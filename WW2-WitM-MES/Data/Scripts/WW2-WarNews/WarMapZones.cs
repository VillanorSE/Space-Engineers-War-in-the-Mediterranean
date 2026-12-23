using System;
using System.Collections.Generic;
using System.Text;

namespace WW2WitM.WarNewsSystem
{
    // One territory zone as the map sees it: a cap on the planet's surface. Dir is the unit vector from the planet's centre
    // to the zone's centre, Half the cap's half angle in radians.
    public struct ZoneShape
    {
        public bool Green;
        public double X, Y, Z, Half;
    }

    // A straight piece of a territory's edge band or hatching; both ends are map positions (X 0..1 left to right, Y 0..1 top to bottom).
    public struct ZoneStrip
    {
        public float X0, Y0, X1, Y1;
        public bool Green;
    }

    // Territory overlay of the map (#94 follow-up): geometry only, no game types, so tools can run it outside the game.
    // Each territory is an edge band plus diagonal hatching inside: green "\" , gray "/". Zones of one side merge like a union:
    // band pieces inside another zone of the same side are left out, and the hatching is one set of lines (a global grid) so it
    // runs on through an overlap. Where the two sides overlap both hatchings show, so they cross.
    // Everything is worked out when a radius or the zoom changes, never per frame; drawing is one rotated sprite per strip.
    // Sizes are in map heights; the caller scales them with the zoom so pieces stay a few pixels long on screen.
    public static class WarMapZones
    {
        // The picture's projection (the same numbers as WarMap and tools/planet-pipeline/build_ingame_map.py).
        public const double LonLeft = -7, LatLimit = 75, Miller = 0.8, LonOffset = 89.609;
        // Planet radius at sea level; a zone's radius is a straight line (as MES measures it), the map wants an angle.
        public const double PlanetRadius = 30101.5;

        private static double Top { get { return MillerY(LatLimit * Math.PI / 180); } }
        public static double Aspect { get { return Math.PI / Top; } }

        public static double MillerY(double latitude)
        {
            return Math.Log(Math.Tan(Math.PI / 4 + Miller * latitude / 2)) / Miller;
        }

        public static ZoneShape Shape(bool green, double x, double y, double z, double radius)
        {
            double length = Math.Sqrt(x * x + y * y + z * z);
            double chord = Math.Min(1, radius / (2 * Math.Max(1, length)));
            return new ZoneShape { Green = green, X = x / length, Y = y / length, Z = z / length, Half = 2 * Math.Asin(chord) };
        }

        // Direction from the planet's centre -> position on the map (Y goes outside 0..1 beyond 75 degrees).
        public static void ToMap(double dx, double dy, double dz, out double x, out double y)
        {
            double lat = -Math.Asin(Math.Max(-1, Math.Min(1, dy)));
            double lon = Math.Atan2(dz, dx) + LonOffset * Math.PI / 180;
            x = (lon * 180 / Math.PI - LonLeft) / 360;
            x -= Math.Floor(x);
            double top = Top;
            y = (top - MillerY(lat)) / (2 * top);
        }

        public static void FromMap(double x, double y, out double dx, out double dy, out double dz)
        {
            double top = Top;
            double lat = 2 / Miller * (Math.Atan(Math.Exp(Miller * (top - y * 2 * top))) - Math.PI / 4);
            double lon = (x * 360 + LonLeft) * Math.PI / 180 - LonOffset * Math.PI / 180;
            dx = Math.Cos(lat) * Math.Cos(lon);
            dy = -Math.Sin(lat);
            dz = Math.Cos(lat) * Math.Sin(lon);
        }

        private static bool Inside(ZoneShape zone, double dx, double dy, double dz)
        {
            return dx * zone.X + dy * zone.Y + dz * zone.Z > Math.Cos(zone.Half);
        }

