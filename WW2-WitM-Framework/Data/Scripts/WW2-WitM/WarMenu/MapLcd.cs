using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRageMath;
using IMyCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace WW2WitM.WarMenu
{
    // Draws the "War Map" LCD (#94): the map with the sites, the territories, the ship cores and friendly players this player
    // may see (the same as the Map tab, CoreMap.cs) and this screen's own position. The LCD app itself stays in the Encounters
    // mod (WarMapTss.cs), which hands over the screen to draw on, so one mod alone registers the app whichever versions are
    // loaded. Each client draws it, only while near it. No installations. Textures: LCDTextures_WarMenu.sbc.
    // Lines in the block's custom data, for every map screen of that block:
    //   territories=off    no territories
    //   corenames=off      no names on your faction's and your allies' icons and arrows
    //   zoom=3             1 (the whole map) to 6, centred on the screen: a moving map in a plane or ship
    public static class MapLcd
    {
        private const string Font = "White";
        private const float MaxZoom = 6;

        // The world is closing.
        public static void Reset()
        {
            named.Clear();
            zoomed.Clear();
            zoomedSpain.Clear();
        }

        private static readonly List<Vector2> placed = new List<Vector2>();
        private static readonly List<RectangleF> taken = new List<RectangleF>();
        private static readonly List<Vector2> spots = new List<Vector2>();
        private static readonly List<MapMarker> shown = new List<MapMarker>();
        private static readonly List<MapName> labels = new List<MapName>();
        // The names each screen wrote last time (see MapNames).
        private static readonly Dictionary<string, HashSet<string>> named = new Dictionary<string, HashSet<string>>();
        private static readonly StringBuilder measure = new StringBuilder();
        // Zoomed territory drawings by zoom (steps of a quarter, so at most 20 of each).
        private static readonly Dictionary<float, ZoneOverlay> zoomed = new Dictionary<float, ZoneOverlay>();
        private static readonly Dictionary<float, SpainOverlay> zoomedSpain = new Dictionary<float, SpainOverlay>();

        // The part of the map a screen shows, set for each screen before drawing it: the zoom, the screen rectangle the map
        // fills, the whole map's size in pixels and the map position (0..1) at the rectangle's top left.
        private static float zoom;
        private static Vector2 corner, size, map;
        private static Vector2D start;

        // Draws the map on this screen; surface and block as the LCD script has them.
        public static void Draw(IMyTextSurface Surface, IMyCubeBlock block)
        {
            WarPlanet.Look(false);
            if (!WarPlanet.Here)
            {
                using (var frame = Surface.DrawFrame())
                    Text(frame, "No map: the WitM planet is not in this world.", Surface.TextureSize * 0.5f, MathHelper.Clamp(Surface.SurfaceSize.X / 1024f * 0.9f, 0.35f, 1.2f), Color.White);
                return;
            }
            WarMap.AskForLcd();
            CoreMap.AskForLcd();
            var terminal = block as Sandbox.ModAPI.IMyTerminalBlock;
            var data = terminal == null ? "" : terminal.CustomData;
            // Where this screen is.
            var position = block.GetPosition();
            var here = WarMap.Project(position);
            here.Y = MathHelper.Clamp(here.Y, 0, 1);
            bool onMap = WarPlanet.Holds(position);

            var screen = Surface.SurfaceSize;
            var middle = Surface.TextureSize * 0.5f;
            float width = Math.Min(screen.X, screen.Y * WarMap.Aspect);
            zoom = onMap ? Zoom(data) : 1;
            map = new Vector2(width, width / WarMap.Aspect) * zoom;
            // Unzoomed, the whole map; zoomed, it fills as much of the screen as it can.
            size = new Vector2(Math.Min(screen.X, map.X), Math.Min(screen.Y, map.Y));
            corner = middle - size * 0.5f;
            // The screen in the middle; left and right wrap around the planet, top and bottom stop at the picture's edge.
            start = zoom > 1 ? new Vector2D(here.X - size.X / map.X * 0.5, MathHelper.Clamp(here.Y - size.Y / map.Y * 0.5, 0, 1 - size.Y / map.Y)) : Vector2D.Zero;

            float icon = Math.Max(8f, size.Y * 0.045f);
            float text = MathHelper.Clamp(size.X / 1024f * 0.55f, 0.35f, 1.2f);
            // Names would only clutter a small screen.
            bool names = size.X >= 400;
            bool coreNames = data.IndexOf("corenames=off", StringComparison.OrdinalIgnoreCase) < 0;

            using (var frame = Surface.DrawFrame())
            {
                if (zoom > 1)
                    frame.Add(MySprite.CreateClipRect(new Rectangle((int)Math.Round(corner.X), (int)Math.Round(corner.Y), (int)Math.Round(size.X), (int)Math.Round(size.Y))));
                for (int copy = -1; copy <= 1; copy++)
                {
                    float left = corner.X + (float)(copy - start.X) * map.X;
                    if (left < corner.X + size.X - 0.5f && left + map.X > corner.X + 0.5f)
                        Sprite(frame, "WitM_LcdMap", new Vector2(left + map.X * 0.5f, corner.Y - (float)start.Y * map.Y + map.Y * 0.5f), map, Color.White, 0);
                }
                Territories(frame, data);
                placed.Clear();
                taken.Clear();
                spots.Clear();
                shown.Clear();
                var markers = new List<MapMarker>(WarMap.LcdMarkers);
                CoreMap.MergeLcd(markers);
                OwnCraft(markers, block, position);
                var dot = Place(here.X, here.Y);
                var cores = markers.FindAll(m => m.Kind != "Player" && WarPlanet.Shows(m));
                int under = onMap ? WarMap.CoreUnder(cores, position, dot, p => Place(p.X, MathHelper.Clamp(p.Y, 0, 1)), icon) : -1;
                if (onMap)
                    taken.Add(new RectangleF(dot.X - icon * 0.4f, dot.Y - icon * 0.4f, icon * 0.8f, icon * 0.8f));
                for (int i = 0; i < cores.Count; i++)
                {
                    var m = cores[i];
                    if (i == under)
                    {
                        shown.Add(m);
                        spots.Add(dot);
                        continue;
                    }
                    var p = WarMap.Project(new Vector3D(m.X, m.Y, m.Z));
                    var at = Place(p.X, MathHelper.Clamp(p.Y, 0, 1));
                    if (!OnScreen(at, icon))
                        continue;
                    at = WarMap.PlaceIcon(taken, placed, at, icon);
                    shown.Add(m);
                    spots.Add(at);
                    Sprite(frame, "WitM_LcdMap" + m.Kind, at, new Vector2(icon), WarMap.ScreenColor(m.Side), 0);
                }
                foreach (var m in markers)
                {
                    var world = new Vector3D(m.X, m.Y, m.Z);
                    if (m.Kind != "Player" || !WarPlanet.Holds(world))
                        continue;
                    var from = WarMap.Project(world);
                    var at = Place(from.X, MathHelper.Clamp(from.Y, 0, 1));
                    if (!OnScreen(at, icon))
                        continue;
                    Arrow(frame, at, WarMap.Heading(from, WarMap.Project(new Vector3D(m.AheadX, m.AheadY, m.AheadZ)), map), icon);
                    shown.Add(m);
                    spots.Add(at);
                }
                if (names)
                {
                    labels.Clear();
                    for (int i = 0; i < shown.Count; i++)
                    {
                        var m = shown[i];
                        if (!coreNames && (m.Side == "Own" || m.Side == "Friend"))
                            continue;
                        measure.Clear().Append(m.Name);
                        labels.Add(new MapName { Marker = m, Icon = spots[i], Size = Surface.MeasureStringInPixels(measure, Font, text) });
                    }
                    var screenKey = block.EntityId + ":" + Surface.Name;
                    HashSet<string> kept;
                    if (!named.TryGetValue(screenKey, out kept))
                        named[screenKey] = kept = new HashSet<string>();
                    MapNames.Choose(labels, taken, icon, new RectangleF(corner.X, corner.Y, size.X, size.Y), kept,
                        p => MapGround.Light(start.X + (p.X - corner.X) / map.X, start.Y + (p.Y - corner.Y) / map.Y));
                    foreach (var n in labels)
                        if (n.Show)
                            Text(frame, n.Marker.Name, n.At, text, WarMap.NameColor(n.Marker.Side, n.OnLight));
                }

                if (onMap)
                {
                    Sprite(frame, "Circle", dot, new Vector2(icon * 0.75f), Color.Black, 0);
                    Sprite(frame, "Circle", dot, new Vector2(icon * 0.5f), new Color(204, 54, 41), 0);
                }
                if (zoom > 1)
                    frame.Add(MySprite.CreateClearClipRect());
            }
        }

        // The "zoom=" line of the custom data: 1 to MaxZoom in steps of a quarter. Anything else is 1.
        private static float Zoom(string data)
        {
            foreach (var line in data.Split('\n'))
            {
                var parts = line.Split('=');
                if (parts.Length != 2 || !parts[0].Trim().Equals("zoom", StringComparison.OrdinalIgnoreCase))
                    continue;
                float value;
                if (!float.TryParse(parts[1].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !(value > 1))
                    return 1;
                return (float)Math.Round(Math.Min(value, MaxZoom) * 4) / 4;
            }
            return 1;
        }

        // Map position (0..1) -> screen pixels; zoomed, the copy of a wrapped X nearest the middle of the view.
        private static Vector2 Place(double x, double y)
        {
            return corner + new Vector2((float)(x - Wrap(x) - start.X) * map.X, (float)(y - start.Y) * map.Y);
        }

        // Whole planets to take off x so that it is the copy nearest the middle of the view.
        private static double Wrap(double x)
        {
            return zoom > 1 ? Math.Round(x - (start.X + size.X / map.X * 0.5)) : 0;
        }

        private static bool OnScreen(Vector2 at, float margin)
        {
            return at.X >= corner.X - margin && at.X <= corner.X + size.X + margin && at.Y >= corner.Y - margin && at.Y <= corner.Y + size.Y + margin;
        }

        // The craft the screen is on moves between the server's answers: its icon goes where the screen is now.
        private static void OwnCraft(List<MapMarker> markers, IMyCubeBlock block, Vector3D position)
        {
            var own = ((VRage.Game.ModAPI.IMyCubeBlock)block).CubeGrid;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                if (m.Grid == 0)
                    continue;
                var grid = MyAPIGateway.Entities.GetEntityById(m.Grid) as VRage.Game.ModAPI.IMyCubeGrid;
                if (grid == null || (grid != own && !MyAPIGateway.GridGroups.HasConnection(grid, own, GridLinkTypeEnum.Mechanical)))
                    continue;
                // A copy: the received marker stays as the server sent it.
                markers[i] = new MapMarker { Name = m.Name, Kind = m.Kind, Side = m.Side, Grid = m.Grid, X = position.X, Y = position.Y, Z = position.Z };
            }
        }

        // A friendly player: a blue arrow with a black edge, at least big enough to read on a cockpit screen.
        private static void Arrow(MySpriteDrawFrame frame, Vector2 at, float turn, float icon)
        {
            float high = Math.Max(9f, icon * 0.6f), edge = Math.Max(1f, icon * 0.07f);
            var arrow = new Vector2(high * 0.7f, high);
            Sprite(frame, "Triangle", at + new Vector2(edge, 0), arrow, Color.Black, turn);
            Sprite(frame, "Triangle", at + new Vector2(-edge, 0), arrow, Color.Black, turn);
            Sprite(frame, "Triangle", at + new Vector2(0, edge), arrow, Color.Black, turn);
            Sprite(frame, "Triangle", at + new Vector2(0, -edge), arrow, Color.Black, turn);
            Sprite(frame, "Triangle", at, arrow, WarMap.ScreenColor("Friend"), turn);
            taken.Add(new RectangleF(at.X - high * 0.4f, at.Y - high * 0.4f, high * 0.8f, high * 0.8f));
        }

        // Territory tint, hatching and edge bands (the same pieces and looks as the full-screen map, see WarMapZones.cs). An LCD can't be
        // clicked, so a line "territories=off" in its custom data hides them on that screen.
        private static void Territories(MySpriteDrawFrame frame, string data)
        {
            if (!WarMap.TerritoriesOn || !WarPlanet.AtOrigin || data.IndexOf("territories=off", StringComparison.OrdinalIgnoreCase) >= 0)
                return;
            var overlay = WarMap.LcdOverlay;
            if (zoom > 1 && !zoomed.TryGetValue(zoom, out overlay))
                zoomed[zoom] = overlay = new ZoneOverlay(0.02, 0.025, 0.006);
            overlay.Update(WarMap.LcdZones, zoom, WarMap.SpainMask);
            var look = TerritoryLook.Get(WarMap.TerritoryStyle);
            // Line widths stay the same on screen at every zoom.
            float high = map.Y / zoom, hairline = Math.Max(1.5f, high * 0.0025f);
            if (look.Fill > 0)
            {
                float row = (float)(overlay.RowHeight * map.Y);
                foreach (var s in overlay.Fill)
                    Row(frame, s, row, TerritoryLook.Paint(Tint(s.Green), look.Fill));
            }
            foreach (var s in overlay.Hatch)
                Line(frame, s, hairline, TerritoryLook.Paint(Tint(s.Green), look.Hatch));
            if (look.Halo > 0)
                foreach (var s in overlay.Bands)
                    Line(frame, s, high * look.Halo, TerritoryLook.Paint(Tint(s.Green), look.HaloAlpha));
            if (look.Outline > 0)
                foreach (var s in overlay.Bands)
                    Line(frame, s, Math.Max(3f, high * look.Outline), TerritoryLook.Paint(Color.Black, 0.7f));
            foreach (var s in overlay.Bands)
                Line(frame, s, Math.Max(2f, high * look.Band), Tint(s.Green));
            if (WarMap.Spain.Count == 0)
                return;
            var spain = WarMap.LcdSpainShape;
            if (zoom > 1 && !zoomedSpain.TryGetValue(zoom, out spain))
                zoomedSpain[zoom] = spain = new SpainOverlay(0.02, 0.025, 0.006);
            spain.Update(WarMap.Spain, zoom);
            if (look.Fill > 0)
            {
                float row = (float)(spain.RowHeight * map.Y);
                foreach (var s in spain.Fill)
                    Row(frame, s, row, TerritoryLook.Paint(WarMap.SpainTerritory, look.Fill));
            }
            foreach (var s in spain.Hatch)
                Line(frame, s, hairline, TerritoryLook.Paint(WarMap.SpainTerritory, look.Hatch));
            if (look.Halo > 0)
                foreach (var s in spain.Bands)
                    Line(frame, s, high * look.Halo, TerritoryLook.Paint(WarMap.SpainTerritory, look.HaloAlpha));
            if (look.Outline > 0)
                foreach (var s in spain.Bands)
                    Line(frame, s, Math.Max(3f, high * look.Outline), TerritoryLook.Paint(Color.Black, 0.7f));
            foreach (var s in spain.Bands)
                Line(frame, s, Math.Max(2f, high * look.Band), WarMap.SpainTerritory);
        }

        private static Color Tint(bool green)
        {
            return green ? WarMap.GreenTerritory : WarMap.GrayTerritory;
        }

        // A strip's ends on screen; false when zoomed and it is wholly outside the view (left out, to spare the screen).
        private static bool Ends(ZoneStrip s, float margin, out Vector2 a, out Vector2 b)
        {
            var shift = new Vector2((float)(Wrap((s.X0 + s.X1) * 0.5) + start.X), (float)start.Y);
            a = corner + (new Vector2(s.X0, s.Y0) - shift) * map;
            b = corner + (new Vector2(s.X1, s.Y1) - shift) * map;
            return zoom <= 1 || (Math.Max(a.X, b.X) >= corner.X - margin && Math.Min(a.X, b.X) <= corner.X + size.X + margin
                && Math.Max(a.Y, b.Y) >= corner.Y - margin && Math.Min(a.Y, b.Y) <= corner.Y + size.Y + margin);
        }

        // A tint row exactly one row high, so rows meet without overlapping.
        private static void Row(MySpriteDrawFrame frame, ZoneStrip s, float height, Color color)
        {
            Vector2 a, b;
            if (Ends(s, height, out a, out b))
                Sprite(frame, TerritoryLook.LcdTexture, (a + b) * 0.5f, new Vector2(b.X - a.X, height), color, 0);
        }

        // A soft-edged line between the strip's ends, half a pixel longer at each end so pieces join.
        private static void Line(MySpriteDrawFrame frame, ZoneStrip s, float width, Color color)
        {
            Vector2 a, b;
            if (!Ends(s, width * 2, out a, out b))
                return;
            var d = b - a;
            Sprite(frame, TerritoryLook.LcdLine, (a + b) * 0.5f, new Vector2(width * TerritoryLook.SoftWidth, d.Length() + 1), color, (float)Math.Atan2(d.X, -d.Y));
        }

        private static void Sprite(MySpriteDrawFrame frame, string texture, Vector2 centre, Vector2 size, Color color, float rotation)
        {
            var sprite = new MySprite(SpriteType.TEXTURE, texture, centre, size, color);
            sprite.RotationOrScale = rotation;
            frame.Add(sprite);
        }

        private static void Text(MySpriteDrawFrame frame, string text, Vector2 position, float scale, Color color)
        {
            var sprite = MySprite.CreateText(text, Font, color, scale, TextAlignment.CENTER);
            sprite.Position = position;
            frame.Add(sprite);
        }
    }
}
