using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.ModelAssignmentsDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.Prediction;
using static Scripts.Structure.WeaponDefinition.TargetingDef.BlockTypes;
using static Scripts.Structure.WeaponDefinition.TargetingDef.Threat;
using static Scripts.Structure.WeaponDefinition.TargetingDef.WhitelistSystem;
using static Scripts.Structure.WeaponDefinition.TargetingDef;
using static Scripts.Structure.WeaponDefinition.TargetingDef.CommunicationDef.Comms;
using static Scripts.Structure.WeaponDefinition.TargetingDef.CommunicationDef.SecurityMode;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.HardwareDef.HardwareType;
using static Scripts.Structure.WeaponDefinition.HardPointDef.LoadingDef;
using static Scripts.Structure.WeaponDefinition.HardPointDef.UiDef;

namespace Scripts
{
    partial class Parts
    {
        const int EngineStartTicks = 300; // the engine starts, settles and revs up, then the plane rolls

        WeaponDefinition WitM_CarrierElevator => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = "WitM_CarrierElevator",
                        SpinPartId = "None",
                        MuzzlePartId = "None",
                        AzimuthPartId = "None",
                        ElevationPartId = "None",
                        DurabilityMod = 0.25f,
                        IconName = "",
                    },
                },
                Muzzles = new[] { "muzzle_projectile_1" },
                Ejector = "",
                Scope = "scope",
            },
            Targeting = new TargetingDef
            {
                Threats = new[] { Projectiles, Grids }, // of the projectiles, only planes from an elevator
                ProjectileTagsList = new[] { PlaneTag },
                ProjectileTagsMeaning = WhitelistOr,
                SubSystems = new[] { Offense, Power, Thrust, Utility, Production, Any },
                ClosestFirst = true,
                IgnoreDumbProjectiles = true,
                MaxTargetDistance = 5000,
                TopTargets = 4,
                TopBlocks = 8,
            },
            HardPoint = new HardPointDef
            {
                PartName = "Carrier Elevator",
                AimingTolerance = 180f,
                AimLeadingPrediction = Off,
                Ui = new UiDef { DisableSupportingPD = true },
                Ai = new AiDef { TrackTargets = false, OverrideLeads = true },
                HardWare = new HardwareDef
                {
                    InventorySize = 3.4f, // three crated aircraft
                    IdlePower = 0.05f,
                    Type = BlockWeapon,
                },
                Other = new OtherDef
                {
                    DisableLosCheck = true,
                    NoVoxelLosCheck = true,
                    AllowNoTargetFiring = true,
                },
                Loading = new LoadingDef
                {
                    RateOfFire = 60,
                    BarrelsPerShot = 1,
                    TrajectilesPerBarrel = 1,
                    ReloadTime = LiftReloadTicks,
                    DelayUntilFire = EngineStartTicks,
                    FireFull = true, // one click is enough: letting go does not stop the engine start
                    MagsToLoad = 1,
                    InventoryFillAmount = 0.9f,
                    InventoryLowAmount = 0.3f,
                },
                Audio = new HardPointAudioDef { PreFiringSound = "WitM_CarrierElevatorEngineStart" },
                Graphics = new HardPointParticleDef(),
            },
            Ammos = WithGuns(
                CarrierAircraftRe2001, Re2001LandingTest,
                Re2001Airborne, Re2001LandingTestAirborne, Re2001Landing),
            Animations = WitM_CarrierElevatorAnimations,
        };
    }
}
