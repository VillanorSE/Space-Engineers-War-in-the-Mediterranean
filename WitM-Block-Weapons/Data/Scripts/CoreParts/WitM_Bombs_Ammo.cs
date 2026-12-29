// Aerial bomb WeaponCore ammo definitions (Stage 2 owner-approved War Thunder-scaled table):
// 250 lb HE, 500 lb HE/AP, 1000 lb HE/AP, plus matching shrapnel fragment definitions.
// Vanilla SE explosion particles and sounds only; DamageVoxels = false so runways are not cratered.
// WC applies EndOfLife only to a grid the round's path touches, so a ground hit gets no area damage.
// Ground splash comes from the shrapnel: an upward half dome, each piece bursts on a grid hit and fades with distance.
// Large light armor, direct hit: 250 lb hurts 3x3x1 but breaks nothing, 500 lb breaks 5 or more of 3x3x1, 1,000 lb all 3x3x1 and hurts the ring and the layer below.
// AP: 500 lb 3 light or 2 heavy blocks deep, 1,000 lb 3 deep, 3 wide at the bottom in light armor and 1 wide in heavy.
// _Core = second charge of the 500 and 1,000 lb HE: falls through the first hole, bursts one layer down and throws the shrapnel.
// 1,000 lb HE _Core is the exception to the 2.4 rule: a full ball (radius 6 = depth 6) so it reaches as far as the 500 on vehicles; its Large 0.55 tunes ships.
// Keep the _Core at 60 m/s: faster, it bursts deeper in the ground and the soil eats the shrapnel.
// Keep EndOfLife Depth at 2.4 (one large layer): at 2.5 WC takes two. Grids Small tunes vehicles, Grids Large ships.
// AccelPerSec 0.3 keeps a bomb dropped from a standstill off the exact line to the planet centre; on that line WC misses the ground.
// Fragment Offset -2.0: WC can place a slow ground hit up to 1.5 m deep, and shrapnel must start above the surface.
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.Falloff;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.AoeShape;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.TracerBaseDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;

