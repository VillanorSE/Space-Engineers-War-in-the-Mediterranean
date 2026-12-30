// Ship torpedoes: Terran Titans' Mk 15 launchers (Workshop 3043566172) fire the WitM torpedo. SmallTargetSpread.cs hands
// their definitions to Change below, so without that mod nothing here runs.
// The stages are copies of the plane torpedo's (WitM_Torpedo_Ammo.cs): 2 m running depth, 5 km, one WitM_Ammo_Torpedo each.
// Deck tubes are aimed by hand (WeaponCore "Manual" control from any seat); the torpedo then corrects 1.5 deg/s for
// 10 s towards the ship selected on the HUD like the plane's torpedo (4 km, 30 deg cone), or runs straight. The submerged tube is fixed and keeps its HUD lock.
using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage.Game.Components;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.Conditions;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.FwdRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ReInitCondition;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.StageEvents;

namespace Scripts
{
    partial class Parts
    {
        internal const float ShipRange = 5000f;
        private const float ShipAimRange = 4000f;   // as far as the plane's rack finds a ship
        private const double ShipDepth = 2;
        private const float ShipLaunchSpeed = 20f;  // m/s out of a deck tube

        // PartName -> reload in ticks, a full load each time
        private static readonly Dictionary<string, int> ShipTubes = new Dictionary<string, int>
        {
            { "Mk-15 Submarine Torpedo Tube", 3600 },  // single, fires under water
            { "Mk-15 Triple Torpedo Tubes", 5400 },
            { "Mk-15 Torpedo Tubes", 7200 },           // quintuple
        };

        // launcher block -> its torpedo in numbers, for the torpedo sight (TorpedoSight.cs)
        internal static readonly Dictionary<string, WitM.ShipTorpedo.TorpedoNumbers> ShipRuns = new Dictionary<string, WitM.ShipTorpedo.TorpedoNumbers>();

        internal static bool IsShipTube(string part) => part != null && ShipTubes.ContainsKey(part);

        internal static void ChangeShipTube(WeaponDefinition gun, string modPath)
        {
            var part = gun.HardPoint.PartName;
            var submerged = gun.HardPoint.CanShootSubmerged;
            var parts = new Parts();

            var settle = parts.WitM_ShipTorpedo_Settle;
            if (!submerged)
                settle.Fragment.AmmoRound = "WitM_ShipTorpedo_DeckAim";
            gun.Ammos = submerged
                ? new[] { parts.WitM_ShipTorpedo_Sub, parts.WitM_ShipTorpedo_Aim, parts.WitM_ShipTorpedo_Run }
                : new[] { parts.WitM_ShipTorpedo_Air, settle, parts.WitM_ShipTorpedo_DeckAim, parts.WitM_ShipTorpedo_Run };
            // WeaponCore looks for a model in the launcher's own mod unless it gets the full path (no leading backslash).
            for (var i = 0; i < gun.Ammos.Length; i++)
                gun.Ammos[i].AmmoGraphics.ModelName = modPath + gun.Ammos[i].AmmoGraphics.ModelName;
            var numbers = WitM.ShipTorpedo.TorpedoNumbers.Read(gun.Ammos);
            foreach (var mount in gun.Assignments.MountPoints)
                ShipRuns[mount.SubtypeId] = numbers;
            gun.Targeting.MaxTargetDistance = (int)ShipRange;
            gun.Targeting.MinTargetDistance = 0;
            gun.Targeting.FocusOnly = submerged; // on a deck tube it would stop the turret following the crosshair
            gun.HardPoint.Ai.TrackTargets = true;
            gun.HardPoint.Ai.SuppressFire = true;  // selecting a ship never fires the tube by itself
            gun.HardPoint.Other.AllowNoTargetFiring = true; // no ship selected: it runs straight
            gun.HardPoint.Loading.ReloadTime = ShipTubes[part];
            if (submerged)
                return;

            // The tubes only turn (no elevation part), but WeaponCore drops a crosshair outside these limits, and the sea
            // is always below the tubes.
            gun.HardPoint.HardWare.MinElevation = -89;
            gun.HardPoint.HardWare.MaxElevation = 89;

            // With those limits WeaponCore also sets the elevation part, once, in the first tick of a loaded world. "None"
            // is the block itself, which it then shrinks to nothing (the triple tubes vanished), so name the turning part.
            var mounts = gun.Assignments.MountPoints;
            for (var i = 0; i < mounts.Length; i++)
                if (mounts[i].ElevationPartId == "None")
                    mounts[i].ElevationPartId = mounts[i].AzimuthPartId;
        }

