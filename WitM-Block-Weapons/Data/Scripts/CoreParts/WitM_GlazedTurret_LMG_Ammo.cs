// Rifle-calibre ammo for the Glazed Turret MG (D-103): interim KGS 100-round magazine (KGS_TYPE_0_CONVENTIONAL_MAG)
// with WitM rifle MG ballistics and damage limits (MaxIntegrity 600, characters x10.1, Large grid -0.8x).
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
        private AmmoDef WitM_GlazedTurret_LMG_Ammo => new AmmoDef
        {
            AmmoMagazine = "KGS_TYPE_0_CONVENTIONAL_MAG",
            AmmoRound = "7.5mm Drum",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 10f,
            Mass = 0.25f,
            Health = 0f,
            BackKickForce = 120f,
            DecayPerShot = 0f,
            HardPointUsable = true,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            HeatModifier = -1f,
            NpcSafe = false,
            NoGridOrArmorScaling = true,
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
                MaxIntegrity = 600f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.15,
                VoxelHitModifier = 1f,
                Characters = 10.1f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 0.5f,
                },
                Grids = new GridSizeDef
                {
                    Large = -0.8f,
                    Small = -1f,
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = -1f,
                    Heavy = -1f,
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
                DesiredSpeed = 550f,
                MaxTrajectory = 2000f,
                GravityMultiplier = 1.25f,
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Decals = new GraphicDef.DecalDef
                {
                    MaxAge = 600,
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
                Lines = new LineDef
                {
                    ColorVariance = Random(start: 30f, end: 20f),
                    WidthVariance = Random(start: 0f, end: 0f),
                    DropParentVelocity = false,
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 0.35f,
                        Width = 0.05f,
                        Color = Color(red: 75f, green: 75f, blue: 75f, alpha: 1f),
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
                        Color = Color(red: 20f, green: 10f, blue: 5f, alpha: 1f),
                        FactionColor = DontUse,
                        UseColorFade = true,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                HitSound = "ArcImpMetalMetalCat0",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };
    }
}
