using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Keeps a depot from spawning its bay vehicle onto one that is already there, whoever owns it.
    // The bay vehicle's own "still parked" ping stops once a player owns it (MES stops the behavior), so the spot itself is checked.
    // Wired via [CustomApiConditions:WitM_DepotBayClear] in SpawnConditions-Depots.sbc; registered by ShipSpawnGuard.
    public static class DepotBayGuard
    {
        public const string ConditionName = "WitM_DepotBayClear";
        // From the spawn point to the nearest face of the other grid's box.
        public const double BayClearRadius = 6.0;

        private static bool registered;
        private static Func<string, string, string, Vector3D, bool> callback;
        private static readonly List<IMyCubeGrid> groupBuffer = new List<IMyCubeGrid>();

        public static void Register(MesApiLite mes)
        {
            if (registered || mes == null || !mes.HasCustomSpawnConditions)
                return;
            callback = CheckBayClear;
            mes.RegisterCustomSpawnCondition(true, ConditionName, callback);
            registered = true;
            SupplySession.Log("registered custom spawn condition " + ConditionName);
        }

        public static void Unregister(MesApiLite mes)
        {
            if (!registered)
                return;
            if (mes != null && mes.HasCustomSpawnConditions)
                mes.RegisterCustomSpawnCondition(false, ConditionName, callback);
            registered = false;
            callback = null;
        }

        public static bool CheckBayClear(string spawnGroup, string conditionId, string spawnType, Vector3D coords)
        {
            var sphere = new BoundingSphereD(coords, BayClearRadius);
            List<IMyEntity> entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
            if (entities == null)
                return true;

            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                // No physics = a projection.
                if (grid == null || grid.MarkedForClose || grid.Physics == null || grid.IsStatic)
                    continue;

                Vector3D local = Vector3D.Transform(coords, grid.PositionComp.WorldMatrixNormalizedInv);
                var box = new BoundingBoxD(grid.LocalAABB.Min, grid.LocalAABB.Max);
                if (box.Distance(local) > BayClearRadius || IsPartOfStatic(grid))
                    continue;

                SupplySession.Log("depot bay spawn skipped (" + spawnGroup + "): '" + grid.DisplayName + "' stands on the spot");
                return false;
            }
            return true;
        }

        // The depot's own moving parts (rotors, hinges, pistons) are not vehicles.
        private static bool IsPartOfStatic(IMyCubeGrid grid)
        {
            groupBuffer.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, groupBuffer);
            for (int i = 0; i < groupBuffer.Count; i++)
                if (groupBuffer[i].IsStatic)
                    return true;
            return false;
        }
    }
}
