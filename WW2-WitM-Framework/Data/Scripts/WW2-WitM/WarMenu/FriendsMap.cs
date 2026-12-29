using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // Friendly players and bases on the War Map (the full-screen map only, never the LCD, which anyone can read).
    // A client knows only the players near it, so it asks the server, every few seconds and only while the Map tab is open.
    // The server answers each asker with what that player may see, so no enemy position ever leaves the server.
    // Players (dots): members of the asker's player faction, or of a player faction on the same side of the war (/alliance).
    // Bases (squares): static grids of the asker's own faction, or of a player faction allied with it through Faction Buddy Up
    // (Workshop 3135330553). Being on the same side is not enough for bases.
    // A player without a faction sees nothing and nothing of theirs is shown.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class FriendsMap : MySessionComponentBase
    {
        private const ushort NetChannel = 47270;
        private const double AskSeconds = 5, AnswerSeconds = 4;
        // An answer older than this is no longer drawn.
        private const double KeepSeconds = 15;
        // Server: static grids are listed again at most this often.
        private const double ScanSeconds = 60;
        // Grids of one base closer than this get one marker, the biggest grid's.
        private const double BaseMetres = 200;
        // As Scoreboard.SideOf in the Encounters mod: SE shows a faction as friendly above this.
        private const int FriendlyRep = 500;

        private static readonly List<MapMarker> received = new List<MapMarker>();
        private static readonly List<MapMarker> none = new List<MapMarker>();
        private static DateTime receivedAt;

        // What this client draws: Kind "Player" or "Base", Side "Friend".
        public static List<MapMarker> Shown
        {
            get { return (DateTime.UtcNow - receivedAt).TotalSeconds < KeepSeconds ? received : none; }
        }

        private readonly List<MyCubeGrid> statics = new List<MyCubeGrid>();
        private readonly Dictionary<ulong, DateTime> answered = new Dictionary<ulong, DateTime>();
        private DateTime scanned, asked;

        public override void LoadData()
        {
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            received.Clear();
            receivedAt = DateTime.MinValue;
            statics.Clear();
        }

        public override void UpdateAfterSimulation()
        {
            if (MyAPIGateway.Utilities.IsDedicated || !WarMap.MapShowing || (DateTime.UtcNow - asked).TotalSeconds < AskSeconds)
                return;
            asked = DateTime.UtcNow;
            if (!MyAPIGateway.Multiplayer.IsServer)
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { 0 });
            else if (MyAPIGateway.Session.Player != null)
                Receive(For(MyAPIGateway.Session.Player.IdentityId));
        }

        private static void Receive(List<MapMarker> markers)
        {
            received.Clear();
            if (markers != null)
                received.AddRange(markers);
            receivedAt = DateTime.UtcNow;
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (MyAPIGateway.Multiplayer.IsServer)
                {
                    DateTime last;
                    if (data == null || data.Length != 1 || (answered.TryGetValue(sender, out last) && (DateTime.UtcNow - last).TotalSeconds < AnswerSeconds))
                        return;
                    answered[sender] = DateTime.UtcNow;
                    var players = new List<IMyPlayer>();
                    MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender && !p.IsBot);
                    if (players.Count == 0)
                        return;
                    var packet = new MapPacket { Markers = For(players[0].IdentityId) };
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(packet), sender);
                }
                else if (fromServer)
                {
                    var packet = MyAPIGateway.Utilities.SerializeFromBinary<MapPacket>(data);
                    if (packet != null)
                        Receive(packet.Markers);
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Menu: friends message: " + e);
            }
        }

        // "Gray" / "Green" for a faction on a side of the war, else "". By the faction's own reputation, which /alliance sets:
        // one member's personal reputation must not let their faction see the other side.
        private static string SideOf(IMyFaction faction)
        {
            if (faction.Tag == "GRAY")
                return "Gray";
            if (faction.Tag == "GREEN")
                return "Green";
            int gray = Rep(faction, "GRAY"), green = Rep(faction, "GREEN");
            if (gray > FriendlyRep && gray >= green)
                return "Gray";
            return green > FriendlyRep ? "Green" : "";
        }

        private static int Rep(IMyFaction faction, string tag)
        {
            var factions = MyAPIGateway.Session.Factions;
            var side = factions.TryGetFactionByTag(tag);
            return side == null ? 0 : factions.GetReputationBetweenFactions(faction.FactionId, side.FactionId);
        }

        // The player faction of this identity, or null. NPCs never count.
        private static IMyFaction FactionOf(long identity)
        {
            if (identity == 0 || MyAPIGateway.Players.TryGetSteamId(identity) == 0)
                return null;
            return MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
        }

        // Buddy Up keeps no list of its own: it makes the two factions "Friends" in the game's faction relations, so an
        // alliance has ended once they are no longer Friends (war declared). /alliance makes a faction Friends with GRAY or
        // GREEN the same way, so the war's own factions are left out.
        private static bool BuddyUp(IMyFaction own, IMyFaction other)
        {
            return PlayerMade(own) && PlayerMade(other)
                && MyAPIGateway.Session.Factions.GetRelationBetweenFactions(own.FactionId, other.FactionId) == MyRelationsBetweenFactions.Friends;
        }

        private static bool PlayerMade(IMyFaction faction)
        {
            return faction.Tag != "GRAY" && faction.Tag != "GREEN" && !faction.IsEveryoneNpc();
        }

        // Server: everything this player may see.
        private List<MapMarker> For(long viewer)
        {
            var list = new List<MapMarker>();
            var own = MyAPIGateway.Session.Factions.TryGetPlayerFaction(viewer);
            if (own == null)
                return list;
            var side = SideOf(own);

            // Dots: own faction and factions on the same side.
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => !p.IsBot && p.IdentityId != viewer);
            foreach (var p in players)
            {
                // A player waiting to respawn has no body and no place.
                var faction = p.Character == null ? null : FactionOf(p.IdentityId);
                if (faction != null && (faction.FactionId == own.FactionId || (side.Length > 0 && SideOf(faction) == side)))
                    Add(list, p.DisplayName, "Player", p.GetPosition());
            }

            if ((DateTime.UtcNow - scanned).TotalSeconds >= ScanSeconds)
                Scan();
            var bases = new List<Vector3D>();
            foreach (var grid in statics)
            {
                if (grid.MarkedForClose || !grid.IsStatic || grid.BigOwners.Count == 0)
                    continue;
                // Squares: own faction and Buddy Up allies only.
                var faction = FactionOf(grid.BigOwners[0]);
                if (faction == null || (faction.FactionId != own.FactionId && !BuddyUp(own, faction)))
                    continue;
                var at = grid.PositionComp.WorldAABB.Center;
                if (bases.Exists(b => Vector3D.DistanceSquared(b, at) < BaseMetres * BaseMetres))
                    continue;
                bases.Add(at);
                Add(list, grid.DisplayName, "Base", at);
            }
            return list;
        }

        // The static grids, biggest first.
        private void Scan()
        {
            scanned = DateTime.UtcNow;
            statics.Clear();
            var grids = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(grids, e => e is IMyCubeGrid && ((IMyCubeGrid)e).IsStatic && e.Physics != null);
            foreach (var e in grids)
                statics.Add((MyCubeGrid)e);
            statics.Sort((a, b) => b.BlocksCount.CompareTo(a.BlocksCount));
        }

        private static void Add(List<MapMarker> list, string name, string kind, Vector3D pos)
        {
            name = name ?? "";
            if (name.Length > 24)
                name = name.Substring(0, 23) + "..";
            list.Add(new MapMarker { Name = name, Kind = kind, Side = "Friend", X = pos.X, Y = pos.Y, Z = pos.Z });
        }
    }
}
