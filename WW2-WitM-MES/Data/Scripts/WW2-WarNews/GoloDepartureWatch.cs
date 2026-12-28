using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace WW2WitM.Supply
{
    // SAFETY NET, NOT THE FIX.
    // The root cause of Golo2 stalling at spawn is addressed in NpcFactionBotCleanup.cs.
    // This watcher guards against any future unexpected departure stall on a WW2-CargoShip-* grid:
    //   - Once a ship moves more than ClearDistance (150 m) from its spawn spot, it is forgotten forever
    //     so this never touches a ship in transit, fighting, or unloading at its destination.
    //   - At 3 min unmoving: sweeps stale NPC bot identities and toggles the Remote Control's ownership
    //     so MES OwnerSystem.CheckIfNpcOwned re-evaluates cleanly.
    //   - At 10 min unmoving: cleanly removes the grid only if it is still dynamic, still NPC-owned,
    //     still has a functional Remote Control, and no human player is within PlayerSafeDistance (2500 m).
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class GoloDepartureWatch : MySessionComponentBase
    {
        public const double ClearDistance = 150.0;
        public const double PlayerSafeDistance = 2500.0;
        public const int CheckIntervalTicks = 60;
        public const int NudgeDelayTicks = 10800;   // 3 min at 60 ticks/s
        public const int RemoveDelayTicks = 36000;  // 10 min at 60 ticks/s

        private class TrackedShip
        {
            public long EntityId;
            public string SpawnGroup;
            public Vector3D SpawnPos;
            public int SpawnTick;
            public bool Nudged;
        }

        private bool isServer;
        private bool hooked;
        private int tick;
        private Action<IMyCubeGrid> spawnAction;
        private readonly List<TrackedShip> tracked = new List<TrackedShip>();
        private readonly List<IMySlimBlock> blockBuf = new List<IMySlimBlock>();
        private readonly List<IMyCubeGrid> groupBuf = new List<IMyCubeGrid>();
        private readonly List<IMyPlayer> playerBuf = new List<IMyPlayer>();

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.IsServer;
        }

        protected override void UnloadData()
        {
            try
            {
                if (hooked)
                {
                    var mes = SupplySession.Mes();
                    if (mes != null)
                        mes.RegisterSuccessfulSpawnAction(spawnAction, false);
                }
            }
            catch (Exception e)
            {
                SupplySession.Log("[safety net] unload: " + e);
            }
            hooked = false;
            spawnAction = null;
            tracked.Clear();
            blockBuf.Clear();
            groupBuf.Clear();
            playerBuf.Clear();
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer)
                return;
            try
            {
                tick++;
                if (!hooked)
                {
                    var mes = SupplySession.Mes();
                    if (mes != null && mes.HasSpawnApi)
                    {
                        spawnAction = OnShipSpawn;
                        mes.RegisterSuccessfulSpawnAction(spawnAction, true);
                        hooked = true;
                    }
                }

                if (tracked.Count == 0 || tick % CheckIntervalTicks != 0)
                    return;

                for (int i = tracked.Count - 1; i >= 0; i--)
                {
                    if (!EvaluateShip(tracked[i]))
                        tracked.RemoveAt(i);
                }
            }
            catch (Exception e)
            {
                SupplySession.Log("[safety net] update: " + e);
            }
        }

        private void OnShipSpawn(IMyCubeGrid grid)
        {
            try
            {
                if (grid == null || grid.MarkedForClose || grid.Closed)
                    return;
                string group = SupplySites.SpawnGroupOf(grid);
                if (group == null || !group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal))
                    return;
                for (int i = 0; i < tracked.Count; i++)
                    if (tracked[i].EntityId == grid.EntityId)
                        return;
                tracked.Add(new TrackedShip
                {
                    EntityId = grid.EntityId,
                    SpawnGroup = group,
                    SpawnPos = grid.GetPosition(),
                    SpawnTick = tick,
                    Nudged = false
                });
            }
            catch (Exception e)
            {
                SupplySession.Log("[safety net] spawn hook: " + e);
            }
        }

        // Returns false when the ship should stop being tracked.
        private bool EvaluateShip(TrackedShip entry)
        {
            var grid = MyAPIGateway.Entities.GetEntityById(entry.EntityId) as IMyCubeGrid;
            if (grid == null || grid.MarkedForClose || grid.Closed)
                return false;

            double dist = Vector3D.Distance(grid.GetPosition(), entry.SpawnPos);
            if (dist > ClearDistance)
                return false;

            // Leave static grids alone (e.g. an admin converted a ship to a station by hand).
            if (grid.IsStatic)
                return true;

            if (grid.BigOwners.Count == 0)
                return true;
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
            if (faction == null || faction.AcceptHumans)
                return false;

            int elapsed = tick - entry.SpawnTick;
            if (!entry.Nudged && elapsed >= NudgeDelayTicks)
            {
                entry.Nudged = true;
                NpcFactionBotCleanup.SweepStaleBots();
                var rc = FindWorkingRemote(grid, faction);
                var cb = rc as MyCubeBlock;
                if (cb != null && rc.OwnerId != 0)
                {
                    long ownerId = rc.OwnerId;
                    var share = cb.IDModule != null ? cb.IDModule.ShareMode : MyOwnershipShareModeEnum.Faction;
                    cb.ChangeBlockOwnerRequest(0, MyOwnershipShareModeEnum.None);
                    cb.ChangeBlockOwnerRequest(ownerId, share);
                }
                SupplySession.Log("[safety net] nudged unmoving cargo ship " + entry.SpawnGroup + " (" + grid.DisplayName + ") at " + (int)dist + " m from spawn");
                return true;
            }

            if (elapsed >= RemoveDelayTicks)
            {
                if (FindWorkingRemote(grid, faction) == null)
                    return true;
                if (HasHumanPlayerNear(grid.GetPosition(), PlayerSafeDistance))
                    return true;

                SupplySession.Log("[safety net] removing unmoving cargo ship " + entry.SpawnGroup + " (" + grid.DisplayName + ") after 10 min with no players within " + (int)PlayerSafeDistance + " m");
                groupBuf.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, groupBuf);
                if (!groupBuf.Contains(grid))
                    groupBuf.Add(grid);
                for (int i = 0; i < groupBuf.Count; i++)
                {
                    var part = groupBuf[i];
                    if (part != null && !part.MarkedForClose && !part.Closed)
                        part.Close();
                }
                groupBuf.Clear();
                return false;
            }

            return true;
        }

        private IMyRemoteControl FindWorkingRemote(IMyCubeGrid grid, IMyFaction npcFaction)
        {
            blockBuf.Clear();
            grid.GetBlocks(blockBuf, b => b.FatBlock is IMyRemoteControl);
            IMyRemoteControl found = null;
            for (int i = 0; i < blockBuf.Count; i++)
            {
                var rc = blockBuf[i].FatBlock as IMyRemoteControl;
                if (rc == null || !rc.IsFunctional || rc.OwnerId == 0)
                    continue;
                var ownerFaction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(rc.OwnerId);
                if (ownerFaction != null && ownerFaction.FactionId == npcFaction.FactionId)
                {
                    found = rc;
                    break;
                }
            }
            blockBuf.Clear();
            return found;
        }

        private bool HasHumanPlayerNear(Vector3D position, double range)
        {
            playerBuf.Clear();
            MyAPIGateway.Players.GetPlayers(playerBuf, p => p != null && !p.IsBot);
            double rangeSq = range * range;
            bool near = false;
            for (int i = 0; i < playerBuf.Count; i++)
            {
                if (Vector3D.DistanceSquared(playerBuf[i].GetPosition(), position) < rangeSq)
                {
                    near = true;
                    break;
                }
            }
            playerBuf.Clear();
            return near;
        }
    }
}
