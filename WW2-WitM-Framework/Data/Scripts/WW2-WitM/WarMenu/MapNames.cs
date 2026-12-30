using System;
using System.Collections.Generic;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // One name a map could write under an icon.
    public class MapName
    {
        public MapMarker Marker;
        // The icon's centre and the name's measured size, both in pixels.
        public Vector2 Icon, Size;
        // Set by MapNames.Choose: whether to write it, and the centre of its top edge.
        public bool Show;
        public Vector2 At;
        // Set with Show: the name lies on light ground.
        public bool OnLight;

        // Sites first, then the viewer's faction, then allies.
        public int Rank
        {
            get
            {
                if (Marker.Kind == "Player")
                    return Marker.Mate ? 1 : 2;
                return Marker.Side == "Own" ? 1 : Marker.Side == "Friend" ? 2 : 0;
            }
        }

        // The same craft or site from one drawing to the next, wherever it has moved.
        public string Key
        {
            get { return Marker.Grid != 0 ? Marker.Grid.ToString() : Marker.Kind + "|" + Marker.Name; }
        }
    }

    // Which names a map writes, for the map LCDs and the Map tab. A name always sits under its own icon. It is left out when
    // a more useful icon (or an equal one already named) is close to its icon, or when it would cover an icon or a name. A
    // name written last time holds on a little longer, so that names don't flicker while craft move.
    public static class MapNames
    {
        // Icon distances and overlaps, in icon sizes: hidden names need CloseToAdd and clear room, shown ones give up only
        // at CloseToDrop and a small overlap.
        private const float CloseToAdd = 1.6f, CloseToDrop = 1.4f, Slack = 0.1f;

        // light: whether the map is light at a point of the screen, or null where that is not known. icons: a box for every icon, arrow and mark on the map. view: the map's rectangle. kept: the keys written last time,
        // replaced by this time's.
        public static void Choose(List<MapName> names, List<RectangleF> icons, float icon, RectangleF view, HashSet<string> kept, Func<Vector2, bool> light)
        {
            names.Sort((a, b) =>
            {
                int by = a.Rank - b.Rank;
                if (by != 0)
                    return by;
                bool hadA = kept.Contains(a.Key), hadB = kept.Contains(b.Key);
                if (hadA != hadB)
                    return hadA ? -1 : 1;
                return string.CompareOrdinal(a.Key, b.Key);
            });
            var written = new List<RectangleF>();
            for (int i = 0; i < names.Count; i++)
            {
                var n = names[i];
                bool had = kept.Contains(n.Key);
                float close = icon * (had ? CloseToDrop : CloseToAdd), room = icon * (had ? -Slack : Slack);
                n.Show = false;
                bool crowded = false;
                for (int j = 0; j < names.Count && !crowded; j++)
                    crowded = j != i && Vector2.Distance(names[j].Icon, n.Icon) < close
                        && (names[j].Rank < n.Rank || (names[j].Rank == n.Rank && names[j].Show));
                if (crowded)
                    continue;
                // Under the icon; near a side edge, slid inwards.
                float x = n.Size.X < view.Width ? MathHelper.Clamp(n.Icon.X, view.X + n.Size.X * 0.5f, view.X + view.Width - n.Size.X * 0.5f) : n.Icon.X;
                var at = new Vector2(x, n.Icon.Y + icon * 0.5f);
                var box = new RectangleF(at.X - n.Size.X * 0.5f, at.Y, n.Size.X, n.Size.Y);
                if (box.Y + box.Height > view.Y + view.Height)
                    continue;
                var wide = new RectangleF(box.X - room, box.Y - room, box.Width + room * 2, box.Height + room * 2);
                if (written.Exists(o => Overlaps(o, wide))
                    || icons.Exists(o => Overlaps(o, wide) && Vector2.Distance(o.Position + o.Size * 0.5f, n.Icon) > 1))
                    continue;
                n.Show = true;
                n.At = at;
                written.Add(box);
                n.OnLight = light != null && OnLight(box, light, had, kept.Contains("light " + n.Key));
            }
            kept.Clear();
            foreach (var n in names)
                if (n.Show)
                {
                    kept.Add(n.Key);
                    if (n.OnLight)
                        kept.Add("light " + n.Key);
                }
        }

        // By most of the ground along the name; a name written last time changes its ink only when that is clear, so that
        // one moving along a coast doesn't blink between the two.
        private static bool OnLight(RectangleF box, Func<Vector2, bool> light, bool had, bool was)
        {
            int count = 0;
            for (int i = 0; i < 9; i++)
                if (light(new Vector2(box.X + box.Width * (i + 0.5f) / 9, box.Y + box.Height * 0.55f)))
                    count++;
            return !had ? count >= 5 : was ? count >= 3 : count >= 7;
        }

        private static bool Overlaps(RectangleF a, RectangleF b)
        {
            return a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
        }
    }
}
