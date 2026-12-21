// Rounds for the Breda 37/54 fixed autocannon (WitM_Breda3754_Fixed), fed by WitM_Ammo_AutoClip (8 rounds).
// Vanilla SE sounds and particles only. Balanced strictly against WitM's own guns:
//   WitM_FixedMG (0 MC, 7.7 mm, 900 rpm, 10 dmg)
//   WitM_FixedHMG (0 MC, 12.7 mm, 600 rpm, 20 dmg)
//   WitM_Breda2065_Fixed (0 MC, 20 mm, 240 rpm, 60 AP / 4+AoE HE)
//   WitM_SA18_Fixed (1 MC, 37 mm L/21, 18 rpm, 344 APHE / HE)
//   WitM_Breda3754_Fixed (4 MC, 37 mm L/54, 120 rpm, 800 m/s, 140+220 HE / 260 AP, 1x1x6, Weapons slot)
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.Falloff;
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
        private AmmoDef WitM_Breda3754_HE => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_AutoClip",
            AmmoRound = "37 mm HE",
            TerminalName = "37 mm HE",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 140f,
            Mass = 0.823f,              // Historical Breda 37/54 HE projectile mass (kg)
            Health = 0f,
            BackKickForce = 4500f,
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
                HealthHitModifier = 1f,
                VoxelHitModifier = 1f,
                Characters = 4f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 0.5f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 1f,
                },
                Armor = new ArmorDef
                {
                    Armor = 1f,
                    Light = 1f,
                    Heavy = 0.85f,
                    NonArmor = 1f,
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
                EndOfLife = new EndOfLifeDef
                {
                    Enable = true,
                    Radius = 2.5f,
                    Damage = 220f,
                    Depth = 1.5f,
                    MaxAbsorb = 0f,
                    Falloff = Linear,
                    ArmOnlyOnHit = true,
                    MinArmingTime = 0,
                    NoVisuals = false,
                    NoSound = false,
                    ParticleScale = 0.55f,
                    CustomParticle = "Explosion_MediumCaliberShell",
                    CustomSound = "ArcWepSmallMissileExpl",
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 360,
                AccelPerSec = 0f,
                DesiredSpeed = 800f,    // Historical muzzle velocity: 800 m/s
                MaxTrajectory = 3500f,
                GravityMultiplier = 1f,
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = true,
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
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "Explosion_MediumCaliberShell",
                        ApplyToShield = true,
                        Color = Color(red: 1f, green: 1f, blue: 1f, alpha: 1f),
                        Offset = Vector(x: 0, y: 0, z: 0),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 2000,
                            MaxDuration = 1f,
                            Scale = 0.45f,
                            HitPlayChance = 1f,
                        },
                    },
                },
                Lines = new LineDef
                {
                    ColorVariance = Random(start: 0.8f, end: 1.2f),
                    WidthVariance = Random(start: 0f, end: 0f),
                    DropParentVelocity = false,
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 6f,
                        Width = 0.08f,
                        Color = Color(red: 45f, green: 12f, blue: 3f, alpha: 1f),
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
                        DecayTime = 4,
                        Color = Color(red: 22f, green: 10f, blue: 4f, alpha: 0.45f),
                        FactionColor = DontUse,
                        UseColorFade = true,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "ArcMediumShellFlightSound",
                HitSound = "ArcImpMetalMetalCat3",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };

        private AmmoDef WitM_Breda3754_AP => new AmmoDef
        {
            AmmoMagazine = "WitM_Ammo_AutoClip",
            AmmoRound = "37 mm AP",
            TerminalName = "37 mm AP",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 260f,
            Mass = 0.823f,
            Health = 0f,
            BackKickForce = 4500f,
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
                HealthHitModifier = 1f,
                VoxelHitModifier = 1f,
                Characters = 2f,
                FallOff = new FallOffDef
                {
                    Distance = 0f,
                    MinMultipler = 0.5f,
                },
                Grids = new GridSizeDef
                {
                    Large = 1f,
                    Small = 1f,
                },
                Armor = new ArmorDef
                {
                    Armor = 1f,
                    Light = 1f,
                    Heavy = 1.15f,
                    NonArmor = 1f,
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
                    Enable = true,
                    Radius = 0.8f,
                    Damage = 40f,
                    Depth = 1.0f,
                    MaxAbsorb = 0f,
                    Falloff = Linear,
                },
            },
            Trajectory = new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 360,
                AccelPerSec = 0f,
                DesiredSpeed = 820f,
                MaxTrajectory = 3500f,
                GravityMultiplier = 1f,
            },
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = true,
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
                Particles = new AmmoParticleDef
                {
                    Hit = new ParticleDef
                    {
                        Name = "MaterialHit_Metal_GatlingGun",
                        ApplyToShield = true,
                        Color = Color(red: 1f, green: 1f, blue: 1f, alpha: 1f),
                        Offset = Vector(x: 0, y: 0, z: 0),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 1500,
                            MaxDuration = 0.5f,
                            Scale = 1.2f,
                            HitPlayChance = 1f,
                        },
                    },
                },
                Lines = new LineDef
                {
                    ColorVariance = Random(start: 0.85f, end: 1.15f),
                    WidthVariance = Random(start: 0f, end: 0f),
                    DropParentVelocity = false,
                    Tracer = new TracerBaseDef
                    {
                        Enable = true,
                        Length = 6f,
                        Width = 0.07f,
                        Color = Color(red: 36f, green: 28f, blue: 14f, alpha: 1f),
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
                        DecayTime = 3,
                        Color = Color(red: 16f, green: 14f, blue: 10f, alpha: 0.35f),
                        FactionColor = DontUse,
                        UseColorFade = true,
                    },
                },
            },
            AmmoAudio = new AmmoAudioDef
            {
                TravelSound = "ArcMediumShellFlightSound",
                HitSound = "ArcImpMetalMetalCat3",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };
    }
}
