using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace WW2WitM.Supply
{
    // Convoy raids, two guards MES can't give (owner 2026-12-11/12; probe RaidWaveProbe on the dedicated server):
    // 1. One wave at a time: a wave sets the sandbox flag WitM_ConvoyRaidLock (Triggers-ConvoyRaid.sbc, Wave-*), the Fire-* triggers
    //    need it clear, and it is cleared here every 10 s. Ships that roll in the same tick used to both fire before hearing each other.
    // 2. No raider in shallow water: MES puts the warship 1500 m astern of the cargo ship with no depth check. If the water there is under
    //    15 m deep (40 m around it; a respawn spot needs 200 m, the ship ends up 100 m or so off the spot MES is given), the same group is spawned further astern (1.0-4 km behind it, then up to 60 degrees to either side) at the first spot that is deep, and the first copy goes.
    public partial class CargoContracts
    {
        private const string RaidLock = "WitM_ConvoyRaidLock";
        private const double RaidMinDepth = 15, RaidReach = 40, RaidSpotReach = 200, RaidShipRange = 3500;
        private static readonly double[] RaidAngles = { 0, 15, -15, 30, -30, 45, -45, 60, -60 };
        private static readonly double[] RaidDistances = { 1500, 1750, 2000, 2250, 2500, 2750, 3000, 3500, 4000, 1250, 1000 };
        private const int RaidLockTicks = 600;
        private bool raidHooked;
        private Action<IMyCubeGrid> raidAction;
        private readonly HashSet<long> raidHandled = new HashSet<long>();
        private readonly List<Vector3D> raidMade = new List<Vector3D>();   // spots of the copies this code spawned: they are not judged again

        private void RaidTick()
        {
            if (tick % RaidLockTicks == 0)
                MyAPIGateway.Utilities.SetVariable(RaidLock, false);
            if (raidHooked)
                return;
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            raidAction = OnRaidSpawn;
            mes.RegisterSuccessfulSpawnAction(raidAction, true);
            raidHooked = true;
        }

        private void UnloadRaid()
        {
            if (raidHooked)
            {
                var mes = SupplySession.Mes();
                if (mes != null)
                    mes.RegisterSuccessfulSpawnAction(raidAction, false);
            }
            raidHooked = false;
            raidHandled.Clear();
            raidMade.Clear();
        }

        private void OnRaidSpawn(IMyCubeGrid grid)
        {
            try
            {
                var group = SupplySites.SpawnGroupOf(grid);
                if (group == null || !group.EndsWith("-Raid", StringComparison.Ordinal) || raidHandled.Contains(grid.EntityId))
                    return;
                for (int i = raidMade.Count - 1; i >= 0; i--)
                    if (Vector3D.DistanceSquared(raidMade[i], grid.GetPosition()) < 300 * 300)
                    {
                        raidMade.RemoveAt(i);
                        return;
                    }
                var parts = new List<IMyCubeGrid>();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, parts);
                if (!parts.Contains(grid))
                    parts.Add(grid);
                foreach (var p in parts)
                    raidHandled.Add(p.EntityId);
                var planet = MyGamePruningStructure.GetClosestPlanet(grid.GetPosition());
                var ship = NearestCargoShip(grid.GetPosition());
                if (planet == null || ship == null)
                    return;
                var centre = planet.PositionComp.WorldAABB.Center;
                double sea = planet.MinimumRadius * SeaRadius;
                if (RaidDeep(planet, centre, sea, grid.GetPosition(), RaidReach) && !WW2WitM.WarNewsSystem.SpainBorder.Contains(grid.GetPosition()))
                    return;
                var from = ship.GetPosition();
                var here = grid.GetPosition();
                double height = Vector3D.Distance(here, centre);
                var bearing = Vector3D.Normalize(Vector3D.Reject(here - from, Vector3D.Normalize(here - centre)));
                double start = Vector3D.Distance(from, here);
                var upHere = Vector3D.Normalize(here - centre);
                foreach (var angle in RaidAngles)
                    foreach (var d in RaidDistances)
                    {
                        double rad = angle * Math.PI / 180;
                        var dir = bearing * Math.Cos(rad) + Vector3D.Cross(upHere, bearing) * Math.Sin(rad);
                        var up = Vector3D.Normalize(from + dir * d - centre);
                        var spot = centre + up * height;
                        if (!RaidDeep(planet, centre, sea, spot, RaidSpotReach) || WW2WitM.WarNewsSystem.SpainBorder.Contains(spot))
                            continue;
                        var forward = Vector3D.Normalize(Vector3D.Reject(grid.WorldMatrix.Forward, up));
                        var mes = SupplySession.Mes();
                        if (mes == null || !mes.Spawn(group, MatrixD.CreateWorld(spot, forward, up)))
                            return;
                        raidMade.Add(spot);
                        Log("raid " + group + ": shallow water " + (int)start + " m from the cargo ship, respawned " + (int)d + " m away, " + angle + " degrees off astern");
                        var drop = parts.ToArray();
                        MyAPIGateway.Utilities.InvokeOnGameThread(() =>
                        {
                            foreach (var p in drop)
                                if (!p.MarkedForClose)
                                    p.Close();
                        });
                        return;
                    }
                Log("raid " + group + ": shallow water or Spain and no deep spot within 4 km astern; left where MES put it");
            }
            catch (Exception e)
            {
                Log("raid spawn: " + e);
            }
        }

        // The seabed is at least RaidMinDepth under the sea here and 'reach' m to each side.
        private static bool RaidDeep(MyPlanet planet, Vector3D centre, double sea, Vector3D spot, double reach)
        {
            var up = Vector3D.Normalize(spot - centre);
            var a = Vector3D.CalculatePerpendicularVector(up);
            var b = Vector3D.Cross(up, a);
            foreach (var p in new[] { spot, spot + a * reach, spot - a * reach, spot + b * reach, spot - b * reach })
                if (Vector3D.Distance(planet.GetClosestSurfacePointGlobal(p), centre) > sea - RaidMinDepth)
                    return false;
            return true;
        }

        private static IMyCubeGrid NearestCargoShip(Vector3D position)
        {
            var sphere = new BoundingSphereD(position, RaidShipRange);
            IMyCubeGrid best = null;
            double bestSq = 0;
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                var group = grid != null && !grid.MarkedForClose ? SupplySites.SpawnGroupOf(grid) : null;
                if (group == null || !group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal))
                    continue;
                double sq = Vector3D.DistanceSquared(grid.GetPosition(), position);
                if (best == null || sq < bestSq)
                {
                    best = grid;
                    bestSq = sq;
                }
            }
            return best;
        }
    }
}
