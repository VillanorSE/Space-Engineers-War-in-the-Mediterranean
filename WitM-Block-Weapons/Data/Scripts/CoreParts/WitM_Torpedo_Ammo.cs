// WitM aerial torpedo (Fiume W 450 x 5.46), one WitM_Ammo_Torpedo per rack. Four stages chained by fragments:
//  Air:    falls like a bomb for at most 5.5 s; a water hit spawns Settle 3 m ahead, anything else is a dud.
//  Settle: 1.5 s, dives to 3 m and levels out, straight ahead; unarmed.
//  Aim:    10 s, turns at most 1.5 deg/s onto a collision course with the target the rack held at release (30 deg cone,
//          one target); makes up about 5 deg of aim error, so the pilot must lead the ship.
//          Arms 150 m after water entry; blows up on a hit.
//  Run:    straight on at 2 m depth to 4 km total; blows up on a hit, sinks at the end.
// 52 m/s = 40 kn x 2.54, WitM's ship speed factor (D-055). Stage design and drop limits: se-mod-production
// tools/assets/block-weapons/torpedo/sim_wc_torpedo.py. Needs Water Mod for the water particles.
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.Conditions;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.UpRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.FwdRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ReInitCondition;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.RelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ConditionOperators;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.StageEvents;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.Falloff;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.AoeShape;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.TracerBaseDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;

namespace Scripts
{
    partial class Parts
    {
        private const float TorpSpeed = 52f;
        private const string TorpModelAir = "\\Models\\WitM\\Torpedo\\WitM_Torpedo.mwm";
        private const string TorpModelRun = "\\Models\\WitM\\Torpedo\\WitM_Torpedo_Run.mwm";

        // keeps the nose `depth` m under the water, aiming `lead` m ahead along `fwd`
        private ApproachDef TorpDepth(double depth, double lead, FwdRelativeTo fwd, bool adjustFwd, Conditions end, double endValue,
            ReInitCondition restart) => new ApproachDef
        {
            RestartCondition = restart,
            Operators = StartEnd_And,
            CanExpireOnceStarted = false,
            ForceRestart = false,
            StartCondition1 = Ignore,
            StartCondition2 = Ignore,
            EndCondition1 = end,
            EndCondition2 = Ignore,
            EndCondition3 = Ignore,
            End1Value = endValue,
            StartEvent = DoNothing,
            EndEvent = DoNothing,
            Forward = fwd,
            AdjustForward = adjustFwd,
            Up = UpRelativeToGravity,
            AdjustUp = true,
            PositionB = Surface,
            PositionC = Surface,
            AdjustPositionB = true,
            AdjustPositionC = true,
            LeadRotateElevatePositionB = false,
            LeadRotateElevatePositionC = true,
            Elevation = Surface,
            ElevationRelativeToC = true,
            TrajectoryRelativeToB = false,
            DesiredElevation = -depth,
            LeadDistance = lead,
            PushLeadByTravelDistance = false,
            AccelMulti = 1,
            SpeedCapMulti = 1,
            TotalAccelMulti = 0,
            DeAccelMulti = 0,
            Orbit = false,
            NoTimedSpawns = false,
            DisableAvoidance = true,
        };

        // never picks its own target (WeaponCore ignores the HUD selection when it does); it keeps the rack's target
        private SmartsDef TorpSmarts(double aggressiveness, float degPerSec, bool oneTarget) => new SmartsDef
        {
            Inaccuracy = 0,
            Aggressiveness = aggressiveness,
            NavAcceleration = -1,
            MaxLateralThrust = 1,
            SteeringLimit = 0,
            DegreesPerSecLimit = degPerSec,
            TrackingDelay = 0,
            MaxChaseTime = 0,
            OverideTarget = false,
            MaxTargets = oneTarget ? 1 : 0,
            NoTargetExpire = false,
            KeepAliveAfterTargetLoss = true,
            NoTargetApproach = true,
            Roam = false,
            FocusOnly = false,
            NoSteering = false,
            AltNavigation = false,
            InheritShooterSpeed = false,
            BleedInheritedSpeed = false,
        };

        private DamageScaleDef TorpScales => new DamageScaleDef
        {
            MaxIntegrity = 0f,
            DamageVoxels = false,
            SelfDamage = false,
            HealthHitModifier = 1,
            VoxelHitModifier = 1,
            Characters = 1f,
            FallOff = new FallOffDef { Distance = 0f, MinMultipler = 1f },
            Grids = new GridSizeDef { Large = 1f, Small = 0.5f },
            Armor = new ArmorDef { Armor = -1f, Light = 1f, Heavy = 1f, NonArmor = -1f },
            Shields = new ShieldDef { Modifier = 1f, Type = Default, BypassModifier = -1f },
            DamageType = new DamageTypes { Base = Kinetic, AreaEffect = Energy, Detonation = Energy, Shield = Energy },
            Deform = new DeformDef { DeformType = HitBlock, DeformDelay = 30 },
        };