        // Is the point inside any zone of the given side other than zone `skip`?
        private static bool InsideOther(List<ZoneShape> zones, int skip, double dx, double dy, double dz)
        {
            for (int j = 0; j < zones.Count; j++)
                if (j != skip && zones[j].Green == zones[skip].Green && Inside(zones[j], dx, dy, dz))
                    return true;
            return false;
        }

        private static void OnEdge(ZoneShape zone, double theta, out double dx, out double dy, out double dz)
        {
            // Two unit vectors at right angles to the centre.
            double ux, uy, uz;
            if (Math.Abs(zone.Y) < 0.9) { ux = -zone.Z; uy = 0; uz = zone.X; }
            else { ux = 0; uy = zone.Z; uz = -zone.Y; }
            double ul = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            ux /= ul; uy /= ul; uz /= ul;
            double vx = zone.Y * uz - zone.Z * uy, vy = zone.Z * ux - zone.X * uz, vz = zone.X * uy - zone.Y * ux;
            double c = Math.Cos(zone.Half), s = Math.Sin(zone.Half), ct = Math.Cos(theta) * s, st = Math.Sin(theta) * s;
            dx = zone.X * c + ux * ct + vx * st;
            dy = zone.Y * c + uy * ct + vy * st;
            dz = zone.Z * c + uz * ct + vz * st;
        }

        // segment: longest band piece; spacing: distance between hatch lines; fillStep: height of the tint rows (0 = no fill),
        // which tile the map exactly so neighbouring rows neither overlap nor leave gaps. All in map heights.
        // Neutral Spain wins over the territories: nothing of a side's tint, hatching or edge band is drawn inside it (Spain draws
        // its own look, WarMapSpain.cs). Set while Build runs.
        private static SpainMask cut;

        public static void Build(List<ZoneShape> zones, double segment, double spacing, double fillStep, List<ZoneStrip> bands, List<ZoneStrip> hatch, List<ZoneStrip> fill, SpainMask spain = null)
        {
            bands.Clear();
            hatch.Clear();
            fill.Clear();
            cut = spain != null && spain.HasInclude ? spain : null;
            try
            {
                Build(zones, segment, spacing, fillStep, bands, hatch, fill);
            }
            finally
            {
                cut = null;
            }
        }

        private static void Build(List<ZoneShape> zones, double segment, double spacing, double fillStep, List<ZoneStrip> bands, List<ZoneStrip> hatch, List<ZoneStrip> fill)
        {
            if (fillStep > 0)
            {
                Fill(zones, true, fillStep, fill);
                Fill(zones, false, fillStep, fill);
            }
            for (int i = 0; i < zones.Count; i++)
                Band(zones, i, segment, bands);
            Hatch(zones, true, spacing, hatch);
            Hatch(zones, false, spacing, hatch);
        }

        private static bool Hidden(List<ZoneShape> zones, int i, double theta)
        {
            double dx, dy, dz;
            OnEdge(zones[i], theta, out dx, out dy, out dz);
            return InsideOther(zones, i, dx, dy, dz) || (cut != null && cut.Covered(dx, dy, dz));
        }

        private static void Band(List<ZoneShape> zones, int i, double segment, List<ZoneStrip> output)
        {
            // Enough pieces that each is at most `segment` long; the map stretches a circle up to about twice its size near
            // the top and bottom edges, so the radius is taken twice over.
            double radius = 2 * zones[i].Half / (2 * Top);
            int points = (int)Math.Min(4000, Math.Max(24, Math.Ceiling(2 * Math.PI * radius / segment)));
            double step = 2 * Math.PI / points;
            bool hidden = Hidden(zones, i, 0), first = hidden;
            for (int k = 0; k < points; k++)
            {
                double a = k * step, b = a + step;
                bool hiddenB = k == points - 1 ? first : Hidden(zones, i, b);
                if (!(hidden && hiddenB))
                {
                    // A piece that ends inside another zone stops where the two edges cross (bisection).
                    double from = a, to = b;
                    if (hidden) from = Cross(zones, i, b, a);
                    if (hiddenB) to = Cross(zones, i, a, b);
                    Add(zones[i], from, to, output);
                }
                hidden = hiddenB;
            }
        }

