using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace WW2WitM.WarNewsSystem
{
    // The data of the War Score tab (owner 2026-12-20): who fights for each side. The tab itself is in the Framework
    // (WarMenu/WarScorePanel.cs there), which reads these classes from bytes: only add members, with new numbers.
    // The server builds the score lists on request (names and contribution only).

    [ProtoContract]
    public class TabPerson
    {
        [ProtoMember(1)] public string Name = "";
        [ProtoMember(2)] public int Points;
    }

    // A player faction's players on one side; Name is empty for players without a faction.
    [ProtoContract]
    public class TabFaction
    {
        [ProtoMember(1)] public string Name = "";
        [ProtoMember(2)] public int Points;
        [ProtoMember(3)] public List<TabPerson> Members = new List<TabPerson>();
    }

    [ProtoContract]
    public class TabSide
    {
        [ProtoMember(1)] public string Side = "";
        [ProtoMember(2)] public int Points;
        [ProtoMember(3)] public int Players;
        [ProtoMember(4)] public List<TabFaction> Factions = new List<TabFaction>();
    }

    [ProtoContract]
    public class WarScoreTabData
    {
        [ProtoMember(1)] public List<TabSide> Sides = new List<TabSide>();
    }

    // Server: builds the lists and keeps when each player was last on the server. Client: asks and passes the answer to the tab.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class WarScoreTabSession : MySessionComponentBase
    {
        private const ushort NetChannel = 47254;
        private const string SeenVariable = "WW2-Scoreboard-LastSeen";
        public const int ActiveDays = 14;
        private const int SeenTicks = 600;
        private const int MaxFactions = 40, MaxMembers = 60;

        public static readonly string[] Sides = { "Gray", "Green" };

        private static WarScoreTabSession instance;
        private readonly Dictionary<long, long> seen = new Dictionary<long, long>();
        private readonly Dictionary<ulong, DateTime> answered = new Dictionary<ulong, DateTime>();
        private byte[] cache;
        private DateTime cacheAt = DateTime.MinValue;
        private bool isServer;
        private int tick;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        public override void BeforeStart()
        {
            if (isServer)
                LoadSeen();
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            instance = null;
        }

        public override void SaveData()
        {
            if (isServer)
                SaveSeen();
        }

        public override void UpdateAfterSimulation()
        {
            if (isServer && ++tick % SeenTicks == 0)
                Touch();
        }

        // The tab asks for a fresh list.
        public static void Ask()
        {
            if (instance == null)
                return;
            if (instance.isServer)
            {
                MenuLink.Send("score", MyAPIGateway.Utilities.SerializeToBinary(instance.Build()));
                return;
            }
            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { 1 });
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (isServer)
                {
                    DateTime last;
                    if (answered.TryGetValue(sender, out last) && (DateTime.UtcNow - last).TotalSeconds < 2)
                        return;
                    answered[sender] = DateTime.UtcNow;
                    if (cache == null || (DateTime.UtcNow - cacheAt).TotalSeconds > 10)
                    {
                        cache = MyAPIGateway.Utilities.SerializeToBinary(Build());
                        cacheAt = DateTime.UtcNow;
                    }
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, cache, sender);
                }
                else if (fromServer)
                    MenuLink.Send("score", data);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("war score tab message: " + e);
            }
        }

        // ---------------- last seen ----------------

        // Players online now are seen now; a player never seen before counts as seen now (the first time this runs, everyone is).
        private void Touch()
        {
            long now = DateTime.UtcNow.Ticks;
            var online = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(online, p => p != null && !p.IsBot && p.SteamUserId != 0);
            foreach (var p in online)
                seen[p.IdentityId] = now;
        }

        private bool Recent(long identity)
        {
            long at;
            if (!seen.TryGetValue(identity, out at))
            {
                seen[identity] = at = DateTime.UtcNow.Ticks;
            }
            return DateTime.UtcNow.Ticks - at <= TimeSpan.FromDays(ActiveDays).Ticks;
        }

        private void LoadSeen()
        {
            try
            {
                string text;
                if (MyAPIGateway.Utilities.GetVariable(SeenVariable, out text) && !string.IsNullOrEmpty(text))
                    foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var f = part.Split(':');
                        long id, ticks;
                        if (f.Length == 2 && long.TryParse(f[0], out id) && long.TryParse(f[1], out ticks))
                            seen[id] = ticks;
                    }
            }
            catch (Exception e)
            {
                WarNewsSession.Log("last seen load: " + e);
            }
        }

        private void SaveSeen()
        {
            try
            {
                Touch();
                var sb = new StringBuilder();
                foreach (var kv in seen)
                    sb.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
                MyAPIGateway.Utilities.SetVariable(SeenVariable, sb.ToString());
            }
            catch (Exception e)
            {
                WarNewsSession.Log("last seen save: " + e);
            }
        }

        // ---------------- the lists ----------------

        private WarScoreTabData Build()
        {
            Touch();
            var result = new WarScoreTabData();
            var state = Scoreboard.State;
            var sideOf = new Dictionary<long, string>();
            var identities = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(identities);
            var active = new Dictionary<string, int>();
            foreach (var i in identities)
            {
                if (MyAPIGateway.Players.TryGetSteamId(i.IdentityId) == 0)
                    continue;
                var side = Scoreboard.SideOf(i.IdentityId);
                sideOf[i.IdentityId] = side;
                int n;
                active.TryGetValue(side, out n);
                if (side.Length > 0 && Recent(i.IdentityId))
                    active[side] = n + 1;
            }

            foreach (var name in Sides)
            {
                var side = new TabSide { Side = name, Points = name == "Gray" ? state.Gray : state.Green };
                active.TryGetValue(name, out side.Players);
                var groups = new Dictionary<string, TabFaction>();
                foreach (var row in state.Players)
                {
                    int points = name == "Green" ? row.GreenPoints : row.GrayPoints;
                    // Points from before the sides were kept apart go to the side the player is on now.
                    int old = row.Total - row.GrayPoints - row.GreenPoints;
                    string current;
                    if (old > 0 && ((sideOf.TryGetValue(row.Id, out current) ? current : Scoreboard.SideOf(row.Id)) == name))
                        points += old;
                    if (points <= 0)
                        continue;
                    var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(row.Id);
                    string key = faction != null && faction.Tag != "GRAY" && faction.Tag != "GREEN" ? faction.Name : "";
                    TabFaction group;
                    if (!groups.TryGetValue(key, out group))
                        groups[key] = group = new TabFaction { Name = key };
                    group.Points += points;
                    group.Members.Add(new TabPerson { Name = row.Name, Points = points });
                }
                foreach (var g in groups.Values)
                {
                    g.Members.Sort((a, b) => b.Points != a.Points ? b.Points.CompareTo(a.Points) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                    if (g.Members.Count > MaxMembers)
                        g.Members.RemoveRange(MaxMembers, g.Members.Count - MaxMembers);
                    side.Factions.Add(g);
                }
                side.Factions.Sort((a, b) => b.Points != a.Points ? b.Points.CompareTo(a.Points) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                if (side.Factions.Count > MaxFactions)
                    side.Factions.RemoveRange(MaxFactions, side.Factions.Count - MaxFactions);
                result.Sides.Add(side);
            }
            return result;
        }
    }
}
