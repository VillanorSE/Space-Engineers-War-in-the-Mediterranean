// 12.7 mm Breda-SAFAT ammo definition for Glazed Turret HMG (D-103): uses CAP_50CalMag (200 rounds, 7.5 L)
// with new WitM balance numbers (30 dmg, Heavy x1.25, Characters x2, 730 m/s, 2000 m max trajectory).
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.TracerBaseDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;

namespace Scripts
{
    partial class Parts
    {
        private AmmoDef WitM_HMG127_Ammo => new AmmoDef
        {
            AmmoMagazine = "CAP_50CalMag",
            AmmoRound = "12.7 mm Belt",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 30f,
            Mass = 0.35f,
            Health = 0f,
            BackKickForce = 125f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            HeatModifier = -1f,
            NpcSafe = false,
            NoGridOrArmorScaling = false,
            Sync = new SynchronizeDef
            {
                Full = false,
                PointDefense = false,
                OnHitDeath = false,
            },
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 0,
                CountBlocks = false,
            },
            Fragment = new FragmentDef
            {
                TimedSpawns = new FragmentDef.TimedSpawnDef
                {
                    Enable = false,
                },
            },
            Pattern = new PatternDef
            {
                Patterns = new[] { "" },
                Mode = PatternDef.PatternModes.Never,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.5,
                VoxelHitModifier = 1f,
                Characters = 2f,
                FallOff = new FallOffDef
                {
                    Distance = 800f,
                    MinMultipler = 0.7f,
                },
                Grids = new GridSizeDef
                {
                    Large = -1f,
                    Small = -1f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = -1f,
                    Heavy = 1.25f,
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
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 900,
                AccelPerSec = 0f,
                DesiredSpeed = 730f,
                MaxTrajectory = 2000f,
                GravityMultiplier = 1f,
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Decals = new GraphicDef.DecalDef
                {
                    MaxAge = 3600,
                    Map = new[]
                    {
                        new GraphicDef.DecalDef.TextureMapDef
                        {
                            HitMaterial = "Metal",
                            DecalMaterial = "GunBullet",
                        },
                        new GraphicDef.DecalDef.TextureMapDef
                        {
                            HitMaterial = "Glass",
                            DecalMaterial = "GunBullet",
                        },
                    },
                },
                Particles = new GraphicDef.AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "CAP_Small_AP_Impact",
                        ApplyToShield = true,
                        Offset = Vector(x: 0, y: 0, z: 0),
                        DisableCameraCulling = true,
                        Extras = new ParticleOptionDef
                        {
                            Scale = 0.75f,
                            HitPlayChance = 1f,
                            MaxDistance = 1200f,
                        },
                    },
                },
                Lines = new LineDef
                {
                    ColorVariance = Random(start: 0.75f, end: 2f),
                    WidthVariance = Random(start: 0f, end: 0f),
                    DropParentVelocity = false,
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 6f,
                        Width = 0.045f,
                        Color = Color(red: 18f, green: 11f, blue: 5f, alpha: 1f),
                        FactionColor = DontUse,
                        Textures = new[]
                        {
                            "ProjectileTrailLine",
                        },
                        TextureMode = Normal,
                    },
                    Trail = new TrailDef
                    {
                        Enable = true,
                        Textures = new[]
                        {
                            "WeaponLaser",
                        },
                        TextureMode = Normal,
                        DecayTime = 2,
                        Color = Color(red: 12f, green: 12f, blue: 14f, alpha: 0.5f),
                        FactionColor = DontUse,
                        UseColorFade = true,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                HitSound = "WepShipGatlingImpMetal",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };
    }
}