        private AmmoDef WitM_ShipTorpedo_Air
        {
            get
            {
                var a = WitM_Torpedo_Air;
                a.AmmoRound = "WitM_ShipTorpedo_Air";
                a.TerminalName = "Torpedo: aim by hand from a seat";
                a.Fragment.AmmoRound = "WitM_ShipTorpedo_Settle";
                a.Trajectory.AccelPerSec = 0f;          // leaves the tube at DesiredSpeed
                a.Trajectory.DesiredSpeed = ShipLaunchSpeed;
                return a;
            }
        }

        private AmmoDef WitM_ShipTorpedo_Settle
        {
            get
            {
                var a = WitM_Torpedo_Settle;
                a.AmmoRound = "WitM_ShipTorpedo_Settle";
                a.Fragment.AmmoRound = "WitM_ShipTorpedo_Aim";
                a.Trajectory.Approaches = new[] { TorpDepth(ShipDepth, 40, ForwardOriginDirection, false, Lifetime, 1e9, Wait) };
                return a;
            }
        }

        // The submerged tube starts in the water: its settle stage is the round it fires. A longer, gentler climb (100 m
        // carrot, 5 s) than a deck launch needs: fired from deeper than about 40 m it breaks the surface and is lost.
        private AmmoDef WitM_ShipTorpedo_Sub
        {
            get
            {
                var a = WitM_ShipTorpedo_Settle;
                a.AmmoMagazine = "WitM_Ammo_Torpedo";
                a.AmmoRound = "WitM_ShipTorpedo_Sub";
                a.TerminalName = "Torpedo: select a ship to steer at it";
                a.HardPointUsable = true;
                a.Fragment.TimedSpawns.StartTime = 300;
                a.Trajectory.MaxLifeTime = 420;
                a.Trajectory.Approaches = new[] { TorpDepth(ShipDepth, 100, ForwardOriginDirection, false, Lifetime, 1e9, Wait) };
                a.Trajectory.MaxTrajectory = ShipRange; // the fired round's length also caps the launcher's target range
                return a;
            }
        }

        private AmmoDef WitM_ShipTorpedo_Aim
        {
            get
            {
                var a = WitM_Torpedo_Aim;
                a.AmmoRound = "WitM_ShipTorpedo_Aim";
                a.Fragment.AmmoRound = "WitM_ShipTorpedo_Run";
                a.Trajectory.Approaches = new[]
                {
                    TorpDepth(ShipDepth, 10, ForwardOriginDirection, false, ReaquiredTarget, 0, MoveToNext),
                    TorpDepth(ShipDepth, 10, ForwardTargetDirection, true, EnemyTargetLoss, 1, MoveToNext),
                    TorpDepth(ShipDepth, 10, ForwardOriginDirection, false, Lifetime, 1e9, Wait),
                };
                return a;
            }
        }

        // A hand-aimed torpedo carries the crosshair point as its target. ForceRetarget swaps it for the ship selected on
        // the HUD when the aim stage starts; FocusOnly keeps it from picking any other ship.
        private AmmoDef WitM_ShipTorpedo_DeckAim
        {
            get
            {
                var a = WitM_ShipTorpedo_Aim;
                a.AmmoRound = "WitM_ShipTorpedo_DeckAim";
                var smarts = a.Trajectory.Smarts;
                smarts.FocusOnly = true;
                // WeaponCore counts every pick-up of a target and gives up past the limit. Finding the ship here already costs one,
                // which the plane's torpedo does not pay, so 2 is its limit of 1; 0 would switch the 30 deg cone off.
                smarts.MaxTargets = 2;
                a.Trajectory.Smarts = smarts;
                a.Trajectory.MaxTrajectory = ShipAimRange;  // how far it looks for the ship; the stage still ends after 10 s
                var first = a.Trajectory.Approaches[0];
                first.StartEvent = ForceRetarget;
                a.Trajectory.Approaches[0] = first;
                return a;
            }
        }

