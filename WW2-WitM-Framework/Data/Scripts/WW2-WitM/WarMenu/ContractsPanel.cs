using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // The Contracts tab: a table drawn into the rectangle the window gives it. The Encounters mod sends the rows, already checked and
    // worded by the server; Accept goes back to it.
    public class ContractsPanel
    {
        public static readonly ContractsPanel Shared = new ContractsPanel();
        private static readonly TextPanel Missing = new TextPanel("Contracts come with the Encounters mod (WW2-WitM-MES), which this world does not have.");

        private const string Font = "White";
        private static readonly MyStringId BoxTexture = MyStringId.GetOrCompute("SquareFullColor");
        // Brand guide v1: Gunmetal, Hull Ink, Field Gray, Salt White, Sun Gold, Pine, Forest Drab, Bow Crimson.
        private static readonly Color Navy = new Color(38, 45, 43), Ink = new Color(20, 24, 26),
            Steel = new Color(176, 178, 170), Edge = new Color(94, 102, 96), Salt = new Color(244, 241, 234), Amber = new Color(242, 177, 56),
            Pine = new Color(47, 93, 58), Forest = new Color(46, 58, 47);
        private static readonly Color[] TypeColor = { new Color(242, 177, 56), new Color(116, 171, 126), new Color(224, 100, 88) };

        // One line of the list: a heading, a column header or a contract.
        private class Item
        {
            public int Kind;                  // 0 section heading, 2 type band, 3 contract (the column header is drawn apart, fixed)
            public string Text = "";
            public bool Open;
            public int Stripe;
            public ContractLine L;
            public string Cut = "";           // the job, shortened to its column
            public float CutWidth = -1;
        }

        private readonly List<Item> items = new List<Item>();
        private readonly StringBuilder measure = new StringBuilder();
        private readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        private int selected = -1;            // contract number
        private float scroll;
        private float listHeight, viewHeight;
        private string notice = "";
        private DateTime noticeAt = DateTime.MinValue, askedAt = DateTime.MinValue;
        private float textScale, widthsScale;
        // Set in OnDraw, read when the mouse is used (pixels).
        private RectangleF listRect, detailRect, acceptRect, closeRect;
        // The text under the list: the contract it shows, and how far it is scrolled (pixels).
        private int detailNumber = -1;
        private float detailScroll, detailMax, detailLine;
        private float rowHeight;
        private bool loaded;
        // Shown above the list while the player has no side; "" otherwise.
        public string SideNotice { get; private set; } = "";

        public void Reset()
        {
            loaded = false;
            items.Clear();
            selected = -1;
            scroll = 0;
            detailNumber = -1;
            notice = SideNotice = "";
            askedAt = DateTime.MinValue;
        }

        private static string Money(int amount)
        {
            return amount.ToString("N0") + " SC";
        }

        public void Notice(string text)
        {
            notice = text ?? "";
            noticeAt = DateTime.UtcNow;
            askedAt = DateTime.MinValue;
        }

        public void Load(ContractWindowData data)
        {
            loaded = true;
            SideNotice = data.SideNotice ?? "";
            items.Clear();
            if (data.Mine.Count > 0)
            {
                items.Add(new Item { Kind = 0, Text = "YOUR CONTRACTS" });
                AddRows(data.Mine, false, false);
            }
            items.Add(new Item { Kind = 0, Text = "OPEN CONTRACTS", Open = true });
            if (data.Open.Count == 0)
                items.Add(new Item { Kind = 2, Text = "None right now." });
            AddRows(data.Open, true, true);
            if (selected >= 0 && !items.Exists(i => i.Kind == 3 && i.L.Number == selected))
                selected = -1;
            askedAt = DateTime.MinValue;
        }

        private void AddRows(List<ContractLine> lines, bool open, bool bands)
        {
            int stripe = 0, last = -1;
            foreach (var l in lines)
            {
                if (bands && l.Order != last)
                {
                    items.Add(new Item { Kind = 2, Text = l.Type.ToUpperInvariant() });
                    last = l.Order;
                }
                items.Add(new Item { Kind = 3, L = l, Open = open, Stripe = stripe++ });
            }
        }

        // Mouse use while the tab is shown; true when the Close button was clicked.
        public bool HandleInput()
        {
            if (!Encounters.Linked)
                return Missing.HandleInput();
            var input = MyAPIGateway.Input;
            var mouse = input.GetMousePosition();
            int notches = input.DeltaMouseScrollWheelValue() / 120;
            if (notches != 0 && Inside(listRect, mouse))
                scroll = MathHelper.Clamp(scroll - notches * rowHeight * 2, 0, Math.Max(0, listHeight - viewHeight));
            else if (notches != 0 && Inside(detailRect, mouse))
                detailScroll = MathHelper.Clamp(detailScroll - notches * detailLine * 2, 0, detailMax);
            if (!input.IsNewLeftMousePressed())
                return false;
            if (Inside(closeRect, mouse))
                return true;
            var chosen = RowAt(mouse);
            if (chosen != null)
                selected = chosen.L.Number;
            else if (Inside(acceptRect, mouse) && CanAccept() && (DateTime.UtcNow - askedAt).TotalSeconds > 2)
            {
                askedAt = DateTime.UtcNow;
                Encounters.Send("accept", selected);
            }
            return false;
        }

        private static bool Inside(RectangleF r, Vector2 p)
        {
            return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
        }

        private Item RowAt(Vector2 mouse)
        {
            if (!Inside(listRect, mouse) || rowHeight <= 0)
                return null;
            int index = (int)Math.Floor((mouse.Y - listRect.Y + scroll) / rowHeight);
            return index >= 0 && index < items.Count && items[index].Kind == 3 ? items[index] : null;
        }

        private Item Selected()
        {
            return items.Find(i => i.Kind == 3 && i.L.Number == selected);
        }

        private bool CanAccept()
        {
            var s = Selected();
            return s != null && s.Open;
        }

        public void Draw(RectangleF area, float scale, float alpha)
        {
            if (!Encounters.Linked)
            {
                Missing.Draw(area, scale, alpha);
                return;
            }
            textScale = scale;
            float lineH = Math.Max(8f, MyScreenSpaceText.MeasurePixels(Font, new StringBuilder("Ag"), textScale).Y);
            rowHeight = (float)Math.Round(lineH * 1.7f);
            float edge = (float)Math.Round(rowHeight * 0.35f), line = Math.Max(2f, (float)Math.Round(rowHeight * 0.07f));
            float detail = lineH * 8.4f, footer = rowHeight * 1.7f;
            float innerW = area.Width - 2 * edge;
            Box(new Vector2(area.X, area.Y), new Vector2(area.Width, area.Height), Navy * alpha);

            // A player without a side reads above the list why it has no war contracts.
            float pad = rowHeight * 0.4f, noticeH = 0;
            if (SideNotice.Length > 0)
            {
                var notes = Wrap(SideNotice, innerW - 2 * pad, 4);
                var noteAt = new Vector2(area.X + edge, area.Y + edge);
                Box(noteAt, new Vector2(innerW, notes.Count * lineH * 1.2f + pad), Pine * alpha);
                for (int i = 0; i < notes.Count; i++)
                    Text(notes[i], noteAt + new Vector2(pad, pad * 0.5f + lineH * 1.2f * (i + 0.5f)), textScale, Salt * alpha, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                noticeH = notes.Count * lineH * 1.2f + pad + edge;
            }

            // The column header stays at the top; the list scrolls under it.
            var headTop = new Vector2(area.X + edge, area.Y + edge + noticeH);
            var listTop = new Vector2(headTop.X, headTop.Y + rowHeight);
            float listH = area.Height - detail - footer - 2 * edge - rowHeight - noticeH;
            listRect = new RectangleF(listTop.X, listTop.Y, innerW, listH);
            viewHeight = listH;
            listHeight = items.Count * rowHeight;
            scroll = MathHelper.Clamp(scroll, 0, Math.Max(0, listHeight - viewHeight));
            if (!loaded)
                Text("Asking for the contracts...", listTop + new Vector2(rowHeight * 0.4f, rowHeight), textScale, Steel * alpha, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

            var mouse = MyAPIGateway.Input.GetMousePosition();
            var hover = RowAt(mouse);

            // Columns: left edge as a share of the row; Pay and Away/Left are right-aligned to the next column's gap.
            float cType = pad, cNo = innerW * 0.07f, cPay = innerW * 0.21f, cAway = cPay + rowHeight * 3.2f, cJob = cAway + rowHeight * 0.8f;
            float scrollBar = rowHeight * 0.5f;
            float jobWidth = innerW - cJob - pad - scrollBar;

            bool openSection = true;   // the section at the top of the view decides the last column's name
            for (int s = Math.Min(items.Count - 1, (int)(scroll / rowHeight)); s >= 0; s--)
                if (items[s].Kind == 0)
                {
                    openSection = items[s].Open;
                    break;
                }
            Box(headTop, new Vector2(innerW, rowHeight), Ink * alpha);
            var dim = Steel * alpha;
            var hl = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            var hr = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER;
            float hmid = headTop.Y + rowHeight * 0.5f;
            Text("Type", new Vector2(headTop.X + cType, hmid), textScale, dim, hl);
            Text("No.", new Vector2(headTop.X + cNo, hmid), textScale, dim, hl);
            Text("Pay", new Vector2(headTop.X + cPay, hmid), textScale, dim, hr);
            Text(openSection ? "Dist." : "Left", new Vector2(headTop.X + cAway, hmid), textScale, dim, hr);
            Text("Job", new Vector2(headTop.X + cJob, hmid), textScale, dim, hl);

            var clip = new Rectangle((int)listRect.X, (int)listRect.Y, (int)listRect.Width, (int)listRect.Height);
            using (MyScreenSpace.UsingScissorRectanglePixels(clip))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    float y = listTop.Y + i * rowHeight - scroll;
                    if (y + rowHeight < listTop.Y || y > listTop.Y + listH)
                        continue;
                    var it = items[i];
                    var at = new Vector2(listTop.X, y);
                    var size = new Vector2(innerW, rowHeight);
                    var mid = y + rowHeight * 0.5f;
                    var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
                    var right = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER;
                    switch (it.Kind)
                    {
                        case 0:
                            Box(at, size, Edge * alpha);
                            Text(it.Text, new Vector2(at.X + pad, mid), textScale * 1.1f, Salt * alpha, left, false);
                            break;
                        case 2:
                            Box(at, size, Forest * alpha);
                            Text(it.Text, new Vector2(at.X + pad, mid), textScale * 0.9f, Steel * alpha, left);
                            break;
                        default:
                            var l = it.L;
                            bool isSel = l.Number == selected, isHover = it == hover;
                            var shade = it.Stripe % 2 == 0 ? new Color(38, 45, 43) : new Color(32, 38, 36);
                            if (isHover)
                                shade = Pine;
                            if (isSel)
                                shade = new Color(99, 85, 47);
                            Box(at, size, shade * alpha);
                            Box(at + new Vector2(0, rowHeight - 1), new Vector2(innerW, 1), Ink * alpha);
                            if (isSel)
                                Box(at, new Vector2(line * 2, rowHeight), Amber * alpha);
                            var tc = TypeColor[Math.Max(0, Math.Min(2, l.Order))];
                            var white = Salt * alpha;
                            Text(l.Type, new Vector2(at.X + cType, mid), textScale, tc * alpha, left);
                            Text(l.Number.ToString(), new Vector2(at.X + cNo, mid), textScale, white, left);
                            Text(Money(l.Pay), new Vector2(at.X + cPay, mid), textScale, white, right);
                            Text(it.Open ? (l.Km >= 0 ? l.Km + " km" : "-") : l.Time.Length > 0 ? l.Time : "-", new Vector2(at.X + cAway, mid), textScale, white, right);
                            if (it.CutWidth != jobWidth)
                            {
                                it.Cut = Fit(l.Job, jobWidth);
                                it.CutWidth = jobWidth;
                            }
                            Text(it.Cut, new Vector2(at.X + cJob, mid), textScale, white, left);
                            break;
                    }
                }
            }
            if (listHeight > viewHeight)
            {
                float barX = listRect.X + innerW - scrollBar * 0.6f, travel = viewHeight - 8;
                float thumb = Math.Max(rowHeight, travel * viewHeight / listHeight);
                float top = listRect.Y + 4 + (travel - thumb) * (scroll / (listHeight - viewHeight));
                Box(new Vector2(barX, listRect.Y), new Vector2(scrollBar * 0.4f, viewHeight), Ink * alpha);
                Box(new Vector2(barX, top), new Vector2(scrollBar * 0.4f, thumb), Steel * alpha);
            }
            Box(new Vector2(listRect.X, listRect.Y + listH), new Vector2(innerW, line), Steel * alpha);

            // Details of the row under the mouse, or of the chosen one.
            var shown = hover ?? Selected();
            var dAt = new Vector2(listRect.X, listRect.Y + listH + line);
            detailRect = new RectangleF(dAt.X, dAt.Y, innerW, detail - line);
            Box(dAt, new Vector2(innerW, detail - line), Ink * alpha);
            DrawDetail(shown, dAt + new Vector2(pad, pad * 0.5f), innerW - 2 * pad, detail - line - pad, lineH, scrollBar, alpha);

            // Footer: Close, the notice, Accept.
            var fAt = new Vector2(listRect.X, dAt.Y + detail - line + edge * 0.5f);
            float bh = footer - edge, bw = rowHeight * 5f;
            closeRect = new RectangleF(fAt.X, fAt.Y, bw, bh);
            Button(closeRect, "Close (" + WarMap.KeyName() + " or Esc)", true, false, line, alpha);
            acceptRect = new RectangleF(fAt.X + innerW - bw * 1.3f, fAt.Y, bw * 1.3f, bh);
            bool can = CanAccept();
            Button(acceptRect, can ? "Accept #" + selected : "Accept", can, can && Inside(acceptRect, mouse), line, alpha);
            if (notice.Length > 0 && (DateTime.UtcNow - noticeAt).TotalSeconds < 20)
            {
                float room = acceptRect.X - closeRect.X - closeRect.Width - 2 * pad;
                string one = notice.Split('\n')[0];
                Text(Fit(one, room), new Vector2(closeRect.X + closeRect.Width + pad, fAt.Y + bh * 0.5f), textScale, Amber * alpha, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
            }
            else if (!can)
                Text("Click a contract to choose it", new Vector2(closeRect.X + closeRect.Width + pad, fAt.Y + bh * 0.5f), textScale, Steel * (0.7f * alpha), MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        // The heading stays; under it the summary and the Contract block's text, wrapped, scrolled with the wheel when too long.
        private void DrawDetail(Item it, Vector2 at, float width, float height, float lineH, float scrollBar, float alpha)
        {
            detailLine = lineH;
            detailMax = 0;
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            if (it == null)
            {
                Text("Point at a contract to read all of it.", at + new Vector2(0, lineH * 0.5f), textScale, Steel * (0.7f * alpha), left);
                return;
            }
            var l = it.L;
            if (detailNumber != l.Number)
            {
                detailNumber = l.Number;
                detailScroll = 0;
            }
            string head = "No. " + l.Number + ", " + l.Type + ", " + Money(l.Pay)
                + (it.Open ? (l.Km >= 0 ? ", about " + l.Km + " km away" : "") : (l.Time.Length > 0 ? ", " + l.Time + " left" : ""));
            Text(head, at + new Vector2(0, lineH * 0.5f), textScale, Amber * alpha, left);

            var top = at + new Vector2(0, lineH * 1.15f);
            float room = height - lineH * 1.15f, textWidth = width - scrollBar;
            var lines = Wrap(l.Job, textWidth, int.MaxValue);
            int summary = lines.Count;
            if (!string.IsNullOrEmpty(l.Full))
                foreach (var paragraph in l.Full.Split('\n'))
                    lines.AddRange(Wrap(paragraph, textWidth, int.MaxValue));
            detailMax = Math.Max(0, lines.Count * lineH - room);
            detailScroll = MathHelper.Clamp(detailScroll, 0, detailMax);

            var clip = new Rectangle((int)top.X, (int)top.Y, (int)width, (int)room);
            using (MyScreenSpace.UsingScissorRectanglePixels(clip))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    float y = top.Y + i * lineH - detailScroll;
                    if (y + lineH >= top.Y && y <= top.Y + room)
                        Text(lines[i], new Vector2(top.X, y + lineH * 0.5f), textScale, (i < summary && lines.Count > summary ? Steel : Salt) * alpha, left);
                }
            }
            if (detailMax > 0)
            {
                float barX = top.X + width - scrollBar * 0.4f, thumb = Math.Max(lineH, room * room / (lines.Count * lineH));
                Box(new Vector2(barX, top.Y), new Vector2(scrollBar * 0.4f, room), Navy * alpha);
                Box(new Vector2(barX, top.Y + (room - thumb) * (detailScroll / detailMax)), new Vector2(scrollBar * 0.4f, thumb), Steel * alpha);
            }
        }

        private void Button(RectangleF r, string label, bool enabled, bool hot, float line, float alpha)
        {
            var at = new Vector2(r.X, r.Y);
            var size = new Vector2(r.Width, r.Height);
            Box(at - new Vector2(line), size + new Vector2(line * 2), (enabled ? Salt : Edge) * alpha);
            Box(at, size, (hot ? new Color(66, 120, 80) : enabled && label.StartsWith("Accept") ? Pine : Ink) * alpha);
            Text(label, at + size * 0.5f, textScale, (enabled ? Salt : Steel * 0.75f) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }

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

        // The text cut to `max` pixels, with "..." at the end when it was cut.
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

        private List<string> Wrap(string s, float max, int maxLines)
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
            if (result.Count > maxLines)
            {
                result.RemoveRange(maxLines, result.Count - maxLines);
                result[maxLines - 1] = Fit(result[maxLines - 1] + " ...", max);
            }
            return result;
        }

        private static void Box(Vector2 topLeft, Vector2 size, Color color)
        {
            var tl = topLeft;
            MyScreenSpaceSprite.DrawPixels(BoxTexture, new Rectangle((int)tl.X, (int)tl.Y, (int)Math.Round(size.X), (int)Math.Round(size.Y)), null, color, 0);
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
