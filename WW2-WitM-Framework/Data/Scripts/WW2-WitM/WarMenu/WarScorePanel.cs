using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // The War Score tab: who fights for each side, and the war news, in two boxes drawn into the rectangle the window gives it. The
    // Encounters mod sends the score lists when asked and the news whenever it changes.
    public class WarScorePanel
    {
        public static readonly WarScorePanel Shared = new WarScorePanel();
        private static readonly TextPanel Missing = new TextPanel("The war score and war news come with the Encounters mod (WW2-WitM-MES), which this world does not have.");

        private const string Font = "White";
        private static readonly MyStringId BoxTexture = MyStringId.GetOrCompute("SquareFullColor");
        // Brand guide v1, as the Contracts tab: Gunmetal, Hull Ink, Field Gray, Salt White, Sun Gold, Pine.
        private static readonly Color Navy = new Color(38, 45, 43), Ink = new Color(20, 24, 26),
            Steel = new Color(176, 178, 170), Edge = new Color(94, 102, 96), Salt = new Color(244, 241, 234), Amber = new Color(242, 177, 56),
            Pine = new Color(47, 93, 58), GreenBand = new Color(116, 171, 126);

        private class Line
        {
            public TabFaction Faction;      // set for a faction row
            public TabPerson Person;        // set for a member row
            public string Key = "";
            public int Stripe;
        }

        private class NewsLine
        {
            public NewsItem Item;
            public List<string> Lines;
            public float Height;
        }

        private static readonly string[] Sides = { "Gray", "Green" };

        private WarScoreTabData data;
        private List<NewsItem> feed = new List<NewsItem>();
        private int feedVersion;
        private readonly HashSet<string> open = new HashSet<string>();
        private readonly float[] scroll = new float[2];
        private readonly RectangleF[] listRect = new RectangleF[2];
        private readonly List<Line>[] lines = { new List<Line>(), new List<Line>() };
        private readonly List<NewsLine> news = new List<NewsLine>();
        private readonly StringBuilder measure = new StringBuilder();
        private readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        private RectangleF closeRect, newsRect, newsBar, newsThumb;
        private float newsScroll, newsHeight, newsView, rowHeight, textScale, widthsScale, newsWidth, newsScaleUsed, grab;
        private int newsVersion = -1;
        private bool dragging;
        private DateTime askedAt = DateTime.MinValue;

        public void Reset()
        {
            data = null;
            feed = new List<NewsItem>();
            feedVersion++;
            open.Clear();
            news.Clear();
            newsVersion = -1;
            dragging = false;
            askedAt = DateTime.MinValue;
        }

        public void Load(WarScoreTabData tab)
        {
            data = tab;
        }

        public void Load(NewsFeed news)
        {
            feed = news.Items ?? new List<NewsItem>();
            feedVersion++;
        }

        public void Request()
        {
            askedAt = DateTime.UtcNow;
            Encounters.Send("score");
        }

        // Mouse use while the tab is shown; true when the Close button was clicked.
        public bool HandleInput()
        {
            if (!Encounters.Linked)
                return Missing.HandleInput();
            var input = MyAPIGateway.Input;
            var mouse = input.GetMousePosition();
            int notches = input.DeltaMouseScrollWheelValue() / 120;
            if (notches != 0 && rowHeight > 0)
            {
                if (Inside(newsRect, mouse))
                    newsScroll = MathHelper.Clamp(newsScroll - notches * rowHeight * 2, 0, Math.Max(0, newsHeight - newsView));
                else
                    for (int s = 0; s < 2; s++)
                        if (Inside(listRect[s], mouse))
                            scroll[s] = Math.Max(0, scroll[s] - notches * rowHeight * 2);
            }
            if (dragging)
            {
                if (input.IsLeftMousePressed())
                    DragTo(mouse.Y);
                else
                    dragging = false;
                return false;
            }
            if (!input.IsNewLeftMousePressed())
                return false;
            if (Inside(closeRect, mouse))
                return true;
            if (Inside(newsBar, mouse) && newsHeight > newsView)
            {
                grab = Inside(newsThumb, mouse) ? mouse.Y - newsThumb.Y : newsThumb.Height * 0.5f;
                dragging = true;
                DragTo(mouse.Y);
                return false;
            }
            for (int s = 0; s < 2; s++)
            {
                var line = LineAt(s, mouse);
                if (line != null && line.Faction != null && !open.Remove(line.Key))
                    open.Add(line.Key);
            }
            return false;
        }

        private void DragTo(float y)
        {
            float travel = newsBar.Height - newsThumb.Height;
            if (travel <= 0)
                return;
            float t = MathHelper.Clamp((y - grab - newsBar.Y) / travel, 0, 1);
            newsScroll = t * (newsHeight - newsView);
        }

        private Line LineAt(int s, Vector2 mouse)
        {
            if (!Inside(listRect[s], mouse) || rowHeight <= 0)
                return null;
            int index = (int)Math.Floor((mouse.Y - listRect[s].Y + scroll[s]) / rowHeight);
            return index >= 0 && index < lines[s].Count ? lines[s][index] : null;
        }

        private static bool Inside(RectangleF r, Vector2 p)
        {
            return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
        }

        public void Draw(RectangleF area, float scale, float alpha)
        {
            if (!Encounters.Linked)
            {
                Missing.Draw(area, scale, alpha);
                return;
            }
            textScale = scale;
            if ((DateTime.UtcNow - askedAt).TotalSeconds >= 15)
                Request();
            float lineH = Math.Max(8f, MyScreenSpaceText.MeasurePixels(Font, new StringBuilder("Ag"), textScale).Y);
            rowHeight = (float)Math.Round(lineH * 1.7f);
            float edge = (float)Math.Round(rowHeight * 0.35f), line = Math.Max(2f, (float)Math.Round(rowHeight * 0.07f));
            float footer = rowHeight * 1.7f, pad = rowHeight * 0.4f;
            float innerW = area.Width - 2 * edge;
            Box(new Vector2(area.X, area.Y), new Vector2(area.Width, area.Height), Navy * alpha);

            float contentH = area.Height - footer - 3 * edge;
            float topH = (float)Math.Round(contentH * 0.52f), bottomH = contentH - topH;
            var topAt = new Vector2(area.X + edge, area.Y + edge);
            var bottomAt = new Vector2(topAt.X, topAt.Y + topH + edge);
            var mouse = MyAPIGateway.Input.GetMousePosition();

            DrawScore(topAt, new Vector2(innerW, topH), line, pad, mouse, alpha);
            DrawNews(bottomAt, new Vector2(innerW, bottomH), lineH, line, pad, alpha);

            float bh = footer - edge, bw = rowHeight * 5f;
            closeRect = new RectangleF(topAt.X, area.Y + area.Height - edge - bh, bw, bh);
            Box(new Vector2(closeRect.X - line, closeRect.Y - line), new Vector2(bw + line * 2, bh + line * 2), Salt * alpha);
            Box(new Vector2(closeRect.X, closeRect.Y), new Vector2(bw, bh), (Inside(closeRect, mouse) ? new Color(66, 120, 80) : Ink) * alpha);
            Text("Close (" + WarMap.KeyName() + " or Esc)", new Vector2(closeRect.X + bw * 0.5f, closeRect.Y + bh * 0.5f), textScale, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            Text("Click a faction to see its players.", new Vector2(closeRect.X + bw + pad, closeRect.Y + bh * 0.5f), textScale, Steel * (0.8f * alpha), MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        // ---------------- the war score box ----------------

        private void DrawScore(Vector2 at, Vector2 size, float line, float pad, Vector2 mouse, float alpha)
        {
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            var right = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER;
            Box(at - new Vector2(line), size + new Vector2(line * 2), Edge * alpha);
            Box(at, size, Ink * alpha);
            Box(at, new Vector2(size.X, rowHeight), Edge * alpha);
            Text("WAR SCORE", at + new Vector2(pad, rowHeight * 0.5f), textScale * 1.1f, Salt * alpha, left, false);
            if (data == null)
            {
                Text("Asking for the war score...", at + new Vector2(pad, rowHeight * 1.5f), textScale, Steel * alpha, left);
                listRect[0] = listRect[1] = new RectangleF();
                lines[0].Clear();
                lines[1].Clear();
                return;
            }
            float gap = line * 2, colW = (size.X - gap) / 2f, barW = rowHeight * 0.3f;
            for (int s = 0; s < 2; s++)
            {
                var side = s < data.Sides.Count ? data.Sides[s] : new TabSide { Side = Sides[s] };
                var col = new Vector2(at.X + s * (colW + gap), at.Y + rowHeight);
                Box(col, new Vector2(colW, rowHeight), Edge * alpha);
                Box(col, new Vector2(rowHeight * 0.2f, rowHeight), (side.Side == "Green" ? GreenBand : Steel) * alpha);
                string head = side.Side + " - " + side.Points.ToString("N0", CultureInfo.InvariantCulture) + " contribution ("
                    + side.Players + (side.Players == 1 ? " player)" : " players)");
                Text(Fit(head, colW - 2 * pad - rowHeight * 0.2f), col + new Vector2(pad + rowHeight * 0.2f, rowHeight * 0.5f), textScale * 1.05f, Salt * alpha, left, false);

                BuildLines(s, side);
                var rect = new RectangleF(col.X, col.Y + rowHeight, colW, size.Y - 2 * rowHeight);
                listRect[s] = rect;
                float listH = lines[s].Count * rowHeight;
                scroll[s] = MathHelper.Clamp(scroll[s], 0, Math.Max(0, listH - rect.Height));
                if (lines[s].Count == 0)
                    Text("No contributions yet.", new Vector2(rect.X + pad, rect.Y + rowHeight * 0.5f), textScale, Steel * alpha, left);
                bool bar = listH > rect.Height;
                float textRight = rect.X + colW - pad - (bar ? barW : 0);
                var clip = new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
                using (MyScreenSpace.UsingScissorRectanglePixels(clip))
                {
                    var hover = LineAt(s, mouse);
                    for (int i = 0; i < lines[s].Count; i++)
                    {
                        float y = rect.Y + i * rowHeight - scroll[s];
                        if (y + rowHeight < rect.Y || y > rect.Y + rect.Height)
                            continue;
                        var l = lines[s][i];
                        var shade = l.Stripe % 2 == 0 ? Navy : new Color(32, 38, 36);
                        if (l == hover && l.Faction != null)
                            shade = Pine;
                        Box(new Vector2(rect.X, y), new Vector2(colW, rowHeight), shade * alpha);
                        float mid = y + rowHeight * 0.5f;
                        string points = (l.Faction != null ? l.Faction.Points : l.Person.Points).ToString("N0", CultureInfo.InvariantCulture);
                        float pointsW = Width(points) + pad;
                        if (l.Faction != null)
                        {
                            string name = (open.Contains(l.Key) ? "[-] " : "[+] ") + (l.Faction.Name.Length > 0 ? l.Faction.Name : "No faction");
                            Text(Fit(name, textRight - rect.X - pad - pointsW), new Vector2(rect.X + pad, mid), textScale, Salt * alpha, left);
                            Text(points, new Vector2(textRight, mid), textScale, Salt * alpha, right);
                        }
                        else
                        {
                            Text(Fit(l.Person.Name, textRight - rect.X - pad * 3 - pointsW), new Vector2(rect.X + pad * 3, mid), textScale, Steel * alpha, left);
                            Text(points, new Vector2(textRight, mid), textScale, Steel * alpha, right);
                        }
                    }
                }
                if (bar)
                {
                    float travel = rect.Height - 8, thumb = Math.Max(rowHeight, travel * rect.Height / listH);
                    float top = rect.Y + 4 + (travel - thumb) * (scroll[s] / (listH - rect.Height));
                    Box(new Vector2(rect.X + colW - barW - 2, rect.Y), new Vector2(barW, rect.Height), Navy * alpha);
                    Box(new Vector2(rect.X + colW - barW - 2, top), new Vector2(barW, thumb), Steel * alpha);
                }
            }
            Box(new Vector2(at.X + colW, at.Y + rowHeight), new Vector2(gap, size.Y - rowHeight), Edge * alpha);
        }

        private void BuildLines(int s, TabSide side)
        {
            var list = lines[s];
            list.Clear();
            int stripe = 0;
            foreach (var f in side.Factions)
            {
                string key = side.Side + "|" + f.Name;
                list.Add(new Line { Faction = f, Key = key, Stripe = stripe++ });
                if (open.Contains(key))
                    foreach (var p in f.Members)
                        list.Add(new Line { Person = p, Key = key, Stripe = stripe++ });
            }
        }

        // ---------------------------------------- war news box ----------------------------------------

        private void DrawNews(Vector2 at, Vector2 size, float lineH, float line, float pad, float alpha)
        {
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            Box(at - new Vector2(line), size + new Vector2(line * 2), Edge * alpha);
            Box(at, size, Ink * alpha);
            Box(at, new Vector2(size.X, rowHeight), Edge * alpha);
            Text("WAR NEWS", at + new Vector2(pad, rowHeight * 0.5f), textScale * 1.1f, Salt * alpha, left, false);
            newsRect = new RectangleF(at.X, at.Y + rowHeight, size.X, size.Y - rowHeight);
            newsView = newsRect.Height;
            float barW = rowHeight * 0.5f;
            float textW = size.X - 3 * pad - barW;
            Layout(textW, lineH);
            newsScroll = MathHelper.Clamp(newsScroll, 0, Math.Max(0, newsHeight - newsView));
            if (news.Count == 0)
                Text("No dispatches yet.", new Vector2(newsRect.X + pad, newsRect.Y + rowHeight * 0.5f), textScale, Steel * alpha, left);

            var clip = new Rectangle((int)newsRect.X, (int)newsRect.Y, (int)newsRect.Width, (int)newsRect.Height);
            using (MyScreenSpace.UsingScissorRectanglePixels(clip))
            {
                float y = newsRect.Y - newsScroll;
                int stripe = 0;
                foreach (var n in news)
                {
                    float bottom = y + n.Height;
                    if (bottom >= newsRect.Y && y <= newsRect.Y + newsRect.Height)
                    {
                        Box(new Vector2(newsRect.X, y), new Vector2(newsRect.Width, n.Height), (stripe % 2 == 0 ? Navy : new Color(32, 38, 36)) * alpha);
                        var side = n.Item.Faction == "Green" ? GreenBand : n.Item.Faction == "Gray" ? Steel : Edge;
                        Box(new Vector2(newsRect.X, y), new Vector2(line * 2, n.Height), side * alpha);
                        float ty = y + lineH * 0.8f;
                        Text(n.Item.Stamp, new Vector2(newsRect.X + pad, ty), textScale * 0.95f, Amber * alpha, left);
                        for (int i = 0; i < n.Lines.Count; i++)
                            Text(n.Lines[i], new Vector2(newsRect.X + pad, ty + lineH * (1.2f + i * 1.15f)), textScale, Salt * alpha, left);
                    }
                    y = bottom;
                    stripe++;
                }
            }

            // The scroll bar: click the track to jump, drag the thumb, or use the wheel over the box.
            newsBar = new RectangleF(newsRect.X + newsRect.Width - barW - pad * 0.5f, newsRect.Y + 4, barW, newsRect.Height - 8);
            Box(new Vector2(newsBar.X, newsBar.Y), new Vector2(newsBar.Width, newsBar.Height), Navy * alpha);
            float range = Math.Max(1f, newsHeight - newsView);
            float thumbH = newsHeight > newsView ? Math.Max(rowHeight, newsBar.Height * newsView / newsHeight) : newsBar.Height;
            float thumbY = newsBar.Y + (newsBar.Height - thumbH) * (newsHeight > newsView ? newsScroll / range : 0);
            newsThumb = new RectangleF(newsBar.X, thumbY, barW, thumbH);
            bool hot = dragging || Inside(newsThumb, MyAPIGateway.Input.GetMousePosition());
            Box(new Vector2(newsThumb.X, newsThumb.Y), new Vector2(newsThumb.Width, newsThumb.Height), (newsHeight > newsView ? (hot ? Salt : Steel) : Edge) * alpha);
        }

        // Wraps the news again only when the feed, the width or the text size changed.
        private void Layout(float width, float lineH)
        {
            int version = feedVersion;
            if (version == newsVersion && width == newsWidth && textScale == newsScaleUsed)
                return;
            newsVersion = version;
            newsWidth = width;
            newsScaleUsed = textScale;
            news.Clear();
            newsHeight = 0;
            foreach (var item in feed)
            {
                var n = new NewsLine { Item = item, Lines = Wrap(item.Text ?? "", width) };
                n.Height = lineH * (1.6f + n.Lines.Count * 1.15f);
                newsHeight += n.Height;
                news.Add(n);
            }
        }

        // ---------------- text ----------------

        private float Width(string s)
        {
            float w;
            if (widthsScale != textScale)
            {
                widths.Clear();
                widthsScale = textScale;
            }
            if (widths.TryGetValue(s, out w))
                return w;
            measure.Clear().Append(s);
            w = MyScreenSpaceText.MeasurePixels(Font, measure, textScale).X;
            if (widths.Count > 4000)
                widths.Clear();
            widths[s] = w;
            return w;
        }

        private string Fit(string s, float max)
        {
            if (Width(s) <= max)
                return s;
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Width(s.Substring(0, mid) + "...") <= max)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return s.Substring(0, lo).TrimEnd() + "...";
        }

        private List<string> Wrap(string s, float max)
        {
            var result = new List<string>();
            var cur = "";
            foreach (var word in s.Split(' '))
            {
                var next = cur.Length == 0 ? word : cur + " " + word;
                if (Width(next) <= max || cur.Length == 0)
                {
                    cur = next;
                    continue;
                }
                result.Add(cur);
                cur = word;
            }
            if (cur.Length > 0)
                result.Add(cur);
            return result;
        }

        private static void Box(Vector2 topLeft, Vector2 size, Color color)
        {
            MyScreenSpaceSprite.DrawPixels(BoxTexture, new Rectangle((int)topLeft.X, (int)topLeft.Y, (int)Math.Round(size.X), (int)Math.Round(size.Y)), null, color, 0);
        }

        private static void Text(string text, Vector2 at, float scale, Color color, MyGuiDrawAlignEnum align, bool shadow = true)
        {
            if (shadow)
            {
                var black = new Color(0, 0, 0, color.A);
                MyScreenSpaceText.DrawPixels(Font, text, at + new Vector2(1, 1), scale, black, align);
            }
            MyScreenSpaceText.DrawPixels(Font, text, at, scale, color, align);
        }
    }
}
