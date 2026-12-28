// Rocket for the Fletcher Armaments 4-rocket rack: about half a 250 lb bomb (WitM_Bombs_Ammo.cs in WitM-Block-Weapons) per rocket.
// Same splash method as the bombs: an EndOfLife blast on a hit grid, plus shrapnel for the ground. Change both together.
// Grids Small is under half of the bomb's 0.3 on purpose: at 0.15 a truck loses almost as many blocks as to the bomb, at 0.1 none.
// Measured with tools/rockets/real in se-mod-production.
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
        private AmmoDef WitM_FA_Rocket_HE => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_Rocket",
            AmmoRound = "WitM_Rocket_HE",
            TerminalName = "127 mm Rocket HE",
            HybridRound = false,
            EnergyCost = 0.00001f,
            BaseDamage = 50f,
            Mass = 73f,
            Health = 10,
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
                AmmoRound = "WitM_Rocket_Frag",
                Fragments = 58,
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
                    Small = 0.14f,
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
                    Damage = 875f,
                    Depth = 2.4f,
                    MaxAbsorb = 0f,
                    Falloff = Curve,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 12,
                    NoVisuals = false,
                    NoSound = true, // the hit sound is the burst: heard even off screen
                    ParticleScale = 0.70f,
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
                MaxLifeTime = 400,
                AccelPerSec = 0f,
                DesiredSpeed = 275f,
                MaxTrajectory = 3800f,
                GravityMultiplier = 0.5f,
                SpeedVariance = Random(start: 0, end: 0),
                RangeVariance = Random(start: 0, end: 0),
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "\\Models\\WitM\\Rocket\\WitM_Rocket.mwm",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = new AmmoParticleDef
                {
                    Ammo = new ParticleDef
                    {
                        Name = "Smoke_Missile",
                        Color = Color(red: 50, green: 6, blue: 1, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 1.25),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 5000,
                            MaxDuration = 1,
                            Scale = 0.2f,
                        },
                    },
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
                HitSound = "WitM_Explosion_Medium",
                ShotSound = "",
                ShieldHitSound = "",
                PlayerHitSound = "",
                VoxelHitSound = "",
                FloatingHitSound = "",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_FA_Rocket_Frag => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "WitM_Rocket_Frag",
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
    }
}
