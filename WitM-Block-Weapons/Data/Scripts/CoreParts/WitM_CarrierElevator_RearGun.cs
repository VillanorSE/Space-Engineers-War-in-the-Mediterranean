using System;
using System.Collections.Generic;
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
        // The rear gunner. A plane has one clock and one target for all it fires, and the bomber needs both for its bomb. So the gunner is a round
        // of its own: a new one leaves the plane every quarter of a second, rides along at the gun, looks for the nearest enemies, and fires
        // when it finds one in its field of fire. The bullets lead the target; the spread is what lets it miss.
        const int GunnerTicks = 16; // four shots, 900 rounds a minute
        const int GunnerBurst = 5, GunnerRest = 75; // so many of them in a row, then ticks without
        // The field of fire: a ball of that radius, centred so far behind the tail. 90 to 800 m, up to 53 degrees to every side.
        const double GunnerCentre = 445, GunnerRadius = 355;
        const float GunnerSpread = 3.5f; // degrees, the full cone: 24 m either way at 800 m

        private static string GunnerOf(PlaneKind plane) => plane.Name + " Rear Gunner";

        // The gunner's rounds, for the lift's ammo list.
        private AmmoDef[] RearGun(PlaneKind plane, double up, double back)
        {
            var gun = plane.Name + " Rear Gun";
            var tracer = Mg77;
            var ball = Ball(Mg77);
            var incendiary = Incendiary(Mg77);
            tracer.AmmoRound = gun + BeltNames[0];
            ball.AmmoRound = gun + BeltNames[1];
            incendiary.AmmoRound = gun + BeltNames[2];
            var flash = MuzzleFlash(new PlaneGun { Name = gun, Flash = "WitM_CarrierElevator_Rear_Flash" });

            var gunner = Rider(GunnerOf(plane), GunnerTicks + 1, tracer.AmmoRound, new[] { LookAround, InField, OpenFire, HoldFire });
            gunner.Fragment.AdvOffset = Vector(0, up, back);
            gunner.Fragment.Degrees = GunnerSpread;
            gunner.Fragment.TimedSpawns = new TimedSpawnDef
            {
                Enable = true, StartTime = 4, Interval = 3, MaxSpawns = 4, // a shot every 4 ticks
                Proximity = GunnerCentre + GunnerRadius + 50, PointAtTarget = true, PointType = Lead,
            };
            gunner.Pattern = FiredFromPlane(2, tracer.AmmoRound, flash.AmmoRound, ball.AmmoRound, flash.AmmoRound, incendiary.AmmoRound, flash.AmmoRound);
            gunner.Trajectory.MaxTrajectory = 850; // also how far off it finds an enemy ship or a player's plane
            gunner.Trajectory.Smarts.OverideTarget = true; // its own target, not the plane's
            return new[] { gunner, tracer, ball, incendiary, flash };
        }

        // An invisible round that keeps the plane's speed and course for a moment.
        private AmmoDef Rider(string name, int ticks, string fires, ApproachDef[] stages)
        {
            var rider = EmptyRound(name);
            rider.Fragment = new FragmentDef { AmmoRound = fires, Fragments = 1 };
            rider.Trajectory = new TrajectoryDef
            {
                Guidance = Smart,
                MaxLifeTime = ticks,
                AccelPerSec = 1f,
                DesiredSpeed = 1f, // on top of the plane's
                MaxTrajectory = 1000f,
                Smarts = new SmartsDef { NoSteering = true, NoTargetApproach = true, KeepAliveAfterTargetLoss = true, IgnoreAntiSmarts = true },
                Approaches = stages,
            };
            return rider;
        }

        private ApproachDef LookAround
        {
            get
            {
                var stage = OneTick();
                stage.StartEvent = ForceRetarget;
                return Branch(stage, Go(1, 1));
            }
        }

        private ApproachDef InField
        {
            get
            {
                var stage = OneTick();
                stage.Forward = ForwardOriginDirection; // the plane's nose
                stage.LeadDistance = GunnerCentre;
                stage.EndCondition1 = DistanceFromPositionC;
                stage.End1Value = GunnerRadius;
                stage.EndCondition3 = EnemyTargetLoss;
                stage.End3Value = 0.01;
                return Branch(stage, Go(3, end3: Forced), Go(2, end1: Forced), Go(3, 1));
            }
        }

        private ApproachDef OpenFire
        {
            get
            {
                var stage = AtTarget();
                stage.NoTimedSpawns = false;
                return stage;
            }
        }

        private ApproachDef HoldFire => AtTarget();
    }
}
