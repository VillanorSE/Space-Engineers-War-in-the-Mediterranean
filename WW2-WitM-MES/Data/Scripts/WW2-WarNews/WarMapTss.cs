using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // "War Map" LCD script (#94): the map with the sites, the viewer's faction's static and naval cores and this screen's
    // own position. Each client draws it; the server only answers one small request a minute from clients drawing one
    // (WarMap.AskForLcd). No installations. Textures: LCDTextures-Map.sbc.
    [MyTextSurfaceScript("WW2WitM_Map", "War Map")]
    public class WarMapTss : MyTSSCommon
    {
        private const string Font = "White";

        private readonly IMyTerminalBlock terminalBlock;
        private readonly List<Vector2> placed = new List<Vector2>();
        private readonly List<RectangleF> taken = new List<RectangleF>();
        private readonly List<Vector2> spots = new List<Vector2>();
        private readonly StringBuilder measure = new StringBuilder();

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update100; } }

        public WarMapTss(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size)
        {
            terminalBlock = (IMyTerminalBlock)block;
            terminalBlock.OnMarkForClose += BlockMarkedForClose;
        }

        public override void Dispose()
        {
            base.Dispose();
            terminalBlock.OnMarkForClose -= BlockMarkedForClose;
        }

        private void BlockMarkedForClose(IMyEntity ent)
        {
            Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();
                if (MyAPIGateway.Utilities.IsDedicated)
                    return;
                WarMap.AskForLcd();
                Draw();
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Map LCD: " + e);
            }
        }

        private void Draw()
        {
            var screen = Surface.SurfaceSize;
            var middle = Surface.TextureSize * 0.5f;
            float width = Math.Min(screen.X, screen.Y * WarMap.Aspect);
            var size = new Vector2(width, width / WarMap.Aspect);
            var corner = middle - size * 0.5f;
            float icon = Math.Max(8f, size.Y * 0.045f);
            float text = MathHelper.Clamp(size.X / 1024f * 0.55f, 0.35f, 1.2f);
            // Names would only clutter a small screen.
            bool names = size.X >= 400;

            using (var frame = Surface.DrawFrame())
            {
                Sprite(frame, "WitM_LcdMap", middle, size, Color.White, 0);
                Territories(frame, corner, size);
                placed.Clear();
                taken.Clear();
                spots.Clear();
                var markers = WarMap.LcdMarkers;
                // Where this screen is.
                var position = ((IMyCubeBlock)Block).GetPosition();
                var here = WarMap.Project(position);
                var dot = corner + new Vector2((float)here.X, (float)MathHelper.Clamp(here.Y, 0, 1)) * size;
                int under = WarMap.CoreUnder(markers, position, dot, corner, size, icon);
                WarMap.PlaceIcon(taken, placed, dot, icon);
                for (int i = 0; i < markers.Count; i++)
                {
                    var m = markers[i];
                    if (i == under)
                    {
                        spots.Add(dot);
                        continue;
                    }
                    var p = WarMap.Project(new Vector3D(m.X, m.Y, m.Z));
                    var at = WarMap.PlaceIcon(taken, placed, corner + new Vector2((float)p.X, (float)MathHelper.Clamp(p.Y, 0, 1)) * size, icon);
                    spots.Add(at);
                    Sprite(frame, "WitM_LcdMap" + m.Kind, at, new Vector2(icon), WarMap.SideColor(m.Side), 0);
                }
                for (int i = 0; names && i < markers.Count; i++)
                {
                    var m = markers[i];
                    bool said = false;
                    for (int j = 0; j < i && !said; j++)
                        said = markers[j].Name == m.Name && Vector2.Distance(spots[j], spots[i]) < icon * 3;
                    if (said)
                        continue;
                    measure.Clear().Append(m.Name);
                    var at = WarMap.PlaceName(taken, spots[i], icon, Surface.MeasureStringInPixels(measure, Font, text));
                    Text(frame, m.Name, at, text, m.Side == "Own" ? WarMap.SideColor(m.Side) : Color.White);
                }

                Sprite(frame, "Circle", dot, new Vector2(icon * 0.75f), Color.Black, 0);
                Sprite(frame, "Circle", dot, new Vector2(icon * 0.5f), Color.Yellow, 0);
            }
        }

        // Territory hatching and edge bands (the same pieces as the full-screen map, see WarMapZones.cs).
        private static void Territories(MySpriteDrawFrame frame, Vector2 corner, Vector2 size)
        {
            WarMap.LcdOverlay.Update(WarMap.LcdZones);
            float hairline = Math.Max(1.5f, size.Y * 0.0025f), band = Math.Max(2.5f, size.Y * 0.007f);
            foreach (var s in WarMap.LcdOverlay.Hatch)
                Strip(frame, s, corner, size, hairline, (s.Green ? WarMap.GreenTerritory : WarMap.SideColor("Gray")) * 0.8f);
            foreach (var s in WarMap.LcdOverlay.Bands)
                Strip(frame, s, corner, size, band, s.Green ? WarMap.GreenTerritory : WarMap.SideColor("Gray"));
        }

        private static void Strip(MySpriteDrawFrame frame, ZoneStrip s, Vector2 corner, Vector2 size, float width, Color color)
        {
            var a = corner + new Vector2(s.X0, s.Y0) * size;
            var b = corner + new Vector2(s.X1, s.Y1) * size;
            var d = b - a;
            Sprite(frame, "SquareSimple", (a + b) * 0.5f, new Vector2(width, d.Length() + width * 0.5f), color, (float)Math.Atan2(d.X, -d.Y));
        }

        private static void Sprite(MySpriteDrawFrame frame, string texture, Vector2 centre, Vector2 size, Color color, float rotation)
        {
            var sprite = new MySprite(SpriteType.TEXTURE, texture, centre, size, color);
            sprite.RotationOrScale = rotation;
            frame.Add(sprite);
        }

        private static void Text(MySpriteDrawFrame frame, string text, Vector2 position, float scale, Color color)
        {
            var shadow = MySprite.CreateText(text, Font, Color.Black, scale, TextAlignment.CENTER);
            shadow.Position = position + new Vector2(1.5f, 1.5f);
            frame.Add(shadow);
            var sprite = MySprite.CreateText(text, Font, color, scale, TextAlignment.CENTER);
            sprite.Position = position;
            frame.Add(sprite);
        }
    }
}
