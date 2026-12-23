using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using VRage;
using VRage.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.SpainZone
{
    class CoreState
    {
        public long Id;
        public double Since;        // play-time seconds when the warning started
        public bool Warned, Reminded, WeSwitchedOff;
    }

    // Neutral Spain, phase 1 (se-mod-production design/spain-neutral-zone-review.md, 4.1 and 4.2). Gray and Green players
    // may not hold a Base, Outpost or Miner core (a station) inside Spain. Refused when placed (the block is removed at
    // once); a core already there gets a warning, and after the grace period is switched off until it is moved out or the
    // owner leaves the side. Nothing is deleted by the sweep. Unaffiliated players, NPCs and mobile ship cores are untouched.
    // The border is Data/Spain/SpainZone.txt. Server does the work; admin chat commands are /witm spain ... Server only.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class SpainZoneSession : MySessionComponentBase
    {
        const string LogPrefix = "[WitM Spain] ";
        const ushort NetChannel = 47268;             // 47263-47267 used by Flight Assist, deeds, cargo, tank handling, recon
        const string Command = "/witm spain";
        const long WarMapMessageId = 4726801;        // WarMap.SpainMessageId in the MES mod
        const string StateVariable = "WitM_Spain_Cores";
        const string From = "Spain";
        const int NoticeEveryTicks = 60;
        const int LeaveAfterTicks = 1800;            // outside this long before the next entry notice
        const int FirstSweepTicks = 600;
        const int RemindBeforeSeconds = 300;
        const int MaxListed = 15;

        static readonly HashSet<string> StationCores = new HashSet<string> { "WW2-Core-Base", "WW2-Core-Outpost", "WW2-Core-Miner" };

        bool isServer, chatHooked, netHooked, entitiesHooked;
        int tick, nextSweep;
        readonly HashSet<IMyCubeGrid> tracked = new HashSet<IMyCubeGrid>();
        readonly List<KeyValuePair<long, Vector3I>> placed = new List<KeyValuePair<long, Vector3I>>();   // grid, block cell to judge next tick
        readonly Dictionary<long, CoreState> states = new Dictionary<long, CoreState>();
        readonly Dictionary<long, int> insideSince = new Dictionary<long, int>();   // identity -> last tick seen inside Spain
        readonly Dictionary<long, bool> notified = new Dictionary<long, bool>();
        readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer.IsServer;
            if (isServer)
            {
                ReadFile();
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
                netHooked = true;
            }
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            LoadStates();
            entities.Clear();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            foreach (IMyEntity e in entities)
                Track((IMyCubeGrid)e, false);
            entities.Clear();
            MyAPIGateway.Entities.OnEntityAdd += EntityAdded;
            entitiesHooked = true;
            nextSweep = FirstSweepTicks;
            Publish();
        }

        protected override void UnloadData()
        {
            if (netHooked) MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked) MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            if (entitiesHooked) MyAPIGateway.Entities.OnEntityAdd -= EntityAdded;
            foreach (IMyCubeGrid g in tracked)
            {
                g.OnBlockAdded -= BlockAdded;
                g.OnClose -= GridClosed;
            }
            tracked.Clear();
            states.Clear();
            placed.Clear();
            Spain.Unload();
        }

        public override void SaveData()
        {
            if (!isServer)
                return;
            var sb = new StringBuilder();
            foreach (CoreState s in states.Values)
                sb.Append(s.Id).Append(',').Append(s.Since.ToString("0.#", CultureInfo.InvariantCulture)).Append(',')
                    .Append(s.Warned ? 1 : 0).Append(s.Reminded ? 1 : 0).Append(s.WeSwitchedOff ? 1 : 0).Append(';');
            MyAPIGateway.Utilities.SetVariable(StateVariable, sb.ToString());
        }

        void LoadStates()
        {
            string saved;
            if (!MyAPIGateway.Utilities.GetVariable(StateVariable, out saved) || string.IsNullOrEmpty(saved))
                return;
            foreach (string item in saved.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = item.Split(',');
                long id;
                double since;
                if (f.Length != 3 || f[2].Length != 3 || !long.TryParse(f[0], out id) ||
                    !double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out since))
                    continue;
                states[id] = new CoreState { Id = id, Since = since, Warned = f[2][0] == '1', Reminded = f[2][1] == '1', WeSwitchedOff = f[2][2] == '1' };
            }
        }

        // The circles to the MES mod's War Map as text "I|x|y|z|radius;E|..." (I include, E exclude), mod message 4726801.
        static void Publish()
        {
            var sb = new StringBuilder();
            foreach (Circle c in Spain.Circles)
                sb.Append(c.Exclude ? "E|" : "I|").Append(c.Centre.X.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(c.Centre.Y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(c.Centre.Z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(c.Radius.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            MyAPIGateway.Utilities.SendModMessage(WarMapMessageId, sb.ToString());
        }

        void ReadFile()
        {
            foreach (string p in Spain.Load(ModContext))
                Log("SpainZone.txt " + p);
            int inc = 0, exc = 0;
            foreach (Circle c in Spain.Circles)
                if (c.Exclude) exc++; else inc++;
            Log("border: " + inc + " include and " + exc + " exclude circles, grace " + Spain.GraceSeconds + " s, sweep every " + Spain.SweepSeconds + " s");
        }

        // ---------------- placement ----------------

        void EntityAdded(IMyEntity e)
        {
            IMyCubeGrid g = e as IMyCubeGrid;
            if (g == null)
                return;
            Track(g, true);
        }

        void Track(IMyCubeGrid g, bool scan)
        {
            if (!tracked.Add(g))
                return;
            g.OnBlockAdded += BlockAdded;
            g.OnClose += GridClosed;
            if (!scan)
                return;
            // a pasted or spawned grid arrives with its blocks already on it
            var blocks = new List<IMySlimBlock>();
            g.GetBlocks(blocks, IsStationCore);
            foreach (IMySlimBlock b in blocks)
                placed.Add(new KeyValuePair<long, Vector3I>(g.EntityId, b.Position));
        }

        void GridClosed(IMyEntity e)
        {
            IMyCubeGrid g = e as IMyCubeGrid;
            if (g == null)
                return;
            g.OnBlockAdded -= BlockAdded;
            g.OnClose -= GridClosed;
            tracked.Remove(g);
        }

        void BlockAdded(IMySlimBlock b)
        {
            if (b.CubeGrid == null || !IsStationCore(b))
                return;
            placed.Add(new KeyValuePair<long, Vector3I>(b.CubeGrid.EntityId, b.Position));
        }

        static bool IsStationCore(IMySlimBlock b)
        {
            return b.FatBlock != null && StationCores.Contains(b.FatBlock.BlockDefinition.SubtypeId);
        }

        // Next tick, so the owner and position are final.
        void JudgePlaced()
        {
            var list = new List<KeyValuePair<long, Vector3I>>(placed);
            placed.Clear();
            foreach (var item in list)
            {
                try
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(item.Key, out ent))
                        continue;
                    IMyCubeGrid grid = ent as IMyCubeGrid;
                    IMySlimBlock b = grid == null ? null : grid.GetCubeBlock(item.Value);
                    if (b == null || !IsStationCore(b) || grid.Physics == null)
                        continue;
                    long who = b.BuiltBy != 0 ? b.BuiltBy : b.OwnerId;
                    if (who == 0 || IsNpc(who) || SideOf(who) == "")
                        continue;
                    if (!Spain.Contains(grid.GridIntegerToWorld(b.Position)))
                        continue;
                    string subtype = b.FatBlock.BlockDefinition.SubtypeId;
                    Vector3D at = grid.GridIntegerToWorld(b.Position);
                    var parts = Parts(b);
                    grid.RemoveBlock(b, true);
                    string where = GiveBack(who, parts, at);
                    Log("refused " + subtype + " on " + grid.DisplayName + " for " + NameOf(who) + ", parts " + where);
                    Say(who, "Neutral Spain: Gray and Green may not build bases here. The " + subtype.Replace("WW2-Core-", "") + " core was removed and its parts " + where + ".");
                }
                catch (Exception e)
                {
                    Log("placement check: " + e);
                }
            }
        }

        // The components that went into the block (what is built, not what is still missing).
        static Dictionary<string, int> Parts(IMySlimBlock b)
        {
            var parts = new Dictionary<string, int>();
            var def = b.BlockDefinition as MyCubeBlockDefinition;
            if (def == null)
                return parts;
            var missing = new Dictionary<string, int>();
            b.GetMissingComponents(missing);
            foreach (var c in def.Components)
            {
                string name = c.Definition.Id.SubtypeName;
                int have;
                int lacking;
                parts.TryGetValue(name, out have);
                missing.TryGetValue(name, out lacking);
                parts[name] = have + c.Count;
                if (lacking > 0)
                    parts[name] = Math.Max(0, parts[name] - lacking);
            }
            return parts;
        }

        // Into the player's inventory; what does not fit (or all of it when they are not in the world) floats at the spot.
        static string GiveBack(long identity, Dictionary<string, int> parts, Vector3D at)
        {
            IMyInventory inv = null;
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.IdentityId == identity);
            if (players.Count > 0 && players[0].Character != null && !players[0].Character.IsDead)
                inv = players[0].Character.GetInventory();
            bool dropped = false;
            foreach (var kv in parts)
            {
                if (kv.Value <= 0)
                    continue;
                var id = new MyDefinitionId(typeof(MyObjectBuilder_Component), kv.Key);
                MyFixedPoint left = kv.Value;
                if (inv != null)
                {
                    var item = (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id);
                    // as many as fit
                    int lo = 0, hi = kv.Value;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (inv.CanItemsBeAdded(mid, id)) lo = mid; else hi = mid - 1;
                    }
                    MyFixedPoint put = lo;
                    if (put > 0)
                    {
                        inv.AddItems(put, item);
                        left -= put;
                    }
                }
                if (left > 0)
                {
                    dropped = true;
                    var ob = new MyObjectBuilder_FloatingObject
                    {
                        Item = new MyObjectBuilder_InventoryItem
                        {
                            Amount = left,
                            PhysicalContent = (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id)
                        },
                        PositionAndOrientation = new MyPositionAndOrientation(at, Vector3.Forward, Vector3.Up)
                    };
                    MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(ob);
                }
            }
            return dropped ? "are in your inventory, the rest on the ground where it stood" : "are in your inventory";
        }

        // ---------------- update ----------------

        public override void UpdateAfterSimulation()
        {
            if (!isServer || !entitiesHooked)
                return;
            tick++;
            try
            {
                if (placed.Count > 0)
                    JudgePlaced();
                if (tick % NoticeEveryTicks == 0)
                    Notices();
                if (tick >= nextSweep)
                {
                    nextSweep = tick + Spain.SweepSeconds * 60;
                    Sweep();
                }
            }
            catch (Exception e)
            {
                Log("update: " + e);
            }
        }

        // The one-time notice on entering Spain; again only after 30 s outside.
        void Notices()
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => !p.IsBot && p.Character != null);
            foreach (IMyPlayer p in players)
            {
                bool inside = Spain.Contains(p.Character.GetPosition());
                int last;
                bool has = insideSince.TryGetValue(p.IdentityId, out last);
                if (inside)
                {
                    insideSince[p.IdentityId] = tick;
                    if (has && tick - last < LeaveAfterTicks && notified.ContainsKey(p.IdentityId))
                        continue;
                    notified[p.IdentityId] = true;
                    string side = SideOf(p.IdentityId);
                    Say(p.IdentityId, "You are in neutral Spain. Gray and Green may not build bases here." +
                        (side != "" ? " As a " + side + " player you may not hold a Base, Outpost or Miner core in Spain." : ""));
                }
                else if (has && tick - last >= LeaveAfterTicks)
                {
                    insideSince.Remove(p.IdentityId);
                    notified.Remove(p.IdentityId);
                }
            }
        }

        // ---------------- sweep ----------------

        List<IMyFunctionalBlock> AllStationCores()
        {
            var result = new List<IMyFunctionalBlock>();
            entities.Clear();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            var blocks = new List<IMySlimBlock>();
            foreach (IMyEntity e in entities)
            {
                IMyCubeGrid g = (IMyCubeGrid)e;
                if (g.Physics == null)
                    continue;
                blocks.Clear();
                g.GetBlocks(blocks, IsStationCore);
                foreach (IMySlimBlock b in blocks)
                {
                    IMyFunctionalBlock f = b.FatBlock as IMyFunctionalBlock;
                    if (f != null)
                        result.Add(f);
                }
            }
            entities.Clear();
            return result;
        }

        void Sweep()
        {
            double now = MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;
            var seen = new HashSet<long>();
            foreach (IMyFunctionalBlock core in AllStationCores())
            {
                long owner = core.OwnerId;
                if (owner == 0 || IsNpc(owner) || SideOf(owner) == "" || !Spain.Contains(core.GetPosition()))
                    continue;
                seen.Add(core.EntityId);
                CoreState s;
                if (!states.TryGetValue(core.EntityId, out s))
                    states[core.EntityId] = s = new CoreState { Id = core.EntityId, Since = now };
                double left = Spain.GraceSeconds - (now - s.Since);
                string what = "The " + core.BlockDefinition.SubtypeId.Replace("WW2-Core-", "") + " core on " + core.CubeGrid.DisplayName;
                if (left <= 0)
                {
                    bool wasOn = core.Enabled;
                    if (wasOn)
                        core.Enabled = false;
                    if (wasOn && !s.WeSwitchedOff)
                        Say(owner, "Neutral Spain: " + what + " is switched off. Move it out of Spain or leave the side to get it back.");
                    if (wasOn)
                    {
                        s.WeSwitchedOff = true;
                        Log("switched off " + core.BlockDefinition.SubtypeId + " on " + core.CubeGrid.DisplayName + " of " + NameOf(owner));
                    }
                }
                else if (!s.Warned)
                {
                    s.Warned = true;
                    Say(owner, "Neutral Spain: " + what + " is in Spain, where Gray and Green may not hold bases. It will be switched off in " +
                        Minutes(left) + " unless you move it out of Spain or leave the side.");
                    Log("warned " + NameOf(owner) + " about " + core.BlockDefinition.SubtypeId + " on " + core.CubeGrid.DisplayName);
                }
                else if (!s.Reminded && left <= RemindBeforeSeconds)
                {
                    s.Reminded = true;
                    Say(owner, "Neutral Spain: " + what + " will be switched off in " + Minutes(left) + ".");
                }
            }
            var gone = new List<long>();
            foreach (long id in states.Keys)
                if (!seen.Contains(id))
                    gone.Add(id);
            foreach (long id in gone)
            {
                CoreState s = states[id];
                states.Remove(id);
                IMyEntity ent;
                IMyFunctionalBlock core = MyAPIGateway.Entities.TryGetEntityById(id, out ent) ? ent as IMyFunctionalBlock : null;
                if (core == null || !s.WeSwitchedOff)
                    continue;
                core.Enabled = true;
                Log("switched back on " + core.BlockDefinition.SubtypeId + " on " + core.CubeGrid.DisplayName);
                if (core.OwnerId != 0)
                    Say(core.OwnerId, "Neutral Spain: the " + core.BlockDefinition.SubtypeId.Replace("WW2-Core-", "") + " core on " + core.CubeGrid.DisplayName + " is no longer in Spain, or you left the side, and is switched on again.");
            }
        }

        static string Minutes(double seconds)
        {
            return seconds >= 90 ? Math.Round(seconds / 60).ToString("0") + " minutes" : Math.Max(1, Math.Round(seconds)).ToString("0") + " seconds";
        }

        // ---------------- identity helpers ----------------

        static bool IsNpc(long identity)
        {
            return MyAPIGateway.Players.TryGetSteamId(identity) == 0;
        }

        // Same rule as Scoreboard.SideOf in the MES mod: "Gray" / "Green" for a member or an ally (/alliance), else "".
        public static string SideOf(long identity)
        {
            if (identity == 0)
                return "";
            var factions = MyAPIGateway.Session.Factions;
            var own = factions.TryGetPlayerFaction(identity);
            if (own != null && own.Tag == "GRAY")
                return "Gray";
            if (own != null && own.Tag == "GREEN")
                return "Green";
            int toGray = Rep(identity, own, factions.TryGetFactionByTag("GRAY"));
            int toGreen = Rep(identity, own, factions.TryGetFactionByTag("GREEN"));
            if (toGray > 500 && toGray >= toGreen)
                return "Gray";
            return toGreen > 500 ? "Green" : "";
        }

        static int Rep(long identity, IMyFaction own, IMyFaction side)
        {
            if (side == null)
                return 0;
            var factions = MyAPIGateway.Session.Factions;
            int rep = factions.GetReputationBetweenPlayerAndFaction(identity, side.FactionId);
            if (own != null)
                rep = Math.Max(rep, factions.GetReputationBetweenFactions(own.FactionId, side.FactionId));
            return rep;
        }

        static string NameOf(long identity)
        {
            var list = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(list, i => i.IdentityId == identity);
            return list.Count > 0 ? list[0].DisplayName : identity.ToString();
        }

        // ---------------- chat commands ----------------

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            if (text == null)
                return;
            text = text.Trim();
            if (!text.Equals(Command, StringComparison.OrdinalIgnoreCase) && !text.StartsWith(Command + " ", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            string args = text.Substring(Command.Length).Trim();
            if (isServer) Run(sender, args);
            else MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes(args));
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            if (fromServer || data == null || data.Length > 200)
                return;
            Run(sender, Encoding.UTF8.GetString(data));
        }

        void Run(ulong steamId, string args)
        {
            IMyPlayer player = null;
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId && !p.IsBot);
                if (players.Count == 0)
                    return;
                player = players[0];
                if (MyAPIGateway.Session.GetUserPromoteLevel(steamId) < MyPromoteLevel.Admin)
                {
                    Say(player.IdentityId, "Only an admin can use /witm spain.");
                    return;
                }
                foreach (string line in Admin(player, args))
                    Say(player.IdentityId, line);
            }
            catch (Exception e)
            {
                Log("command: " + e);
                if (player != null)
                    Say(player.IdentityId, "Something went wrong: " + e.Message);
            }
        }

        const string Usage = "/witm spain: cores (list station cores in Spain), show / hide (GPS marks of the border circles), where (is your position in Spain), sweep (run the check now), reload (read SpainZone.txt again)";

        List<string> Admin(IMyPlayer player, string args)
        {
            var reply = new List<string>();
            switch (args.ToLowerInvariant())
            {
                case "cores":
                    ListCores(reply);
                    break;
                case "show":
                    Show(player.IdentityId, reply);
                    break;
                case "hide":
                    Hide(player.IdentityId);
                    reply.Add("Spain border marks removed.");
                    break;
                case "where":
                    Where(player, reply);
                    break;
                case "sweep":
                    Sweep();
                    reply.Add("Sweep done. " + states.Count + " core(s) in warning or switched off.");
                    break;
                case "reload":
                    ReadFile();
                    Publish();
                    reply.Add("Read SpainZone.txt: " + Spain.Circles.Count + " circles. Problems are in the game log (search [WitM Spain]).");
                    break;
                default:
                    reply.Add(Usage);
                    break;
            }
            return reply;
        }

        void ListCores(List<string> reply)
        {
            double now = MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;
            int n = 0;
            foreach (IMyFunctionalBlock core in AllStationCores())
            {
                if (!Spain.Contains(core.GetPosition()))
                    continue;
                n++;
                if (n > MaxListed)
                    continue;
                long owner = core.OwnerId;
                string side = owner == 0 ? "no owner" : IsNpc(owner) ? "NPC" : (SideOf(owner) == "" ? "unaffiliated" : SideOf(owner));
                CoreState s;
                string status = states.TryGetValue(core.EntityId, out s)
                    ? (s.WeSwitchedOff ? ", SWITCHED OFF" : ", warned, " + Minutes(Math.Max(0, Spain.GraceSeconds - (now - s.Since))) + " left")
                    : (side == "Gray" || side == "Green" ? ", not swept yet" : "");
                reply.Add(core.BlockDefinition.SubtypeId.Replace("WW2-Core-", "") + " on " + core.CubeGrid.DisplayName + ": " +
                    (owner == 0 ? "-" : NameOf(owner)) + " (" + side + ")" + status);
            }
            reply.Insert(0, n == 0 ? "No Base, Outpost or Miner cores in Spain." : n + " station core(s) in Spain" + (n > MaxListed ? " (first " + MaxListed + " shown)" : "") + ":");
        }

        static string MarkName(Circle c, int rim)
        {
            return "SPAIN" + (c.Exclude ? "-" : "+") + " " + c.Name + (rim > 0 ? " " + rim : "");
        }

        // A mark in the centre and eight on the rim of each circle: green = Spain, red = excluded.
        void Show(long identity, List<string> reply)
        {
            Hide(identity);
            if (Spain.Circles.Count == 0)
            {
                reply.Add("No circles in SpainZone.txt yet.");
                return;
            }
            var planet = MyGamePruningStructure.GetClosestPlanet(Spain.Circles[0].Centre);
            if (planet == null)
            {
                reply.Add("No planet found near the first circle.");
                return;
            }
            Vector3D pc = planet.PositionComp.GetPosition();
            foreach (Circle c in Spain.Circles)
            {
                Color color = c.Exclude ? Color.Red : Color.LimeGreen;
                MyVisualScriptLogicProvider.AddGPS(MarkName(c, 0), "radius " + (c.Radius / 1000).ToString("0.#") + " km", c.Centre, color, 0, identity);
                Vector3D up = c.Centre - pc;
                double r = up.Length();
                up /= r;
                Vector3D east = Vector3D.CalculatePerpendicularVector(up);
                Vector3D north = Vector3D.Cross(up, east);
                double theta = c.Radius / r;
                for (int i = 1; i <= 8; i++)
                {
                    double phi = (i - 1) * Math.PI / 4;
                    Vector3D tangent = east * Math.Cos(phi) + north * Math.Sin(phi);
                    Vector3D dir = up * Math.Cos(theta) + tangent * Math.Sin(theta);
                    MyVisualScriptLogicProvider.AddGPS(MarkName(c, i), c.Name + " border", pc + dir * r, color, 0, identity);
                }
                reply.Add((c.Exclude ? "Excluded: " : "Spain: ") + c.Name + ", radius " + (c.Radius / 1000).ToString("0.#") + " km");
            }
            reply.Add("Marks added to your GPS list (green = Spain, red = excluded). /witm spain hide removes them.");
        }

        void Hide(long identity)
        {
            foreach (Circle c in Spain.Circles)
                for (int i = 0; i <= 8; i++)
                    MyVisualScriptLogicProvider.RemoveGPS(MarkName(c, i), identity);
        }

        void Where(IMyPlayer player, List<string> reply)
        {
            if (player.Character == null)
            {
                reply.Add("You need to be alive.");
                return;
            }
            Vector3D pos = player.Character.GetPosition();
            reply.Add(Spain.Contains(pos) ? "Your position is in neutral Spain." : "Your position is not in Spain.");
            foreach (Circle c in Spain.Circles)
            {
                var planet = MyGamePruningStructure.GetClosestPlanet(pos);
                if (planet == null)
                    break;
                Vector3D pc = planet.PositionComp.GetPosition();
                if (Spain.Within(pos, pc, c))
                    reply.Add("Inside " + (c.Exclude ? "exclusion circle " : "circle ") + c.Name + ".");
            }
        }

        // ---------------- output ----------------

        static void Say(long identity, string text)
        {
            MyVisualScriptLogicProvider.SendChatMessage(text, From, identity, "White");
        }

        static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole(LogPrefix + text);
        }
    }
}
