// Rifle-calibre ammo for the fixed 7.7 mm MG (WitM_FixedMG / WitM_FixedMG_Offset): interim KGS 100-round
// magazine (KGS_TYPE_0_CONVENTIONAL_MAG) until WitM_Ammo_MG is added. Tuned for fixed aircraft/vehicle gun
// against light targets and infantry (12 dmg, 750 m/s, 1600 m max trajectory, MaxIntegrity 600, Characters x8.5).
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
        private AmmoDef WitM_FixedMG_Ammo => new AmmoDef
        {
            AmmoMagazine = "KGS_TYPE_0_CONVENTIONAL_MAG",
            AmmoRound = "7.7 mm Belt",
            TerminalName = "7.7 mm Belt",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 12f,
            Mass = 0.25f,
            Health = 0f,
            BackKickForce = 100f,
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
                MaxIntegrity = 600f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.15,
                VoxelHitModifier = 1f,
                Characters = 8.5f,
                FallOff = new FallOffDef
                {
                    Distance = 500f,
                    MinMultipler = 0.5f,
                },
                Grids = new GridSizeDef
                {
                    Large = 0.25f,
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
                DesiredSpeed = 750f,
                MaxTrajectory = 1600f,
                GravityMultiplier = 1.15f,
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
                    ColorVariance = Random(start: 0.75f, end: 1.5f),
                    WidthVariance = Random(start: 0f, end: 0f),
                    DropParentVelocity = false,
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 4f,
                        Width = 0.035f,
                        Color = Color(red: 24f, green: 20f, blue: 12f, alpha: 1f),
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
                        Color = Color(red: 14f, green: 12f, blue: 10f, alpha: 0.4f),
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
