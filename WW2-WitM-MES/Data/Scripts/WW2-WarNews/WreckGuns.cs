using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace WW2WitM.Supply
{
    // Guns on shipwrecks keep a third of their Military, Advanced and Industrial Components (owner, 2026-12-30), rounded to whole parts, at least 1.
    // MES sets build levels in whole percents, and all of a gun's special parts lie within 0.2%. So MES leaves these guns just above them
    // (the Guns-Third profiles in Manipulations-Wrecks.sbc), and this takes the rest off once, right after the wreck spawns.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class WreckGuns : MySessionComponentBase
    {
        // The build levels the Guns-Third profiles give. Any other level means someone has worked on the gun: hands off.
        private static readonly float[] SpawnLevels = { 0.15f, 0.25f, 0.30f };
        private const int GiveUpTicks = 120;

        private readonly Dictionary<IMyCubeGrid, int> fresh = new Dictionary<IMyCubeGrid, int>();
        private readonly List<IMyCubeGrid> done = new List<IMyCubeGrid>();
        private bool registered;

        // Not earlier: wrecks loaded with the world were handled when they spawned.
        public override void BeforeStart()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;
            MyAPIGateway.Entities.OnEntityAdd += Watch;
            registered = true;
        }

        protected override void UnloadData()
        {
            if (registered)
                MyAPIGateway.Entities.OnEntityAdd -= Watch;
        }

        private void Watch(IMyEntity entity)
        {
            var grid = entity as IMyCubeGrid;
            if (grid != null && grid.GridSizeEnum == MyCubeSize.Large && grid.Physics != null)
                fresh[grid] = 0;
        }

        public override void UpdateAfterSimulation()
        {
            if (fresh.Count == 0)
                return;
            foreach (var grid in new List<IMyCubeGrid>(fresh.Keys))
            {
                try
                {
                    var group = grid.Closed ? null : SupplySites.SpawnGroupOf(grid);
                    if (group != null && group.Contains("Wreck"))
                        Strip(grid);
                    if (grid.Closed || group != null || ++fresh[grid] > GiveUpTicks)
                        done.Add(grid);
                }
                catch (Exception e)
                {
                    SupplySession.Log("wreck guns: " + e);
                    done.Add(grid);
                }
            }
            foreach (var grid in done)
                fresh.Remove(grid);
            done.Clear();
        }

        private static void Strip(IMyCubeGrid grid)
        {
            var guns = new List<IMySlimBlock>();
            grid.GetBlocks(guns, b => b.FatBlock is IMyConveyorSorter && AtSpawnLevel(b));
            foreach (var gun in guns)
            {
                var definition = (MyCubeBlockDefinition)gun.BlockDefinition;
                double target = Target(definition);
                if (target < 0)
                    continue;
                for (int i = 0; i < 10 && gun.BuildIntegrity > target + 0.4; i++)
                    gun.DecreaseMountLevel((float)(gun.BuildIntegrity - target) * gun.FatBlock.DisassembleRatio / definition.IntegrityPointsPerSec, null, true);
                gun.ClearConstructionStockpile(null);
            }
        }

        private static bool AtSpawnLevel(IMySlimBlock block)
        {
            foreach (var level in SpawnLevels)
                if (Math.Abs(block.BuildLevelRatio - level) < 0.0005f)
                    return true;
            return false;
        }

        // Integrity points with a third of the special parts in (at least 1), or -1 for a gun without them. They are one group, low in the list.
        private static double Target(MyCubeBlockDefinition gun)
        {
            double below = 0;
            foreach (var part in gun.Components)
            {
                var name = part.Definition.Id.SubtypeName;
                if (name == "PrototechFrame" || name == "PrototechCircuitry" || name == "PrototechMachinery")
                    return below + (Math.Max(1, Math.Round(part.Count / 3.0)) - 0.5) * part.Definition.MaxIntegrity;
                below += (double)part.Count * part.Definition.MaxIntegrity;
            }
            return -1;
        }
    }
}