        private EndOfLifeDef TorpWarhead(int armingTicks) => new EndOfLifeDef
        {
            Enable = true,
            Radius = 8f,
            Damage = 25000f,
            Depth = 6f,
            MaxAbsorb = 0f,
            Falloff = Curve,
            ArmOnlyOnHit = true,
            MinArmingTime = armingTicks,
            NoVisuals = false,
            NoSound = false,
            ParticleScale = 1f,
            CustomParticle = "WaterBlast",
            CustomSound = "WitM_Blast_LargeWater",
            Shape = Round,
        };

        // wakeLift: metres above the nose (model up) where the wake is drawn, about the water surface; 0 = no wake
        private GraphicDef TorpGraphics(string model, string waterHit, double wakeLift) => new GraphicDef
        {
            ModelName = model,
            VisualProbability = 1f,
            ShieldHitDraw = false,
            Particles = new AmmoParticleDef
            {
                Ammo = new ParticleDef
                {
                    Name = wakeLift > 0 ? "WitM_TorpedoWake" : "",
                    Color = Color(red: 1f, green: 1f, blue: 1f, alpha: 1),
                    Offset = Vector(x: 0, y: wakeLift, z: 3),   // z 3 = from the tail
                    DisableCameraCulling = true,                 // keeps emitting while only the trail is on screen
                    Extras = new ParticleOptionDef { Loop = true, Restart = false, MaxDistance = 4000, MaxDuration = 0, Scale = 1f },
                },
                Hit = new ParticleDef { Name = "" },
                WaterHit = new ParticleDef
                {
                    Name = waterHit,
                    Color = Color(red: 1f, green: 1f, blue: 1f, alpha: 1),
                    Offset = Vector(x: 0, y: 0, z: 0),
                    Extras = new ParticleOptionDef { Loop = false, Restart = false, MaxDistance = 3000, MaxDuration = 0, Scale = 1.5f, HitPlayChance = 1f },
                },
            },
            Lines = new LineDef
            {
                Tracer = new TracerBaseDef { Enable = false },
                Trail = new TrailDef { Enable = false },
            },
        };

        private AmmoAudioDef TorpAudio => new AmmoAudioDef
        {
            TravelSound = "",
            HitSound = "",
            ShotSound = "",
            ShieldHitSound = "",
            PlayerHitSound = "",
            VoxelHitSound = "",
            FloatingHitSound = "",
            WaterHitSound = "",
            HitPlayChance = 1f,
            HitPlayShield = true,
        };

