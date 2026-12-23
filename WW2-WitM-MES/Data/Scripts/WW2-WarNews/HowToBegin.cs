using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // The Start Here tab of the War Map. It opens by itself once for a player who has no side yet; the map key brings it back.
    // The server decides (it knows the sides) and keeps who has seen it in the world, by Steam ID.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class HowToBegin : MySessionComponentBase
    {
        public const int Tab = 4;
        private const ushort NetChannel = 47255;
        private const string SeenVariable = "WW2-HowToBegin-Seen";
        // Client to server: Ask, Seen. Server to client: Show, Skip.
        private const byte Ask = 1, Seen = 2, Show = 3, Skip = 4;
        private const int CheckTicks = 30;
        private const int SteadyChecks = 6;     // 3 seconds in the character with nothing else open
        private const double AskAgainSeconds = 15;

        private static HowToBegin instance;
        private readonly HashSet<ulong> seen = new HashSet<ulong>();
        private bool isServer, wanted, done;
        private int tick, steady;
        private DateTime asked = DateTime.MinValue;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        public override void BeforeStart()
        {
            string text;
            if (!isServer || !MyAPIGateway.Utilities.GetVariable(SeenVariable, out text) || string.IsNullOrEmpty(text))
                return;
            ulong id;
            foreach (var part in text.Split(','))
                if (ulong.TryParse(part, out id))
                    seen.Add(id);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            instance = null;
        }

        // ---------------- server ----------------

        // Public for tests.
        public static bool ShouldShow(ulong steamId)
        {
            if (instance == null || steamId == 0 || instance.seen.Contains(steamId))
                return false;
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId && !p.IsBot);
            return players.Count > 0 && Scoreboard.SideOf(players[0].IdentityId).Length == 0;
        }

        private void MarkSeen(ulong steamId)
        {
            if (steamId != 0 && seen.Add(steamId))
                MyAPIGateway.Utilities.SetVariable(SeenVariable, string.Join(",", seen));
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length != 1)
                    return;
                if (isServer)
                {
                    if (data[0] == Ask)
                        MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, new[] { ShouldShow(sender) ? Show : Skip }, sender);
                    else if (data[0] == Seen)
                        MarkSeen(sender);
                }
                else if (fromServer && !done)
                    Answer(data[0] == Show);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("how to begin message: " + e);
            }
        }

        // ---------------- client ----------------

        public override void UpdateAfterSimulation()
        {
            if (done || ++tick % CheckTicks != 0 || MyAPIGateway.Utilities.IsDedicated)
                return;
            steady = Playing() ? steady + 1 : 0;
            if (steady < SteadyChecks)
                return;
            if (wanted)
                Open();
            else if ((DateTime.UtcNow - asked).TotalSeconds >= AskAgainSeconds)
            {
                asked = DateTime.UtcNow;
                if (isServer)
                    Answer(ShouldShow(MyAPIGateway.Multiplayer.MyId));
                else
                    MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { Ask });
            }
        }

        // In a living character, past the respawn screen, with no other screen open.
        private static bool Playing()
        {
            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            return player != null && player.Character != null && !player.Character.IsDead
                && !MyAPIGateway.Gui.ChatEntryVisible && !MyAPIGateway.Gui.IsCursorVisible
                && MyAPIGateway.Gui.GetCurrentScreen == MyTerminalPageEnum.None;
        }

        private void Answer(bool show)
        {
            wanted = show;
            done = !show;
        }

        private void Open()
        {
            done = true;
            try
            {
                WarMap.OpenTab(Tab);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("how to begin: " + e);
                return;
            }
            if (isServer)
                MarkSeen(MyAPIGateway.Multiplayer.MyId);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { Seen });
        }
    }

    public class HowToBeginPanel
    {
        public static readonly HowToBeginPanel Shared = new HowToBeginPanel();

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
            if (size == wrapScale && width == wrapWidth && key == wrapKey)
                return;
            wrapScale = size;
            wrapWidth = width;
            wrapKey = key;
            lines.Clear();
            foreach (var p in Content(key))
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
