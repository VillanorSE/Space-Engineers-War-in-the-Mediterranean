using System;
using System.Collections.Generic;
using System.Linq;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.AoeShape;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.Falloff;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.CustomScalesDef.SkipMode;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EjectionDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EjectionDef.SpawnType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.EwarMode;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.EwarType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.PushPullDef.Force;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef.TimedSpawnDef.PointTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.AdvBillboardsDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.DecalDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.TracerBaseDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.PatternDef.PatternModes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ConditionOperators;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.Conditions;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.FwdRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ReInitCondition;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.RelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.StageEvents;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.UpRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ModelRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;
using static VRageRender.MyBillboard.BlendTypeEnum;

namespace Scripts
{
    partial class Parts
    {
        // The way home, a round of its own: level around the ship until it is behind it, down the centre line of the deck, touchdown, and an
        // arrestor wire stops it behind the lift, see LiftKind. It gives no lead (Aggressiveness 0), so an enemy that WeaponCore still tracks cannot pull it aside.
        // Everything is measured from the lift in the ship's own frame, so it follows a ship that moves or turns.
        // "Behind" is metres behind the lift's centre, "height" is metres of the main wheels above the deck.
        double StopBehind => _lift.StopBehind; // where the wheels stop
        double GlideFoot => StopBehind + _lift.FootBehind; // behind: where the glide path meets the deck
        double WireCatches => StopBehind + 25.5; // behind: 34 m/s to a stop in 25 m, 2.3 g
        double LastLook => StopBehind + 97.5; // behind: too far off the centre line here, it goes around
        double SlowFrom => StopBehind + 257.5; // behind: the last stretch at approach speed
        const double GlideSlope = 0.09;
        const double ApproachSpeed = 34; // m/s; 80 is full speed in the circuit
        const float AlignSpeed = 0.9f;
        const double CircuitRadius = 1100, CircuitHeight = 150; // WeaponCore adds the ship's own radius
        double BrakeFrom => StopBehind + 937.5; // behind: from full speed
        double BrakeTo => StopBehind + 387.5; // to approach speed
        const double SpeedStep = 1.5; // m/s from one braking stage to the next
        const double FarAhead = 1e7; // so far that neither the plane's place nor an enemy's speed changes the direction
        const int LandingTicks = 18000;
        const int PropellerStops = 150; // ticks after the plane has stopped

        // The propeller's last turn, 15 degrees at a time: ticks that each place is shown. A model for each place, and with three blades
        // the ninth looks like the first.
        static readonly int[] LastTurn = { 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 5, 5, 6, 7, 9 };

        const int MarkStartId = 0;
        const int MarkSternId = 1;
        const int MarkLevelId = 2;
        const int MarkBowId = 3;
        const int MarkAttitudeId = 4;
        const int CircuitId = 5;
        const int BehindShipId = 6;
        const int CircuitOnId = 7;
        const int ClimbHomeId = 8;
        const int LineUpId = 9;

        private AmmoDef Re2001Landing => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = LandingRound,
            BaseDamage = 1f,
            Mass = 0f,
            Health = PlaneHealth,
            HardPointUsable = false,
            GridsTargetSeekersTargetingThis = true, // so ships and planes can find it
            Shape = new ShapeDef { Shape = LineShape, Diameter = 1 },
            DamageScales = Harmless(PlaneDamage),
            Sync = PlaneSync,
            Trajectory = new TrajectoryDef
            {
                Guidance = Smart,
                MaxLifeTime = LandingTicks,
                AccelPerSec = 15f,
                DesiredSpeed = 80,
                MaxTrajectory = 40000f,
                GravityMultiplier = 0.001f, // lets the model bank against gravity; the plane itself does not sink
                Smarts = new SmartsDef
                {
                    Aggressiveness = 0,
                    NavAcceleration = -1f,
                    MaxLateralThrust = 1,
                    SteeringLimit = 88,
                    NoTargetApproach = true,
                    KeepAliveAfterTargetLoss = true,
                    IgnoreAntiSmarts = true,
                },
                Approaches = LandingStages(),
            },
            AmmoGraphics = PlaneGraphics(PlaneRolling, LandingLights),
            AmmoAudio = new AmmoAudioDef { TravelSound = global::WitM_CarrierElevator.EngineSound.Scripted ? "" : "WitM_CarrierElevatorEngineFlying" },
        };

