// Puteaux SA 18 37 mm fixed gun (D-087), blocks WitM_SA18_Fixed and WitM_SA18_Fixed_Vehicle (R35 jacket) (Data/WitM_Weapons/CubeBlocks_WitM_SA18.sbc). A copy of WitM's
// Sh.37 override (WitM_SHA_Sh37_Gun.cs: Threats + Characters, MaxTrackingTime 300) with its own block and PartName. Fires the
// Sh.37's rounds (WitM_SHA_Sh37_Ammos.cs) at the Sh.37's 18 rpm (owner 2026-11-13: GAMEPLAY_DECISION; the real gun's maximum
// was 15). Aiming line offset 0: the muzzle dummy sits on the bore axis.
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.TargetingDef;
using static Scripts.Structure.WeaponDefinition.TargetingDef.CommunicationDef.Comms;
using static Scripts.Structure.WeaponDefinition.TargetingDef.CommunicationDef.SecurityMode;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;

namespace Scripts {   
    partial class Parts {
        // Don't edit above this line
        WeaponDefinition WitM_SA18_Fixed => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef 
            {
                MountPoints = new[] {
                    new MountPointDef {
                        SubtypeId = "WitM_SA18_Fixed",
                        MuzzlePartId = "None", //Specifies what dummy is linked to whichever file the barrel dummy is in
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
						DurabilityMod = 0.3f,
                    },
                    new MountPointDef {
                        SubtypeId = "WitM_SA18_Fixed_Vehicle",
                        MuzzlePartId = "None", //Specifies what dummy is linked to whichever file the barrel dummy is in
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
						DurabilityMod = 0.3f,
                    },
                },
                Muzzles = new [] {
                    "muzzle_projectile_1",
                },
            },
            Targeting = new TargetingDef
            {
                Threats = new[] {
                    Projectiles, Grids, Characters,
                },
                SubSystems = new[] {
                    Thrust, Utility, Offense, Power, Production, Any,
                },
                ClosestFirst = true, // tries to pick closest targets first (blocks on grids, projectiles, etc...).
                MinimumDiameter = 0, // 0 = unlimited, Minimum radius of threat to engage.
                MaximumDiameter = 0, // 0 = unlimited, Maximum radius of threat to engage.
                TopTargets = 0, // 0 = unlimited, max number of top targets to randomize between.
                TopBlocks = 4, // 0 = unlimited, max number of blocks to randomize between
                StopTrackingSpeed = 1000, // do not track target threats traveling faster than this speed
                MaxTrackingTime = 300, // WitM 2026-11-07 (#62), 5 s since 2026-12-02 (owner): drop the target every 5 s and re-acquire. A CTC-aimed fixed gun gets WC's terrain re-check only on (re)acquisition, so without this it fires through hills.
            },
            HardPoint = new HardPointDef 
            {
                PartName = "Puteaux SA 18 37mm Gun", // name of weapon in terminal
                DeviateShotAngle = 0.14f,
                AimingTolerance = 8f, // 0 - 180 firing angle
                AimLeadingPrediction = Accurate, // Off, Basic, Accurate, Advanced
                DelayCeaseFire = 0, // Measured in game ticks (6 = 100ms, 60 = 1 seconds, etc..).

                Ui = new UiDef {
                    RateOfFire = true,
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef {
                    TrackTargets = true,
                    TurretAttached = false,
                    TurretController = false,
                    PrimaryTracking = false,
                    LockOnFocus = false,
                },
                HardWare = new HardwareDef {
                    RotateRate = 0.0f,
                    ElevateRate = 0.0f,
                    MinAzimuth = 0,
                    MaxAzimuth = 0,
                    MinElevation = 0,
                    MaxElevation = 0,
                    FixedOffset = false,
                    Type = BlockWeapon, // BlockWeapon, HandWeapon, Phantom

                    IdlePower = 0.001f, // Power draw in MW while not charging, or for non-energy weapons. Defaults to 0.001.

                    InventorySize = 0.024f, // 3 Light Shells.
                    Offset = Vector(x: 0, y: 0, z: 0),
                },
                Other = new OtherDef {
                    AllowNoTargetFiring = true, // a fixed gun still fires at anything
                    ConstructPartCap = 6,
                    RotateBarrelAxis = 0,
                    EnergyPriority = 0,
                    MuzzleCheck = false,
                    Debug = false,
                },
                Loading = new LoadingDef {
                    RateOfFire = 18,
                    BarrelSpinRate = 0, // visual only, 0 disables and uses RateOfFire
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1, // Number of Trajectiles per barrel per fire event.
                    SkipBarrels = 0,

                    MagsToLoad = 1, // Number of physical magazines to consume on reload.
                    SpinFree = false, // Spin barrel while not firing
                    StayCharged = false, // Will start recharging whenever power cap is not full

                    ReloadTime = 155, // Measured in game ticks (6 = 100ms, 60 = 1 seconds, etc..).
                    DelayUntilFire = 0, // Measured in game ticks (6 = 100ms, 60 = 1 seconds, etc..).
                    HeatPerShot = 50, //heat generated per shot
                    MaxHeat = 50000, //max heat before weapon enters cooldown (70% of max heat)
                    Cooldown = .95f, //percent of max heat to be under to start firing again after overheat accepts .2-.95
                    HeatSinkRate = 9000, //amount of heat lost per second
                    DegradeRof = false, // progressively lower rate of fire after 80% heat threshold (80% of max heat)
                    ShotsInBurst = 0,
                    DelayAfterBurst = 0, // Measured in game ticks (6 = 100ms, 60 = 1 seconds, etc..).
                    FireFull = false,
                },
                Audio = new HardPointAudioDef {
					PreFiringSound = "",
                    FiringSound = "ArcWepMediumCalibreShot", // vanilla stand-in, ours: WitM_SA18_Shot
                    FiringSoundPerShot = true,
                    ReloadSound = "", //"LoadSound",
                    NoAmmoSound = "ArcWepShipGatlingNoAmmo",
                },
                Graphics = new HardPointParticleDef
                {
                    
                    Effect1 = new ParticleDef
                    {
                        Name = "Smoke_Autocannon", // Muzzle_Flash_Large
                        Color = Color(red: 90, green: 90, blue: 90, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: 0),

                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 250,
                            MaxDuration = 0.1f,
                            Scale = 0.03f,
                        },
                    },
                    Effect2 = new ParticleDef
                    {
                        Name = "Muzzle_Flash_MediumCalibre",
                        Color = Color(red: 10, green: 10, blue: 10, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: -0.1),

                        Extras = new ParticleOptionDef
                        {
                            Loop = false,
                            Restart = false,
                            MaxDistance = 70,
                            MaxDuration = 0.075f,
                            Scale = 0.1f,
                        },
                    },
                    
                },
            },
            Ammos = new [] {
                YtD_Sh37_APHE,
				YtD_Sh37_HE, YtD_CC30_Secondary,
            },
            //Animations = ,
            // Don't edit below this line
        };
    }
}