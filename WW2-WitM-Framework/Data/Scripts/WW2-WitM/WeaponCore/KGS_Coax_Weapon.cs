using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.TargetingDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;

namespace Scripts
{
    partial class Parts
    {
        // KGS (2930049835) MG-7A "Hammer" LMG and coaxial MG, replacing KGS_Coax_Weapon.cs. Copied from KGS with the
        // MG6-35's (YtD 3431829641, YtD_Lmg_Mounted.cs) rate of fire, reload, spread and ammo. Owner 2026-10-29.
        WeaponDefinition WitM_KGS_Coaxial_MG => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[] {
                    new MountPointDef {
                        SubtypeId = "KGS_CoaxialMG",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.2f,
                    },
                    new MountPointDef {
                        SubtypeId = "KGS_LMG_Hammer_762",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.2f,
                    },
                },
                Muzzles = new[] {
                    "muzzle_projectile_1",
                },
                Ejector = "",
                Scope = "muzzle_projectile_1"
            },
            Targeting = new TargetingDef
            {
                Threats = new[] {
                    Grids, Characters,
                },
                SubSystems = new[] {
                    Thrust, Utility, Offense, Power, Production, Any,
                },
                ClosestFirst = true,
                MaxTargetDistance = 2000, // as before the rounds flew further
                TopTargets = 4, // as the Fixed MG
                TopBlocks = 8,
                MaxTrackingTime = 300, // WitM 2026-11-07 (#62), 5 s since 2026-12-02 (owner): drop the target every 5 s and re-acquire. A CTC-aimed fixed gun gets WC's terrain re-check only on (re)acquisition, so without this it fires through hills.
            },
            HardPoint = new HardPointDef
            {
                PartName = "Coaxial Machine Gun", // must stay KGS's name for the override to replace it
                DefinitionPriority = 10, // KGS sets none (0)
                DeviateShotAngle = 0.24f, // MG6-35 (KGS 0.2)
                AimingTolerance = 1f,
                AimLeadingPrediction = Advanced, // as the Fixed MG
                DelayCeaseFire = 0,
                AddToleranceToTracking = false,
                CanShootSubmerged = false,

                Ui = new UiDef {
                    RateOfFire = false, // the firing sound is a loop at the full rate
                    DamageModifier = false,
                    ToggleGuidance = false,
                    EnableOverload = false,
                },
                Ai = new AiDef {
                    TrackTargets = false,
                    TurretAttached = false,
                    TurretController = false,
                    PrimaryTracking = false,
                    LockOnFocus = false,
                },
                HardWare = new HardwareDef {
                    InventorySize = 0.024f, // 3 MG Belts; 400 rounds with the loaded one (as the Fixed MG)
                    IdlePower = 0.001f,
                    Offset = Vector(x: 0, y: 0, z: 0),
                    Type = BlockWeapon,
                },
                Loading = new LoadingDef {
                    RateOfFire = 900, // same as the Fixed MG
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    ReloadTime = 240,
                    MagsToLoad = 1,
                    InventoryFillAmount = 1f, // pull until the inventory is full
                    DelayUntilFire = 0,
                    HeatPerShot = 31, // as the Fixed MG
                    MaxHeat = 3000,
                    Cooldown = 0.4f, // fires again about 8 s after overheating
                    HeatSinkRate = 225,
                },
                Audio = new HardPointAudioDef {
                    FiringSound = "WitM_MG77_Loop",
                    FiringSoundPerShot = false,
                },
                Graphics = new HardPointParticleDef {
                    Effect1 = new ParticleDef {
                        Name = "KGS_RWS_MuzzleFlash",
                        Color = Color(red: 0, green: 0, blue: 0, alpha: 1),
                        Offset = Vector(x: 0, y: 0, z: -0.25f),
                        Extras = new ParticleOptionDef {
                            MaxDistance = 1000,
                            Scale = 1f,
                        },
                    },
                },
            },
            Ammos = new[] {
                WitM_KGS_762_MG, WitM_KGS_762_MG_Ball, WitM_KGS_762_MG_Tracers, WitM_KGS_762_MG_Incendiary,
            },
        };
    }
}