        // The angle between visible and hidden where the edge goes under another zone.
        private static double Cross(List<ZoneShape> zones, int i, double visible, double hidden)
        {
            for (int n = 0; n < 12; n++)
            {
                double mid = (visible + hidden) * 0.5;
                if (Hidden(zones, i, mid)) hidden = mid; else visible = mid;
            }
            return visible;
        }

        private static void Add(ZoneShape zone, double from, double to, List<ZoneStrip> output)
        {
            double dx, dy, dz, x0, y0, x1, y1;
            OnEdge(zone, from, out dx, out dy, out dz);
            ToMap(dx, dy, dz, out x0, out y0);
            OnEdge(zone, to, out dx, out dy, out dz);
            ToMap(dx, dy, dz, out x1, out y1);
            // Across the picture's side edges, or past its top and bottom: leave out.
            if (Math.Abs(x1 - x0) > 0.5 || y0 < 0 || y0 > 1 || y1 < 0 || y1 > 1)
                return;
            output.Add(new ZoneStrip { X0 = (float)x0, Y0 = (float)y0, X1 = (float)x1, Y1 = (float)y1, Green = zone.Green });
        }

        // Green hatches top left to bottom right ("\"), gray bottom left to top right ("/"). Lines sit on a grid fixed to the
        // map, so every zone of a side shares them.
        private static void Hatch(List<ZoneShape> all, bool green, double spacing, List<ZoneStrip> output)
        {
            var zones = new List<ZoneShape>();
            foreach (var z in all)
                if (z.Green == green)
                    zones.Add(z);
            if (zones.Count == 0)
                return;
            double aspect = Aspect, sample = 0.01, pitch = spacing * Math.Sqrt(2);
            // Each line is sampled only where it crosses a zone's bounding box (in X = x * aspect, y), which keeps a zoomed
            // rebuild quick.
            var boxes = new List<double>();
            foreach (var z in zones)
                Box(z, aspect, boxes);
            var spans = new List<double>();
            // Green: x - y = c; gray: x + y = c.
            double from = green ? -1 : 0, to = green ? aspect : aspect + 1;
            for (double c = Math.Ceiling(from / pitch) * pitch; c <= to; c += pitch)
            {
                spans.Clear();
                for (int b = 0; b < boxes.Count; b += 4)
                {
                    double x0 = green ? Math.Max(boxes[b], c + boxes[b + 2]) : Math.Max(boxes[b], c - boxes[b + 3]);
                    double x1 = green ? Math.Min(boxes[b + 1], c + boxes[b + 3]) : Math.Min(boxes[b + 1], c - boxes[b + 2]);
                    if (x0 < x1) { spans.Add(x0); spans.Add(x1); }
                }
                for (int k = 0; k < spans.Count; k += 2)
                {
                    double x0 = spans[k], x1 = spans[k + 1];
                    // Overlapping boxes: start where an earlier span ended.
                    for (int m = 0; m < k; m += 2)
                        if (spans[m] <= x0 && spans[m + 1] > x0)
                            x0 = spans[m + 1];
                    if (x0 < x1)
                        Sample(zones, green, c, aspect, x0, x1, sample, output);
                }
            }
        }

