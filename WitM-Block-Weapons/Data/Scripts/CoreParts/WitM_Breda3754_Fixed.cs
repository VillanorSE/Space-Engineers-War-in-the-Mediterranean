// Cannone-Mitragliera da 37/54 (Breda) fixed aircraft autocannon (FC 20 nose replacement).
// Uses WitM_Ammo_AutoClip (8-round clip, 5 L, small-conveyor safe).
// Balanced strictly against WitM's own guns (4 Military Components in Framework TechCosts-BlockWeapons.xml).
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;

namespace Scripts
{
    partial class Parts
    {
        WeaponDefinition WitM_Breda3754_Fixed => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_Breda3754_Fixed",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
                        IconName = "TestIcon.dds"
                    },
                },
                Muzzles = new[]
                {
                    "muzzle_projectile_1",
                },
                Ejector = "",
                Scope = "muzzle_projectile_1",
            },
            Targeting = new TargetingDef
            {
                Threats = new[]
                {
                    Projectiles, Grids, Characters,
                },
                SubSystems = new[]
                {
                    Thrust, Utility, Offense, Power, Production, Any,
                },
                ClosestFirst = true,
                IgnoreDumbProjectiles = false,
                LockedSmartOnly = false,
                MinimumDiameter = 0,
                MaximumDiameter = 0,
                MaxTargetDistance = 0,
                MinTargetDistance = 0,
                TopTargets = 4,
                TopBlocks = 4,
                StopTrackingSpeed = 0,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Breda 37/54 Cannon",
                DeviateShotAngle = 0.16f,
                AimingTolerance = 8f,
                AimLeadingPrediction = Advanced,
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,

                Ui = new UiDef
                {
                    RateOfFire = true,
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef
                {
                    TrackTargets = true,
                    TurretAttached = false,
                    TurretController = false,
                    PrimaryTracking = false,
                    LockOnFocus = false,
                    SuppressFire = false,
                    OverrideLeads = false,
                },
                HardWare = new HardwareDef
                {
                    RotateRate = 0f,
                    ElevateRate = 0f,
                    MinAzimuth = 0,
                    MaxAzimuth = 0,
                    MinElevation = 0,
                    MaxElevation = 0,
                    HomeAzimuth = 0,
                    HomeElevation = 0,
                    InventorySize = 0.0241f, // 24 L = 3 Autocannon Clips (8 L each)
                    IdlePower = 0.001f,
                    FixedOffset = false,
                    Offset = Vector(x: 0, y: 0, z: 0),
                    Type = BlockWeapon,
                },
                Other = new OtherDef
                {
                    AllowNoTargetFiring = true, // a fixed gun still fires at anything
                    ConstructPartCap = 0,
                    RotateBarrelAxis = 0,
                    EnergyPriority = 0,
                    Debug = false,
                    RestrictionRadius = 0,
                    CheckInflatedBox = false,
                    CheckForAnyWeapon = false,
                },
                Loading = new LoadingDef
                {
                    RateOfFire = 120,           // Historical cyclic: 120 rpm (2 rds/s)
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    SkipBarrels = 0,
                    ReloadTime = 90,            // 1.5 s clip reload
                    MagsToLoad = 1,             // 1 x 8-round WitM_Ammo_AutoClip per clip cycle
                    InventoryFillAmount = 1f,
                    DelayUntilFire = 0,
                    HeatPerShot = 240,          // WitM heat style: full rate, then ~8 s cool
                    MaxHeat = 3000,
                    Cooldown = 0.4f,
                    HeatSinkRate = 225,
                    DegradeRof = false,
                    ShotsInBurst = 0,
                    DelayAfterBurst = 0,
                    FireFull = false,
                    GiveUpAfter = false,
                    BarrelSpinRate = 0,
                    DeterministicSpin = false,
                    SpinFree = false,
                    StayCharged = false,
                    MaxActiveProjectiles = 0,
                    MaxReloads = 0,
                },
                Audio = new HardPointAudioDef
                {
                    PreFiringSound = "",
                    FiringSound = "WitM_Breda3754_Shot",
                    FiringSoundPerShot = true,
                    ReloadSound = "",
                    NoAmmoSound = "ArcWepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 60,
                    FireSoundNoBurst = true,
                },
                Graphics = new HardPointParticleDef
                {
                    Effect1 = new ParticleDef
                    {
                        Name = "Muzzle_Flash_MediumCalibre",
                        Color = Color(red: 1, green: 1, blue: 1, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0.25),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 1200,
                            MaxDuration = 0,
                            Scale = 0.55f,
                        },
                    },
                    Effect2 = new ParticleDef
                    {
                        Name = "Smoke_Autocannon",
                        Color = Color(red: 1, green: 1, blue: 1, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0.25),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 800,
                            MaxDuration = 0.2f,
                            Scale = 0.4f,
                        },
                    },
                },
            },
            Ammos = new[]
            {
                WitM_Breda3754_HE,
                WitM_Breda3754_AP,
            },
        };
    }
}
