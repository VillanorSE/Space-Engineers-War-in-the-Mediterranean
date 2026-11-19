using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WW2WitM.Capture
{
    // Captured NPC vehicles go wholly to the capturing player (D-080). When a player owns a cockpit or remote control of
    // a grid group that an NPC held, and no other player or NPC still owns a controller there, the whole group goes to
    // that player, shared with faction. Hostile Takeover gives a grid it no longer holds to nobody (shared All), which can
    // overwrite the transfer once; the re-check after each transfer applies it again. Ship Core does not reactivate a
    // core that went inactive while AI-owned until the world reloads (se-mod-production#67). Server only.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class CaptureOwnershipSession : MySessionComponentBase
    {
        const string LogPrefix = "WW2-WitM capture: ";
        const int CheckDelayTicks = 120;      // after the last ownership event
        const int CaptureWindowTicks = 3600;  // a capture is acted on for 60 s
        const int MaxTransfers = 3;

        class Capture
        {
            public long Player;
            public int Tick;
            public int Transfers;
            public bool Confirmed;
        }

        readonly HashSet<IMyCubeGrid> tracked = new HashSet<IMyCubeGrid>();
        readonly HashSet<long> npcHeld = new HashSet<long>();
        readonly Dictionary<long, Capture> captures = new Dictionary<long, Capture>();
        readonly Dictionary<IMyCubeGrid, int> pending = new Dictionary<IMyCubeGrid, int>();
        readonly Dictionary<long, int> tally = new Dictionary<long, int>();
        readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        readonly List<IMyCubeGrid> due = new List<IMyCubeGrid>();
        readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();
        int tick;
        bool registered;

        public override void BeforeStart()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;
            entities.Clear();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            foreach (IMyEntity e in entities)
                Track((IMyCubeGrid)e);
            entities.Clear();
            MyAPIGateway.Entities.OnEntityAdd += EntityAdded;
            registered = true;
        }

        protected override void UnloadData()
        {
            if (registered)
                MyAPIGateway.Entities.OnEntityAdd -= EntityAdded;
            foreach (IMyCubeGrid g in tracked)
            {
                g.OnBlockOwnershipChanged -= OwnershipChanged;
                g.OnClose -= GridClosed;
            }
            tracked.Clear();
            pending.Clear();
            captures.Clear();
            npcHeld.Clear();
        }

        void EntityAdded(IMyEntity e)
        {
            IMyCubeGrid g = e as IMyCubeGrid;
            if (g != null)
                Track(g);
        }

        void Track(IMyCubeGrid g)
        {
            if (g.MarkedForClose || !tracked.Add(g))
                return;
            g.OnBlockOwnershipChanged += OwnershipChanged;
            g.OnClose += GridClosed;
            if (HasNpcBlock(g))
                npcHeld.Add(g.EntityId);
        }

        void GridClosed(IMyEntity e)
        {
            IMyCubeGrid g = e as IMyCubeGrid;
            if (g == null)
                return;
            g.OnBlockOwnershipChanged -= OwnershipChanged;
            g.OnClose -= GridClosed;
            tracked.Remove(g);
            pending.Remove(g);
            captures.Remove(g.EntityId);
            npcHeld.Remove(g.EntityId);
        }

        // SE raises this from whatever reads a stale owner list, sometimes off the game thread.
        void OwnershipChanged(IMyCubeGrid g)
        {
            MyAPIGateway.Utilities.InvokeOnGameThread(() =>
            {
                try
                {
                    Observe(g);
                }
                catch (Exception e)
                {
                    MyLog.Default.WriteLineAndConsole(LogPrefix + "error: " + e);
                }
            });
        }

        static bool IsPlayer(long identityId)
        {
            if (identityId == 0 || MyAPIGateway.Players.TryGetSteamId(identityId) == 0)
                return false;
            IMyPlayer p = MyAPIGateway.Players.TryGetIdentityId(identityId);
            return p == null || !p.IsBot;
        }

        static bool IsController(MyCubeBlock b)
        {
            IMyShipController c = b as IMyShipController;
            return c != null && c.CanControlShip;
        }

        bool HasNpcBlock(IMyCubeGrid g)
        {
            MyCubeGrid grid = g as MyCubeGrid;
            if (grid == null)
                return false;
            foreach (MyCubeBlock b in grid.GetFatBlocks())
                if (b.IDModule != null && b.OwnerId != 0 && !IsPlayer(b.OwnerId))
                    return true;
            return false;
        }

        void Observe(IMyCubeGrid g)
        {
            if (g.MarkedForClose)
                return;
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(g))
                group.Add(g);

            bool npc = false;
            tally.Clear();
            foreach (IMyCubeGrid member in group)
            {
                MyCubeGrid grid = member as MyCubeGrid;
                if (grid == null)
                    continue;
                foreach (MyCubeBlock b in grid.GetFatBlocks())
                {
                    if (b.IDModule == null || b.OwnerId == 0)
                        continue;
                    if (!IsPlayer(b.OwnerId))
                        npc = true;
                    else if (IsController(b))
                    {
                        int n;
                        tally.TryGetValue(b.OwnerId, out n);
                        tally[b.OwnerId] = n + 1;
                    }
                }
            }

            // A grid stays marked until a capture of it has run out: Hostile Takeover may hand it to nobody after we
            // transferred it, and a grid it gave away before anyone took a controller can still be captured.
            bool held = npc;
            foreach (IMyCubeGrid member in group)
            {
                if (npc)
                {
                    npcHeld.Add(member.EntityId);
                    continue;
                }
                if (!npcHeld.Contains(member.EntityId))
                    continue;
                Capture old;
                if (captures.TryGetValue(member.EntityId, out old) && tick - old.Tick > CaptureWindowTicks)
                {
                    npcHeld.Remove(member.EntityId);
                    captures.Remove(member.EntityId);
                    continue;
                }
                held = true;
            }
            if (!held)
                return;

            if (tally.Count > 0)
            {
                long best = 0;
                int bestCount = 0;
                foreach (KeyValuePair<long, int> kv in tally)
                    if (kv.Value > bestCount)
                    {
                        best = kv.Key;
                        bestCount = kv.Value;
                    }
                Capture c = null;
                foreach (IMyCubeGrid member in group)
                {
                    Capture old;
                    if (captures.TryGetValue(member.EntityId, out old) && old.Player == best)
                        c = old;
                }
                if (c == null)
                    c = new Capture { Player = best };
                c.Tick = tick;
                foreach (IMyCubeGrid member in group)
                    captures[member.EntityId] = c;
            }
            pending[g] = tick + CheckDelayTicks;
        }

        public override void UpdateAfterSimulation()
        {
            tick++;
            if (pending.Count == 0)
                return;
            due.Clear();
            foreach (KeyValuePair<IMyCubeGrid, int> kv in pending)
                if (kv.Value <= tick)
                    due.Add(kv.Key);
            foreach (IMyCubeGrid g in due)
            {
                pending.Remove(g);
                try
                {
                    Evaluate(g);
                }
                catch (Exception e)
                {
                    MyLog.Default.WriteLineAndConsole(LogPrefix + "error: " + e);
                }
            }
            due.Clear();
        }

        void Evaluate(IMyCubeGrid g)
        {
            if (g.MarkedForClose)
                return;
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(g))
                group.Add(g);

            Capture c = null;
            foreach (IMyCubeGrid member in group)
            {
                Capture found;
                if (captures.TryGetValue(member.EntityId, out found) && tick - found.Tick <= CaptureWindowTicks)
                    c = found;
            }
            if (c == null)
                return;

            int controllers = 0;
            bool needed = false;
            bool allStatic = true;
            foreach (IMyCubeGrid member in group)
            {
                if (!member.IsStatic)
                    allStatic = false;
                MyCubeGrid grid = member as MyCubeGrid;
                if (grid == null)
                    continue;
                foreach (MyCubeBlock b in grid.GetFatBlocks())
                {
                    if (b.IDModule == null)
                        continue;
                    if (IsController(b))
                    {
                        controllers++;
                        if (b.OwnerId != 0 && b.OwnerId != c.Player)
                            return;  // another player or an NPC still holds a controller
                    }
                    if (b.OwnerId != c.Player || b.IDModule.ShareMode != MyOwnershipShareModeEnum.Faction)
                        needed = true;
                }
            }
            if (controllers == 0 || allStatic)
                return;

            if (!needed)
            {
                if (c.Transfers > 0 && !c.Confirmed)
                    MyLog.Default.WriteLineAndConsole(LogPrefix + g.DisplayName + " is now wholly owned by " + c.Player);
                c.Confirmed = true;
                return;
            }
            c.Confirmed = false;
            if (c.Transfers >= MaxTransfers)
                return;

            c.Transfers++;
            foreach (IMyCubeGrid member in group)
                member.ChangeGridOwnership(c.Player, MyOwnershipShareModeEnum.Faction);
            MyLog.Default.WriteLineAndConsole(LogPrefix + g.DisplayName + " (" + group.Count + " grids) given to " + c.Player
                + ", shared with faction (transfer " + c.Transfers + ")");
            pending[g] = tick + CheckDelayTicks;
        }
    }
}