        // It hits nothing. WeaponCore gives this round the fighter's last target, also an enemy plane that is gone, and that one's place in
        // memory can by then be this very round's: it then hit itself, and the winner of a dogfight vanished instead of landing.
        private static DamageScaleDef Harmless(DamageScaleDef damage)
        {
            damage.MaxIntegrity = 0.001f;
            return damage;
        }

        private ApproachDef[] LandingStages()
        {
            var stages = new List<ApproachDef> { MarkStart, MarkStern, MarkLevel, MarkBow, MarkAttitude, Circuit, BehindShip, CircuitOn, ClimbHome };
            stages.Add(Glide(BrakeFrom, 80, 300));
            var wheelsDown = stages.Count; // from the first braking step on

            // Down the glide path, slowing in small steps: WeaponCore can only cut the speed at once.
            var steps = (int)((80 - ApproachSpeed) / SpeedStep);
            for (int i = 1; i <= steps; i++)
            {
                var speed = 80 - (80 - ApproachSpeed) * i / steps;
                stages.Add(Glide(BehindAt(speed, ApproachSpeed, 80, BrakeTo, BrakeFrom), speed, 100 + (speed - ApproachSpeed) * 4));
            }
            stages.Add(Glide(SlowFrom, ApproachSpeed, 60));
            stages.Add(Flare(Glide(LastLook, ApproachSpeed, 40)));
            stages.Add(GoAround(LastLook, 12, stages.Count + 1));
            stages.Add(OnDeck(WireCatches + 14, ApproachSpeed));
            stages.Add(OnDeck(WireCatches, ApproachSpeed));

            // The arrestor wire.
            steps = (int)(ApproachSpeed / SpeedStep);
            var parked = stages.Count + steps;
            for (int i = 1; i <= steps; i++)
            {
                var speed = ApproachSpeed * (steps - i + 0.5) / steps;
                var stage = OnDeck(BehindAt(speed, 0, ApproachSpeed, StopBehind, WireCatches), speed);
                stage.EndCondition2 = RelativeLifetime; // on a moving ship: it has come to rest on the deck before the place
                stage.End2Value = 20;
                stages.Add(Branch(stage, Go(stages.Count + 1, end1: Forced), Go(parked, 1)));
            }
            // WeaponCore makes 64 models for every stage that names one, so most of them use the round's own, with its wheels down.
            for (int i = 0; i < wheelsDown; i++)
                stages[i] = With(PlaneFlying, stages[i]);
            stages.Add(Standing(PropellerStops - LastTurn.Sum()));
            for (int i = 0; i < LastTurn.Length; i++)
            {
                var place = (i + 1) % 8;
                stages.Add(With(place == 0 ? PlaneStopped : PlaneSpinning + place + ".mwm", Standing(LastTurn[i])));
            }
            stages.Add(With(PlaneStopped, Parked(stages.Count)));
            return stages.ToArray();
        }

        // Where it reaches a speed when it brakes evenly from one place to the other.
        private static double BehindAt(double speed, double slow, double fast, double slowBehind, double fastBehind)
        {
            return slowBehind + (fastBehind - slowBehind) * (speed * speed - slow * slow) / (fast * fast - slow * slow);
        }

        private double GlideHeight(double behind)
        {
            return Math.Max(behind - GlideFoot, 0) * GlideSlope;
        }

