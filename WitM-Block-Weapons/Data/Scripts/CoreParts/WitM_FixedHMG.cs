// Fixed 12.7 mm heavy machine gun (Breda-SAFAT): WitM_FixedHMG and WitM_FixedHMG_Offset, 1x1x2 ConveyorSorter.
// Fixed gun (no turret parts), 600 rpm (200 DPS / 250 vs Heavy), overheats after about 10 s
// of fire, WitM_Ammo_HMG via WitM_HMG127_Ammo, MaxTrackingTime 300.
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;

namespace Scripts
{
    partial class Parts
    {
        WeaponDefinition WitM_FixedHMG => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_FixedHMG",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
                    },
                    new MountPointDef
                    {
                        SubtypeId = "WitM_FixedHMG_Offset",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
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
                TopBlocks = 8,
                StopTrackingSpeed = 0,
                MaxTrackingTime = 300,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Fixed HMG [12.7 mm]",
                DeviateShotAngle = 0.20f,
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
                    DefaultLeadGroup = 0,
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
                    InventorySize = 0.016f, // 2 Heavy MG Belts; 300 rounds with the loaded one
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
                    RateOfFire = 600,
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    SkipBarrels = 0,
                    ReloadTime = 1,
                    MagsToLoad = 1,
                    InventoryFillAmount = 1f, // pull until the inventory is full
                    DelayUntilFire = 0,
                    HeatPerShot = 52, // heat style: full rate, then cool (owner to adjust)
                    MaxHeat = 3000,
                    Cooldown = 0.4f, // fires again about 8 s after overheating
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
                    FiringSound = "WitM_HMG_Shot",
                    FiringSoundPerShot = true,
                    ReloadSound = "",
                    NoAmmoSound = "WepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 40,
                    FireSoundNoBurst = true,
                },
                Graphics = new HardPointParticleDef
                {
                    Effect1 = new ParticleDef
                    {
                        Name = "Muzzle_Flash_Ironsights",
                        Color = Color(red: 0, green: 0, blue: 0, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0.635),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 1200,
                            MaxDuration = 0,
                            Scale = 0.85f,
                        },
                    },
                },
            },
            Ammos = new[]
            {
                WitM_HMG127_Ammo, WitM_HMG127_Ball, WitM_HMG127_Tracers, WitM_HMG127_Incendiary,
            },
        };
    }
}