        private AmmoDef WitM_Torpedo_Air => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Torpedo",
            AmmoRound = "WitM_Torpedo_Air",
            TerminalName = "Torpedo: drop flying level, 10-100 m above water",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 500f,
            Mass = 1000f,
            Health = 20,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            UnderwaterOnly = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef { Shape = LineShape, Diameter = 0.45f },
            ObjectsHit = new ObjectsHitDef { MaxObjectsHit = 1, CountBlocks = true, SkipBlocksForAOE = true },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Torpedo_Settle",
                Fragments = 1,
                Degrees = 0,
                Reverse = false,
                DropVelocity = true,
                Offset = 3f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                ArmWhenHit = false,
                TimedSpawns = new TimedSpawnDef { Enable = false },
            },
            DamageScales = TorpScales,
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef { Enable = false },
                // only here so a hit (the water counts) releases the settle stage; no blast of its own
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 0.1f,
                    Damage = 1f,
                    Depth = 0.1f,
                    MaxAbsorb = 0f,
                    Falloff = Linear,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    ParticleScale = 1f,
                    CustomParticle = "",
                    CustomSound = "",
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 330,
                AccelPerSec = 0.000001f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = TorpGraphics(TorpModelAir, "WaterSplashSmall", 0),   // no wake in the air
            AmmoAudio = TorpAudio,
        };

        private AmmoDef WitM_Torpedo_Settle => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Torpedo_Settle",
            TerminalName = "Torpedo (settle)",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 500f,
            Mass = 1000f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            UnderwaterOnly = true,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef { Shape = LineShape, Diameter = 0.45f },
            ObjectsHit = new ObjectsHitDef { MaxObjectsHit = 1, CountBlocks = true, SkipBlocksForAOE = true },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Torpedo_Aim",
                Fragments = 1,
                Degrees = 0,
                Reverse = false,
                DropVelocity = true,
                Offset = 0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = true,
                ArmWhenHit = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = true,
                    Interval = 0,
                    StartTime = 90,
                    MaxSpawns = 1,
                    Proximity = 0,
                    ParentDies = true,
                    PointAtTarget = false,
                    GroupSize = 0,
                    GroupDelay = 0,
                },
            },
            DamageScales = TorpScales,
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef { Enable = false },
                EndOfLife = new EndOfLifeDef { Enable = false },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = Smart,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 200,
                AccelPerSec = 60f,
                DesiredSpeed = TorpSpeed,
                MaxTrajectory = 400f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
                Smarts = TorpSmarts(0, 0, false),
                Approaches = new[]
                {
                    TorpDepth(3, 40, ForwardOriginDirection, false, Lifetime, 1e9, Wait),
                },
            },
            AmmoGraphics = TorpGraphics(TorpModelRun, "", 2.5),   // settle dives ~0.5 to 3.4 m
            AmmoAudio = TorpAudio,
        };

        private AmmoDef WitM_Torpedo_Aim => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Torpedo_Aim",
            TerminalName = "Torpedo (aim)",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 1000f,
            Mass = 1000f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            UnderwaterOnly = true,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef { Shape = LineShape, Diameter = 0.45f },
            ObjectsHit = new ObjectsHitDef { MaxObjectsHit = 1, CountBlocks = true, SkipBlocksForAOE = true },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Torpedo_Run",
                Fragments = 1,
                Degrees = 0,
                Reverse = false,
                DropVelocity = true,
                Offset = 0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = true,           // no run stage out of a hit
                ArmWhenHit = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = true,
                    Interval = 0,
                    StartTime = 600,
                    MaxSpawns = 1,
                    Proximity = 0,
                    ParentDies = true,
                    PointAtTarget = false,
                    GroupSize = 0,
                    GroupDelay = 0,
                },
            },
            DamageScales = TorpScales,
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef { Enable = false },
                EndOfLife = TorpWarhead(110),  // ~57 m settle + 110 ticks at 52 m/s = 150 m in the water
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = Smart,
                TargetLossDegree = 30f,
                TargetLossTime = 0,
                MaxLifeTime = 660,
                AccelPerSec = 300f,
                DesiredSpeed = TorpSpeed,
                MaxTrajectory = 900f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
                Smarts = TorpSmarts(40, 1.5f, true),   // strong ProNav on the 10 m carrot: settles on the collision course
                Approaches = new[]
                {
                    // carrot 10 m: steadier depth than 8 m, and breaches less than 12-16 m when chasing a fast ship
                    TorpDepth(3, 10, ForwardOriginDirection, false, ReaquiredTarget, 0, MoveToNext),   // straight until a target
                    TorpDepth(3, 10, ForwardTargetDirection, true, EnemyTargetLoss, 1, MoveToNext),    // 1.5 deg/s onto the collision course
                    TorpDepth(3, 10, ForwardOriginDirection, false, Lifetime, 1e9, Wait),              // lost: back to the entry heading
                },
            },
            AmmoGraphics = TorpGraphics(TorpModelRun, "", 3.3),
            AmmoAudio = TorpAudio,
        };

        private AmmoDef WitM_Torpedo_Run => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Torpedo_Run",
            TerminalName = "Torpedo (run)",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 1000f,
            Mass = 1000f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            UnderwaterOnly = true,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef { Shape = LineShape, Diameter = 0.45f },
            ObjectsHit = new ObjectsHitDef { MaxObjectsHit = 1, CountBlocks = true, SkipBlocksForAOE = true },
            Fragment = new FragmentDef { AmmoRound = "", Fragments = 0 },
            DamageScales = TorpScales,
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef { Enable = false },
                EndOfLife = TorpWarhead(0),
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = Smart,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 4100,
                AccelPerSec = 60f,
                DesiredSpeed = TorpSpeed,
                MaxTrajectory = 3426f,          // 4000 m - 57 m settle - 517 m aim window
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
                Smarts = TorpSmarts(0, 0, false),
                Approaches = new[]
                {
                    TorpDepth(2, 40, ForwardOriginDirection, false, Lifetime, 1e9, Wait),
                },
            },
            AmmoGraphics = TorpGraphics(TorpModelRun, "", 2.3),
            AmmoAudio = TorpAudio,
        };
    }
}