        // A zone's bounding box on the map as x0, x1 (times aspect), y0, y1; split in two where it crosses the side edges.
        private static void Box(ZoneShape z, double aspect, List<double> boxes)
        {
            double lat = -Math.Asin(Math.Max(-1, Math.Min(1, z.Y))), lon = Math.Atan2(z.Z, z.X);
            double y0 = RowOf(lat + z.Half), y1 = RowOf(lat - z.Half);
            double across = Math.Abs(lat) + z.Half < Math.PI / 2 * 0.999 ? Math.Asin(Math.Min(1, Math.Sin(z.Half) / Math.Cos(lat))) : Math.PI;
            double half = across / (2 * Math.PI) + 0.002, x = (lon * 180 / Math.PI + LonOffset - LonLeft) / 360;
            x -= Math.Floor(x);
            if (half >= 0.5) { AddBox(boxes, 0, 1, y0, y1, aspect); return; }
            AddBox(boxes, Math.Max(0, x - half), Math.Min(1, x + half), y0, y1, aspect);
            if (x - half < 0) AddBox(boxes, x - half + 1, 1, y0, y1, aspect);
            if (x + half > 1) AddBox(boxes, 0, x + half - 1, y0, y1, aspect);
        }

        private static void AddBox(List<double> boxes, double x0, double x1, double y0, double y1, double aspect)
        {
            boxes.Add(x0 * aspect);
            boxes.Add(x1 * aspect);
            boxes.Add(Math.Max(0, y0 - 0.002));
            boxes.Add(Math.Min(1, y1 + 0.002));
        }

        // Runs of one line between x0 and x1 that lie inside the side's zones.
        private static void Sample(List<ZoneShape> zones, bool green, double c, double aspect, double x0, double x1, double sample, List<ZoneStrip> output)
        {
            bool inside = false;
            double start = 0, last = x0;
            for (double x = x0; ; x += sample)
            {
                double at = Math.Min(x, x1);
                bool now = OnLine(zones, green, c, at, aspect);
                // Each end is found exactly (bisection between the last two samples), so it meets the band at any zoom.
                if (now && !inside) { start = at == x0 ? x0 : Edge(zones, green, c, aspect, last, at); inside = true; }
                if (!now && inside) { Run(output, green, start, Edge(zones, green, c, aspect, at, last), c, aspect); inside = false; }
                last = at;
                if (at >= x1)
                    break;
            }
            if (inside)
                Run(output, green, start, last, c, aspect);
        }

        private static bool OnLine(List<ZoneShape> zones, bool green, double c, double x, double aspect)
        {
            return Covered(zones, x / aspect, green ? x - c : c - x);
        }

        // Between an outside x and an inside x: where the line crosses the zones' edge.
        private static double Edge(List<ZoneShape> zones, bool green, double c, double aspect, double outside, double inside)
        {
            for (int n = 0; n < 12; n++)
            {
                double mid = (outside + inside) * 0.5;
                if (OnLine(zones, green, c, mid, aspect)) inside = mid; else outside = mid;
            }
            return inside;
        }

        // Map row (0 top .. 1 bottom) of a latitude, clamped to the picture.
        private static double RowOf(double latitude)
        {
            double top = Top;
            double lat = Math.Max(-LatLimit, Math.Min(LatLimit, latitude * 180 / Math.PI)) * Math.PI / 180;
            return Math.Max(0, Math.Min(1, (top - MillerY(lat)) / (2 * top)));
        }