        // A goal behind the lift and above the deck. Up is the direction to a point far ahead of the bow, Forward is the lift's up.
        private ApproachDef BehindLift(double behind, double height)
        {
            var stage = FlightStage();
            stage.Up = UpStoredStartLocalPosition;
            stage.StoredStartId = MarkBowId;
            stage.DesiredElevation = -behind;
            stage.Forward = ForwardRelativeToShooter;
            stage.LeadDistance = _lift.WheelsOnDeck + height;
            stage.LeadRotateElevatePositionC = true;
            stage.Elevation = Nothing;
            stage.StoredEndId = MarkAttitudeId;
            return stage;
        }

        // Flies down the glide path until it is this far behind the lift, steering for a point on the path further on.
        private ApproachDef Glide(double until, double speed, double lookAhead)
        {
            var stage = BehindLift(until - lookAhead, GlideHeight(until - lookAhead));
            stage.SpeedCapMulti = (float)(speed / 80);
            stage.AccelMulti = speed > 79 ? 3 : 12;
            stage.EndCondition1 = DesiredElevation; // measured along the deck, from the lift
            stage.End1Value = until / 2;
            stage.ElevationTolerance = until / 2 - 1;
            stage.ModelUp = speed > 79 ? ModelAcceleration : ModelRelativeToGravity;
            stage.ModelMaximumAngleToRotate = speed > 79 ? 100 : 30;
            return stage;
        }

        // Steers hard and close ahead, so the wheels come down at once and stay on the deck.
        private ApproachDef OnDeck(double until, double speed)
        {
            var stage = Flare(Glide(until, speed, 7));
            stage.AccelMulti = 45;
            return stage;
        }

        // Nose up like the parked plane: it touches down on all three wheels.
        private static ApproachDef Flare(ApproachDef stage)
        {
            stage.ModelForwards = ModelStoredEndLocalPosition;
            stage.ModelUp = ModelRelativeToShooterUp;
            stage.ModelMaximumAngleToRotate = 12;
            return stage;
        }

        // A third of a second straight on. The last thing the fighter did was to fly level in the direction of the bow, so the line
        // back to where this stage began is the direction of the deck. (WeaponCore spreads the round's launch direction like a gun's.)
        private ApproachDef MarkStart
        {
            get
            {
                var stage = FlightStage();
                stage.StartEvent = StorePositionA;
                stage.StoredStartType = Nothing;
                stage.AccelMulti = 0;
                stage.SpeedCapMulti = AlignSpeed;
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 20;
                return stage;
            }
        }

        // The fighter's last direction can be a degree or two off level with the deck, and 55 m behind the lift that is a metre or two of
        // height. The next three stages, one tick each, take the error out. This one stores a point far astern on that line. WeaponCore's
        // Elevation puts it twice as far from the level of the lift as the line is.
        private ApproachDef MarkStern
        {
            get
            {
                var stage = MarkStart;
                stage.StartEvent = DoNothing;
                stage.StoredStartId = MarkStartId;
                stage.Forward = ForwardStoredStartPosition; // back to where MarkStart began
                stage.LeadDistance = 2 * FarAhead;
                stage.LeadRotateElevatePositionC = true;
                stage.Up = UpRelativeToShooter;
                stage.Elevation = Shooter;
                stage.EndEvent = StorePositionC;
                stage.StoredEndType = Target; // means the place it steers for, with the Elevation
                stage.End1Value = 1;
                return stage;
            }
        }

        // Halfway from there to a point twice as far ahead on the line, which is as far off the other way: exactly level with the lift.
        private ApproachDef MarkLevel
        {
            get
            {
                var stage = MarkStart;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = MidPoint;
                stage.StoredStartId = MarkStartId;
                stage.Up = UpStoredStartPosition;
                stage.DesiredElevation = -4 * FarAhead;
                stage.LeadRotateElevatePositionB = true;
                stage.PositionC = StoredEndPosition;
                stage.StoredEndId = MarkSternId;
                stage.Elevation = Nothing;
                stage.End1Value = 1;
                return stage;
            }
        }

