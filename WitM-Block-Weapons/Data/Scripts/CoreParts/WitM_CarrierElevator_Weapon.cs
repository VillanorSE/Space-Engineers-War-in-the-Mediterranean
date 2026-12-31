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

        // The two lifts differ only in what is listed here; the plane and its flight are the same.
        struct LiftKind
        {
            public string Block, Name;
            public double Drop; // metres from the flight deck to the hangar floor
            public double WheelsOnDeck; // metres: the parked wheels' height above the block's centre
            public double GoneBehind; // metres behind the lift where a landed plane's wheels are when it is gone. The whole approach moves with it
            public double FootBehind; // metres: the glide path meets the deck this far behind that; the wheels follow 15 to 20 m later
        }

        // Five blocks deep. A landed plane fades out 22 blocks behind, so planes for a front lift stay clear of a rear one.
        WeaponDefinition WitM_CarrierElevator => Elevator(new LiftKind
        {
            Block = "WitM_CarrierElevator", Name = "Carrier Elevator", Drop = 10, WheelsOnDeck = 6.5, GoneBehind = 55, FootBehind = 52.5,
        });

        // Four blocks deep, for a ship with less deck behind its lift: 41 m are enough. A landed plane is gone just short of the platform.
        WeaponDefinition WitM_CarrierElevator_Short => Elevator(new LiftKind
        {
            Block = "WitM_CarrierElevator_Short", Name = "Carrier Elevator, Short", Drop = 7.5, WheelsOnDeck = 5.25, GoneBehind = 12.5, FootBehind = 45,
        });

        LiftKind _lift; // the one being defined: its animations and its plane's landing read it

        WeaponDefinition Elevator(LiftKind lift)
        {
            _lift = lift;
            return ElevatorDefinition;
        }

        WeaponDefinition ElevatorDefinition => new WeaponDefinition
        {
            Assignments = new ModelAssignmentsDef
            {
                MountPoints = new[]
                {
                    new MountPointDef
                    {
                        SubtypeId = _lift.Block,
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
                MaxTargetDistance = 6000, // its planes give up at 8 km: Leash in WitM_CarrierElevator_Fighter.cs
                MaxTrackingTime = 1500, // then the lift aims at another ship or base in range, if there is one
                TopTargets = 4,
                TopBlocks = 8,
            },
            HardPoint = new HardPointDef
            {
                PartName = _lift.Name,
                AimingTolerance = 180f,
                AimLeadingPrediction = Off,
                Ui = new UiDef { DisableSupportingPD = false }, // off, it sees no enemy that attacks its planes instead of the ship
                Ai = new AiDef { TrackTargets = false, OverrideLeads = true, TargetGridCenter = true }, // no block: gone when a bomb hits it
                HardWare = new HardwareDef
                {
                    MinAzimuth = -180, // nothing turns, but without a range here WeaponCore gives a lift no ship as a target, only planes
                    MaxAzimuth = 180,
                    InventorySize = 0.005f, // m3: 10 deeds, the same as in CubeBlocks_WitM_CarrierElevator.sbc
                    FixedInventorySize = true,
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
                    InventoryFillAmount = 0.2f, // pulls no more than 2 out of the ship's cargo: a deed is worth a plane
                    InventoryLowAmount = 0.15f,
                },
                Audio = new HardPointAudioDef { PreFiringSound = global::WitM_CarrierElevator.Effects.ScriptedSound ? "" : "WitM_CarrierElevatorEngineStart", ReloadSound = "WitM_CarrierElevatorLift" },
                Graphics = new HardPointParticleDef(),
            },
            Ammos = WithGuns(
                TakeOff(Re2001), Fighter(Re2001), Landing(Re2001),
                TakeOff(V156), DiveBomber(V156), Landing(V156),
                BombRack, DroppedBomb, WitM_Bomb_1000_HE_Core, WitM_Bomb_1000_HE_Frag),
            Animations = WitM_CarrierElevatorAnimations,
        };
    }
}
