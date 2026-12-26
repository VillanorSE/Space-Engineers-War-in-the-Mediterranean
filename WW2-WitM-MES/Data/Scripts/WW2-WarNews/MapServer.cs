using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.Supply;

namespace WW2WitM.WarNewsSystem
{
    // What the map shows (#94). The window and all drawing live in the Framework (Data/Scripts/WW2-WitM/WarMenu), which reads the
    // same classes from bytes: only add members here, with new numbers, and never change old ones.
    [ProtoContract]
    public class MapMarker
    {
        [ProtoMember(1)] public string Name = "";
        // Port, Airfield, Depot, Installation, NavalCore or StaticCore: the icon is WitM_Map{Kind}.
        [ProtoMember(2)] public string Kind = "";
        // "Gray", "Green", "" for neutral, or "Own" for the viewer's faction's cores.
        [ProtoMember(3)] public string Side = "";
        [ProtoMember(4)] public double X;
        [ProtoMember(5)] public double Y;
        [ProtoMember(6)] public double Z;
    }

    // A territory zone: centre in world coordinates and the radius it has now.
    [ProtoContract]
    public class MapZone
    {
        [ProtoMember(1)] public bool Green;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Y;
        [ProtoMember(4)] public double Z;
        [ProtoMember(5)] public double Radius;
    }

    // A circle of neutral Spain (Framework Data/Spain/SpainZone.txt): centre in world coordinates, radius in metres along the ground.
    [ProtoContract]
    public class MapCircle
    {
        [ProtoMember(1)] public bool Exclude;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Y;
        [ProtoMember(4)] public double Z;
        [ProtoMember(5)] public double Radius;
    }

    [ProtoContract]
    public class MapPacket
    {
        [ProtoMember(1)] public List<MapMarker> Markers = new List<MapMarker>();
        // Answer to a map LCD (no installations).
        [ProtoMember(2)] public bool Lcd;
        [ProtoMember(3)] public List<MapZone> Zones = new List<MapZone>();
        [ProtoMember(4)] public List<MapCircle> Spain = new List<MapCircle>();
    }

    // The server's half of the map: ports, airfields and vehicle depots with who holds them, the static and naval cores of the
    // viewer's faction, installations within InstallationRange of the player, the territories and neutral Spain. The server
    // answers each request, so a client never learns about installations further away or another faction's cores. A client passes
    // the answer to the Framework's menu (MenuLink.cs).
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class WarMap : MySessionComponentBase
    {
        private const ushort NetChannel = 47253;
        private const double InstallationRange = 15000;
        // Installations this close to a listed site belong to it (depot garages).
        private const double SiteRadius = 1500;
        // The list of core blocks is rebuilt at most this often, and only when someone asks for a map.
        private const double CoreScanSeconds = 60;

        // Prefab name prefix -> name on the map.
        private static readonly string[][] Installations =
        {
            new[] { "NPC-WW2-Factory-Ground", "Vehicle factory" }, new[] { "NPC-WW2-Factory-Plane", "Plane factory" },
            new[] { "NPC-WW2-Manufactory", "Manufactory" }, new[] { "NPC-WW2-Hangar", "Hangar" },
            new[] { "NPC-WW2-Garage", "Garage" }, new[] { "NPC-WW2-Ammo_Depot", "Ammo depot" },
        };

        // The map name of an installation prefab, or null when it is not one. Recon contracts use the same list.
        public static string InstallationName(string prefab)
        {
            if (prefab != null)
                foreach (var kind in Installations)
                    if (prefab.StartsWith(kind[0], StringComparison.Ordinal))
                        return kind[1];
            return null;
        }

        // Neutral Spain, server only. The Framework sends the circles as text: "I|x|y|z|radius" (include) or "E|..." (exclude),
        // joined by ";".
        public const long SpainMessageId = 4726801;
        public static readonly List<MapCircle> Spain = new List<MapCircle>();
        private static SpainMask spainMask;
        public static SpainMask SpainMask { get { return spainMask; } }

        private static WarMap instance;
        private readonly List<IMyCubeBlock> cores = new List<IMyCubeBlock>();
        private readonly Dictionary<string, DateTime> answered = new Dictionary<string, DateTime>();
        private DateTime coresScanned;
        private bool isServer;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            MyAPIGateway.Utilities.RegisterMessageHandler(SpainMessageId, OnSpainMessage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            MyAPIGateway.Utilities.UnregisterMessageHandler(SpainMessageId, OnSpainMessage);
            Spain.Clear();
            spainMask = null;
            cores.Clear();
            instance = null;
        }

        // The menu wants a fresh map (lcd: for a map LCD, without installations).
        public static void Ask(bool lcd)
        {
            if (instance == null)
                return;
            if (!instance.isServer)
            {
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { (byte)(lcd ? 1 : 0) });
                return;
            }
            var player = MyAPIGateway.Session.Player;
            if (player != null)
                MenuLink.Send("map", MyAPIGateway.Utilities.SerializeToBinary(instance.Answer(player, lcd)));
        }

