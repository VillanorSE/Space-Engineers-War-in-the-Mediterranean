// Rifle-calibre ammo for the fixed 7.7 mm MG (WitM_FixedMG / WitM_FixedMG_Offset): WitM 100-round
// belt (WitM_Ammo_MG). Tuned for fixed aircraft/vehicle gun
// against light targets and infantry (same figures as the turret and coax MGs (owner)).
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
            AmmoMagazine = "WitM_Ammo_MG",
            AmmoRound = "7.7 mm Belt",
            TerminalName = "7.7 mm Belt",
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
            NoGridOrArmorScaling = false, // off, or MgHeavy would not count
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
            Pattern = WitM_Belt("7.7 mm Belt", 3),
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 600f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.15,
                VoxelHitModifier = 1f,
                Characters = 10f,
                FallOff = new FallOffDef
                {
                    Distance = 400f,
                    MinMultipler = 0.8f,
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
                    Heavy = MgHeavy,
                    NonArmor = -1f,
                },
                Custom = WitM_MgPlates,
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
            Trajectory = WitM_Reach(MgReach, new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 900,
                AccelPerSec = 0f,
                DesiredSpeed = 730f,
                MaxTrajectory = 2400f, // not the range: with FallOff it makes the damage fall from 100% at 400 m to 80% at 800 m
                GravityMultiplier = 1.25f,
            }),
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
                Particles = WitM_TracerParticles("WitM_TracerSparksMG", "WitM_MG_Hit", 0.8f, 0.75f, 2000),
                Lines = WitM_TracerLines(18.25f, 0.1f, MgAmber),
            },
            AmmoAudio = new AmmoAudioDef
            {
                HitSound = "WitM_Hit_BulletMetal",
                ShieldHitSound = "WitM_Hit_Bullet",
                PlayerHitSound = "WitM_Hit_Bullet",
                VoxelHitSound = "WitM_Hit_BulletDirt",
                FloatingHitSound = "WitM_Hit_Bullet",
                WaterHitSound = "WitM_Hit_BulletWater",
                HitPlayChance = 0.5f,
                HitPlayShield = true,
            },
        };
    }
}
