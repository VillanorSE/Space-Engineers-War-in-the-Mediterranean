using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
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

        // Plain white texture for the tint rows (screen: transparent material, LCD: LCD texture). SquareFullColor is a see-through
        // dark blue square, which turned every territory colour near black.
        public const string ScreenTexture = "WhiteBlock", LcdTexture = "SquareSimple";
        // Lines (bands, outline, hatching): white with soft long edges (Textures/GUI/Map/WitM_MapLine.dds, premultiplied alpha),
        // so they come out smooth instead of stair-stepped. The edge fades over the outer quarter on each side, so a line is
        // drawn SoftWidth times wider to keep its weight.
        public const string ScreenLine = "WitM_MapLine", LcdLine = "WitM_LcdMapLine";
        public const float SoftWidth = 1 / 0.75f;

        // A colour at the given opacity. The game's sprite shader multiplies the colour by its alpha itself, so `color * alpha`
        // (which scales RGB too) would apply it twice and darken the map under a see-through strip.
        public static Color Paint(Color color, float alpha)
        {
            return new Color(color.R, color.G, color.B, (int)(MathHelper.Clamp(alpha, 0, 1) * 255 + 0.5f));
        }
    }

    // The territory edge bands and hatching of one map, worked out again only when a zone changes size (WarMapZones.cs).
    public class ZoneOverlay
    {
        public readonly List<ZoneStrip> Bands = new List<ZoneStrip>(), Hatch = new List<ZoneStrip>(), Fill = new List<ZoneStrip>();
        private readonly List<ZoneShape> shapes = new List<ZoneShape>();
        private readonly double segment, spacing, fillStep;
        private List<MapZone> last = new List<MapZone>();
        private SpainMask lastSpain;
        private float zoom;

        // Height of one tint row in map heights at the zoom last built.
        public double RowHeight { get; private set; }

        // Sizes in map heights at zoom 1; the zoom divides them, so on screen they stay the same.
        public ZoneOverlay(double segment, double spacing, double fillStep)
        {
            this.segment = segment;
            this.spacing = spacing;
            this.fillStep = fillStep;
        }

        // spain: neutral Spain, cut out of every territory (see WarMapZones.cs).
        public void Update(List<MapZone> zones, float zoom = 1, SpainMask spain = null)
        {
            bool same = zones.Count == last.Count && zoom == this.zoom && ReferenceEquals(spain, lastSpain);
            for (int i = 0; same && i < zones.Count; i++)
                same = zones[i].Radius == last[i].Radius && zones[i].X == last[i].X && zones[i].Y == last[i].Y && zones[i].Z == last[i].Z;
            if (same)
                return;
            last = new List<MapZone>(zones);
            lastSpain = spain;
            this.zoom = zoom;
            shapes.Clear();
            foreach (var z in zones)
                shapes.Add(WarMapZones.Shape(z.Green, z.X, z.Y, z.Z, z.Radius));
            int rows = Math.Max(1, (int)Math.Round(zoom / fillStep));
            RowHeight = 1.0 / rows;
            WarMapZones.Build(shapes, segment / zoom, spacing / zoom, RowHeight, Bands, Hatch, Fill, spain);
        }
    }

    // The War in the Mediterranean menu (the = key; /map key changes it): a window with the tabs Map, Contracts, War Score,
    // Settings and Start Here. It lives here so that it opens in every world with this mod; what comes from the war (sites,
    // territories, contracts, score, news) comes from the Encounters mod through EncountersLink.cs, and is left out without it.
    // The map: the planet unrolled to a rectangle (Miller cylindrical, 75 degrees north to south), with the player and the
    // static and naval cores of their faction, plus the sites and territories the Encounters mod sends. Without our planet
    // there is no map (WarPlanet.cs). Drawn with the game's own screens (SE 1.211), no other mod needed.
    // The full-screen map's cores come from CoreMap.cs; the LCD's from the Encounters mod's answer.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class WarMap : MySessionComponentBase
    {
        private const double ScreenRefreshSeconds = 10;
        private const double LcdRefreshSeconds = 60;
        private const string KeyFile = "map-key.txt";

        // The picture (tools/planet-pipeline/build_ingame_map.py in the production repo uses the same three numbers).
        private const double LonLeft = -7;
        private const double LatLimit = 75;
        private const double Miller = 0.8;
        public static readonly double LatLimitRadians = MathHelper.ToRadians(LatLimit);
        // Width over height of the map.
        public static readonly float Aspect = (float)(Math.PI / MillerY(MathHelper.ToRadians(LatLimit)));

        // What the full-screen map and the map LCDs show on this client.
        public static readonly List<MapMarker> Markers = new List<MapMarker>();
        public static readonly List<MapMarker> LcdMarkers = new List<MapMarker>();
        // Territory zones (green and gray) and the drawing worked out from them; the LCD's is coarser.
        public static readonly List<MapZone> Zones = new List<MapZone>();
        public static readonly List<MapZone> LcdZones = new List<MapZone>();
        public static readonly ZoneOverlay Overlay = new ZoneOverlay(0.008, 0.015, 0.003);
        public static readonly ZoneOverlay LcdOverlay = new ZoneOverlay(0.02, 0.025, 0.006);
        // Neutral Spain: the circles as the Encounters mod sent them, and the drawing.
        public static readonly List<MapCircle> Spain = new List<MapCircle>();
        public static readonly SpainOverlay SpainShape = new SpainOverlay(0.008, 0.015, 0.003);
        public static readonly SpainOverlay LcdSpainShape = new SpainOverlay(0.02, 0.025, 0.006);
        // Sand/khaki: not the olive of Green's territory nor Gray's gray.
        public static readonly Color SpainTerritory = new Color(214, 190, 120);
        // Spain as a test for the drawing: rebuilt when the circles change.
        private static SpainMask spainMask;
        private static bool spainMaskStale = true;
        public static SpainMask SpainMask
        {
            get
            {
                if (spainMaskStale)
                {
                    spainMask = Spain.Count > 0 ? new SpainMask(Spain) : null;
                    spainMaskStale = false;
                }
                return spainMask;
            }
        }

        // Replaces the circles this client has when they differ; the map's drawing and Spain tests are rebuilt only then.
        private static void SetSpain(List<MapCircle> circles)
        {
            bool same = circles.Count == Spain.Count;
            for (int i = 0; same && i < circles.Count; i++)
                same = circles[i].X == Spain[i].X && circles[i].Y == Spain[i].Y && circles[i].Z == Spain[i].Z
                    && circles[i].Radius == Spain[i].Radius && circles[i].Exclude == Spain[i].Exclude;
            if (same)
                return;
            Spain.Clear();
            Spain.AddRange(circles);
            spainMaskStale = true;
        }
        // Olive drab for Green's territory, neutral gray (no blue) for Gray's.
        public static readonly Color GreenTerritory = new Color(75, 83, 32), GrayTerritory = new Color(112, 114, 112);
        // Territories on or off (button and T on the map, "territories=off" in an LCD's custom data) and the look (/map style 1-3).
        public static bool TerritoriesOn = true;
        public static int TerritoryStyle = 3;
        private const string TerritoryFile = "map-territories.txt";
        // Names under core icons and friendly arrows (button and N on the map). Off: never, but one shows while the mouse is over it.
        public static bool CoreNamesOn = true;
        private const string NamesFile = "map-core-names.txt";
        private static WarMap instance;

        private DateTime screenAsked, lcdAsked, screenClosed;
        private WarMapScreen screen;
        private bool client;
        public static MyKeys Key = MyKeys.OemPlus;

        public override void LoadData()
        {
            instance = this;
            client = !MyAPIGateway.Utilities.IsDedicated;
            if (client)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                LoadKey();
                LoadTerritories();
                LoadCoreNames();
                SettingsPanel.Shared.Hook();
                Encounters.Load();
            }
        }

        public override void BeforeStart()
        {
            if (client)
                Encounters.Start();
        }

        protected override void UnloadData()
        {
            if (client)
            {
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
                SettingsPanel.Shared.Unhook();
                Encounters.Unload();
            }
            ContractsPanel.Shared.Reset();
            MapLcd.Reset();
            WarScorePanel.Shared.Reset();
            WarPlanet.Reset();
            Spain.Clear();
            spainMaskStale = true;
            Markers.Clear();
            LcdMarkers.Clear();
            Zones.Clear();
            LcdZones.Clear();
            Key = MyKeys.OemPlus;
            TerritoriesOn = true;
            TerritoryStyle = 3;
            CoreNamesOn = true;
            instance = null;
        }

        public override void HandleInput()
        {
            if (!client || Encounters.OldWindow || MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null)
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
            OpenTab(0);
        }

        // /contracts and the Contracts tab: the window on its Contracts tab, with the list the server sent.
        public static void ShowContracts(ContractWindowData data)
        {
            ContractsPanel.Shared.Load(data);
            OpenTab(1);
        }

        // Opens the window on a tab (see WarMapScreen.tabRects), or switches the open one to it.
        public static void OpenTab(int tab)
        {
            if (instance == null || MyAPIGateway.Session.Player == null)
                throw new InvalidOperationException("the map is not running");
            if (instance.screen == null || !instance.screen.IsOpen)
            {
                Markers.Clear();
                CoreMap.Merge(Markers);
                WarPlanet.Look(true);
                instance.Request(false);
                instance.screen = new WarMapScreen();
                instance.screen.ShowTab(tab);
                instance.screen.Open();
            }
            else
                instance.screen.ShowTab(tab);
        }

        // The full-screen window is open on its Map tab: CoreMap asks the server only then.
        public static bool MapShowing
        {
            get { return instance != null && instance.screen != null && instance.screen.IsOpen && instance.screen.OnMapTab; }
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
            if (text == null || Encounters.OldWindow)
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
                Say("Press " + KeyName() + " to open the map. To change the key: /map key <name>, for example /map key M or /map key F10. T or the Territories button shows or hides territories; N or the Core names button shows or hides core and player names; names appear when you zoom in, or point at an icon; /map style 1-3 changes how territories look.");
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

        // The Encounters mod hands over the key and territory choices a player saved while the window was still its own. Each is
        // taken only while this mod has no saved choice of its own.
        public static void Adopt(string keyText, string territoryText)
        {
            MyKeys key;
            if (!string.IsNullOrEmpty(keyText) && !Saved(KeyFile) && TryKey(keyText.Trim(), out key))
            {
                Key = key;
                SaveKey();
            }
            if (!string.IsNullOrEmpty(territoryText) && !Saved(TerritoryFile))
            {
                ParseTerritories(territoryText);
                SaveTerritories();
            }
        }

        private static bool Saved(string file)
        {
            try
            {
                return MyAPIGateway.Utilities.FileExistsInLocalStorage(file, typeof(WarMap));
            }
            catch (Exception e)
            {
                Log("settings file: " + e);
                return true;
            }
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
                Log("map key load: " + e);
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
                Log("map territories save: " + e);
            }
        }

        private static void LoadTerritories()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(TerritoryFile, typeof(WarMap)))
                    return;
                using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(TerritoryFile, typeof(WarMap)))
                    ParseTerritories(reader.ReadLine() ?? "");
            }
            catch (Exception e)
            {
                Log("map territories load: " + e);
            }
        }

        public static void SaveCoreNames()
        {
            try
            {
                using (var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(NamesFile, typeof(WarMap)))
                    writer.WriteLine(CoreNamesOn ? "on" : "off");
            }
            catch (Exception e)
            {
                Log("map core names save: " + e);
            }
        }

        private static void LoadCoreNames()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(NamesFile, typeof(WarMap)))
                    return;
                using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(NamesFile, typeof(WarMap)))
                    CoreNamesOn = (reader.ReadLine() ?? "").Trim() != "off";
            }
            catch (Exception e)
            {
                Log("map core names load: " + e);
            }
        }

        private static void ParseTerritories(string line)
        {
            var parts = line.Trim().Split(' ');
            TerritoriesOn = parts[0] != "off";
            int style;
            if (parts.Length > 1 && int.TryParse(parts[1], out style) && style >= 1 && style <= TerritoryLook.Styles)
                TerritoryStyle = style;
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
                Log("map key save: " + e);
            }
        }

        private static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Menu: " + text);
        }

        private void Request(bool lcd)
        {
            if (lcd)
                lcdAsked = DateTime.UtcNow;
            else
                screenAsked = DateTime.UtcNow;
            if (Encounters.Linked)
                Encounters.Send("map", lcd);
        }

        // The Encounters mod's answer to "map".
        public static void Load(MapPacket packet)
        {
            var list = packet.Lcd ? LcdMarkers : Markers;
            list.Clear();
            if (packet.Markers != null)
                list.AddRange(packet.Markers);
            if (!packet.Lcd)
                CoreMap.Merge(list);
            var zones = packet.Lcd ? LcdZones : Zones;
            zones.Clear();
            if (packet.Zones != null)
                zones.AddRange(packet.Zones);
            SetSpain(packet.Spain ?? new List<MapCircle>());
        }

        private static double MillerY(double latitude)
        {
            return Math.Log(Math.Tan(Math.PI / 4 + Miller * latitude / 2)) / Miller;
        }

        private static void LatLon(Vector3D world, out double latitude, out double longitude)
        {
            var d = Vector3D.Normalize(world - WarPlanet.Centre);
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
            return CoreUnder(markers, here, mark, p => corner + new Vector2((float)p.X, (float)MathHelper.Clamp(p.Y, 0, 1)) * size, icon);
        }

        // place: map position (0..1) -> screen.
        public static int CoreUnder(List<MapMarker> markers, Vector3D here, Vector2 mark, Func<Vector2D, Vector2> place, float icon)
        {
            int found = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].Kind == "Player" || (markers[i].Side != "Own" && markers[i].Side != "Friend"))
                    continue;
                var world = new Vector3D(markers[i].X, markers[i].Y, markers[i].Z);
                var p = Project(world);
                var at = place(p);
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
            // Gray: true neutral gray. Own: Sun Gold.
            return side == "Gray" ? new Color(170, 172, 170) : side == "Green" ? new Color(140, 215, 105)
                : side == "Own" ? new Color(242, 177, 56) : Color.White;
        }

        // The map and the map LCDs: own cores orange, Buddy Up allies' blue.
        public static Color ScreenColor(string side)
        {
            return side == "Own" ? new Color(255, 140, 26) : side == "Friend" ? new Color(70, 160, 255) : SideColor(side);
        }

        // Names are plain letters: light ones on sea and dark land, dark ones of the same hue on sand and snow. Allies' light
        // ones are a lighter blue than their icons, to read over deep water.
        public static Color NameColor(string side, bool onLight)
        {
            if (onLight)
                return side == "Friend" ? new Color(0, 30, 90) : side == "Own" ? new Color(80, 32, 0) : new Color(18, 22, 14);
            return side == "Friend" ? new Color(155, 210, 255) : side == "Own" ? ScreenColor(side) : Color.White;
        }

        // Which way an arrow points on the screen: from one map position (0..1) towards another; size is the map's in pixels.
        public static float Heading(Vector2D from, Vector2D to, Vector2 size)
        {
            double dx = to.X - from.X;
            dx -= Math.Round(dx);   // across the left and right edges
            return (float)Math.Atan2(dx * size.X, -(to.Y - from.Y) * size.Y);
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
        private static readonly MyStringId LineTexture = MyStringId.GetOrCompute(TerritoryLook.ScreenLine);
        // Zoom: 1.25x per wheel notch, 8 notches up to about 6x (1.25^8 = 5.96).
        private const int ZoomLevels = 8;
        private const float ZoomStep = 1.25f;
        // Names are written from this zoom level on (1.25^3 = about 2x); below it, only under the mouse.
        private static int NameZoomLevel = 3;
        // The map is drawn in tiles of the texture, so a zoomed map's sprites stay near the screen (the game sends sprite
        // positions as half-precision numbers, which get coarse far off screen).
        private const int TilesX = 8, TilesY = 4;
        // Brand guide v1: Gunmetal panel, Hull Ink, Field Gray borders, Salt White text, Pine and Bow Crimson accents.
        // Dim text is Salt White toward Field Gray. Khaki Sand is not used here so Spain's sand stays distinct.
        private static readonly Color Navy = new Color(38, 45, 43), Ink = new Color(20, 24, 26),
            Steel = new Color(94, 102, 96), Dim = new Color(176, 178, 170), Salt = new Color(244, 241, 234),
            Pine = new Color(47, 93, 58), Crimson = new Color(204, 54, 41);
        private readonly List<Vector2> placed = new List<Vector2>();
        private readonly List<RectangleF> taken = new List<RectangleF>();
        private readonly List<MapMarker> shown = new List<MapMarker>();
        private readonly List<Vector2> spots = new List<Vector2>();
        private readonly StringBuilder measure = new StringBuilder();
        private readonly DateTime opened = DateTime.UtcNow;
        // The Territories and Core names buttons below the map (pixels), set in OnDraw and read when the mouse is clicked.
        private RectangleF button, namesButton;
        private readonly List<MapName> labels = new List<MapName>();
        private readonly HashSet<string> named = new HashSet<string>(), namedAtPole = new HashSet<string>();
        // Names left out, with where their icons are: HoverNames shows the ones under the mouse.
        private readonly List<MapMarker> hidden = new List<MapMarker>();
        private readonly List<Vector2> hiddenAt = new List<Vector2>();
        // The tabs in the title bar: 0 Map, 1 Contracts, 2 War Score, 3 Settings, 4 Start Here.
        private readonly RectangleF[] tabRects = new RectangleF[5];
        private int tab;
        public bool OnMapTab { get { return tab == 0; } }
        // The map's rectangle on screen (pixels), set in OnDraw. The view: zoom, and the map position (0..1) at its top left;
        // X wraps around the planet.
        private Vector2 mapCorner, mapSize;
        private int zoomLevel;
        private float zoom = 1;
        private double viewX, viewY;
        private bool dragging;
        private Vector2 dragFrom;

        public WarMapScreen() : base("WitM Map")
        {
        }

        public void ShowTab(int index)
        {
            tab = index;
        }

        protected override void OnHandleInput()
        {
            var input = MyAPIGateway.Input;
            if ((DateTime.UtcNow - opened).TotalSeconds > 0.25 && input.IsNewKeyPressed(WarMap.Key))
                Close();
            var mouse = input.GetMousePosition();
            if (input.IsNewLeftMousePressed())
                for (int i = 0; i < tabRects.Length; i++)
                {
                    var t = tabRects[i];
                    if (mouse.X < t.X || mouse.X > t.X + t.Width || mouse.Y < t.Y || mouse.Y > t.Y + t.Height)
                        continue;
                    if (i != tab && i == 1)
                        Encounters.Send("contracts");
                    if (i != tab && i == 2)
                        WarScorePanel.Shared.Request();
                    if (i != tab && i == 3)
                        SettingsPanel.Shared.Request();
                    tab = i;
                    dragging = false;
                    return;
                }
            if (tab == 1)
            {
                dragging = false;
                if (ContractsPanel.Shared.HandleInput())
                    Close();
                return;
            }
            if (tab == 2)
            {
                dragging = false;
                if (WarScorePanel.Shared.HandleInput())
                    Close();
                return;
            }
            if (tab == 3)
            {
                dragging = false;
                if (SettingsPanel.Shared.HandleInput())
                    Close();
                return;
            }
            if (tab == 4)
            {
                dragging = false;
                if (TextPanel.StartHere.HandleInput())
                    Close();
                return;
            }
            WarPlanet.Look(false);
            if (!WarPlanet.Here)
            {
                dragging = false;
                return;
            }
            bool click = false, names = false, onMap = mouse.X >= mapCorner.X && mouse.X <= mapCorner.X + mapSize.X
                && mouse.Y >= mapCorner.Y && mouse.Y <= mapCorner.Y + mapSize.Y;
            if (input.IsNewLeftMousePressed())
            {
                click = Over(button, mouse);
                names = Over(namesButton, mouse);
                // Dragging the map pans it.
                dragging = !click && !names && onMap;
                dragFrom = mouse;
            }
            if (click || (Encounters.Linked && input.IsNewKeyPressed(MyKeys.T)))
            {
                WarMap.TerritoriesOn = !WarMap.TerritoriesOn;
                WarMap.SaveTerritories();
            }
            // Not N when that is the key that opens the map.
            if (names || (WarMap.Key != MyKeys.N && input.IsNewKeyPressed(MyKeys.N)))
            {
                WarMap.CoreNamesOn = !WarMap.CoreNamesOn;
                WarMap.SaveCoreNames();
            }
            if (dragging && input.IsLeftMousePressed())
            {
                if (mapSize.X > 0)
                {
                    viewX -= (mouse.X - dragFrom.X) / (mapSize.X * zoom);
                    viewY -= (mouse.Y - dragFrom.Y) / (mapSize.Y * zoom);
                    KeepInside();
                }
                dragFrom = mouse;
            }
            else
                dragging = false;
            int notches = input.DeltaMouseScrollWheelValue() / 120;
            if (notches != 0)
                ZoomAt(onMap ? mouse : mapCorner + mapSize * 0.5f, notches);
        }

        // Zoom by whole wheel notches, keeping the map point under `at` where it is.
        private void ZoomAt(Vector2 at, int notches)
        {
            int level = MathHelper.Clamp(zoomLevel + notches, 0, ZoomLevels);
            if (level == zoomLevel || mapSize.X <= 0)
                return;
            double x = viewX + (at.X - mapCorner.X) / (mapSize.X * zoom), y = viewY + (at.Y - mapCorner.Y) / (mapSize.Y * zoom);
            zoomLevel = level;
            zoom = (float)Math.Pow(ZoomStep, level);
            viewX = x - (at.X - mapCorner.X) / (mapSize.X * zoom);
            viewY = y - (at.Y - mapCorner.Y) / (mapSize.Y * zoom);
            KeepInside();
        }

        // Top and bottom stay inside the picture; left and right wrap. Unzoomed, the map sits as it always has.
        private void KeepInside()
        {
            if (zoomLevel == 0)
            {
                viewX = viewY = 0;
                return;
            }
            viewY = MathHelper.Clamp(viewY, 0, 1 - 1.0 / zoom);
            viewX -= Math.Floor(viewX);
        }

        // Map position (0..1) -> screen pixels, taking the copy of a wrapped X nearest the middle of the view.
        private Vector2 Place(double x, double y)
        {
            double width = 1.0 / zoom, dx = x - (viewX + width * 0.5);
            dx -= Math.Round(dx);
            return mapCorner + new Vector2((float)((dx + width * 0.5) * mapSize.X * zoom), (float)((y - viewY) * mapSize.Y * zoom));
        }

        private Vector2 PlaceMarker(Vector2D p)
        {
            return Place(p.X, MathHelper.Clamp(p.Y, 0, 1));
        }

        private bool OnScreen(Vector2 at, float margin)
        {
            return at.X >= mapCorner.X - margin && at.X <= mapCorner.X + mapSize.X + margin && at.Y >= mapCorner.Y - margin && at.Y <= mapCorner.Y + mapSize.Y + margin;
        }

        private static bool Over(RectangleF box, Vector2 at)
        {
            return at.X >= box.X && at.X <= box.X + box.Width && at.Y >= box.Y && at.Y <= box.Y + box.Height;
        }

        protected override void OnDraw(float alpha)
        {
            namesButton = new RectangleF();
            var view = MyAPIGateway.Session.Camera.ViewportSize;
            float edge = (float)Math.Round(view.Y * 0.012f), line = Math.Max(2f, (float)Math.Round(view.Y * 0.0025f));
            float title = view.Y * 0.045f, rows = view.Y * 0.085f;
            // The two buttons sit at the bottom right beside the legend; on a narrow screen (4:3, 5:4) there is no room beside it,
            // so they get a row of their own under it.
            bool narrow = view.X < view.Y * 1.5f;
            float legend = rows + (narrow ? title * 0.9f : 0);
            float width = Math.Min(view.X * 0.96f - 2 * edge, (view.Y * 0.95f - title - legend - edge) * WarMap.Aspect);
            var size = new Vector2(width, width / WarMap.Aspect);
            // The window: title bar, map and legend inside a steel-edged navy frame.
            var window = new Vector2(size.X + 2 * edge, title + size.Y + legend + edge);
            var frame = (view - window) * 0.5f;
            var corner = frame + new Vector2(edge, title);
            if (corner != mapCorner || size != mapSize)
            {
                mapCorner = corner;
                mapSize = size;
                KeepInside();
            }
            float icon = size.Y * 0.032f;
            float text = 0.55f * view.Y / 1080f / Math.Max(0.01f, MyScreenSpaceText.MeasurePixels(Font, new StringBuilder("Ag"), 1f).Y / 37f);

            Box(Vector2.Zero, view, Color.Black * (0.55f * alpha));
            Box(frame - new Vector2(line * 2), window + new Vector2(line * 4), Ink * alpha);
            Box(frame - new Vector2(line), window + new Vector2(line * 2), Steel * alpha);
            Box(frame, window, Navy * alpha);
            // The name sits in the middle of the title bar with Start Here after it. Where the bar is narrow, both move right of
            // the tabs at the left end.
            measure.Clear().Append("WAR IN THE MEDITERRANEAN");
            float half = MyScreenSpaceText.MeasurePixels(Font, measure, text * 1.6f).X * 0.5f, gap = title * 0.6f;
            float tabsEnd = title * (0.4f + 4 * 2.4f + 3 * 0.25f);
            float nameAt = frame.X + Math.Max(tabsEnd + gap + half, Math.Min(window.X * 0.5f, window.X - title * (0.4f + 2.4f) - gap - half));
            Tabs(frame, nameAt + half + gap, title, line, text, alpha);
            Text("WAR IN THE MEDITERRANEAN", new Vector2(nameAt, frame.Y + title * 0.5f), text * 1.6f, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            if (tab == 1)
            {
                button = new RectangleF();
                ContractsPanel.Shared.Draw(new RectangleF(corner.X, corner.Y, size.X, size.Y + legend), text * 1.1f, alpha);
                return;
            }
            if (tab == 2)
            {
                button = new RectangleF();
                WarScorePanel.Shared.Draw(new RectangleF(corner.X, corner.Y, size.X, size.Y + legend), text * 1.1f, alpha);
                return;
            }
            if (tab == 3)
            {
                button = new RectangleF();
                SettingsPanel.Shared.Draw(new RectangleF(corner.X, corner.Y, size.X, size.Y + legend), text * 1.1f, alpha);
                return;
            }
            if (tab == 4)
            {
                button = new RectangleF();
                TextPanel.StartHere.Draw(new RectangleF(corner.X, corner.Y, size.X, size.Y + legend), text * 1.1f, alpha);
                return;
            }
            Box(corner - new Vector2(line), size + new Vector2(line * 2), Steel * alpha);
            WarPlanet.Look(false);
            if (!WarPlanet.Here)
            {
                button = new RectangleF();
                Box(corner, size, Ink * alpha);
                Text(WarPlanet.Missing, corner + size * 0.5f, text * 1.2f, Dim * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
                CloseHint(WarMap.KeyName() + " or Esc closes the window", corner + new Vector2(0, size.Y + line), new Vector2(size.X, rows - line), icon, text, alpha);
                return;
            }
            Buttons(corner + new Vector2(size.X, size.Y), rows, edge, narrow, title, line, text, alpha);
            Legend(corner + new Vector2(0, size.Y + line), new Vector2(size.X - (narrow ? 0 : title * ButtonWidth), rows - line), icon, text, alpha);
            var clip = new Rectangle((int)Math.Round(corner.X), (int)Math.Round(corner.Y), (int)Math.Round(size.X), (int)Math.Round(size.Y));
            using (MyScreenSpace.UsingScissorRectanglePixels(clip))
            {
                DrawMap(corner, size, icon, text, alpha);
                HoverNames(corner, size, icon, text, alpha);
            }
        }

        // Everything inside the map's rectangle, clipped to it.
        private void DrawMap(Vector2 corner, Vector2 size, float icon, float text, float alpha)
        {
            hidden.Clear();
            hiddenAt.Clear();
            MapTiles(alpha);
            if (WarMap.TerritoriesOn && Encounters.Linked && WarPlanet.AtOrigin)
                Territories(size, alpha);

            var player = MyAPIGateway.Session.Player;
            var controlled = player != null ? player.Controller.ControlledEntity : null;
            var body = controlled != null ? controlled.Entity : null;
            // On another planet the player has no place on this map.
            if (body != null && !WarPlanet.Holds(body.GetPosition()))
                body = null;
            var pos = body != null ? body.GetPosition() : Vector3D.Zero;
            var here = body != null ? WarMap.Project(pos) : Vector2D.Zero;
            var mine = PlaceMarker(here);

            Begin();
            int under = -1;
            if (body != null)
            {
                under = WarMap.CoreUnder(WarMap.Markers, pos, mine, PlaceMarker, icon);
                // Names keep clear of the player's arrow. Icons don't: moved aside, they showed the player kilometres off when zoomed out.
                taken.Add(new RectangleF(mine.X - icon * 0.4f, mine.Y - icon * 0.4f, icon * 0.8f, icon * 0.8f));
            }
            for (int i = 0; i < WarMap.Markers.Count; i++)
            {
                var m = WarMap.Markers[i];
                if (m.Kind == "Player")
                    continue;
                if (i == under)
                {
                    shown.Add(m);
                    spots.Add(mine);
                    continue;
                }
                if (!WarPlanet.Shows(m))
                    continue;
                var at = PlaceMarker(WarMap.Project(new Vector3D(m.X, m.Y, m.Z)));
                if (OnScreen(at, icon * 4))
                    Icon(m, at, icon, alpha);
            }
            foreach (var m in WarMap.Markers)
            {
                var world = new Vector3D(m.X, m.Y, m.Z);
                if (m.Kind != "Player" || !WarPlanet.Holds(world))
                    continue;
                var from = WarMap.Project(world);
                var at = PlaceMarker(from);
                if (OnScreen(at, icon * 4))
                    Arrow(m, at, WarMap.Heading(from, WarMap.Project(new Vector3D(m.AheadX, m.AheadY, m.AheadZ)), size), icon, alpha);
            }
            Names(named, icon, text, alpha, p => MapGround.Light(viewX + (p.X - mapCorner.X) / (mapSize.X * zoom), viewY + (p.Y - mapCorner.Y) / (mapSize.Y * zoom)));
            if (body == null)
                return;

            var ahead = pos + body.WorldMatrix.Forward * 100;
            var next = WarMap.Project(ahead);
            float turn = WarMap.Heading(here, next, size);
            Sprite(PlayerTexture, mine, new Vector2(icon * 0.7f, icon), Crimson * alpha, turn);

            bool north;
            if (WarMap.BeyondEdge(pos, out north))
                PoleInset(north, here.X < 0.5, corner, size, pos, ahead, icon, text, alpha);
        }

        // The map picture as tiles of its texture; tile edges are rounded to whole pixels from the same numbers on both sides,
        // so tiles meet without gaps.
        private void MapTiles(float alpha)
        {
            var texture = MyScreenSpaceSprite.GetTextureSize(MapTexture);
            int tw = texture.X > 0 ? (int)texture.X / TilesX : 256, th = texture.Y > 0 ? (int)texture.Y / TilesY : 256;
            var tile = new Vector2(mapSize.X * zoom / TilesX, mapSize.Y * zoom / TilesY);
            for (int i = 0; i < TilesX; i++)
            {
                var left = Place((i + 0.5) / TilesX, 0).X - tile.X * 0.5f;
                if (left > mapCorner.X + mapSize.X || left + tile.X < mapCorner.X)
                    continue;
                int x0 = (int)Math.Round(left), x1 = (int)Math.Round(left + tile.X);
                for (int j = 0; j < TilesY; j++)
                {
                    float top = Place(0, (double)j / TilesY).Y;
                    if (top > mapCorner.Y + mapSize.Y || top + tile.Y < mapCorner.Y)
                        continue;
                    int y0 = (int)Math.Round(top), y1 = (int)Math.Round(top + tile.Y);
                    MyScreenSpaceSprite.DrawPixels(MapTexture, new Rectangle(x0, y0, x1 - x0, y1 - y0), new Rectangle(i * tw, j * th, tw, th), Color.White * alpha);
                }
            }
        }

        // The tabs in the title bar: Map, Contracts, War Score and Settings at its left end, Start Here at startHere (pixels),
        // after the name; the open one is lit.
        private void Tabs(Vector2 frame, float startHere, float title, float line, float text, float alpha)
        {
            var names = new[] { "Map", "Contracts", "War Score", "Settings", "Start Here" };
            var size = new Vector2(title * 2.4f, title * 0.7f);
            for (int i = 0; i < names.Length; i++)
            {
                var at = new Vector2(i == 4 ? startHere : frame.X + title * 0.4f + i * (size.X + title * 0.25f), frame.Y + (title - size.Y) * 0.5f);
                tabRects[i] = new RectangleF(at.X, at.Y, size.X, size.Y);
                Box(at - new Vector2(line), size + new Vector2(line * 2), Steel * alpha);
                Box(at, size, (i == tab ? Pine : Ink) * alpha);
                Text(names[i], at + size * 0.5f, text * 1.1f, (i == tab ? Salt : Dim) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            }
        }

        private const float ButtonWidth = 3.6f, ButtonHeight = 0.7f;   // in title bar heights

        // Core names and, with the Encounters mod, Territories, below the map's bottom right corner: stacked beside the
        // legend, or side by side in their own row on a narrow screen.
        private void Buttons(Vector2 mapEnd, float rows, float edge, bool narrow, float title, float line, float text, float alpha)
        {
            float step = title * (ButtonHeight + 0.12f), count = Encounters.Linked ? 2 : 1;
            var at = narrow
                ? new Vector2(mapEnd.X - title * ButtonWidth, mapEnd.Y + rows + title * (0.9f - ButtonHeight) * 0.5f)
                : new Vector2(mapEnd.X - title * ButtonWidth, mapEnd.Y + (rows + edge - count * step + title * 0.12f) * 0.5f);
            var next = narrow ? new Vector2(-title * (ButtonWidth + 0.25f), 0) : new Vector2(0, step);
            var names = "Core names: " + (WarMap.CoreNamesOn ? "on" : "off") + (WarMap.Key == MyKeys.N ? "" : " (N)");
            var territories = "Territories: " + (WarMap.TerritoriesOn ? "on" : "off") + " (T)";
            // Side by side, Territories keeps the corner; stacked, it is the lower one.
            button = new RectangleF();
            if (Encounters.Linked)
                button = Button(narrow ? at : at + next, title, line, territories, WarMap.TerritoriesOn, text, alpha);
            namesButton = Button(narrow && Encounters.Linked ? at + next : at, title, line, names, WarMap.CoreNamesOn, text, alpha);
        }

        // A steel-edged box, lit while what it names is shown.
        private RectangleF Button(Vector2 at, float title, float line, string words, bool lit, float text, float alpha)
        {
            var size = new Vector2(title * ButtonWidth, title * ButtonHeight);
            Box(at - new Vector2(line), size + new Vector2(line * 2), Steel * alpha);
            Box(at, size, (lit ? Pine : Ink) * alpha);
            Text(words, at + size * 0.5f, text, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            return new RectangleF(at.X, at.Y, size.X, size.Y);
        }

        // Territories: tint and hatching inside, then a halo, an outline and a solid band along the outer edge of each side's merged zones.
        // Line widths stay the same on screen at every zoom.
        private void Territories(Vector2 size, float alpha)
        {
            var overlay = WarMap.Overlay;
            overlay.Update(WarMap.Zones, zoom, WarMap.SpainMask);
            var look = TerritoryLook.Get(WarMap.TerritoryStyle);
            float hairline = Math.Max(1.5f, size.Y * 0.0025f);
            if (look.Fill > 0)
            {
                float row = (float)(overlay.RowHeight * size.Y * zoom);
                foreach (var s in overlay.Fill)
                    Row(s, row, TerritoryLook.Paint(Tint(s.Green), look.Fill * alpha));
            }
            foreach (var s in overlay.Hatch)
                Line(s, hairline, TerritoryLook.Paint(Tint(s.Green), look.Hatch * alpha));
            if (look.Halo > 0)
                foreach (var s in overlay.Bands)
                    Line(s, size.Y * look.Halo, TerritoryLook.Paint(Tint(s.Green), look.HaloAlpha * alpha));
            if (look.Outline > 0)
                foreach (var s in overlay.Bands)
                    Line(s, Math.Max(3f, size.Y * look.Outline), TerritoryLook.Paint(Color.Black, 0.7f * alpha));
            foreach (var s in overlay.Bands)
                Line(s, Math.Max(2f, size.Y * look.Band), TerritoryLook.Paint(Tint(s.Green), alpha));
            SpainTerritory(size, alpha, hairline, look);
        }

        // Neutral Spain in sand: tint, vertical hatching, then the outline of the joined shape (Gibraltar's edge shows as a hole).
        private void SpainTerritory(Vector2 size, float alpha, float hairline, TerritoryLook look)
        {
            if (WarMap.Spain.Count == 0)
                return;
            var spain = WarMap.SpainShape;
            spain.Update(WarMap.Spain, zoom);
            if (look.Fill > 0)
            {
                float row = (float)(spain.RowHeight * size.Y * zoom);
                foreach (var s in spain.Fill)
                    Row(s, row, TerritoryLook.Paint(WarMap.SpainTerritory, look.Fill * alpha));
            }
            foreach (var s in spain.Hatch)
                Line(s, hairline, TerritoryLook.Paint(WarMap.SpainTerritory, look.Hatch * alpha));
            if (look.Halo > 0)
                foreach (var s in spain.Bands)
                    Line(s, size.Y * look.Halo, TerritoryLook.Paint(WarMap.SpainTerritory, look.HaloAlpha * alpha));
            if (look.Outline > 0)
                foreach (var s in spain.Bands)
                    Line(s, Math.Max(3f, size.Y * look.Outline), TerritoryLook.Paint(Color.Black, 0.7f * alpha));
            foreach (var s in spain.Bands)
                Line(s, Math.Max(2f, size.Y * look.Band), TerritoryLook.Paint(WarMap.SpainTerritory, alpha));
        }

        private static Color Tint(bool green)
        {
            return green ? WarMap.GreenTerritory : WarMap.GrayTerritory;
        }

        // A strip's ends on screen; false when it is wholly off the map's rectangle.
        private bool Ends(ZoneStrip s, float margin, out Vector2 a, out Vector2 b)
        {
            a = Place(s.X0, s.Y0);
            b = a + new Vector2(s.X1 - s.X0, s.Y1 - s.Y0) * mapSize * zoom;
            return Math.Max(a.X, b.X) >= mapCorner.X - margin && Math.Min(a.X, b.X) <= mapCorner.X + mapSize.X + margin
                && Math.Max(a.Y, b.Y) >= mapCorner.Y - margin && Math.Min(a.Y, b.Y) <= mapCorner.Y + mapSize.Y + margin;
        }

        // A tint row: a box `height` high centred on the row. Top and bottom are rounded from the row's own edges, so rows meet
        // exactly (no overlap darkening every row, no gaps).
        private void Row(ZoneStrip s, float height, Color color)
        {
            Vector2 a, b;
            if (!Ends(s, height, out a, out b))
                return;
            int x0 = (int)Math.Round(a.X), x1 = (int)Math.Round(b.X), y0 = (int)Math.Round(a.Y - height * 0.5f), y1 = (int)Math.Round(a.Y + height * 0.5f);
            if (x1 > x0 && y1 > y0)
                MyScreenSpaceSprite.DrawPixels(StripTexture, new Rectangle(x0, y0, x1 - x0, y1 - y0), null, color);
        }

        // A line from one end of the strip to the other, half a pixel longer at each end so pieces join (more
        // overlap darkens the see-through outline in dots where pieces meet), with the soft-edged texture.
        // It turns about its own top left corner, put on a whole pixel: the game rounds sprite positions to about a pixel
        // anyway, and this way the rounding only shifts the line instead of also twisting it about a rounded centre.
        private void Line(ZoneStrip s, float width, Color color)
        {
            Vector2 a, b;
            if (!Ends(s, width * 2, out a, out b))
                return;
            var d = b - a;
            float length = d.Length();
            if (length < 0.01f)
                return;
            int w = Math.Max(1, (int)Math.Round(width * TerritoryLook.SoftWidth)), h = (int)Math.Round(length + 1);
            float angle = (float)Math.Atan2(d.X, -d.Y), cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            var centre = (a + b) * 0.5f;
            float hx = w * 0.5f, hy = h * 0.5f;
            var topLeft = centre - new Vector2(hx * cos - hy * sin, hx * sin + hy * cos);
            int x = (int)Math.Round(topLeft.X), y = (int)Math.Round(topLeft.Y);
            MyScreenSpaceSprite.DrawPivoted(LineTexture, new Rectangle(x, y, w, h), null, color, angle, new Vector2(x, y));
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
            {
                if (!WarPlanet.Shows(m) || !WarMap.ProjectPole(new Vector3D(m.X, m.Y, m.Z), north, out p))
                    continue;
                var on = at + new Vector2((float)p.X, (float)p.Y) * box;
                if (m.Kind != "Player")
                    Icon(m, on, icon, alpha);
                else
                    Arrow(m, on, WarMap.ProjectPole(new Vector3D(m.AheadX, m.AheadY, m.AheadZ), north, out n)
                        ? (float)Math.Atan2(n.X - p.X, -(n.Y - p.Y)) : 0, icon, alpha);
            }
            var inset = new RectangleF(at.X, at.Y, box.X, box.Y);
            for (int i = hidden.Count - 1; i >= 0; i--)
                if (Over(inset, hiddenAt[i]))
                {
                    hidden.RemoveAt(i);
                    hiddenAt.RemoveAt(i);
                }
            Names(namedAtPole, icon, text, alpha, null);
            if (!WarMap.ProjectPole(pos, north, out p))
                return;
            float turn = WarMap.ProjectPole(ahead, north, out n) ? (float)Math.Atan2(n.X - p.X, -(n.Y - p.Y)) : 0;
            Sprite(PlayerTexture, at + new Vector2((float)p.X, (float)p.Y) * box, new Vector2(icon * 0.7f, icon), Crimson * alpha, turn);
        }

        private void Begin()
        {
            placed.Clear();
            taken.Clear();
            shown.Clear();
            spots.Clear();
        }

        // A friendly player: the viewer's own arrow, smaller and blue. Never moved aside: it is where the player is.
        private void Arrow(MapMarker m, Vector2 at, float turn, float icon, float alpha)
        {
            // A black edge, to stand out on sea: the same triangle nudged each way.
            float edge = Math.Max(1f, icon * 0.07f);
            foreach (var nudge in new[] { new Vector2(edge, 0), new Vector2(-edge, 0), new Vector2(0, edge), new Vector2(0, -edge) })
                Sprite(PlayerTexture, at + nudge, new Vector2(icon * 0.7f, icon) * 0.6f, Color.Black * alpha, turn);
            Sprite(PlayerTexture, at, new Vector2(icon * 0.7f, icon) * 0.6f, WarMap.ScreenColor("Friend") * alpha, turn);
            taken.Add(new RectangleF(at.X - icon * 0.25f, at.Y - icon * 0.25f, icon * 0.5f, icon * 0.5f));
            shown.Add(m);
            spots.Add(at);
        }

        // All icons first, so that no name is put over one.
        private void Icon(MapMarker m, Vector2 at, float icon, float alpha)
        {
            at = WarMap.PlaceIcon(taken, placed, at, icon);
            shown.Add(m);
            spots.Add(at);
            Sprite(Icon(m.Kind), at, new Vector2(icon), WarMap.ScreenColor(m.Side) * alpha, 0);
        }

        // Names from NameZoomLevel on, plain text, as MapNames chooses them; the rest wait for the mouse (HoverNames).
        private void Names(HashSet<string> kept, float icon, float text, float alpha, Func<Vector2, bool> light)
        {
            labels.Clear();
            for (int i = 0; i < shown.Count; i++)
            {
                var m = shown[i];
                bool off = !WarMap.CoreNamesOn && (m.Side == "Own" || m.Side == "Friend");
                if (off || zoomLevel < NameZoomLevel)
                {
                    hidden.Add(m);
                    hiddenAt.Add(spots[i]);
                    continue;
                }
                measure.Clear().Append(m.Name);
                labels.Add(new MapName { Marker = m, Icon = spots[i], Size = MyScreenSpaceText.MeasurePixels(Font, measure, text) });
            }
            MapNames.Choose(labels, taken, icon, new RectangleF(mapCorner.X, mapCorner.Y, mapSize.X, mapSize.Y), kept, light);
            foreach (var n in labels)
                if (n.Show)
                    MyScreenSpaceText.DrawPixels(Font, n.Marker.Name, n.At, text, WarMap.NameColor(n.Marker.Side, n.OnLight) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP);
                else
                {
                    hidden.Add(n.Marker);
                    hiddenAt.Add(n.Icon);
                }
        }

        // Names not written on the map: those of the icon under the mouse, one under the other with those of any icons stacked
        // with it, drawn last so nothing covers them.
        private void HoverNames(Vector2 corner, Vector2 size, float icon, float text, float alpha)
        {
            var mouse = MyAPIGateway.Input.GetMousePosition();
            if (hidden.Count == 0 || mouse.X < corner.X || mouse.X > corner.X + size.X || mouse.Y < corner.Y || mouse.Y > corner.Y + size.Y)
                return;
            var found = new List<int>();
            for (int i = 0; i < hidden.Count; i++)
                if (Vector2.Distance(hiddenAt[i], mouse) <= icon * 0.75f)
                    found.Add(i);
            if (found.Count == 0)
                return;
            // Icons that lay on top of each other were set side by side, one icon apart.
            for (int k = 0; k < found.Count; k++)
                for (int i = 0; i < hidden.Count; i++)
                    if (!found.Contains(i) && Vector2.Distance(hiddenAt[i], hiddenAt[found[k]]) <= icon * 1.35f)
                        found.Add(i);
            found.Sort();
            // A port and an airfield of one town: its name once.
            for (int k = found.Count - 1; k > 0; k--)
                if (found.GetRange(0, k).Exists(i => hidden[i].Name == hidden[found[k]].Name))
                    found.RemoveAt(k);
            float width = 0, high = 0, top = float.MaxValue, bottom = float.MinValue, x = 0;
            foreach (int i in found)
            {
                measure.Clear().Append(hidden[i].Name);
                var one = MyScreenSpaceText.MeasurePixels(Font, measure, text);
                width = Math.Max(width, one.X);
                high = Math.Max(high, one.Y);
                top = Math.Min(top, hiddenAt[i].Y);
                bottom = Math.Max(bottom, hiddenAt[i].Y);
                x += hiddenAt[i].X / found.Count;
            }
            var panel = new Vector2(width + text * 16, high * found.Count + text * 8);
            // Under the icons, or above them near the map's lower edge; never outside the map.
            float y = bottom + icon * 0.6f;
            if (y + panel.Y > corner.Y + size.Y)
                y = top - icon * 0.6f - panel.Y;
            var at = new Vector2(MathHelper.Clamp(x - panel.X * 0.5f, corner.X, corner.X + size.X - panel.X), y);
            Box(at, panel, Navy * alpha);
            for (int k = 0; k < found.Count; k++)
                Text(hidden[found[k]].Name, at + new Vector2(panel.X * 0.5f, text * 4 + high * k), text, WarMap.NameColor(hidden[found[k]].Side, false) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP);
        }

        // Two rows, each entry as wide as its words. Above: what the icons are. Below: whose colour is whose.
        private void Legend(Vector2 corner, Vector2 size, float icon, float text, float alpha)
        {
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            var white = Color.White * alpha;
            var kinds = new[] { "Port", "Airfield", "Depot", "Installation", "AirCore", "NavalCore", "StaticCore", "GroundCore" };
            var names = new[] { "Port", "Airfield", "Vehicle depot", "Installation near you", "Air core", "Naval core", "Static core", "Ground core" };
            var at = corner + new Vector2(icon, size.Y * 0.28f);
            // Without the Encounters mod only the cores and the player can be on the map.
            for (int i = Encounters.Linked ? 0 : 4; i < kinds.Length; i++)
            {
                Sprite(Icon(kinds[i]), at, new Vector2(icon), white, 0);
                Text(names[i], at + new Vector2(icon * 0.7f, 0), text, white, left);
                at.X += icon * 2.1f + Width(names[i], text);
            }
            Sprite(PlayerTexture, at, new Vector2(icon * 0.7f, icon), Crimson * alpha, 0);
            Text("You", at + new Vector2(icon * 0.7f, 0), text, white, left);

            at = corner + new Vector2(icon, size.Y * 0.74f);
            foreach (var side in Encounters.Linked ? new[] { "Gray", "Green", "" } : new string[0])
                Key(ref at, side == "" ? "Neutral" : side == "Gray" ? "Italy" : "France", WarMap.SideColor(side) * alpha, icon, text);
            if (WarMap.Spain.Count > 0 && WarMap.TerritoriesOn)
                Key(ref at, "Spain (neutral)", WarMap.SpainTerritory * alpha, icon, text);
            Key(ref at, "Your faction", WarMap.ScreenColor("Own") * alpha, icon, text);
            Key(ref at, "Buddy Up allies", WarMap.ScreenColor("Friend") * alpha, icon, text);
            Sprite(PlayerTexture, at, new Vector2(icon * 0.7f, icon) * 0.6f, WarMap.ScreenColor("Friend") * alpha, 0);
            at.X += icon * 0.6f;
            Key(ref at, "Friendly player", white, icon, text);
            CloseHint("Wheel zooms, drag pans. " + WarMap.KeyName() + " or Esc closes the map", corner, size, icon, text, alpha);
        }

        private void Key(ref Vector2 at, string words, Color color, float icon, float text)
        {
            Text(words, at, text, color, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
            at.X += Width(words, text) + icon * 1.4f;
        }

        private float Width(string words, float text)
        {
            measure.Clear().Append(words);
            return MyScreenSpaceText.MeasurePixels(Font, measure, text).X;
        }

        private static void CloseHint(string hint, Vector2 corner, Vector2 size, float icon, float text, float alpha)
        {
            Text(hint, corner + new Vector2(size.X - icon, size.Y * 0.74f), text, Color.White * alpha * 0.7f, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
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
