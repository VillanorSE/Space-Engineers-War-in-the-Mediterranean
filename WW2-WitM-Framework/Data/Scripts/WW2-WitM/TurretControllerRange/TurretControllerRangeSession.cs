using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using SpaceEngineers.Game.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WW2WitM.TurretControllerRange
{
    // Players may build the vanilla Custom Turret Controller, but only to aim by hand (GAMEPLAY_DECISION, owner
    // 2026-12-01/02, D-100). NPC-owned controllers keep their AI (NPC ships use the vanilla controllers too); the
    // modded TurretTraverseCTC on NPC ground vehicles is not a vanilla subtype and is never touched.
    //
    // Two layers (2026-12-02, after the publish test showed the switch could still be turned on and the range set):
    // - Every client hides the "Enable AI" switch and the targeting controls (range, target filters, idle movement,
    //   target locking, targeting groups) and their toolbar actions on controllers that are not NPC-owned. The
    //   "Control" button (take manual control), the rotor/camera/tool setup and the speed sliders stay.
    // - The server switches AI off on player-owned controllers every 2 s, in case it was set some other way (a
    //   blueprint, a PB, an older toolbar slot), and writes a log line each time it does.
    // Control IDs read from the game (SpaceEngineers.Game MyTurretControlBlock.CreateTerminalControls and Sandbox.Game
    // MyLargeTurretTargetingSystem.InjectTerminalControls, 2026-12-02).
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class TurretControllerRangeSession : MySessionComponentBase
    {
        static readonly HashSet<string> PlayerSubtypes = new HashSet<string> { "LargeTurretControlBlock", "SmallTurretControlBlock" };
        static readonly HashSet<string> HiddenIds = new HashSet<string>
        {
            "AI", "Range", "EnableIdleMovement", "TargetMeteors", "TargetMissiles", "TargetSmallShips",
            "TargetLargeShips", "TargetCharacters", "TargetStations", "TargetNeutrals", "TargetFriends",
            "TargetEnemies", "EnableTargetLocking", "TargetingGroup_Selector", "FocusLockedTarget",
        };
        const int CheckTicks = 120;                  // 2 s

        readonly Dictionary<long, IMyTurretControlBlock> controllers = new Dictionary<long, IMyTurretControlBlock>();
        readonly List<IMyTurretControlBlock> work = new List<IMyTurretControlBlock>();
        bool server;
        bool hooked;
        int tick;

        public override void BeforeStart()
        {
            server = MyAPIGateway.Session.IsServer;
            if (server)
            {
                MyAPIGateway.Entities.GetEntities(null, e => { Track(e); return false; });
                MyAPIGateway.Entities.OnEntityAdd += Track;
            }
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.TerminalControls.CustomControlGetter += HideControls;
                MyAPIGateway.TerminalControls.CustomActionGetter += HideActions;
                hooked = true;
            }
        }

        protected override void UnloadData()
        {
            if (server) MyAPIGateway.Entities.OnEntityAdd -= Track;
            if (hooked)
            {
                MyAPIGateway.TerminalControls.CustomControlGetter -= HideControls;
                MyAPIGateway.TerminalControls.CustomActionGetter -= HideActions;
            }
        }

        static bool Restricted(IMyTerminalBlock b)
        {
            var t = b as IMyTurretControlBlock;
            return t != null && PlayerSubtypes.Contains(t.BlockDefinition.SubtypeId) && !IsNpc(t.OwnerId);
        }

        static void HideControls(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            if (!Restricted(block)) return;
            controls.RemoveAll(c => HiddenIds.Contains(c.Id));
        }

        static void HideActions(IMyTerminalBlock block, List<IMyTerminalAction> actions)
        {
            if (!Restricted(block)) return;
            actions.RemoveAll(a => HiddenIds.Contains(BaseId(a.Id)) || a.Id.StartsWith("TargetingGroup_"));
        }

        // Toolbar actions are named after their control: "AI", "AI_On", "AI_Off", "IncreaseRange", "DecreaseRange".
        static string BaseId(string id)
        {
            if (id.EndsWith("_On")) return id.Substring(0, id.Length - 3);
            if (id.EndsWith("_Off")) return id.Substring(0, id.Length - 4);
            if (id.StartsWith("Increase")) return id.Substring(8);
            if (id.StartsWith("Decrease")) return id.Substring(8);
            return id;
        }

        void Track(IMyEntity e)
        {
            var grid = e as IMyCubeGrid;
            if (grid == null) return;
            grid.GetBlocks(null, s => { Add(s.FatBlock); return false; });
            grid.OnBlockAdded += s => Add(s.FatBlock);
        }

        void Add(IMyCubeBlock fb)
        {
            var t = fb as IMyTurretControlBlock;
            if (t != null && PlayerSubtypes.Contains(t.BlockDefinition.SubtypeId)) controllers[t.EntityId] = t;
        }

        public override void UpdateAfterSimulation()
        {
            if (!server || ++tick % CheckTicks != 0) return;
            work.Clear();
            work.AddRange(controllers.Values);
            foreach (var t in work)
            {
                if (t.Closed || t.MarkedForClose) { controllers.Remove(t.EntityId); continue; }
                if (t.OwnerId == 0 || IsNpc(t.OwnerId) || !t.AIEnabled) continue;
                t.AIEnabled = false;
                MyLog.Default.WriteLine("[WitM TurretController] AI switched off on '" + t.CustomName + "' (" + t.EntityId +
                    ") on grid '" + t.CubeGrid.DisplayName + "', owner " + t.OwnerId + "; now " + t.AIEnabled);
            }
        }

        // NPC = an owner without a Steam ID, the same test as CaptureOwnershipSession and FlightAssistSession. Not the
        // faction: one player joining GRAY or GREEN would make the whole side count as players and switch its ships' AI off.
        static bool IsNpc(long identityId)
        {
            return identityId != 0 && MyAPIGateway.Players.TryGetSteamId(identityId) == 0;
        }
    }
}
