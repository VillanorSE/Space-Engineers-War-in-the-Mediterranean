// Torpedo Rack: WitM_TorpedoRack (1x1x11 top-mounted ConveyorSorter, ShipCore SpecialWeapons weight 2).
// Holds 1x WitM_Ammo_Torpedo, 20 s reload (1200 ticks). Ammo stages: WitM_Torpedo_Ammo.cs.
// NPC planes need the rack in Mouse Control shoot mode or MES cannot fire it.
// The rack holds a target in any direction (the HUD-selected ship first, else an armed enemy) and the torpedo
// inherits it; Player racks are saved with Focus Targets on, so they take only the selected ship. Drops with no target.
using System.Collections.Generic;
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;
using static Scripts.Structure.WeaponDefinition.AnimationDef;
using static Scripts.Structure.WeaponDefinition.AnimationDef.PartAnimationSetDef.EventTriggers;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove.MoveType;

namespace Scripts
{
    partial class Parts
    {
        WeaponDefinition WitM_TorpedoRack => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_TorpedoRack",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
                    },
                },
                Muzzles = new[]
                {
                    "muzzle_torpedo_1",
                },
                Ejector = "",
                Scope = "muzzle_torpedo_1",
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
                MaxTargetDistance = 4000,
                MinTargetDistance = 0,
                TopTargets = 4,
                TopBlocks = 8,
                StopTrackingSpeed = 0,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Torpedo Rack",
                DeviateShotAngle = 0f,
                AimingTolerance = 180f,         // keeps a target in any direction; the torpedo turns, not the rack
                AimLeadingPrediction = Accurate,
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,

                Ui = new UiDef
                {
                    RateOfFire = false,
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef
                {
                    TrackTargets = true,        // the rack picks the target the torpedo inherits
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
                    InventorySize = 1.0f,       // one 950 L torpedo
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
                    AllowNoTargetFiring = true, // TrackTargets would otherwise block drops with no target
                },
                Loading = new LoadingDef
                {
                    RateOfFire = 60,
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    SkipBarrels = 0,
                    ReloadTime = 1200,
                    MagsToLoad = 1,
                    InventoryFillAmount = 0.75f,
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
                    FiringSound = "WepShipGatlingNoAmmo",
                    FiringSoundPerShot = true,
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
                WitM_Torpedo_Air,
                WitM_Torpedo_Settle,
                WitM_Torpedo_Aim,
                WitM_Torpedo_Run,
            },
            Animations = WitM_TorpedoRack_Anim,
        };

        private RelMove TorpInstant(MoveType moveType, uint ticks = 1) => new RelMove
        {
            CenterEmpty = "",
            TicksToMove = ticks,
            MovementType = moveType,
            LinearPoints = moveType == Show ? new XYZ[0] : new[] { Transformation(0, 0, 0) },
            Rotation = Transformation(0, 0, 0),
            RotAroundCenter = Transformation(0, 0, 0),
        };

        // the hanging torpedo hides on release and shows again just before the 1200-tick reload ends
        private AnimationDef WitM_TorpedoRack_Anim => new AnimationDef
        {
            AnimationSets = new[]
            {
                new PartAnimationSetDef
                {
                    SubpartId = Names("Torpedo_1"),
                    BarrelId = "muzzle_torpedo_1",
                    StartupFireDelay = 0,
                    AnimationDelays = Delays(),
                    Reverse = Events(),
                    Loop = Events(),
                    EventMoveSets = new Dictionary<PartAnimationSetDef.EventTriggers, RelMove[]>
                    {
                        [NoMagsToLoad] = new[] { TorpInstant(Hide) },
                        [EmptyOnGameLoad] = new[] { TorpInstant(Hide) },
                        [Firing] = new[] { TorpInstant(Hide) },
                        [Reloading] = new[]
                        {
                            TorpInstant(Hide),
                            TorpInstant(Delay, 1195),
                            TorpInstant(Show),
                        },
                    },
                },
            },
        };
    }
}