namespace Scripts
{
    partial class Parts
    {
        private AmmoDef WitM_Bomb_250_HE => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Bomb",
            AmmoRound = "WitM_Bomb_250_HE",
            TerminalName = "250 lb HE",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 100f,
            Mass = 110f,
            Health = 20,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_250_Frag",
                Fragments = 115,
                Degrees = 190,
                Reverse = true,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 0.3f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1f,
                    Heavy = 0.75f,
                    NonArmor = -1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 3.4f,
                    Damage = 1750f,
                    Depth = 2.4f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 30,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 0.90f,
                    CustomParticle = "WitM_Explosion_Bomb_Small",
                    CustomSound = "ArcWepSmallWarheadExpl",
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 2400,
                AccelPerSec = 0.3f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Bombs\\WitM_Bomb_250.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "WitM_Blast_Medium",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_500_HE => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Bomb500",
            AmmoRound = "WitM_Bomb_500_HE",
            TerminalName = "500 lb HE",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 800f,
            Mass = 225f,
            Health = 40,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_500_HE_Core",
                Fragments = 1,
                Degrees = 0,
                Reverse = false,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 0.6f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1f,
                    Heavy = 1f,
                    NonArmor = -1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 6.5f,
                    Damage = 2970f,
                    Depth = 2.4f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 30,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 1.10f,
                    CustomParticle = "WitM_Explosion_Bomb_Medium",
                    CustomSound = "ArcWepLrgWarheadExpl",
                    Shape = Diamond,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 2400,
                AccelPerSec = 0.3f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Bombs\\WitM_Bomb_500.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "WitM_Blast_Large",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "WitM_Blast_LargeGround",
                WaterHitSound = "WitM_Blast_LargeWater",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_500_HE_Core => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_500_HE_Core",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 20f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_500_HE_Frag",
                Fragments = 190,
                Degrees = 190,
                Reverse = true,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.02f,
                    Small = 1f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1f,
                    Heavy = 1f,
                    NonArmor = -1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 6f,
                    Damage = 1500f,
                    Depth = 6f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = false,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 20,
                AccelPerSec = 0f,
                DesiredSpeed = 60f,
                MaxTrajectory = 12f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_500_AP => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Bomb500",
            AmmoRound = "WitM_Bomb_500_AP",
            TerminalName = "500 lb AP",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 7700f,
            Mass = 225f,
            Health = 50,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 3,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_500_AP_Frag",
                Fragments = 60,
                Degrees = 190,
                Reverse = true,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 0.30f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 0.75f,
                    Heavy = 3.00f,
                    NonArmor = 1.1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 4f,
                    Damage = 3600f,
                    Depth = 5f,
                    MaxAbsorb = 0f,
                    Falloff = InvCurve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 30,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 0.85f,
                    CustomParticle = "WitM_Explosion_Bomb_Small",
                    CustomSound = "ArcWepSmallWarheadExpl",
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 2400,
                AccelPerSec = 0.3f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Bombs\\WitM_Bomb_500.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "WitM_Blast_Medium",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_1000_HE => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Bomb1000",
            AmmoRound = "WitM_Bomb_1000_HE",
            TerminalName = "1000 lb HE",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 1500f,
            Mass = 450f,
            Health = 80,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_1000_HE_Core",
                Fragments = 1,
                Degrees = 0,
                Reverse = false,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 0.65f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1f,
                    Heavy = 1f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 5.05f,
                    Damage = 3450f,
                    Depth = 2.4f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 30,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 1.35f,
                    CustomParticle = "WitM_Explosion_Bomb_Large",
                    CustomSound = "ArcWepLrgWarheadExpl",
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 2400,
                AccelPerSec = 0.3f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Bombs\\WitM_Bomb_1000.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "WitM_Blast_Large",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "WitM_Blast_LargeGround",
                WaterHitSound = "WitM_Blast_LargeWater",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_1000_HE_Core => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_1000_HE_Core",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 50f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_1000_HE_Frag",
                Fragments = 275,
                Degrees = 190,
                Reverse = true,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.55f,
                    Small = 1.0f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1f,
                    Heavy = 1f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 6f,
                    Damage = 1550f,
                    Depth = 6f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = false,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 20,
                AccelPerSec = 0f,
                DesiredSpeed = 60f,
                MaxTrajectory = 12f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_1000_AP => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Bomb1000",
            AmmoRound = "WitM_Bomb_1000_AP",
            TerminalName = "1000 lb AP",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 17000f,
            Mass = 450f,
            Health = 100,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.25f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 3,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            Fragment = new FragmentDef
            {
                AmmoRound = "WitM_Bomb_1000_AP_Frag",
                Fragments = 90,
                Degrees = 190,
                Reverse = true,
                DropVelocity = true,
                Offset = -2.0f,
                Radial = 0f,
                MaxChildren = 0,
                IgnoreArming = false,
                TimedSpawns = new TimedSpawnDef
                {
                    Enable = false,
                },
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 1f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 0.30f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 0.75f,
                    Heavy = 3.00f,
                    NonArmor = 1.15f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Energy,
                    Detonation = Energy,
                    Shield = Energy,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 3.4f,
                    Damage = 4900f,
                    Depth = 2.4f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 30,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 0.90f,
                    CustomParticle = "WitM_Explosion_Bomb_Medium",
                    CustomSound = "ArcWepLrgWarheadExpl",
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 2400,
                AccelPerSec = 0.3f,
                DesiredSpeed = 250f,
                MaxTrajectory = 20000f,
                GravityMultiplier = 1f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Bombs\\WitM_Bomb_1000.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = false,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "WitM_Blast_Large",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "WitM_Blast_LargeGround",
                WaterHitSound = "WitM_Blast_LargeWater",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Bomb_250_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_250_Frag",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 140f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 2f,
                    MinMultipler = 0.15f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.15f,
                    Small = 0.18f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1.0f,
                    Heavy = 0.35f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 1.25f,
                    Damage = 400f,
                    Depth = 1.25f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 10,
                AccelPerSec = 0f,
                DesiredSpeed = 450f,
                MaxTrajectory = 18f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0.35f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 1.6f,
                        Width = 0.04f,
                        Color = Color(red: 12f, green: 5f, blue: 1.5f, alpha: 1f),
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 0f,
                HitPlayShield = false,
            },
        };

