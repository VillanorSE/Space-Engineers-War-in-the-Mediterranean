using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.Capture
{
    // Captured NPC vehicles go wholly to the capturing player (D-080). When a player owns a cockpit or remote control of
    // a grid group that an NPC held, and no other player or NPC still owns a controller there, the whole group goes to
    // that player, shared with faction. Hostile Takeover gives a grid it no longer holds to nobody (shared All), which can
    // overwrite the transfer once; the re-check after each transfer applies it again. Server only.
    //
    // Ship Core (IgnoreAiFactions on) switches a group off while an NPC holds it and never switches it back on; only a
    // group it builds fresh, as at world load, starts active (se-mod-production#67). So once a captured group with a
    // WitM core is wholly the player's, it is rebuilt in place from its own object builders (same entity ids, position,
    // velocity, damage, inventory): seated characters are taken out, the grids closed and recreated, and the
    // characters put back in their seats. Remove this once Ship Core reactivates groups that leave the ignored state.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class CaptureOwnershipSession : MySessionComponentBase
    {
        const string LogPrefix = "WW2-WitM capture: ";
        const int CheckDelayTicks = 120;      // after the last ownership event
        const int CaptureWindowTicks = 3600;  // a capture is acted on for 60 s
        const int MaxTransfers = 3;
        const string CorePrefix = "WW2-Core-";
        const int RebuildWaitTicks = 60;      // for the closed grids to leave the entity list before reusing their ids
        const int RebuildAttempts = 5;        // tries per grid before its builder is written to world storage

        class Capture
        {
            public long Player;
            public int Tick;
            public int Transfers;
            public bool Confirmed;
        }

        class Seat
        {
            public int Grid;           // index into the group, kept when ids have to be remapped
            public Vector3I Position;
            public IMyCharacter Character;
        }

        class Rebuild
        {
            public string Name;
            public int Tick;
            public bool Built;
            public int Attempts;
            public readonly List<MyObjectBuilder_EntityBase> Grids = new List<MyObjectBuilder_EntityBase>();
            public readonly List<IMyCubeGrid> Created = new List<IMyCubeGrid>();
            public readonly List<Seat> Seats = new List<Seat>();
        }

        readonly HashSet<IMyCubeGrid> tracked = new HashSet<IMyCubeGrid>();
        readonly HashSet<long> npcHeld = new HashSet<long>();
        readonly Dictionary<long, Capture> captures = new Dictionary<long, Capture>();
        readonly Dictionary<IMyCubeGrid, int> pending = new Dictionary<IMyCubeGrid, int>();
        readonly Dictionary<long, int> tally = new Dictionary<long, int>();
        readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        readonly List<IMyCubeGrid> due = new List<IMyCubeGrid>();
        readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();
        readonly List<Rebuild> rebuilds = new List<Rebuild>();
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

        // A save between closing a captured group and recreating it would lose the vehicle: finish the rebuild first.
        public override void SaveData()
        {
            if (rebuilds.Count > 0)
                RunRebuilds(true);
        }

        protected override void UnloadData()
        {
            foreach (Rebuild r in rebuilds)
                if (!r.Built)
                    Dump(r, "the world unloaded before it was rebuilt");
            rebuilds.Clear();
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
            if (rebuilds.Count > 0)
                RunRebuilds(false);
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
                if (c.Confirmed)
                    return;
                if (c.Transfers > 0)
                    MyLog.Default.WriteLineAndConsole(LogPrefix + g.DisplayName + " is now wholly owned by " + c.Player);
                c.Confirmed = true;
                if (HasCore(group))
                    StartRebuild(group, g.DisplayName);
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

        static bool HasCore(List<IMyCubeGrid> grids)
        {
            foreach (IMyCubeGrid member in grids)
            {
                MyCubeGrid grid = member as MyCubeGrid;
                if (grid == null)
                    continue;
                foreach (MyCubeBlock b in grid.GetFatBlocks())
                    if (((IMyCubeBlock)b).BlockDefinition.SubtypeName.StartsWith(CorePrefix, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole(LogPrefix + text);
        }

        // Takes the seated characters out, snapshots the grids and closes them; RunRebuilds recreates them.
        void StartRebuild(List<IMyCubeGrid> grids, string name)
        {
            const string notDone = "; not rebuilt, its ship core stays off until the world reloads";
            foreach (IMyCubeGrid member in grids)
                if (member.MarkedForClose || member.Physics == null || !(member is MyCubeGrid))
                {
                    Log(name + ": " + member.DisplayName + " is closing or has no physics" + notDone);
                    return;
                }

            Rebuild r = new Rebuild { Name = name, Tick = tick };
            List<IMyCockpit> emptied = new List<IMyCockpit>();
            for (int i = 0; i < grids.Count; i++)
            {
                foreach (MyCubeBlock b in ((MyCubeGrid)grids[i]).GetFatBlocks())
                {
                    IMyCockpit cockpit = b as IMyCockpit;
                    if (cockpit == null || cockpit.Pilot == null)
                        continue;
                    IMyCharacter pilot = cockpit.Pilot;
                    r.Seats.Add(new Seat { Grid = i, Position = b.Position, Character = pilot });
                    emptied.Add(cockpit);
                    using (((MyEntity)pilot).Pin())
                        cockpit.RemovePilot();
                }
            }
            // Closing a grid with someone still in a seat would close them with it.
            for (int i = 0; i < emptied.Count; i++)
                if (emptied[i].Pilot != null || r.Seats[i].Character.Parent != null)
                {
                    Log(name + ": a seat could not be emptied" + notDone);
                    Reseat(r, grids);
                    return;
                }

            try
            {
                foreach (IMyCubeGrid member in grids)
                {
                    MyObjectBuilder_CubeGrid ob = member.GetObjectBuilder(true) as MyObjectBuilder_CubeGrid;
                    if (ob == null)
                        throw new Exception("no object builder for " + member.DisplayName);
                    ob.LinearVelocity = member.Physics.LinearVelocity;
                    ob.AngularVelocity = member.Physics.AngularVelocity;
                    foreach (MyObjectBuilder_CubeBlock block in ob.CubeBlocks)
                    {
                        MyObjectBuilder_Cockpit seat = block as MyObjectBuilder_Cockpit;
                        if (seat != null)
                            seat.Pilot = null;
                    }
                    r.Grids.Add(ob);
                    r.Created.Add(null);
                }
            }
            catch (Exception e)
            {
                Log(name + ": snapshot failed (" + e.Message + ")" + notDone);
                Reseat(r, grids);
                return;
            }

            foreach (IMyCubeGrid member in grids)
                member.Close();
            rebuilds.Add(r);
            Log("rebuilding " + name + " (" + grids.Count + " grids, " + r.Seats.Count + " seated) so Ship Core starts its core");
        }

        // now: recreate in this call even if the old ids are still taken (just before a save).
        void RunRebuilds(bool now)
        {
            for (int i = rebuilds.Count - 1; i >= 0; i--)
            {
                Rebuild r = rebuilds[i];
                if (r.Built)
                {
                    if (tick - r.Tick < 2 && !now)
                        continue;
                    try
                    {
                        Reseat(r, r.Created);
                    }
                    catch (Exception e)
                    {
                        Log(r.Name + ": putting people back in their seats failed: " + e);
                    }
                    Log(r.Name + " rebuilt");
                    rebuilds.RemoveAt(i);
                    continue;
                }

                if (r.Attempts == 0)
                {
                    bool free = true;
                    foreach (MyObjectBuilder_EntityBase ob in r.Grids)
                        if (MyAPIGateway.Entities.EntityExists(ob.EntityId))
                            free = false;
                    if (!free && !now && tick - r.Tick < RebuildWaitTicks)
                        continue;
                    if (!free)
                    {
                        MyAPIGateway.Entities.RemapObjectBuilderCollection(r.Grids);
                        Log(r.Name + ": old ids still in use, rebuilding with new ids");
                    }
                }

                // All grids in one pass, so their rotors, hinges and wheels find each other again. A grid that fails
                // is tried again next tick, and written to world storage after the last try.
                r.Attempts++;
                bool done = true;
                for (int n = 0; n < r.Grids.Count; n++)
                {
                    if (r.Created[n] != null)
                        continue;
                    try
                    {
                        r.Created[n] = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(r.Grids[n]) as IMyCubeGrid;
                    }
                    catch (Exception e)
                    {
                        Log(r.Name + ": creating grid " + r.Grids[n].EntityId + " failed (try " + r.Attempts + "): " + e.Message);
                    }
                    if (r.Created[n] == null)
                        done = false;
                }
                if (done)
                {
                    r.Built = true;
                    r.Tick = tick;  // seats a tick later, as MES does for its bots
                    continue;
                }
                if (r.Attempts >= RebuildAttempts || now)
                {
                    Dump(r, "it could not be recreated");
                    if (r.Created.Exists(g => g != null))
                    {
                        r.Built = true;
                        r.Tick = tick;
                    }
                    else
                        rebuilds.RemoveAt(i);
                }
            }
        }

        // Last resort: keep what could not be recreated, so an admin can paste it back.
        static void Dump(Rebuild r, string why)
        {
            for (int n = 0; n < r.Grids.Count; n++)
            {
                if (r.Created.Count > n && r.Created[n] != null)
                    continue;
                string file = "capture-lost-" + r.Grids[n].EntityId + ".xml";
                try
                {
                    using (System.IO.TextWriter w = MyAPIGateway.Utilities.WriteFileInWorldStorage(file, typeof(CaptureOwnershipSession)))
                        w.Write(MyAPIGateway.Utilities.SerializeToXML((MyObjectBuilder_CubeGrid)r.Grids[n]));
                    Log("LOST GRID: " + r.Name + " grid " + r.Grids[n].EntityId + " was not recreated (" + why
                        + "); its builder is in the world's Storage folder as " + file);
                }
                catch (Exception e)
                {
                    Log("LOST GRID: " + r.Name + " grid " + r.Grids[n].EntityId + " was not recreated (" + why
                        + ") and could not be saved: " + e.Message);
                }
            }
        }

        static void Reseat(Rebuild r, List<IMyCubeGrid> grids)
        {
            foreach (Seat s in r.Seats)
            {
                IMyCubeGrid grid = s.Grid < grids.Count ? grids[s.Grid] : null;
                IMyCharacter ch = s.Character;
                if (grid == null || grid.MarkedForClose || ch == null || ch.MarkedForClose || ch.IsDead || ch.Parent != null)
                    continue;
                IMySlimBlock block = grid.GetCubeBlock(s.Position);
                IMyCockpit cockpit = block == null ? null : block.FatBlock as IMyCockpit;
                if (cockpit != null && cockpit.Pilot == null)
                    cockpit.AttachPilot(ch);
            }
        }
    }
}