        private MapPacket Answer(IMyPlayer player, bool lcd)
        {
            var packet = new MapPacket { Lcd = lcd };
            Build(player, lcd, packet.Markers);
            BuildZones(packet.Zones);
            packet.Spain.AddRange(Spain);
            return packet;
        }

        // The Framework's circles, as text (see SpainMessageId); an empty or bad message clears them.
        private static void OnSpainMessage(object message)
        {
            try
            {
                Spain.Clear();
                spainMask = null;
                var text = message as string;
                if (!string.IsNullOrEmpty(text))
                    foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var f = part.Split('|');
                        double x, y, z, r;
                        if (f.Length != 5 || (f[0] != "I" && f[0] != "E")
                            || !double.TryParse(f[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                            || !double.TryParse(f[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)
                            || !double.TryParse(f[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out z)
                            || !double.TryParse(f[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r))
                            continue;
                        Spain.Add(new MapCircle { Exclude = f[0] == "E", X = x, Y = y, Z = z, Radius = r });
                    }
                if (Spain.Count > 0)
                    spainMask = new SpainMask(Spain);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("spain message: " + e);
            }
        }

        // Server and host: each anchor's zone as MES has it now (radius from the sandbox variables, which clients can't read).
        private static void BuildZones(List<MapZone> list)
        {
            list.Clear();
            foreach (var anchor in SupplySites.AnchorNames)
            {
                bool green;
                Vector3D centre;
                double radius;
                SupplySites.AnchorInfo(anchor, out green, out centre, out radius);
                list.Add(new MapZone { Green = green, X = centre.X, Y = centre.Y, Z = centre.Z, Radius = radius });
            }
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (isServer)
                {
                    if (data == null || data.Length != 1)
                        return;
                    bool lcd = data[0] == 1;
                    DateTime last;
                    var who = sender + (lcd ? "L" : "S");
                    if (answered.TryGetValue(who, out last) && (DateTime.UtcNow - last).TotalSeconds < 2)
                        return;
                    answered[who] = DateTime.UtcNow;
                    var players = new List<IMyPlayer>();
                    MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender);
                    if (players.Count == 0)
                        return;
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(Answer(players[0], lcd)), sender);
                }
                else if (fromServer)
                    MenuLink.Send("map", data);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("map message: " + e);
            }
        }

        private void Build(IMyPlayer player, bool lcd, List<MapMarker> list)
        {
            foreach (var site in RefreshSites.All)
            {
                Vector3D pos;
                if (!SupplySites.Position(site, out pos))
                    pos = site.Depot ? site.Coords : site.Dir * 30000;
                var side = site.Owned ? SupplyApi.GetOwner(site.Group) : SupplySites.PortFaction(site.Group);
                Add(list, site.Name, site.Kind.ToString(), side, pos);
            }
            int sites = list.Count;
            AddCores(player.IdentityId, list);
            // A map LCD leaves installations out: finding them means going through every grid for each viewer.
            if (lcd)
                return;

            var viewer = player.GetPosition();
            var viewerSide = Scoreboard.SideOf(player.IdentityId);
            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid && ((IMyCubeGrid)e).IsStatic
                && Vector3D.DistanceSquared(e.GetPosition(), viewer) < InstallationRange * InstallationRange);
            foreach (var e in entities)
            {
                var grid = (IMyCubeGrid)e;
                var prefab = SupplySites.PrefabOf(grid);
                if (prefab == null || grid.BigOwners.Count == 0)
                    continue;
                var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
                if (owner == null || (owner.Tag != "GRAY" && owner.Tag != "GREEN"))
                    continue;
                var pos = grid.GetPosition();
                var side = owner.Tag == "GRAY" ? "Gray" : "Green";
                var name = InstallationName(prefab);
                // Enemy installations show only while the viewer's side has a live recon mark on them (design 3.7, owner 2026-12-17).
                if (name != null && !NearSite(list, sites, pos) && (side == viewerSide || ReconLink.Marked(viewerSide, grid.EntityId)))
                    Add(list, name, "Installation", side, pos);
            }
        }