        // Horizontal rows covering a side's merged zones (the tint under the hatching). A row of constant latitude crosses a zone in
        // one span of longitude, worked out exactly, so the row ends follow the edge at any zoom.
        private static void Fill(List<ZoneShape> all, bool green, double step, List<ZoneStrip> output)
        {
            var spans = new List<double>();
            int rows = Math.Max(1, (int)Math.Round(1 / step));
            double top = Top;
            for (int r = 0; r < rows; r++)
            {
                double y = (r + 0.5) / rows;
                double lat = 2 / Miller * (Math.Atan(Math.Exp(Miller * (top - y * 2 * top))) - Math.PI / 4);
                spans.Clear();
                foreach (var z in all)
                {
                    if (z.Green != green)
                        continue;
                    double lat0 = -Math.Asin(Math.Max(-1, Math.Min(1, z.Y))), lon0 = Math.Atan2(z.Z, z.X);
                    double across = Math.Cos(lat) * Math.Cos(lat0), k;
                    k = Math.Abs(across) < 1e-12 ? (Math.Sin(lat) * Math.Sin(lat0) > Math.Cos(z.Half) ? -2 : 2)
                        : (Math.Cos(z.Half) - Math.Sin(lat) * Math.Sin(lat0)) / across;
                    if (k >= 1)
                        continue;
                    double half = k <= -1 ? Math.PI : Math.Acos(k);
                    double x = ((lon0 - half) * 180 / Math.PI + LonOffset - LonLeft) / 360, w = half / Math.PI;
                    x -= Math.Floor(x);
                    if (w >= 1) { spans.Add(0); spans.Add(1); }
                    else if (x + w > 1) { spans.Add(x); spans.Add(1); spans.Add(0); spans.Add(x + w - 1); }
                    else { spans.Add(x); spans.Add(x + w); }
                }
                Merge(spans, green, y, lat, output);
            }
        }

        // Spans as start/end pairs -> merged rows.
        private static void Merge(List<double> spans, bool green, double y, double lat, List<ZoneStrip> output)
        {
            int n = spans.Count / 2;
            if (n == 0)
                return;
            // Spain's stretches of this row are cut out of the merged spans.
            var cuts = cut != null ? cut.RowSpans(lat) : null;
            if (cuts != null && cuts.Count > 0)
            {
                var starts2 = new double[n];
                var ends2 = new double[n];
                for (int i = 0; i < n; i++) { starts2[i] = spans[2 * i]; ends2[i] = spans[2 * i + 1]; }
                Array.Sort(starts2, ends2);
                var merged = new List<double[]>();
                double ma = starts2[0], mb = ends2[0];
                for (int i = 1; i < n; i++)
                {
                    if (starts2[i] <= mb) { mb = Math.Max(mb, ends2[i]); continue; }
                    merged.Add(new[] { ma, mb });
                    ma = starts2[i];
                    mb = ends2[i];
                }
                merged.Add(new[] { ma, mb });
                foreach (var piece in WarMapSpain.Subtract(merged, cuts))
                    output.Add(new ZoneStrip { X0 = (float)piece[0], Y0 = (float)y, X1 = (float)piece[1], Y1 = (float)y, Green = green });
                return;
            }
            var starts = new double[n];
            var ends = new double[n];
            for (int i = 0; i < n; i++) { starts[i] = spans[2 * i]; ends[i] = spans[2 * i + 1]; }
            Array.Sort(starts, ends);
            double a = starts[0], b = ends[0];
            for (int i = 1; i < n; i++)
            {
                if (starts[i] <= b) { b = Math.Max(b, ends[i]); continue; }
                output.Add(new ZoneStrip { X0 = (float)a, Y0 = (float)y, X1 = (float)b, Y1 = (float)y, Green = green });
                a = starts[i];
                b = ends[i];
            }
            output.Add(new ZoneStrip { X0 = (float)a, Y0 = (float)y, X1 = (float)b, Y1 = (float)y, Green = green });
        }

        private static bool Covered(List<ZoneShape> zones, double x, double y)
        {
            double dx, dy, dz;
            FromMap(x, y, out dx, out dy, out dz);
            if (cut != null && cut.Covered(dx, dy, dz))
                return false;
            foreach (var zone in zones)
                if (Inside(zone, dx, dy, dz))
                    return true;
            return false;
        }

        private static void Run(List<ZoneStrip> output, bool green, double xa, double xb, double c, double aspect)
        {
            if (xb - xa < 1e-4)
                return;
            double ya = green ? xa - c : c - xa, yb = green ? xb - c : c - xb;
            output.Add(new ZoneStrip { X0 = (float)(xa / aspect), Y0 = (float)ya, X1 = (float)(xb / aspect), Y1 = (float)yb, Green = green });
        }
    }
}