        private AmmoDef WitM_ShipTorpedo_Run
        {
            get
            {
                var a = WitM_Torpedo_Run;
                a.AmmoRound = "WitM_ShipTorpedo_Run";
                a.Trajectory.MaxTrajectory = ShipRange - 574f; // less about 57 m settle and 517 m aim window
                a.Trajectory.MaxLifeTime = 5300;
                return a;
            }
        }
    }

    // Player-owned deck launchers only; NPC ships keep their saved settings.
    //  - Ready-made ships saved the launcher's old 1 m range, so a selected ship was never "in range".
    //  - Each launcher is switched to Manual control once, then left alone: the mark is saved with the block and its
    //    blueprints, so a player who picks Auto afterwards keeps it.
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false, "TTMK15", "TTMK15Triple")]
    public class ShipTorpedoDefaults : MyGameLogicComponent
    {
        private static readonly Guid Mark = new Guid("6b0f4a52-9d3e-4f0b-8a57-2c1e9b7d4e31");

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            if (MyAPIGateway.Multiplayer.IsServer)
                NeedsUpdate |= MyEntityUpdateEnum.EACH_100TH_FRAME;
        }

        public override void UpdateAfterSimulation100()
        {
            var block = Entity as IMyTerminalBlock;
            if (block == null || block.OwnerId == 0 || MyAPIGateway.Players.TryGetSteamId(block.OwnerId) == 0)
                return;

            var range = block.GetProperty("Weapon Range"); // WeaponCore's slider; absent until it has set the block up
            if (range != null && block.GetValueFloat("Weapon Range") == 1f)
                block.SetValueFloat("Weapon Range", 5000f);

            if (block.Storage != null && block.Storage.ContainsKey(Mark) || block.GetProperty(ShipTorpedoGunner.Control) == null)
                return;

            // WeaponCore reads Auto and ignores the change until the block is ready, so mark only once it reads otherwise.
            if (block.GetValue<long>(ShipTorpedoGunner.Control) == 0)
            {
                block.SetValue<long>(ShipTorpedoGunner.Control, ShipTorpedoGunner.Manual);
                return;
            }

            if (block.Storage == null)
                block.Storage = new MyModStorageComponent();
            block.Storage[Mark] = "1";
        }
    }

    // WeaponCore lets a seated player aim a Manual weapon only if that player was the last to change its settings. Whoever
    // sits down on the ship (pilot or passenger) therefore sets Manual again on its Manual launchers, which makes them theirs.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ShipTorpedoGunner : MySessionComponentBase
    {
        internal const string Control = "WC_ControlModes"; // WeaponCore's "Control Mode" list
        internal const long Manual = 1;

        private readonly HashSet<long> _mine = new HashSet<long>();
        private readonly List<IMyTerminalBlock> _launchers = new List<IMyTerminalBlock>();
        private IMyShipController _seat;
        private int _tick;

        public override void UpdateAfterSimulation()
        {
            if (++_tick % 60 != 0 || MyAPIGateway.Utilities.IsDedicated)
                return;

            var player = MyAPIGateway.Session.Player;
            var seat = player?.Controller?.ControlledEntity?.Entity as IMyShipController;
            if (seat != _seat)
            {
                _seat = seat;
                _mine.Clear();
            }
            if (seat == null)
                return;

            var terminal = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(seat.CubeGrid);
            if (terminal == null)
                return;

            _launchers.Clear();
            terminal.GetBlocksOfType<IMyTerminalBlock>(_launchers, b => b.BlockDefinition.SubtypeId == "TTMK15" || b.BlockDefinition.SubtypeId == "TTMK15Triple");
            foreach (var block in _launchers)
            {
                if (_mine.Contains(block.EntityId) || !block.HasPlayerAccess(player.IdentityId)
                    || block.GetProperty(Control) == null || block.GetValue<long>(Control) != Manual)
                    continue;

                block.SetValue<long>(Control, Manual);
                _mine.Add(block.EntityId);
            }
        }
    }
}
