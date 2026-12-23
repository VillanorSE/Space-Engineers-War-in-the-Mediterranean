using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace WW2WitM.Supply
{
    // Downed-plane beacon (owner 2026-12-22). Every NPC plane carries a beacon block. A downed plane or recon wreck gets it switched
    // on at 500 m with a name players understand. It stays on while the wreck exists, so it goes when MES or the contract closes the grid.
    public static class DownedBeacon
    {
        public const float Range = 500f;

        // label: "plane" or "car". Side comes from the grid's owner faction (GRAY or GREEN) unless given.
        public static void Apply(IMyCubeGrid grid, string label, string side = null)
        {
            if (grid == null || grid.MarkedForClose || grid.Closed)
                return;
            if (string.IsNullOrEmpty(side))
                side = SideOfGrid(grid);
            var text = (label == "car" ? "Disabled " : "Downed ") + (string.IsNullOrEmpty(side) ? "" : side + " ") + label;
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, b => b.FatBlock is IMyBeacon);
            foreach (var b in blocks)
            {
                var beacon = (IMyBeacon)b.FatBlock;
                if (!beacon.IsFunctional)
                    continue;
                beacon.Radius = Range;
                beacon.HudText = text;
                beacon.ShowOnHUD = true;
                beacon.Enabled = true;
            }
            // A battery left on keeps the beacon powered once the engines are off.
            blocks.Clear();
            grid.GetBlocks(blocks, b => b.FatBlock is IMyBatteryBlock);
            foreach (var b in blocks)
            {
                var battery = (IMyBatteryBlock)b.FatBlock;
                if (battery.IsFunctional)
                    battery.Enabled = true;
            }
        }

        private static string SideOfGrid(IMyCubeGrid grid)
        {
            if (grid.BigOwners == null || grid.BigOwners.Count == 0)
                return "";
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
            if (faction == null)
                return "";
            return faction.Tag == "GRAY" ? "Gray" : faction.Tag == "GREEN" ? "Green" : "";
        }
    }
}
