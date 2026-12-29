// The 127 mm rocket racks: WitM_RocketRack_A (3x1x4), WitM_RocketRack_B (2x1x4, two ports) and the Fletcher Armaments rack
// (Workshop 2844434226, 127HvarMain), which keeps its original PartName and wins over Fletcher's part by priority.
// All three: 4 rockets, one per click or a 0.4 s ripple when held, 45 s reload. One builder, so they cannot drift apart.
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
        // Fletcher's launch sound only exists with that mod loaded, so our own racks use the game's missile sound.
        WeaponDefinition WitM_FA_RocketRack => RocketRack("127HvarMain", "Hvar Rack Remodel", "127mmHVARLaunch", 10);
        WeaponDefinition WitM_RocketRack_A => RocketRack("WitM_RocketRack_A", "127 mm Quad Rocket Rack", "WepShipSmallMissileShot", 0);
        WeaponDefinition WitM_RocketRack_B => RocketRack("WitM_RocketRack_B", "127 mm Dense Rocket Rack", "WepShipSmallMissileShot", 0);

        private WeaponDefinition RocketRack(string subtype, string partName, string firingSound, int priority) => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = subtype,
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
                    },
                },
                Muzzles = new[]
                {
                    "muzzle_missile_1",
                    "muzzle_missile_2",
                    "muzzle_missile_3",
                    "muzzle_missile_4",
                },
                Ejector = "",
                Scope = "muzzle_missile_1",
            },
            Targeting = new TargetingDef
            {
                Threats = new[]
                {
                    Grids,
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
                MaxTargetDistance = 1200,
                MinTargetDistance = 0,
                TopTargets = 4,
                TopBlocks = 8,
                StopTrackingSpeed = 0,
            },
            HardPoint = new HardPointDef
            {
                PartName = partName,
                DeviateShotAngle = 0.1f,
                AimingTolerance = 1f,
                AimLeadingPrediction = Accurate,
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,
                DefinitionPriority = priority,

                Ui = new UiDef
                {
                    RateOfFire = false,
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef
                {
                    TrackTargets = false,
                    TurretAttached = false,
                    TurretController = false,
                    PrimaryTracking = false,
                    LockOnFocus = false,
                    SuppressFire = false,
                    OverrideLeads = false,
                    DefaultLeadGroup = 1,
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
                    InventorySize = 0.3f,
                    FixedInventorySize = true,
                    IdlePower = 0.002f,
                    FixedOffset = false,
                    Offset = Vector(x: 0, y: 0, z: 0),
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
                    RateOfFire = 150,
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    SkipBarrels = 0,
                    ReloadTime = 2700,
                    MagsToLoad = 4,
                    InventoryFillAmount = 1f,
                    DelayUntilFire = 0,
                    HeatPerShot = 0,
                    MaxHeat = 100,
                    Cooldown = 0.95f,
                    HeatSinkRate = 1,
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
                    FiringSound = firingSound,
                    FiringSoundPerShot = true,
                    ReloadSound = "",
                    NoAmmoSound = "WepShipGatlingNoAmmo",
                    HardPointRotationSound = "",
                    BarrelRotationSound = "",
                    FireSoundEndDelay = 120,
                    FireSoundNoBurst = false,
                },
                Graphics = new HardPointParticleDef
                {
                    Effect1 = new ParticleDef
                    {
                        Name = "",
                        Color = Color(red: 0, green: 0, blue: 0, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0),
                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 800,
                            MaxDuration = 0,
                            Scale = 1f,
                        },
                    },
                },
            },
            Ammos = new[]
            {
                WitM_Rocket_HE,
                WitM_Rocket_Frag,
            },
            Animations = WitM_RocketRack_Anim,
        };
    }
}
