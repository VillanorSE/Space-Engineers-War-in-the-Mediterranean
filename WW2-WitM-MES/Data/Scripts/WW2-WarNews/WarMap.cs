using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.Supply;

namespace WW2WitM.WarNewsSystem
{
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

    // How the territories look. Widths are fractions of the map's height, alphas 0..1; zero leaves a part out.
    // 1 Clean: one thin band and hatching. 2 Edge: dark outline, band, soft halo outside it, hatching.
    // 3 Tint: a light fill under the hatching, a thin outlined band.
    public class TerritoryLook
    {
        public float Fill, Hatch, Band, Outline, Halo, HaloAlpha;
        public const int Styles = 3;

        public static TerritoryLook Get(int style)
        {
            switch (style)
            {
                case 1: return new TerritoryLook { Hatch = 0.75f, Band = 0.0045f };
                case 3: return new TerritoryLook { Fill = 0.28f, Hatch = 0.5f, Band = 0.0035f, Outline = 0.0065f };
                default: return new TerritoryLook { Hatch = 0.6f, Band = 0.0035f, Outline = 0.0065f, Halo = 0.016f, HaloAlpha = 0.2f };
            }
        }

        // Plain white texture for the strips (screen: transparent material, LCD: LCD texture). SquareFullColor is a see-through
        // dark blue square, which turned every territory colour near black.
        public const string ScreenTexture = "WhiteBlock", LcdTexture = "SquareSimple";

        // A colour at the given opacity. The game's sprite shader multiplies the colour by its alpha itself, so `color * alpha`
        // (which scales RGB too) would apply it twice and darken the map under a see-through strip.
        public static Color Paint(Color color, float alpha)
        {
            return new Color(color.R, color.G, color.B, (int)(MathHelper.Clamp(alpha, 0, 1) * 255 + 0.5f));
        }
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

    [ProtoContract]
    public class MapPacket
    {
        [ProtoMember(1)] public List<MapMarker> Markers = new List<MapMarker>();
        // Answer to a map LCD (no installations).
        [ProtoMember(2)] public bool Lcd;
        [ProtoMember(3)] public List<MapZone> Zones = new List<MapZone>();
    }

    // The territory edge bands and hatching of one map, worked out again only when a zone changes size (WarMapZones.cs).
    public class ZoneOverlay
    {
        public readonly List<ZoneStrip> Bands = new List<ZoneStrip>(), Hatch = new List<ZoneStrip>(), Fill = new List<ZoneStrip>();
        private readonly List<ZoneShape> shapes = new List<ZoneShape>();
        private readonly int circlePoints;
        private readonly double spacing, fillStep;
        private List<MapZone> last = new List<MapZone>();

        public ZoneOverlay(int circlePoints, double spacing, double fillStep)
        {
            this.circlePoints = circlePoints;
            this.spacing = spacing;
            this.fillStep = fillStep;
        }

        public void Update(List<MapZone> zones)
        {
            bool same = zones.Count == last.Count;
            for (int i = 0; same && i < zones.Count; i++)
                same = zones[i].Radius == last[i].Radius && zones[i].X == last[i].X && zones[i].Y == last[i].Y && zones[i].Z == last[i].Z;
            if (same)
                return;
            last = new List<MapZone>(zones);
            shapes.Clear();
            foreach (var z in zones)
                shapes.Add(WarMapZones.Shape(z.Green, z.X, z.Y, z.Z, z.Radius));
            WarMapZones.Build(shapes, circlePoints, spacing, fillStep, Bands, Hatch, Fill);
        }
    }

