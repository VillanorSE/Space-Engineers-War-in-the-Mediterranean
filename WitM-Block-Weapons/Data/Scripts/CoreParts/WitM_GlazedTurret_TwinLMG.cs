// Twin glazed plane turret LMG: WitM_GlazedTurret_TwinLMG_{Centered,Even}{,_Tall}, two MAC 1934 7.5 mm guns, one
// slot each, on one GatlingTurretBase2 subpart (muzzle_projectile_1 right, _2 left). Same as two WitM_GlazedTurret_LMG:
// 1800 rpm alternating, double heat capacity and cooling, double ammo, same ammo.
// HardWare.Offset.y = -0.0310 from measured Z bounds. Elevation -10..+60: the guns fill the dome slots.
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
        WeaponDefinition WitM_GlazedTurret_TwinLMG => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_GlazedTurret_TwinLMG_Centered",
                        SpinPartId = "None",
                        MuzzlePartId = "GatlingTurretBase2",
                        AzimuthPartId = "GatlingTurretBase1",
                        ElevationPartId = "GatlingTurretBase2",
                        DurabilityMod = 0.255f,
                    },
                    new MountPointDef
                    {
                        SubtypeId = "WitM_GlazedTurret_TwinLMG_Even",
                        SpinPartId = "None",
                        MuzzlePartId = "GatlingTurretBase2",
                        AzimuthPartId = "GatlingTurretBase1",
                        ElevationPartId = "GatlingTurretBase2",
                        DurabilityMod = 0.255f,
                    },
                    new MountPointDef
                    {
                        SubtypeId = "WitM_GlazedTurret_TwinLMG_Centered_Tall",
                        SpinPartId = "None",
                        MuzzlePartId = "GatlingTurretBase2",
                        AzimuthPartId = "GatlingTurretBase1",
                        ElevationPartId = "GatlingTurretBase2",
                        DurabilityMod = 0.255f,
                    },
                    new MountPointDef
                    {
                        SubtypeId = "WitM_GlazedTurret_TwinLMG_Even_Tall",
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
                    "muzzle_projectile_2",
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
                PartName = "Glazed Turret Twin MG [7.5-7.92 mm]",
                DeviateShotAngle = TurretSpreadMG,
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
                    MinElevation = -10,
                    MaxElevation = 60,
                    HomeAzimuth = 0,
                    HomeElevation = 0,
                    InventorySize = 0.032f, // 4 MG Belts, twice the single
                    IdlePower = 0.001f,
                    FixedOffset = false,
                    Offset = Vector(x: 0, y: -0.0310, z: 0),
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
                    RateOfFire = 1800, // 2 x 900 rpm, one barrel per shot, alternating
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    SkipBarrels = 0,
                    ReloadTime = 240,
                    MagsToLoad = 1,
                    InventoryFillAmount = 1f, // pull until the inventory is full
                    DelayUntilFire = 0,
                    HeatPerShot = 31, // heat style: full rate, then cool (owner to adjust)
                    MaxHeat = 6000, // two guns: same burst length as the single
                    Cooldown = 0.4f, // fires again about 8 s after overheating
                    HeatSinkRate = 450,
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
                    FiringSound = "WitM_MG77Twin_Loop",
                    FiringSoundPerShot = false,
                    ReloadSound = "",
                    NoAmmoSound = "WepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 0,
                    FireSoundNoBurst = false,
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
                            MaxDistance = 600,
                            MaxDuration = 0,
                            Scale = 0.75f,
                        },
                    },
                },
            },
            Ammos = new[]
            {
                WitM_GlazedTurret_LMG_Ammo, WitM_GlazedTurret_LMG_Ball, WitM_GlazedTurret_LMG_Tracers, WitM_GlazedTurret_LMG_Incendiary,
            },
        };
    }
}
