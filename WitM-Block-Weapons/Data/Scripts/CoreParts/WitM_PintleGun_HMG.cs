// Open pintle tail gun mount HMG: WitM_PintleGun_HMG_{Low,High}, 1x1x1 small-grid LargeGatlingTurret with
// GatlingTurretBase1 (swivel sleeve) / GatlingTurretBase2 (yoke + Breda-SAFAT 12.7 mm) subparts pivoting at yoke hinge.
// 360 deg traverse, -15..+90 deg elevation, 600 rpm (overheats after about 10 s of fire),
// WitM_Ammo_HMG via WitM_HMG127_Ammo, AI 400 m, MaxTrackingTime 300,
// Threats Grids + Characters. HardWare.Offset.y from measured _Gun.mwm Y bounds: -0.0170 (Low), 0.0545 (High).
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
        WeaponDefinition WitM_PintleGun_HMG_Low => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_PintleGun_HMG_Low",
                        SpinPartId = "None",
                        MuzzlePartId = "GatlingTurretBase2",
                        AzimuthPartId = "GatlingTurretBase1",
                        ElevationPartId = "GatlingTurretBase2",
                        DurabilityMod = 0.255f,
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
                    Grids, Projectiles, Characters,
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
                MaxTargetDistance = 400,
                MinTargetDistance = 0,
                TopTargets = 0,
                TopBlocks = 4,
                StopTrackingSpeed = 0,
                MaxTrackingTime = 300,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Pintle HMG [12.7 mm]",
                DeviateShotAngle = TurretSpreadHMG,
                AimingTolerance = 1f,
                AimLeadingPrediction = Advanced,
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,

                Ui = new UiDef
                {
                    RateOfFire = false, // the firing sound is a loop at the full rate
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef
                {
                    TrackTargets = true,
                    TurretAttached = true,
                    TurretController = true,
                    PrimaryTracking = true,
                    LockOnFocus = false,
                    SuppressFire = false,
                    OverrideLeads = false,
                    DefaultLeadGroup = 0,
                },
                HardWare = new HardwareDef
                {
                    RotateRate = 0.05f,
                    ElevateRate = 0.05f,
                    MinAzimuth = -180,
                    MaxAzimuth = 180,
                    MinElevation = -15,
                    MaxElevation = 60,
                    HomeAzimuth = 0,
                    HomeElevation = 0,
                    InventorySize = 0.008f, // 8 L = 1 Heavy MG Belt
                    IdlePower = 0.001f,
                    FixedOffset = false,
                    Offset = Vector(x: 0, y: -0.0170, z: 0),
                    Type = BlockWeapon,
                },
                Other = new OtherDef
                {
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
                    FiringSound = "WitM_HMG_Loop",
                    FiringSoundPerShot = false,
                    ReloadSound = "",
                    NoAmmoSound = "WepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 0,
                    FireSoundNoBurst = true,
                },
                Graphics = new HardPointParticleDef
                {
                    Effect1 = new ParticleDef
                    {
                        Name = "Muzzle_Flash_Ironsights",
                        Color = Color(red: 0, green: 0, blue: 0, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 1000,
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

        WeaponDefinition WitM_PintleGun_HMG_High => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_PintleGun_HMG_High",
                        SpinPartId = "None",
                        MuzzlePartId = "GatlingTurretBase2",
                        AzimuthPartId = "GatlingTurretBase1",
                        ElevationPartId = "GatlingTurretBase2",
                        DurabilityMod = 0.255f,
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
                    Grids, Projectiles, Characters,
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
                MaxTargetDistance = 400,
                MinTargetDistance = 0,
                TopTargets = 0,
                TopBlocks = 4,
                StopTrackingSpeed = 0,
                MaxTrackingTime = 300,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Pintle HMG [12.7 mm]",
                DeviateShotAngle = TurretSpreadHMG,
                AimingTolerance = 1f,
                AimLeadingPrediction = Advanced,
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,

                Ui = new UiDef
                {
                    RateOfFire = false, // the firing sound is a loop at the full rate
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef
                {
                    TrackTargets = true,
                    TurretAttached = true,
                    TurretController = true,
                    PrimaryTracking = true,
                    LockOnFocus = false,
                    SuppressFire = false,
                    OverrideLeads = false,
                    DefaultLeadGroup = 0,
                },
                HardWare = new HardwareDef
                {
                    RotateRate = 0.05f,
                    ElevateRate = 0.05f,
                    MinAzimuth = -180,
                    MaxAzimuth = 180,
                    MinElevation = -15,
                    MaxElevation = 90,
                    HomeAzimuth = 0,
                    HomeElevation = 0,
                    InventorySize = 0.008f, // 8 L = 1 Heavy MG Belt
                    IdlePower = 0.001f,
                    FixedOffset = false,
                    Offset = Vector(x: 0, y: 0.0545, z: 0),
                    Type = BlockWeapon,
                },
                Other = new OtherDef
                {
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
                    FiringSound = "WitM_HMG_Loop",
                    FiringSoundPerShot = false,
                    ReloadSound = "",
                    NoAmmoSound = "WepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 0,
                    FireSoundNoBurst = true,
                },
                Graphics = new HardPointParticleDef
                {
                    Effect1 = new ParticleDef
                    {
                        Name = "Muzzle_Flash_Ironsights",
                        Color = Color(red: 0, green: 0, blue: 0, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 1000,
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
