using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace WW2WitM.Supply
{
    // NPC beacon helper (owner 2026-12-22, 2026-12-28). Every NPC prefab carries WitM_NpcBeaconLarge or WitM_NpcBeaconSmall.
    // Recon wrecks call Apply to light the beacon at 500 m; downed planes and disabled ground vehicles call RemoveNpcBeacons so
    // Torch Essentials cleanup sweeps dead NPC grids without touching player beacons.
    public static class DownedBeacon
    {
        public const float Range = 500f;
        public const string NpcLargeSubtype = "WitM_NpcBeaconLarge";
        public const string NpcSmallSubtype = "WitM_NpcBeaconSmall";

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

        // True only for the mod's NPC beacon blocks, never regular player beacons.
        public static bool IsNpcBeacon(IMySlimBlock block)
        {
            if (block == null || block.BlockDefinition == null)
                return false;
            var id = block.BlockDefinition.Id;
            if (id.TypeId.ToString() != "MyObjectBuilder_Beacon")
                return false;
            var subtype = id.SubtypeName;
            return subtype == NpcLargeSubtype || subtype == NpcSmallSubtype;
        }

        // Server: removes NPC beacon blocks from grid and mechanically connected subgrids. Returns the number removed.
        public static int RemoveNpcBeacons(IMyCubeGrid grid)
        {
            if (grid == null || grid.MarkedForClose || grid.Closed)
                return 0;
            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(grid))
                group.Add(grid);
            var toRemove = new List<IMySlimBlock>();
            int removed = 0;
            foreach (var g in group)
            {
                if (g == null || g.MarkedForClose || g.Closed)
                    continue;
                toRemove.Clear();
                g.GetBlocks(toRemove, IsNpcBeacon);
                bool updatePhysics = g.Physics != null;
                foreach (var b in toRemove)
                {
                    g.RemoveBlock(b, updatePhysics);
                    removed++;
                }
            }
            return removed;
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