        // The same point, far ahead of the bow, fixed to the ship.
        private ApproachDef MarkBow
        {
            get
            {
                var stage = MarkStart;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = StoredStartLocalPosition;
                stage.StoredStartId = MarkLevelId;
                stage.PositionC = StoredStartPosition;
                stage.Elevation = Nothing;
                stage.End1Value = 1;
                return stage;
            }
        }

        // One tick: the same, but where the nose of a parked plane points.
        private ApproachDef MarkAttitude
        {
            get
            {
                var stage = BehindLift(-FarAhead, FarAhead * ParkedPitchSlope);
                stage.AccelMulti = 0;
                stage.SpeedCapMulti = AlignSpeed;
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 1;
                stage.EndEvent = StorePositionC;
                stage.StoredEndType = StoredEndLocalPosition;
                return stage;
            }
        }

        // Level around the ship, from wherever the fight ended, until it comes to the centre line.
        private ApproachDef Circuit
        {
            get
            {
                var stage = FlyCircuit();
                stage.EndCondition1 = DistanceFromPositionC; // from the centre line, at the height of the circuit
                stage.End1Value = 250;
                return Branch(stage, Go(ClimbHomeId, end5: Forced), Go(BehindShipId, 1));
            }
        }

        // One tick: behind the ship it turns in, ahead of it or too close it flies on.
        private ApproachDef BehindShip
        {
            get
            {
                var stage = BehindLift(1500, CircuitHeight);
                stage.LeadRotateElevatePositionB = true;
                stage.EndCondition1 = DesiredElevation; // measured along the deck, from 1500 m behind
                stage.End1Value = 300; // WeaponCore squares both limits, so the lower one has to come out at nothing
                stage.ElevationTolerance = 299;
                stage.EndCondition2 = RelativeLifetime;
                stage.End2Value = 0;
                return Branch(stage, Go(LineUpId, end1: Forced), Go(CircuitOnId, 1));
            }
        }

        private ApproachDef CircuitOn
        {
            get
            {
                var stage = FlyCircuit();
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 600;
                return Branch(stage, Go(ClimbHomeId, end5: Forced), Go(CircuitId, 1));
            }
        }

        private ApproachDef FlyCircuit()
        {
            var stage = BehindLift(-1, CircuitHeight);
            stage.Orbit = true;
            stage.OrbitRadius = CircuitRadius;
            stage.AccelMulti = 3;
            PullUpBelow(ref stage, 60);
            return stage;
        }

        private ApproachDef ClimbHome
        {
            get
            {
                var stage = SteepClimb;
                stage.AccelMulti = 16; // already low when it gets here
                stage.SpeedCapMulti = 1;
                stage.End1Value = 240;
                stage.EndCondition3 = Ignore;
                return Branch(stage, Go(CircuitId, 1));
            }
        }

        // One tick: too far off the centre line, it goes around.
        private ApproachDef GoAround(double behind, double tooFar, int next)
        {
            var stage = BehindLift(behind, GlideHeight(behind));
            stage.SpeedCapMulti = (float)(ApproachSpeed / 80);
            stage.EndCondition1 = DistanceToPositionC; // off the glide path, sideways or up and down
            stage.End1Value = tooFar;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 0;
            return Branch(stage, Go(CircuitId, end1: Forced), Go(next, 1));
        }

        // Stands on the deck. On a moving deck it cannot stand still, so there it goes on at once.
        private ApproachDef Standing(int ticks)
        {
            var stage = Flare(BehindLift(StopBehind, 0));
            stage.SpeedCapMulti = 0.0001f;
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = ticks;
            stage.EndCondition2 = DistanceToEndTrajectory;
            stage.End2Value = 2;
            return stage;
        }

        // The engine has stopped. Then it is gone. The stage goes on to itself: past the last one, WeaponCore turns the model to face the way it
        // moves for one more frame, which on a standing plane can be backwards.
        private ApproachDef Parked(int id)
        {
            var stage = Standing(360 - PropellerStops);
            stage.EndEvent = EndProjectile;
            return Branch(stage, Go(id, 1));
        }
    }
}