        private AmmoDef WitM_Bomb_500_HE_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_500_HE_Frag",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 200f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 3f,
                    MinMultipler = 0.15f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.07f,
                    Small = 0.9f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1.0f,
                    Heavy = 0.40f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 1.5f,
                    Damage = 600f,
                    Depth = 1.5f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 12,
                AccelPerSec = 0f,
                DesiredSpeed = 500f,
                MaxTrajectory = 25f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0.35f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 1.6f,
                        Width = 0.04f,
                        Color = Color(red: 12f, green: 5f, blue: 1.5f, alpha: 1f),
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 0f,
                HitPlayShield = false,
            },
        };

        private AmmoDef WitM_Bomb_500_AP_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_500_AP_Frag",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 260f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 2f,
                    MinMultipler = 0.15f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.15f,
                    Small = 0.35f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1.0f,
                    Heavy = 0.75f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 1.0f,
                    Damage = 300f,
                    Depth = 1.0f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 8,
                AccelPerSec = 0f,
                DesiredSpeed = 550f,
                MaxTrajectory = 16f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0.35f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 1.6f,
                        Width = 0.04f,
                        Color = Color(red: 12f, green: 5f, blue: 1.5f, alpha: 1f),
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 0f,
                HitPlayShield = false,
            },
        };

        private AmmoDef WitM_Bomb_1000_HE_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_1000_HE_Frag",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 260f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 4f,
                    MinMultipler = 0.15f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.15f,
                    Small = 0.35f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1.0f,
                    Heavy = 0.45f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 2.0f,
                    Damage = 900f,
                    Depth = 2.0f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 14,
                AccelPerSec = 0f,
                DesiredSpeed = 550f,
                MaxTrajectory = 35f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0.35f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 1.6f,
                        Width = 0.04f,
                        Color = Color(red: 12f, green: 5f, blue: 1.5f, alpha: 1f),
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 0f,
                HitPlayShield = false,
            },
        };

        private AmmoDef WitM_Bomb_1000_AP_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Bomb_1000_AP_Frag",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 350f,
            Mass = 1f,
            Health = 0,
            BackKickForce = 0f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            Synchronize = false,
            HeatModifier = -1f,
            NpcSafe = false,
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 0.1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 1,
                CountBlocks = true,
                SkipBlocksForAOE = true,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 1,
                VoxelHitModifier = 1,
                Characters = 1f,
                FallOff = new FallOffDef
                {
                    Distance = 2f,
                    MinMultipler = 0.15f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.15f,
                    Small = 0.35f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = 1.0f,
                    Heavy = 0.85f,
                    NonArmor = 1.25f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            AreaOfDamage = new AreaOfDamageDef
            {
                ByBlockHit = new ByBlockHitDef
                {
                    Enable = false,
                },
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 1.25f,
                    Damage = 450f,
                    Depth = 1.25f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = true,
                    NoSound = true,
                    Shape = Round,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                TargetLossDegree = 0f,
                TargetLossTime = 0,
                MaxLifeTime = 10,
                AccelPerSec = 0f,
                DesiredSpeed = 600f,
                MaxTrajectory = 22f,
                GravityMultiplier = 0f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 0.35f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "",
                    },
                },
                Lines = new LineDef
                {
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 1.6f,
                        Width = 0.04f,
                        Color = Color(red: 12f, green: 5f, blue: 1.5f, alpha: 1f),
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = false,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "",
                HitSound = "",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 0f,
                HitPlayShield = false,
            },
        };
    }
}