    // The in-game map (#94): the planet unrolled to a rectangle (Miller cylindrical, 75 degrees north to south), with
    // ports, airfields and vehicle depots coloured by who holds them, the static and naval cores of the viewer's faction,
    // the player, and installations spawned within InstallationRange of the player. Opened with a key (= unless changed
    // with /map key). The server answers each request, so a client never learns about installations further away or
    // another faction's cores. Map LCDs (WarMapTss.cs) are drawn by each client and ask at most once a minute.
    // Drawn with the game's own screens (SE 1.211), no other mod needed.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class WarMap : MySessionComponentBase
    {
        private const ushort NetChannel = 47253;
        private const double InstallationRange = 15000;
        // Installations this close to a listed site belong to it (depot garages).
        private const double SiteRadius = 1500;
        private const double ScreenRefreshSeconds = 10;
        private const double LcdRefreshSeconds = 60;
        // Server: the list of core blocks is rebuilt at most this often, and only when someone asks for a map.
        private const double CoreScanSeconds = 60;
        private const string KeyFile = "map-key.txt";

        // The picture (tools/planet-pipeline/build_ingame_map.py in the production repo uses the same three numbers).
        private const double LonLeft = -7;
        private const double LatLimit = 75;
        private const double Miller = 0.8;
        public static readonly double LatLimitRadians = MathHelper.ToRadians(LatLimit);
        // Width over height of the map.
        public static readonly float Aspect = (float)(Math.PI / MillerY(MathHelper.ToRadians(LatLimit)));

        // Prefab name prefix -> name on the map.
        private static readonly string[][] Installations =
        {
            new[] { "NPC-WW2-Factory-Ground", "Vehicle factory" }, new[] { "NPC-WW2-Factory-Plane", "Plane factory" },
            new[] { "NPC-WW2-Manufactory", "Manufactory" }, new[] { "NPC-WW2-Hangar", "Hangar" },
            new[] { "NPC-WW2-Garage", "Garage" }, new[] { "NPC-WW2-Ammo_Depot", "Ammo depot" },
        };

        // What the full-screen map and the map LCDs show on this client.
        public static readonly List<MapMarker> Markers = new List<MapMarker>();
        public static readonly List<MapMarker> LcdMarkers = new List<MapMarker>();
        // Territory zones (green and gray) and the drawing worked out from them; the LCD's is coarser.
        public static readonly List<MapZone> Zones = new List<MapZone>();
        public static readonly List<MapZone> LcdZones = new List<MapZone>();
        public static readonly ZoneOverlay Overlay = new ZoneOverlay(144, 0.015, 0.008);
        public static readonly ZoneOverlay LcdOverlay = new ZoneOverlay(64, 0.025, 0.02);
        // Military green (olive drab) for Green's territory, neutral gray for Gray's.
        public static readonly Color GreenTerritory = new Color(75, 83, 32), GrayTerritory = new Color(150, 150, 150);
        // Territories on or off (button and T on the map, "territories=off" in an LCD's custom data) and the look (/map style 1-3).
        public static bool TerritoriesOn = true;
        public static int TerritoryStyle = 3;
        private const string TerritoryFile = "map-territories.txt";
        private static WarMap instance;

        private readonly List<IMyCubeBlock> cores = new List<IMyCubeBlock>();
        private readonly Dictionary<string, DateTime> answered = new Dictionary<string, DateTime>();
        private DateTime coresScanned, screenAsked, lcdAsked, screenClosed;
        private WarMapScreen screen;
        private bool isServer, chatHooked;
        public static MyKeys Key = MyKeys.OemPlus;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
                LoadKey();
                LoadTerritories();
            }
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked)
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            Markers.Clear();
            LcdMarkers.Clear();
            Zones.Clear();
            LcdZones.Clear();
            cores.Clear();
            Key = MyKeys.OemPlus;
            TerritoriesOn = true;
            TerritoryStyle = 3;
            instance = null;
        }

        public override void HandleInput()
        {
            if (MyAPIGateway.Utilities.IsDedicated || MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null)
                return;
            if (screen != null && screen.IsOpen)
            {
                screenClosed = DateTime.UtcNow;
                return;
            }
            // The key that closed the map must not open it again.
            if (!MyAPIGateway.Input.IsNewKeyPressed(Key) || (DateTime.UtcNow - screenClosed).TotalSeconds < 0.25)
                return;
            if (MyAPIGateway.Gui.ChatEntryVisible || MyAPIGateway.Gui.IsCursorVisible
                || MyAPIGateway.Gui.GetCurrentScreen != MyTerminalPageEnum.None
                || MyAPIGateway.Input.IsAnyCtrlKeyPressed() || MyAPIGateway.Input.IsAnyAltKeyPressed())
                return;
            Markers.Clear();
            Request(false);
            screen = new WarMapScreen();
            screen.Open();
        }

        public override void UpdateAfterSimulation()
        {
            if (screen != null && screen.IsOpen && (DateTime.UtcNow - screenAsked).TotalSeconds >= ScreenRefreshSeconds)
                Request(false);
        }

        // Called by every map LCD this client is drawing; however many there are, one request a minute.
        public static void AskForLcd()
        {
            if (instance == null || MyAPIGateway.Session.Player == null)
                return;
            double wait = LcdMarkers.Count == 0 ? 10 : LcdRefreshSeconds;
            if ((DateTime.UtcNow - instance.lcdAsked).TotalSeconds >= wait)
                instance.Request(true);
        }

        private void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            if (text == null)
                return;
            var parts = text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !parts[0].Equals("/map", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            MyKeys key;
            int style;
            if (parts.Length == 3 && parts[1].Equals("style", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[2], out style) && style >= 1 && style <= TerritoryLook.Styles)
            {
                TerritoryStyle = style;
                TerritoriesOn = true;
                SaveTerritories();
                Say("Territory style " + style + ".");
            }
            else if (parts.Length == 3 && parts[1].Equals("key", StringComparison.OrdinalIgnoreCase) && TryKey(parts[2], out key))
            {
                Key = key;
                SaveKey();
                Say("The map now opens with " + KeyName() + ".");
            }
            else
                Say("Press " + KeyName() + " to open the map. To change the key: /map key <name>, for example /map key M or /map key F10. T or the Territories button shows or hides territories; /map style 1-3 changes how they look.");
        }

        private static void Say(string text)
        {
            MyAPIGateway.Utilities.ShowMessage("Map", text);
        }

        public static string KeyName()
        {
            return Key == MyKeys.OemPlus ? "=" : Key.ToString();
        }

        private static bool TryKey(string name, out MyKeys key)
        {
            if (name == "=")
            {
                key = MyKeys.OemPlus;
                return true;
            }
            if (name.Length == 1 && char.IsDigit(name[0]))
                name = "D" + name;
            return Enum.TryParse(name, true, out key) && Enum.IsDefined(typeof(MyKeys), key)
                && key != MyKeys.None && key != MyKeys.Escape && key != MyKeys.Enter;
        }

        private static void LoadKey()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(KeyFile, typeof(WarMap)))
                    return;
                using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(KeyFile, typeof(WarMap)))
                {
                    MyKeys key;
                    var line = reader.ReadLine();
                    if (line != null && TryKey(line.Trim(), out key))
                        Key = key;
                }
            }
            catch (Exception e)
            {
                WarNewsSession.Log("map key load: " + e);
            }
        }

        public static void SaveTerritories()
        {
            try
            {
                using (var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(TerritoryFile, typeof(WarMap)))
                    writer.WriteLine((TerritoriesOn ? "on " : "off ") + TerritoryStyle);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("map territories save: " + e);
            }
        }

        private static void LoadTerritories()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(TerritoryFile, typeof(WarMap)))
                    return;
                using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(TerritoryFile, typeof(WarMap)))
                {
                    var parts = (reader.ReadLine() ?? "").Trim().Split(' ');
                    TerritoriesOn = parts[0] != "off";
                    int style;
                    if (parts.Length > 1 && int.TryParse(parts[1], out style) && style >= 1 && style <= TerritoryLook.Styles)
                        TerritoryStyle = style;
                }
            }
            catch (Exception e)
            {
                WarNewsSession.Log("map territories load: " + e);
            }
        }

        private static void SaveKey()
        {
            try
            {
                using (var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(KeyFile, typeof(WarMap)))
                    writer.WriteLine(Key.ToString());
            }
            catch (Exception e)
            {
                WarNewsSession.Log("map key save: " + e);
            }
        }

        private void Request(bool lcd)
        {
            if (lcd)
                lcdAsked = DateTime.UtcNow;
            else
                screenAsked = DateTime.UtcNow;
            if (!isServer)
            {
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { (byte)(lcd ? 1 : 0) });
                return;
            }
            var player = MyAPIGateway.Session.Player;
            var list = lcd ? LcdMarkers : Markers;
            list.Clear();
            if (player != null)
            {
                Build(player, lcd, list);
                BuildZones(lcd ? LcdZones : Zones);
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
                    var packet = new MapPacket { Lcd = lcd };
                    Build(players[0], lcd, packet.Markers);
                    BuildZones(packet.Zones);
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(packet), sender);
                }
                else if (fromServer)
                {
                    var packet = MyAPIGateway.Utilities.SerializeFromBinary<MapPacket>(data);
                    if (packet == null)
                        return;
                    var list = packet.Lcd ? LcdMarkers : Markers;
                    list.Clear();
                    if (packet.Markers != null)
                        list.AddRange(packet.Markers);
                    var zones = packet.Lcd ? LcdZones : Zones;
                    zones.Clear();
                    if (packet.Zones != null)
                        zones.AddRange(packet.Zones);
                }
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
                foreach (var kind in Installations)
                    if (prefab.StartsWith(kind[0], StringComparison.Ordinal) && !NearSite(list, sites, pos))
                        Add(list, kind[1], "Installation", owner.Tag == "GRAY" ? "Gray" : "Green", pos);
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

        private static double MillerY(double latitude)
        {
            return Math.Log(Math.Tan(Math.PI / 4 + Miller * latitude / 2)) / Miller;
        }

        private static void LatLon(Vector3D world, out double latitude, out double longitude)
        {
            var d = Vector3D.Normalize(world);
            latitude = -Math.Asin(MathHelper.Clamp(d.Y, -1, 1));
            // Same maths as the production repo's tools/planet-pipeline (smooth_roads.world_to_pixel).
            longitude = Math.Atan2(d.Z, d.X) + MathHelper.ToRadians(89.609);
        }

        // World position -> point on the map picture: X 0..1 left to right, Y 0..1 top to bottom. Y goes outside 0..1
        // beyond the map's northern or southern edge.
        public static Vector2D Project(Vector3D world)
        {
            double lat, lon;
            LatLon(world, out lat, out lon);
            double x = (MathHelper.ToDegrees(lon) - LonLeft) / 360;
            x -= Math.Floor(x);
            double top = MillerY(MathHelper.ToRadians(LatLimit));
            return new Vector2D(x, (top - MillerY(lat)) / (2 * top));
        }

        // The pole pictures (the top and bottom squares of the wiki's cube cross): false if the position isn't on that face.
        public static bool ProjectPole(Vector3D world, bool north, out Vector2D at)
        {
            double lat, lon;
            LatLon(world, out lat, out lon);
            double x = Math.Cos(lat) * Math.Cos(lon), y = Math.Cos(lat) * Math.Sin(lon), z = Math.Sin(lat);
            at = Vector2D.Zero;
            if ((z > 0) != north || Math.Abs(z) < Math.Abs(x) || Math.Abs(z) < Math.Abs(y))
                return false;
            double s = 1 / Math.Abs(z);
            double pu = 1 - ((north ? -s * y : s * y) + 1) / 2, pv = (s * x + 1) / 2;
            at = north ? new Vector2D(1 - pu, 1 - pv) : new Vector2D(pu, pv);
            return true;
        }

        public static bool BeyondEdge(Vector3D world, out bool north)
        {
            double lat, lon;
            LatLon(world, out lat, out lon);
            north = lat > 0;
            return Math.Abs(lat) > LatLimitRadians;
        }

        // Where a marker's name goes (the centre of its top edge) so that it covers no icon or earlier name: under the icon,
        // else above, right or left of it, else further down. taken holds the icons and names so far.
        public static Vector2 PlaceName(List<RectangleF> taken, Vector2 at, float icon, Vector2 name)
        {
            var spots = new[]
            {
                new Vector2(0, icon * 0.5f), new Vector2(0, -icon * 0.5f - name.Y),
                new Vector2((icon + name.X) * 0.5f, -name.Y * 0.5f), new Vector2(-(icon + name.X) * 0.5f, -name.Y * 0.5f),
                new Vector2(0, icon * 0.5f + name.Y), new Vector2(0, -icon * 0.5f - name.Y * 2),
            };
            var chosen = at + spots[0];
            foreach (var spot in spots)
            {
                var box = new RectangleF(at.X + spot.X - name.X * 0.5f, at.Y + spot.Y, name.X, name.Y);
                if (taken.Exists(o => o.X < box.X + box.Width && box.X < o.X + o.Width && o.Y < box.Y + box.Height && box.Y < o.Y + o.Height))
                    continue;
                chosen = at + spot;
                break;
            }
            taken.Add(new RectangleF(chosen.X - name.X * 0.5f, chosen.Y, name.X, name.Y));
            return chosen;
        }

        // Moves an icon left until it isn't on top of another (a port and an airfield at one town: side by side).
        public static Vector2 PlaceIcon(List<RectangleF> taken, List<Vector2> placed, Vector2 at, float icon)
        {
            while (placed.Exists(o => Vector2.Distance(o, at) < icon * 0.8f))
                at.X -= icon;
            placed.Add(at);
            taken.Add(new RectangleF(at.X - icon * 0.4f, at.Y - icon * 0.4f, icon * 0.8f, icon * 0.8f));
            return at;
        }

        // The faction core the "you are here" mark covers (the nearest one in the world), or -1. Its icon is left out and
        // only its name is shown, so the two don't pile up.
        public static int CoreUnder(List<MapMarker> markers, Vector3D here, Vector2 mark, Vector2 corner, Vector2 size, float icon)
        {
            int found = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].Side != "Own")
                    continue;
                var world = new Vector3D(markers[i].X, markers[i].Y, markers[i].Z);
                var p = Project(world);
                var at = corner + new Vector2((float)p.X, (float)MathHelper.Clamp(p.Y, 0, 1)) * size;
                double distance = Vector3D.DistanceSquared(world, here);
                if (Vector2.Distance(at, mark) < icon * 0.8f && distance < nearest)
                {
                    found = i;
                    nearest = distance;
                }
            }
            return found;
        }

        public static Color SideColor(string side)
        {
            // Stronger than the LCD colours, which are too close to white on the terrain.
            return side == "Gray" ? new Color(125, 150, 185) : side == "Green" ? new Color(140, 215, 105)
                : side == "Own" ? new Color(255, 140, 40) : Color.White;
        }
    }

    public class WarMapScreen : MyModScreen
    {
        private const string Font = "White";
        private static readonly MyStringId MapTexture = MyStringId.GetOrCompute("WitM_Map");
        private static readonly MyStringId NorthTexture = MyStringId.GetOrCompute("WitM_MapNorth");
        private static readonly MyStringId SouthTexture = MyStringId.GetOrCompute("WitM_MapSouth");
        private static readonly MyStringId PlayerTexture = MyStringId.GetOrCompute("Triangle");
        private static readonly MyStringId BoxTexture = MyStringId.GetOrCompute("SquareFullColor");
        private static readonly MyStringId StripTexture = MyStringId.GetOrCompute(TerritoryLook.ScreenTexture);
        // The brand guide's twilight navy, hull ink, steel and salt white.
        private static readonly Color Navy = new Color(12, 30, 51), Ink = new Color(27, 35, 44),
            Steel = new Color(169, 180, 194), Salt = new Color(244, 241, 234);
        private readonly List<Vector2> placed = new List<Vector2>();
        private readonly List<RectangleF> taken = new List<RectangleF>();
        private readonly List<MapMarker> shown = new List<MapMarker>();
        private readonly List<Vector2> spots = new List<Vector2>();
        private readonly StringBuilder measure = new StringBuilder();
        private readonly DateTime opened = DateTime.UtcNow;
        // The Territories button in the title bar (pixels), set in OnDraw and read when the mouse is clicked.
        private RectangleF button;

        public WarMapScreen() : base("WitM Map")
        {
        }

        protected override void OnHandleInput()
        {
            if ((DateTime.UtcNow - opened).TotalSeconds > 0.25 && MyAPIGateway.Input.IsNewKeyPressed(WarMap.Key))
                Close();
            bool click = false;
            if (MyAPIGateway.Input.IsNewLeftMousePressed())
            {
                var mouse = MyAPIGateway.Input.GetMousePosition();
                click = mouse.X >= button.X && mouse.X <= button.X + button.Width && mouse.Y >= button.Y && mouse.Y <= button.Y + button.Height;
            }
            if (click || MyAPIGateway.Input.IsNewKeyPressed(MyKeys.T))
            {
                WarMap.TerritoriesOn = !WarMap.TerritoriesOn;
                WarMap.SaveTerritories();
            }
        }

        protected override void OnDraw(float alpha)
        {
            var view = MyAPIGateway.Session.Camera.ViewportSize;
            float edge = (float)Math.Round(view.Y * 0.012f), line = Math.Max(2f, (float)Math.Round(view.Y * 0.0025f));
            float title = view.Y * 0.045f, legend = view.Y * 0.085f;
            float width = Math.Min(view.X * 0.96f - 2 * edge, (view.Y * 0.95f - title - legend - edge) * WarMap.Aspect);
            var size = new Vector2(width, width / WarMap.Aspect);
            // The window: title bar, map and legend inside a steel-edged navy frame.
            var window = new Vector2(size.X + 2 * edge, title + size.Y + legend + edge);
            var frame = (view - window) * 0.5f;
            var corner = frame + new Vector2(edge, title);
            float icon = size.Y * 0.032f;
            float text = 0.55f * view.Y / 1080f / Math.Max(0.01f, MyScreenSpaceText.MeasurePixels(Font, new StringBuilder("Ag"), 1f).Y / 37f);
            var white = Color.White * alpha;

            Box(Vector2.Zero, view, Color.Black * (0.55f * alpha));
            Box(frame - new Vector2(line * 2), window + new Vector2(line * 4), Ink * alpha);
            Box(frame - new Vector2(line), window + new Vector2(line * 2), Steel * alpha);
            Box(frame, window, Navy * alpha);
            Text("WAR IN THE MEDITERRANEAN", frame + new Vector2(window.X * 0.5f, title * 0.5f), text * 1.6f, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            Box(corner - new Vector2(line), size + new Vector2(line * 2), Steel * alpha);
            Sprite(MapTexture, corner + size * 0.5f, size, white, 0);
            if (WarMap.TerritoriesOn)
                Territories(corner, size, alpha);
            TerritoryButton(frame, window, title, line, text, alpha);
            Legend(corner + new Vector2(0, size.Y + line), new Vector2(size.X, legend - line), icon, text, alpha);

            var player = MyAPIGateway.Session.Player;
            var controlled = player != null ? player.Controller.ControlledEntity : null;
            var body = controlled != null ? controlled.Entity : null;
            var pos = body != null ? body.GetPosition() : Vector3D.Zero;
            var here = body != null ? WarMap.Project(pos) : Vector2D.Zero;
            var mine = corner + new Vector2((float)here.X, (float)MathHelper.Clamp(here.Y, 0, 1)) * size;

            Begin();
            int under = -1;
            if (body != null)
            {
                under = WarMap.CoreUnder(WarMap.Markers, pos, mine, corner, size, icon);
                // Other icons and all names keep clear of the player's arrow.
                WarMap.PlaceIcon(taken, placed, mine, icon);
            }
            for (int i = 0; i < WarMap.Markers.Count; i++)
            {
                var m = WarMap.Markers[i];
                if (i == under)
                {
                    shown.Add(m);
                    spots.Add(mine);
                    continue;
                }
                var p = WarMap.Project(new Vector3D(m.X, m.Y, m.Z));
                Icon(m, corner + new Vector2((float)p.X, (float)MathHelper.Clamp(p.Y, 0, 1)) * size, icon, alpha);
            }
            Names(icon, text, alpha);
            if (body == null)
                return;

            var ahead = pos + body.WorldMatrix.Forward * 100;
            var next = WarMap.Project(ahead);
            double dx = next.X - here.X;
            dx -= Math.Round(dx);   // across the left and right edges
            float turn = (float)Math.Atan2(dx * size.X, -(next.Y - here.Y) * size.Y);
            Sprite(PlayerTexture, mine, new Vector2(icon * 0.7f, icon), Color.Yellow * alpha, turn);

            bool north;
            if (WarMap.BeyondEdge(pos, out north))
                PoleInset(north, here.X < 0.5, corner, size, pos, ahead, icon, text, alpha);
        }

        // The button: a steel-edged box in the title bar's right end, lit while territories are shown.
        private void TerritoryButton(Vector2 frame, Vector2 window, float title, float line, float text, float alpha)
        {
            var size = new Vector2(title * 3.6f, title * 0.7f);
            var at = new Vector2(frame.X + window.X - size.X - title * 0.4f, frame.Y + (title - size.Y) * 0.5f);
            button = new RectangleF(at.X, at.Y, size.X, size.Y);
            Box(at - new Vector2(line), size + new Vector2(line * 2), Steel * alpha);
            Box(at, size, (WarMap.TerritoriesOn ? new Color(40, 62, 40) : Ink) * alpha);
            Text("Territories: " + (WarMap.TerritoriesOn ? "on" : "off") + " (T)", at + size * 0.5f, text, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }

        // Territories: tint and hatching inside, then a halo, an outline and a solid band along the outer edge of each side's merged zones.
        private static void Territories(Vector2 corner, Vector2 size, float alpha)
        {
            var overlay = WarMap.Overlay;
            overlay.Update(WarMap.Zones);
            var look = TerritoryLook.Get(WarMap.TerritoryStyle);
            float hairline = Math.Max(1.5f, size.Y * 0.0025f);
            if (look.Fill > 0)
                foreach (var s in overlay.Fill)
                    Strip(s, corner, size, Math.Max(2f, size.Y * 0.008f) + 1, TerritoryLook.Paint(Tint(s.Green), look.Fill * alpha), true);
            foreach (var s in overlay.Hatch)
                Strip(s, corner, size, hairline, TerritoryLook.Paint(Tint(s.Green), look.Hatch * alpha), false);
            if (look.Halo > 0)
                foreach (var s in overlay.Bands)
                    Strip(s, corner, size, size.Y * look.Halo, TerritoryLook.Paint(Tint(s.Green), look.HaloAlpha * alpha), false);
            if (look.Outline > 0)
                foreach (var s in overlay.Bands)
                    Strip(s, corner, size, Math.Max(3f, size.Y * look.Outline), TerritoryLook.Paint(Color.Black, 0.7f * alpha), false);
            foreach (var s in overlay.Bands)
                Strip(s, corner, size, Math.Max(2f, size.Y * look.Band), TerritoryLook.Paint(Tint(s.Green), alpha), false);
        }

        private static Color Tint(bool green)
        {
            return green ? WarMap.GreenTerritory : WarMap.GrayTerritory;
        }

        // One rotated rectangle between the strip's ends (a little longer, so band pieces join). A fill row is a plain horizontal
        // box as high as `width`.
        private static void Strip(ZoneStrip s, Vector2 corner, Vector2 size, float width, Color color, bool row)
        {
            var a = corner + new Vector2(s.X0, s.Y0) * size;
            var b = corner + new Vector2(s.X1, s.Y1) * size;
            if (row)
            {
                Sprite(StripTexture, (a + b) * 0.5f, new Vector2(b.X - a.X, width), color, 0);
                return;
            }
            var d = b - a;
            Sprite(StripTexture, (a + b) * 0.5f, new Vector2(width, d.Length() + width * 0.5f), color, (float)Math.Atan2(d.X, -d.Y));
        }

        // Beyond the map's northern or southern edge: that pole seen from above, in the corner away from the player's arrow.
        private void PoleInset(bool north, bool onRight, Vector2 corner, Vector2 size, Vector3D pos, Vector3D ahead, float icon, float text, float alpha)
        {
            var box = new Vector2(size.Y * 0.4f);
            var at = new Vector2(corner.X + (onRight ? size.X - box.X - icon : icon), north ? corner.Y + icon : corner.Y + size.Y - box.Y - icon);
            Sprite(BoxTexture, at + box * 0.5f, box + new Vector2(4), Color.Black * alpha, 0);
            Sprite(north ? NorthTexture : SouthTexture, at + box * 0.5f, box, Color.White * alpha, 0);
            Text(north ? "North pole" : "South pole", at + new Vector2(box.X * 0.5f, 2), text, Color.White * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP);
            Begin();
            Vector2D p, n;
            foreach (var m in WarMap.Markers)
                if (WarMap.ProjectPole(new Vector3D(m.X, m.Y, m.Z), north, out p))
                    Icon(m, at + new Vector2((float)p.X, (float)p.Y) * box, icon, alpha);
            Names(icon, text, alpha);
            if (!WarMap.ProjectPole(pos, north, out p))
                return;
            float turn = WarMap.ProjectPole(ahead, north, out n) ? (float)Math.Atan2(n.X - p.X, -(n.Y - p.Y)) : 0;
            Sprite(PlayerTexture, at + new Vector2((float)p.X, (float)p.Y) * box, new Vector2(icon * 0.7f, icon), Color.Yellow * alpha, turn);
        }

        private void Begin()
        {
            placed.Clear();
            taken.Clear();
            shown.Clear();
            spots.Clear();
        }

        // All icons first, so that no name is put over one.
        private void Icon(MapMarker m, Vector2 at, float icon, float alpha)
        {
            at = WarMap.PlaceIcon(taken, placed, at, icon);
            shown.Add(m);
            spots.Add(at);
            Sprite(Icon(m.Kind), at, new Vector2(icon), WarMap.SideColor(m.Side) * alpha, 0);
        }

        private void Names(float icon, float text, float alpha)
        {
            for (int i = 0; i < shown.Count; i++)
            {
                var m = shown[i];
                // One name for a port and an airfield of the same town.
                bool said = false;
                for (int j = 0; j < i && !said; j++)
                    said = shown[j].Name == m.Name && Vector2.Distance(spots[j], spots[i]) < icon * 3;
                if (said)
                    continue;
                measure.Clear().Append(m.Name);
                var at = WarMap.PlaceName(taken, spots[i], icon, MyScreenSpaceText.MeasurePixels(Font, measure, text));
                Text(m.Name, at, text, (m.Side == "Own" ? WarMap.SideColor(m.Side) : Color.White) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP);
            }
        }

        private static void Legend(Vector2 corner, Vector2 size, float icon, float text, float alpha)
        {
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            var white = Color.White * alpha;
            float column = size.X / 7f;
            var kinds = new[] { "Port", "Airfield", "Depot", "Installation", "NavalCore", "StaticCore" };
            var names = new[] { "Port", "Airfield", "Vehicle depot", "Installation near you", "Faction naval core", "Faction static core" };
            var at = corner + new Vector2(icon, size.Y * 0.28f);
            for (int i = 0; i < kinds.Length; i++)
            {
                Sprite(Icon(kinds[i]), at, new Vector2(icon), i >= 4 ? WarMap.SideColor("Own") * alpha : white, 0);
                Text(names[i], at + new Vector2(icon, 0), text, white, left);
                at.X += column;
            }
            Sprite(PlayerTexture, at, new Vector2(icon * 0.7f, icon), Color.Yellow * alpha, 0);
            Text("You", at + new Vector2(icon, 0), text, white, left);

            at = corner + new Vector2(icon, size.Y * 0.74f);
            foreach (var side in new[] { "Gray", "Green", "" })
            {
                Text(side == "" ? "Neutral" : WarNewsText.Nation(side), at, text, WarMap.SideColor(side) * alpha, left);
                at.X += column;
            }
            Text(WarMap.KeyName() + " or Esc closes the map", corner + new Vector2(size.X - icon, size.Y * 0.74f), text, white * 0.7f, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
        }

        private static void Box(Vector2 topLeft, Vector2 size, Color color)
        {
            Sprite(BoxTexture, topLeft + size * 0.5f, size, color, 0);
        }

        private static MyStringId Icon(string kind)
        {
            return MyStringId.GetOrCompute("WitM_Map" + kind);
        }

        private static void Sprite(MyStringId texture, Vector2 centre, Vector2 size, Color color, float rotation)
        {
            var tl = centre - size * 0.5f;
            MyScreenSpaceSprite.DrawPixels(texture, new Rectangle((int)tl.X, (int)tl.Y, (int)size.X, (int)size.Y), null, color, rotation);
        }

        private static void Text(string text, Vector2 at, float scale, Color color, MyGuiDrawAlignEnum align)
        {
            var black = new Color(0, 0, 0, color.A);
            MyScreenSpaceText.DrawPixels(Font, text, at + new Vector2(1, 1), scale, black, align);
            MyScreenSpaceText.DrawPixels(Font, text, at + new Vector2(-1, -1), scale, black, align);
            MyScreenSpaceText.DrawPixels(Font, text, at, scale, color, align);
        }
    }
}
