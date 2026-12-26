using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // A tab of plain text with a Close button: Start Here, and the one line of a tab that needs the Encounters mod.
    // Start Here with the Encounters mod: how to join the war, and that mod opens the tab by itself once (HowToBegin.cs
    // there). Without it: what the player can do in this world.
    public class TextPanel
    {
        public static readonly TextPanel StartHere = new TextPanel(null);

        // The text of a tab that has nothing to show in this world; null for Start Here.
        private readonly string[] fixedText;

        public TextPanel(string text)
        {
            fixedText = text == null ? null : new[] { text };
        }

        private const string Font = "White";
        private static readonly MyStringId BoxTexture = MyStringId.GetOrCompute("SquareFullColor");
        // Brand guide v1, as the other tabs: Gunmetal, Hull Ink, Field Gray, Salt White, Forest Drab, Pine.
        private static readonly Color Gunmetal = new Color(38, 45, 43), Ink = new Color(20, 24, 26), Edge = new Color(94, 102, 96),
            Salt = new Color(244, 241, 234), Forest = new Color(46, 58, 47), Pine = new Color(47, 93, 58);

        private class Line
        {
            public string Text;
            public bool Heading;
        }

        private readonly List<Line> lines = new List<Line>();
        private readonly StringBuilder measure = new StringBuilder();
        private float wrapWidth, wrapScale;
        private string wrapKey = "";
        private RectangleF closeRect;

        // The whole player text. A line that starts with "#" is a heading.
        public static string[] Content(string key)
        {
            if (!Encounters.Linked)
                return new[]
                {
                    "This world has no war. The Encounters mod (WW2-WitM-MES) brings the two sides, the contracts, and the enemy, and it is not loaded here.",
                    "#What you can do",
                    "Build and test your ships, planes, and vehicles.",
                    "The Settings tab changes how planes and ships answer your keys and mouse.",
                    WarPlanet.Here ? "The Map tab shows the Mediterranean, where you are, and your faction's naval and static cores."
                        : "The Map tab stays empty until the world has the WitM planet (WW2-WitM-Planet).",
                    "#Join the war",
                    "Play in a world that has WW2-WitM-MES. This tab then tells you how to pick a side and find work.",
                    "#Read this again",
                    "Press " + key + " and click Start Here.",
                    "#Recommended plugins (optional)",
                    "These run on your own PC through Pulsar, a free plugin loader for Space Engineers.",
                    "Rover Camera: made by Mike Dude and a significant improvement for the third-person camera.",
                    "Zoom: hold Caps Lock and scroll to look closer at distant ships and planes.",
                    "Respawn Screen Improvements: search and sort your spawn points.",
                    "Multigrid Projector: build blueprints that have turrets and wheels.",
                    "Bugfixes: fixes a memory leak; use it with Multigrid Projector.",
                };
            return new[]
            {
                "Italy (GRAY) and France (GREEN) are at war. Three steps put you in it.",
                "#1. Make a faction",
                "Press K, open the Factions tab, and click Create. You need a faction even if you play alone.",
                "To play with friends, join their faction instead. You then fight for the side it has chosen.",
                "#2. Pick a side",
                "Press Enter and type /alliance GRAY for Italy or /alliance GREEN for France.",
                "Your side becomes your friend and the other side your enemy. Until you pick, both sides treat your faction as an enemy.",
                "Only the faction's founder or a leader can pick, and only once.",
                "#3. Find work",
                "Press " + key + " for the map. It shows ports, airfields, and vehicle depots, and who holds them.",
                "The Contracts tab lists paid jobs. Click one, then click Accept.",
                "#Read this again",
                "Press " + key + " and click Start Here.",
                "#Recommended plugins (optional)",
                "These run on your own PC through Pulsar, a free plugin loader for Space Engineers.",
                "Rover Camera: made by Mike Dude and a significant improvement for the third-person camera.",
                "Zoom: hold Caps Lock and scroll to look closer at distant ships and planes.",
                "Respawn Screen Improvements: search and sort your spawn points.",
                "Multigrid Projector: build blueprints that have turrets and wheels.",
                "Bugfixes: fixes a memory leak; use it with Multigrid Projector.",
            };
        }

        // Mouse use while the tab is shown; true when the Close button was clicked.
        public bool HandleInput()
        {
            return MyAPIGateway.Input.IsNewLeftMousePressed() && Inside(closeRect, MyAPIGateway.Input.GetMousePosition());
        }

        private static bool Inside(RectangleF r, Vector2 p)
        {
            return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
        }

        public void Draw(RectangleF area, float scale, float alpha)
        {
            WarPlanet.Look(false);
            float small = Math.Max(8f, Measure("Ag", scale).Y), row = small * 1.7f, edge = row * 0.35f, border = Math.Max(2f, row * 0.07f);
            var close = new Vector2(row * 6.5f, row * 1.35f);
            float room = area.Height - 3 * edge - close.Y, width = area.Width - 2 * edge;
            // Larger than the other tabs' text, but never past the space above the button.
            float size = scale * 1.35f;
            Wrap(size, width - 2 * edge);
            float height = Height(size);
            if (height > room)
            {
                size *= room / height;
                Wrap(size, width - 2 * edge);
                height = Height(size);
            }
            float lineH = Measure("Ag", size).Y;
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;

            Box(area.X, area.Y, area.Width, area.Height, Gunmetal * alpha);
            float y = area.Y + edge;
            foreach (var l in lines)
            {
                float h = lineH * (l.Heading ? HeadingRows : TextRows);
                if (l.Heading)
                {
                    y += lineH * GapRows;
                    Box(area.X + edge, y, width, h, Forest * alpha);
                }
                Text(l.Text, new Vector2(area.X + 2 * edge, y + h * 0.5f), l.Heading ? size * 1.1f : size, Salt * alpha, left);
                y += h;
            }

            closeRect = new RectangleF(area.X + edge, area.Y + area.Height - edge - close.Y, close.X, close.Y);
            bool hot = Inside(closeRect, MyAPIGateway.Input.GetMousePosition());
            Box(closeRect.X - border, closeRect.Y - border, close.X + 2 * border, close.Y + 2 * border, Edge * alpha);
            Box(closeRect.X, closeRect.Y, close.X, close.Y, (hot ? Pine : Ink) * alpha);
            Text("Close (" + WarMap.KeyName() + " or Esc)", new Vector2(closeRect.X + close.X * 0.5f, closeRect.Y + close.Y * 0.5f), scale, Salt * alpha,
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }

        private const float HeadingRows = 1.6f, TextRows = 1.35f, GapRows = 0.6f;

        private float Height(float size)
        {
            float rows = 0;
            foreach (var l in lines)
                rows += l.Heading ? HeadingRows + GapRows : TextRows;
            return rows * Measure("Ag", size).Y;
        }

        private void Wrap(float size, float width)
        {
            var key = WarMap.KeyName();
            var state = key + (Encounters.Linked ? "+" : WarPlanet.Here ? "p" : "-");
            if (size == wrapScale && width == wrapWidth && state == wrapKey)
                return;
            wrapScale = size;
            wrapWidth = width;
            wrapKey = state;
            lines.Clear();
            foreach (var p in fixedText ?? Content(key))
            {
                if (p[0] == '#')
                {
                    lines.Add(new Line { Text = p.Substring(1), Heading = true });
                    continue;
                }
                var cur = "";
                foreach (var word in p.Split(' '))
                {
                    var next = cur.Length == 0 ? word : cur + " " + word;
                    if (cur.Length > 0 && Measure(next, size).X > width)
                    {
                        lines.Add(new Line { Text = cur });
                        next = word;
                    }
                    cur = next;
                }
                lines.Add(new Line { Text = cur });
            }
        }

        private Vector2 Measure(string s, float size)
        {
            measure.Clear().Append(s);
            return MyScreenSpaceText.MeasurePixels(Font, measure, size);
        }

        private static void Box(float x, float y, float width, float height, Color color)
        {
            MyScreenSpaceSprite.DrawPixels(BoxTexture, new Rectangle((int)x, (int)y, (int)Math.Round(width), (int)Math.Round(height)), null, color, 0);
        }

        private static void Text(string text, Vector2 at, float size, Color color, MyGuiDrawAlignEnum align)
        {
            MyScreenSpaceText.DrawPixels(Font, text, at + new Vector2(1, 1), size, new Color(0, 0, 0, color.A), align);
            MyScreenSpaceText.DrawPixels(Font, text, at, size, color, align);
        }
    }
}