        // Static (Base, Outpost, Miner) and naval cores owned by the viewer or a member of their faction. NPC-owned cores
        // never count.
        private void AddCores(long viewer, List<MapMarker> list)
        {
            if ((DateTime.UtcNow - coresScanned).TotalSeconds >= CoreScanSeconds)
                ScanCores();
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(viewer);
            foreach (var core in cores)
            {
                if (core.MarkedForClose || core.CubeGrid == null || core.CubeGrid.MarkedForClose)
                    continue;
                long owner = core.OwnerId;
                if (owner == 0 || MyAPIGateway.Players.TryGetSteamId(owner) == 0)
                    continue;
                if (owner != viewer && (faction == null || !faction.IsMember(owner)))
                    continue;
                var name = core.CubeGrid.CustomName ?? "";
                if (name.Length > 24)
                    name = name.Substring(0, 23) + "..";
                var kind = core.BlockDefinition.SubtypeId.StartsWith("WW2-Core-Naval-", StringComparison.Ordinal) ? "NavalCore" : "StaticCore";
                Add(list, name, kind, "Own", core.GetPosition());
            }
        }

        private void ScanCores()
        {
            coresScanned = DateTime.UtcNow;
            cores.Clear();
            var grids = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(grids, e => e is IMyCubeGrid && e.Physics != null);
            foreach (var e in grids)
                foreach (MyCubeBlock b in ((MyCubeGrid)e).GetFatBlocks())
                {
                    var block = (IMyCubeBlock)b;
                    if (IsMapCore(block.BlockDefinition.SubtypeId))
                        cores.Add(block);
                }
        }

        private static bool IsMapCore(string subtype)
        {
            return subtype != null && subtype.StartsWith("WW2-Core-", StringComparison.Ordinal)
                && (subtype.StartsWith("WW2-Core-Naval-", StringComparison.Ordinal) || subtype == "WW2-Core-Base"
                    || subtype == "WW2-Core-Outpost" || subtype == "WW2-Core-Miner");
        }

        private static bool NearSite(List<MapMarker> list, int sites, Vector3D pos)
        {
            for (int i = 0; i < sites; i++)
                if (Vector3D.DistanceSquared(new Vector3D(list[i].X, list[i].Y, list[i].Z), pos) < SiteRadius * SiteRadius)
                    return true;
            return false;
        }

        private static void Add(List<MapMarker> list, string name, string kind, string side, Vector3D pos)
        {
            list.Add(new MapMarker { Name = name, Kind = kind, Side = side ?? "", X = pos.X, Y = pos.Y, Z = pos.Z });
        }
    }
}
