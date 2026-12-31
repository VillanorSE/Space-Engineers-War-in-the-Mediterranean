// 12.7 mm Breda-SAFAT ammo definition for Glazed Turret HMG (D-103): uses WitM_Ammo_HMG (100 rounds, 2 L)
// with new WitM balance numbers (20 dmg, Heavy x0.5, tank plates in WitM_HMG_Plates.cs, 100 to a player, 760 m/s, 3000 m reach).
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
            AmmoMagazine = "WitM_Ammo_HMG",
            AmmoRound = "12.7 mm Belt",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 20f,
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
            Pattern = WitM_Belt("12.7 mm Belt", 3),
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.5,
                VoxelHitModifier = 1f,
                Characters = 5f,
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
                    Heavy = 0.5f,
                    NonArmor = -1f,
                },
                Custom = WitM_HmgPlates,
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
            Trajectory = WitM_Reach(HmgReach, new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 900,
                AccelPerSec = 0f,
                DesiredSpeed = 760f,
                MaxTrajectory = 2000f, // not the range: with FallOff it makes the damage fall from 100% at 800 m to 70% at 1160 m
                GravityMultiplier = 1f,
            }),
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
                Particles = WitM_TracerParticles("WitM_TracerSparksHMG", "WitM_HMG_Tracer_Hit", 0.65f, 0.6f, 2000),
                Lines = WitM_TracerLines(19f, 0.15f, HmgRed),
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
