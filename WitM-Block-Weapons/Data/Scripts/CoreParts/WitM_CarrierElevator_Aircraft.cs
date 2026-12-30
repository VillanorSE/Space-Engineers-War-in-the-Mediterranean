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
        // A sortie is two rounds: this one does the take-off run and the climb-out, then hands over to
        // the fighter in WitM_CarrierElevator_Fighter.cs. Only the fighter may use a steering limit: at walking pace it would
        // swing the take-off run off course.
        // The muzzle is pitched up like the parked plane, so the flying one starts in the same attitude.
        const double ParkedPitchSlope = 0.19765; // tangent of the muzzle's 11.18 degrees, the parked Re.2001's
        const int TakeOffTicks = 480; // a little less than the stages below take

        // The lift's ammo list: one item each (Ammo_WitM_CarrierPlanes.sbc).
        // Every round of a flight is named after its aircraft: also in Hangar (Effects.cs) and in Tags.cs.
        private class PlaneKind
        {
            public string Name, Landing, Item;
            public double ParkedSlope; // tangent of its angle on three wheels
            public double Speed; // level, m/s
            public int Sortie; // ticks from the end of the climb-out to the landing
            public int Earliest; // the same for a plane that may go home before that: no landing follows one that ends sooner
            // Parts of a round cannot move, so each look of the plane is a model of its own, and a flight stage picks one.
            public string Rolling; // wheels down, propeller a blurred disc
            public string Flying; // wheels up
            public string Empty, RollingEmpty; // the same with the bomb gone
            public string Landed; // looks like RollingEmpty; Effects.cs fades it by its file name
            // Red on the left wing tip, green on the right, white on the tail. With the wheels down also a white lamp under the left wing.
            public string Lights, LandingLights;
            public string Airborne { get { return Name + " Airborne"; } }
        }

        const string PlaneModels = "\\Models\\WitM\\CarrierElevator\\WitM_CarrierElevator_";

        private static readonly PlaneKind Re2001 = new PlaneKind
        {
            Name = "Re.2001 Fighter", Landing = "Re.2001 Landing", Item = "WitM_Ammo_Re2001", ParkedSlope = ParkedPitchSlope, Speed = LevelSpeed, Sortie = SortieTicks, Earliest = NothingLeft + 800,
            Rolling = PlaneModels + "Plane_Roll.mwm", Flying = PlaneModels + "Plane_Flight.mwm",
            Empty = PlaneModels + "Plane_Flight.mwm", RollingEmpty = PlaneModels + "Plane_Roll.mwm", Landed = PlaneModels + "Plane_Landed.mwm",
            Lights = "WitM_CarrierElevator_PlaneLights", LandingLights = "WitM_CarrierElevator_PlaneLandingLights",
        };

        private static readonly PlaneKind V156 = new PlaneKind
        {
            Name = "V-156 Dive Bomber", Landing = "V-156 Landing", Item = "WitM_Ammo_V156FBomber", ParkedSlope = 0.15964, Speed = BomberSpeed, Sortie = BomberSortie, Earliest = 1200, // 9.07 degrees
            Rolling = PlaneModels + "V156_Roll.mwm", Flying = PlaneModels + "V156_Flight.mwm",
            Empty = PlaneModels + "V156_Empty.mwm", RollingEmpty = PlaneModels + "V156_Return.mwm", Landed = PlaneModels + "V156_Landed.mwm",
            Lights = "WitM_CarrierElevator_V156Lights", LandingLights = "WitM_CarrierElevator_V156LandingLights",
        };

        private AmmoDef TakeOff(PlaneKind plane)
        {
            return new AmmoDef
            {
                AmmoMagazine = plane.Item,
                AmmoRound = plane.Name,
                TerminalName = plane.Name,
                BaseDamage = 1f,
                Mass = 0f,
                Health = PlaneHealth,
                HardPointUsable = true,
                GridsTargetSeekersTargetingThis = true, // so ships and planes can find it
                Fragment = new FragmentDef { AmmoRound = plane.Airborne, Fragments = 1 },
                AreaOfDamage = new AreaOfDamageDef
                {
                    EndOfLife = new EndOfLifeDef { MinArmingTime = TakeOffTicks }, // shot down before this: no fighter appears
                },
                Sync = PlaneSync,
                Shape = new ShapeDef { Shape = LineShape, Diameter = 1 },
                DamageScales = PlaneDamage,
                Trajectory = new TrajectoryDef
                {
                    Guidance = Smart,
                    MaxLifeTime = 10800,
                    AccelPerSec = 15f, // the take-off run: about 46 m/s after 70 m
                    DesiredSpeed = (float)plane.Speed - 5, // below the next round's, or WeaponCore would double that round's limit
                    SpeedVariance = Random(-5, 1),
                    MaxTrajectory = 20000f,
                    GravityMultiplier = 0.001f, // lets the model bank against gravity; the plane itself does not sink
                    Smarts = new SmartsDef
                    {
                        Aggressiveness = 2.5f,
                        NavAcceleration = -1f,
                        MaxLateralThrust = 1,
                        TrackingDelay = 0, // the stages steer from the first tick
                        MinTurnSpeed = 0,
                        OverideTarget = false,
                        NoTargetApproach = true,
                        KeepAliveAfterTargetLoss = true,
                        IgnoreAntiSmarts = true,
                    },
                    Approaches = new[]
                    {
                        With(plane.Rolling, MarkParked(plane.ParkedSlope)), With(plane.Rolling, RollTailDown), With(plane.Rolling, RollTailUp),
                        With(plane.Rolling, ClimbOut(60, 1)), With(plane.Flying, ClimbOut(210, 1)),
                        With(plane.Flying, ClimbOut(30, 20)), With(plane.Flying, FaceTarget),
                    },
                },
                AmmoGraphics = PlaneGraphics(plane.Rolling, plane.LandingLights),
                AmmoAudio = new AmmoAudioDef { TravelSound = global::WitM_CarrierElevator.Effects.ScriptedSound ? "" : "WitM_CarrierElevatorEngineFlying" },
            };
        }

        // A hit takes 1 (WitM 20 and 37 mm), 0.15 (7.7 mm) or 0.5 (12.7 mm, and all other mods' AA guns up to 40 mm), less with
        // distance. At 20 a dozen AA guns needed about 5 times the hits expected.
        const float PlaneHealth = 4f;

        private static DamageScaleDef PlaneDamage => new DamageScaleDef
        {
            SelfDamage = false,
            Characters = -1f,
            Grids = new GridSizeDef { Large = -1f, Small = -1f },
            Armor = new ArmorDef { Armor = -1f, Light = -1f, Heavy = -1f, NonArmor = -1f },
            DamageType = new DamageTypes { Base = Kinetic, AreaEffect = Kinetic, Detonation = Kinetic, Shield = Kinetic },
            Deform = new DeformDef { DeformType = NoDeform },
        };

        // In a round with stages every stage has to pick one. WeaponCore puts the model of a round that is shot down or ends in a stage
        // among the round's own (ModelName), where the next plane would find it: wheels up on the deck, or fading all the way home.
        private static GraphicDef PlaneGraphics(string model, string lights)
        {
            return new GraphicDef
            {
                ModelName = model,
                VisualProbability = 1f,
                Particles = new AmmoParticleDef
                {
                    Ammo = new ParticleDef { Name = lights, Extras = new ParticleOptionDef { Scale = 1f, MaxDistance = 3000, Restart = true } },
                },
            };
        }

        const int MarkParkedId = 0;
        const int RollTailDownId = 1;

        private static ApproachDef With(string model, ApproachDef stage)
        {
            stage.AlternateModel = model;
            return stage;
        }

        // One tick: stores a point far ahead where the nose of the parked plane points.
        private ApproachDef MarkParked(double slope)
        {
            var stage = DeckStage();
            stage.DesiredElevation = FarAhead * (slope - ParkedPitchSlope);
            stage.End1Value = 0;
            stage.EndEvent = StorePositionC;
            stage.StoredEndType = StoredEndLocalPosition;
            stage.ModelForwards = ModelOriginForwards;
            stage.ModelMaximumAngleToRotate = 36000; // takes its attitude at once
            return stage;
        }

        // First 1.25 s: along the deck with the tail wheel down, to 19 m/s.
        private ApproachDef RollTailDown
        {
            get
            {
                var stage = DeckStage();
                stage.StartEvent = StorePositionC; // a point far ahead of the bow, level with the deck and fixed to the ship
                stage.StoredStartType = StoredStartLocalPosition;
                stage.End1Value = 75;
                stage.ModelForwards = ModelStoredEndLocalPosition;
                stage.StoredEndId = MarkParkedId;
                stage.ModelMaximumAngleToRotate = 36000;
                return stage;
            }
        }

        // Then the tail comes up as it gains speed, level at about 38 m/s.
        private ApproachDef RollTailUp
        {
            get
            {
                var stage = DeckStage();
                stage.End1Value = 110;
                stage.ModelForwards = ModelNone;
                stage.ModelMaximumAngleToRotate = 9;
                return stage;
            }
        }

        private ApproachDef DeckStage()
        {
            var stage = StraightStage();
            stage.Up = UpRelativeToBlock; // the muzzle's up, so the point ahead comes out level with the deck
            stage.DesiredElevation = -FarAhead * ParkedPitchSlope;
            stage.ModelUp = ModelOriginUp;
            return stage;
        }

        // Aims at a point that stays far ahead of the plane. Far, because WeaponCore steers for the target's speed even here:
        // at 500 m a fast target would pull the plane off the deck.
        private ApproachDef StraightStage()
        {
            var stage = FlightStage();
            stage.EndCondition1 = RelativeLifetime;
            stage.PositionB = PositionA;
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.LeadDistance = FarAhead;
            stage.Elevation = Nothing;
            stage.AccelMulti = 1;
            return stage;
        }

        // 11 degrees up, in the direction of the bow. When the ship turns, the plane turns with it, and harder in the second part:
        // the fighter takes its own direction for the ship's, and the landing works out the angle of the deck from it.
        private ApproachDef ClimbOut(int ticks, double accel)
        {
            var stage = StraightStage();
            stage.Forward = ForwardStoredStartLocalPosition;
            stage.StoredStartId = RollTailDownId;
            stage.Up = UpRelativeToShooter;
            stage.DesiredElevation = FarAhead * ParkedPitchSlope;
            stage.AccelMulti = accel;
            stage.End1Value = ticks;
            return stage;
        }

        // One tick, too short to turn it. The next round starts with the point this one steers for as its target's place. With the point far ahead
        // enemy ships took it for out of their range, and their fighters never saw a plane unless it was after their own ship.
        private ApproachDef FaceTarget
        {
            get
            {
                var stage = HoldWings(AtTarget());
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 0;
                stage.AccelMulti = 0.1;
                stage.EndEvent = EndProjectile; // the fighter takes over
                return stage;
            }
        }

        // In multiplayer the server flies the planes and corrects the players' copies.
        private static SynchronizeDef PlaneSync => new SynchronizeDef
        {
            Full = true,
            PointDefense = true,
            OnHitDeath = true,
            PositionSyncInterval = 60,
            PositionPatchWindow = 30,
        };

        private ApproachDef FlightStage()
        {
            return new ApproachDef
            {
                RestartCondition = MoveToNext,
                Operators = StartAnd_EndOr,
                CanExpireOnceStarted = false,
                StartCondition1 = Spawn,
                StartCondition2 = Ignore,
                EndCondition1 = Ignore,
                EndCondition2 = Ignore,
                EndCondition3 = Ignore,
                EndCondition4 = Ignore,
                EndCondition5 = Ignore,
                StartEvent = DoNothing,
                EndEvent = DoNothing,
                Forward = ForwardOriginDirection,
                Up = UpRelativeToGravity,
                PositionB = Shooter,
                PositionC = Shooter,
                Elevation = Shooter,
                ElevationRelativeToC = true,
                AdjustForward = true,
                AdjustUp = true,
                AdjustPositionB = true,
                AdjustPositionC = true,
                AlternateModelForwardUp = true, // banks into its turns
                ModelForwards = ModelNone,
                ModelUp = ModelAcceleration,
                ModelMaximumAngleToRotate = 100, // degrees per second, nose and wings alike. At 60 it seemed to slide through its turns, 240 was jarring
                AccelMulti = 2,
                SpeedCapMulti = 1f,
                NoTimedSpawns = true,
                DisableAvoidance = true,
                SelfPhasing = true, // passes through its own ship
                IgnoreAntiSmart = true,
            };
        }
    }
}
