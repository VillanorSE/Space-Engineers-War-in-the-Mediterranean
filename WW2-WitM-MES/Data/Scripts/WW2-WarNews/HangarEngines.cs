using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Planes placed in hangars run their engine, so beacon and battery keep their power (owner 2026-12-29). Hangars only: store, deed
    // and plane factory planes keep it off. A script and not a MES trigger, because those need a powered Remote Control and the
    // Breguet 693 has no battery.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class HangarEngines : MySessionComponentBase
    {
        private const string HangarGroup = "WW2-Hangar-", EngineType = "MyObjectBuilder_HydrogenEngine";

        private Action<IMyCubeGrid> spawned;

        public override void UpdateAfterSimulation()
        {
            if (spawned != null || !MyAPIGateway.Session.IsServer)
                return;
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            spawned = OnSpawned;
            mes.RegisterSuccessfulSpawnAction(spawned, true);
        }

        protected override void UnloadData()
        {
            var mes = SupplySession.Mes();
            if (spawned != null && mes != null)
                mes.RegisterSuccessfulSpawnAction(spawned, false);
            spawned = null;
        }

        private static void OnSpawned(IMyCubeGrid grid)
        {
            try
            {
                var group = SupplySites.SpawnGroupOf(grid);
                if (group == null || !group.StartsWith(HangarGroup, StringComparison.Ordinal))
                    return;
                var grids = new List<IMyCubeGrid>();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, grids);
                if (!grids.Contains(grid))
                    grids.Add(grid);
                var blocks = new List<IMySlimBlock>();
                foreach (var g in grids)
                    g.GetBlocks(blocks, b => b.FatBlock is IMyPowerProducer && b.BlockDefinition.Id.TypeId.ToString() == EngineType);
                foreach (var b in blocks)
                    ((IMyPowerProducer)b.FatBlock).Enabled = true;
            }
            catch (Exception e)
            {
                SupplySession.Log("hangar engine: " + e);
            }
        }
    }
}
