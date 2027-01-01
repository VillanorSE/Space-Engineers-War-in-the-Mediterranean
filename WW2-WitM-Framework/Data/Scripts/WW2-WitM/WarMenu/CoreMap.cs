using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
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
    // The ship cores and friendly players on the full-screen War Map (issue 129). One icon for every grid with a working core
    // that the viewer may see: orange ("Own") for the viewer's and their player faction's, blue ("Friend") for player factions
    // allied with it through Faction Buddy Up (Workshop 3135330553). The players of those same factions, all blue, get an arrow,
    // unless they are aboard a grid that has an icon. Nothing of NPCs, and being on the same side of the war (/alliance) is not
    // enough.
    // A client knows only the grids near it, so it asks the server, every few seconds and only while the Map tab is open.
    // The server answers each asker with what that player may see, so no enemy position ever leaves the server.
    // The map LCDs ask the same way (MapLcd.cs), less often and only while one is being drawn. Every client draws its own
    // screens from its own answer, so someone else looking at a screen sees only what they may see themselves.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class CoreMap : MySessionComponentBase
    {
        private const ushort NetChannel = 47270;
        private const double AskSeconds = 5, LcdAskSeconds = 15, AnswerSeconds = 4;
        // An answer older than this is no longer drawn.
        private const double KeepSeconds = 15, LcdKeepSeconds = 45;
        // Server: the list of core blocks is built again at most this often, and only when someone asks. Positions are read
        // at each answer, so moving ships and planes are where they are.
        private const double ScanSeconds = 60;

        // The names the game gives a grid nobody has named.
        private static readonly Regex DefaultName = new Regex(@"(small|large|static) grid|^\s*((small|large) ship|station|platform)?( \d+)?\s*$",
            RegexOptions.IgnoreCase);

        private static readonly List<MapMarker> received = new List<MapMarker>();
        private static DateTime receivedAt;
        // The map LCDs' own answer, kept apart so that neither clock upsets the other.
        private static readonly List<MapMarker> lcdReceived = new List<MapMarker>();
        private static DateTime lcdReceivedAt, lcdAsked;

        private readonly List<IMyCubeBlock> cores = new List<IMyCubeBlock>();
        private readonly Dictionary<ulong, DateTime> answered = new Dictionary<ulong, DateTime>(), lcdAnswered = new Dictionary<ulong, DateTime>();
        private static CoreMap instance;
        private DateTime scanned, asked;

        public override void LoadData()
        {
            instance = this;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            received.Clear();
            receivedAt = DateTime.MinValue;
            lcdReceived.Clear();
            lcdReceivedAt = lcdAsked = DateTime.MinValue;
            cores.Clear();
            instance = null;
        }

        // Called by every map LCD this client is drawing; however many there are, one request in LcdAskSeconds.
        public static void AskForLcd()
        {
            if (instance == null || MyAPIGateway.Session.Player == null || (DateTime.UtcNow - lcdAsked).TotalSeconds < LcdAskSeconds)
                return;
            lcdAsked = DateTime.UtcNow;
            if (!MyAPIGateway.Multiplayer.IsServer)
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { 1 });
            else
                Receive(instance.For(MyAPIGateway.Session.Player.IdentityId, true), true);
        }

        // In a map LCD's markers, puts the cores and friendly players in place of the own cores the Encounters mod sent. Until
        // the first answer the Encounters mod's stay.
        public static void MergeLcd(List<MapMarker> markers)
        {
            if ((DateTime.UtcNow - lcdReceivedAt).TotalSeconds >= LcdKeepSeconds)
                return;
            markers.RemoveAll(m => m.Side == "Own" || m.Side == "Friend");
            markers.AddRange(lcdReceived);
        }

        // Puts the cores into the full-screen map's markers, in place of any it holds (the Encounters mod's answer has the
        // viewer's own static and naval cores too), so no grid is drawn twice.
        public static void Merge(List<MapMarker> markers)
        {
            markers.RemoveAll(m => m.Side == "Own" || m.Side == "Friend");
            if ((DateTime.UtcNow - receivedAt).TotalSeconds < KeepSeconds)
                markers.AddRange(received);
        }

        public override void UpdateAfterSimulation()
        {
            if (MyAPIGateway.Utilities.IsDedicated || !WarMap.MapShowing || (DateTime.UtcNow - asked).TotalSeconds < AskSeconds)
                return;
            asked = DateTime.UtcNow;
            if (!MyAPIGateway.Multiplayer.IsServer)
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { 0 });
            else if (MyAPIGateway.Session.Player != null)
                Receive(For(MyAPIGateway.Session.Player.IdentityId, false), false);
        }

        private static void Receive(List<MapMarker> markers, bool lcd)
        {
            if (lcd)
            {
                lcdReceived.Clear();
                if (markers != null)
                    lcdReceived.AddRange(markers);
                lcdReceivedAt = DateTime.UtcNow;
                return;
            }
            received.Clear();
            if (markers != null)
                received.AddRange(markers);
            receivedAt = DateTime.UtcNow;
            Merge(WarMap.Markers);
        }
        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (MyAPIGateway.Multiplayer.IsServer)
                {
                    DateTime last;
                    if (data == null || data.Length != 1)
                        return;
                    bool lcd = data[0] == 1;
                    var times = lcd ? lcdAnswered : answered;
                    if (times.TryGetValue(sender, out last) && (DateTime.UtcNow - last).TotalSeconds < AnswerSeconds)
                        return;
                    times[sender] = DateTime.UtcNow;
                    var players = new List<IMyPlayer>();
                    MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender && !p.IsBot);
                    if (players.Count == 0)
                        return;
                    var packet = new MapPacket { Markers = For(players[0].IdentityId, lcd), Lcd = lcd };
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(packet), sender);
                }
                else if (fromServer)
                {
                    var packet = MyAPIGateway.Utilities.SerializeFromBinary<MapPacket>(data);
                    if (packet != null)
                        Receive(packet.Markers, packet.Lcd);
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Menu: friends message: " + e);
            }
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

        // Server: every core and every friendly player this player may see. For a map LCD, the viewer's and their faction's
        // static and naval cores show even when switched off, as the screens always have.
        private List<MapMarker> For(long viewer, bool lcd)
        {
            var list = new List<MapMarker>();
            if ((DateTime.UtcNow - scanned).TotalSeconds >= ScanSeconds)
                Scan();
            var factions = MyAPIGateway.Session.Factions;
            var own = factions.TryGetPlayerFaction(viewer);
            var shownGrids = new List<VRage.Game.ModAPI.IMyCubeGrid>();
            var group = new List<VRage.Game.ModAPI.IMyCubeGrid>();
            foreach (var core in cores)
            {
                // Working: built far enough and switched on.
                if (core.MarkedForClose || core.CubeGrid == null || core.CubeGrid.MarkedForClose)
                    continue;
                long owner = core.OwnerId;
                if (owner == 0 || MyAPIGateway.Players.TryGetSteamId(owner) == 0)
                    continue;
                var faction = factions.TryGetPlayerFaction(owner);
                bool mine = owner == viewer || (own != null && faction != null && faction.FactionId == own.FactionId);
                if (!mine && (own == null || faction == null || !BuddyUp(own, faction)))
                    continue;
                var subtype = core.BlockDefinition.SubtypeId;
                var kind = Kind(subtype);
                if (!core.IsWorking && !(lcd && mine && (kind == "StaticCore" || kind == "NavalCore")))
                    continue;
                var at = core.GetPosition();
                list.Add(new MapMarker { Name = Label(core.CubeGrid.CustomName, subtype, faction == null ? "" : faction.Tag),
                    Kind = kind, Side = mine ? "Own" : "Friend", X = at.X, Y = at.Y, Z = at.Z, Grid = core.CubeGrid.EntityId });
                group.Clear();
                MyAPIGateway.GridGroups.GetGroup(core.CubeGrid, GridLinkTypeEnum.Mechanical, group);
                shownGrids.AddRange(group);
            }
            if (own != null)
                AddPlayers(viewer, own, shownGrids, list);
            return list;
        }

        // Arrows: the viewer's faction and its Buddy Up allies. Someone aboard a grid with an icon needs none.
        private static void AddPlayers(long viewer, IMyFaction own, List<VRage.Game.ModAPI.IMyCubeGrid> shownGrids, List<MapMarker> list)
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => !p.IsBot && p.IdentityId != viewer);
            foreach (var p in players)
            {
                if (MyAPIGateway.Players.TryGetSteamId(p.IdentityId) == 0)
                    continue;
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(p.IdentityId);
                if (faction == null || (faction.FactionId != own.FactionId && !BuddyUp(own, faction)))
                    continue;
                // A player waiting to respawn has no body and no place.
                var body = p.Character == null || p.Controller.ControlledEntity == null ? null : p.Controller.ControlledEntity.Entity;
                if (body == null)
                    continue;
                var at = body.GetPosition();
                if (shownGrids.Exists(g => Aboard(g, at)))
                    continue;
                var ahead = at + body.WorldMatrix.Forward * 100;
                var name = p.DisplayName ?? "";
                list.Add(new MapMarker { Name = name.Length > 24 ? name.Substring(0, 23) + ".." : name, Kind = "Player", Side = "Friend", Mate = faction.FactionId == own.FactionId,
                    X = at.X, Y = at.Y, Z = at.Z, AheadX = ahead.X, AheadY = ahead.Y, AheadZ = ahead.Z });
            }
        }

        // Seated in it, or standing on or in it: inside the grid's own box, with a little room for a deck.
        private static bool Aboard(VRage.Game.ModAPI.IMyCubeGrid grid, Vector3D at)
        {
            var box = grid.LocalAABB;
            box.Inflate(3f);
            return box.Contains((Vector3)Vector3D.Transform(at, grid.WorldMatrixNormalizedInv)) != ContainmentType.Disjoint;
        }

        private void Scan()
        {
            scanned = DateTime.UtcNow;
            cores.Clear();
            var grids = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(grids, e => e is IMyCubeGrid && e.Physics != null);
            foreach (var e in grids)
                foreach (MyCubeBlock b in ((MyCubeGrid)e).GetFatBlocks())
                {
                    var block = (IMyCubeBlock)b;
                    var subtype = block.BlockDefinition.SubtypeId;
                    if (subtype != null && subtype.StartsWith("WW2-Core-", StringComparison.Ordinal))
                        cores.Add(block);
                }
        }

        private static string Kind(string subtype)
        {
            return subtype.StartsWith("WW2-Core-Air-", StringComparison.Ordinal) ? "AirCore"
                : subtype.StartsWith("WW2-Core-Naval-", StringComparison.Ordinal) ? "NavalCore"
                : subtype.StartsWith("WW2-Core-Ground-", StringComparison.Ordinal) ? "GroundCore" : "StaticCore";
        }

        // The class as players call it, from the block's subtype.
        private static string Class(string subtype)
        {
            switch (subtype.Substring(subtype.LastIndexOf('-') + 1))
            {
                case "Utility":
                    return Kind(subtype) == "AirCore" ? "Utility Plane" : Kind(subtype) == "NavalCore" ? "Utility Ship" : "Utility Vehicle";
                case "ArmoredCar": return "Armored Car";
                case "HeavyCruiser": return "Heavy Cruiser";
                case "LightTank": return "Light Tank";
                case "MediumTank": return "Medium Tank";
                case "HeavyTank": return "Heavy Tank";
                default: return subtype.Substring(subtype.LastIndexOf('-') + 1);
            }
        }

        // The grid's name, or for a grid still under a game default, "Destroyer - TAG".
        private static string Label(string name, string subtype, string tag)
        {
            name = name ?? "";
            if (DefaultName.IsMatch(name))
                return tag.Length > 0 ? Class(subtype) + " - " + tag : Class(subtype);
            return name.Length > 24 ? name.Substring(0, 23) + ".." : name;
        }
    }
}
