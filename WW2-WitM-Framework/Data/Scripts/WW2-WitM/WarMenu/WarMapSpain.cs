using System;
using System.Collections.Generic;

namespace WW2WitM.WarMenu
{
    // Neutral Spain on the map: the circles of the Framework's Data/Spain/SpainZone.txt (include circles joined, exclude
    // circles such as Gibraltar cut out). Geometry only, no game types, like WarMapZones.cs, so tools can run it.
    // Look: a tint, vertical hatching ("|", the sides use "\" and "/") and an edge band around the joined shape; the edge of
    // an excluded circle shows as a band too, so Gibraltar is a hole. Pieces are ZoneStrip, drawn like the territories'.
    public class SpainOverlay
    {
        public readonly List<ZoneStrip> Bands = new List<ZoneStrip>(), Hatch = new List<ZoneStrip>(), Fill = new List<ZoneStrip>();
        private readonly double segment, spacing, fillStep;
        private List<MapCircle> last = new List<MapCircle>();
        private float zoom;

        public double RowHeight { get; private set; }

        public SpainOverlay(double segment, double spacing, double fillStep)
        {
            this.segment = segment;
            this.spacing = spacing;
            this.fillStep = fillStep;
        }

        public void Update(List<MapCircle> circles, float zoom = 1)
        {
            bool same = circles.Count == last.Count && zoom == this.zoom;
            for (int i = 0; same && i < circles.Count; i++)
                same = circles[i].Radius == last[i].Radius && circles[i].X == last[i].X && circles[i].Y == last[i].Y
                    && circles[i].Z == last[i].Z && circles[i].Exclude == last[i].Exclude;
            if (same)
                return;
            last = new List<MapCircle>(circles);
            this.zoom = zoom;
            int rows = Math.Max(1, (int)Math.Round(zoom / fillStep));
            RowHeight = 1.0 / rows;
            WarMapSpain.Build(circles, segment / zoom, spacing / zoom, RowHeight, Bands, Hatch, Fill);
        }
    }

    // Neutral Spain as a test: Covered says whether a direction from the planet's centre is in Spain; RowSpans gives the
    // stretches of map X on a row of latitude that are in Spain (the territory drawing cuts those out). The Encounters mod
    // keeps its own small copy of the test for its war rules (SpainBorder.cs there).
    public sealed class SpainMask
    {
        internal readonly List<Cap> Caps = new List<Cap>();

        public SpainMask(List<MapCircle> circles)
        {
            foreach (var c in circles)
            {
                double length = Math.Sqrt(c.X * c.X + c.Y * c.Y + c.Z * c.Z);
                if (length < 1 || c.Radius <= 0)
                    continue;
                // A radius is distance along the ground (the Framework's Spain.Contains), so the half angle is radius / planet radius.
                Caps.Add(new Cap { X = c.X / length, Y = c.Y / length, Z = c.Z / length, Half = Math.Min(Math.PI, c.Radius / length), Exclude = c.Exclude });
            }
        }

        public bool HasInclude
        {
            get
            {
                foreach (var c in Caps)
                    if (!c.Exclude)
                        return true;
                return false;
            }
        }

        // dx, dy, dz: unit vector from the planet's centre.
        public bool Covered(double dx, double dy, double dz)
        {
            return WarMapSpain.Covered(Caps, dx, dy, dz);
        }

        // Map X spans (start, end pairs, 0..1) in Spain on the row at this latitude (radians).
        public List<double[]> RowSpans(double lat)
        {
            var include = new List<double>();
            var exclude = new List<double>();
            foreach (var c in Caps)
                WarMapSpain.Span(c, lat, c.Exclude ? exclude : include);
            return WarMapSpain.Subtract(WarMapSpain.Merge(include), WarMapSpain.Merge(exclude));
        }
    }

    internal struct Cap
    {
        public double X, Y, Z, Half;
        public bool Exclude;
    }

    public static class WarMapSpain
    {
        public static void Build(List<MapCircle> circles, double segment, double spacing, double fillStep, List<ZoneStrip> bands, List<ZoneStrip> hatch, List<ZoneStrip> fill)
        {
            bands.Clear();
            hatch.Clear();
            fill.Clear();
            var mask = new SpainMask(circles);
            if (!mask.HasInclude)
                return;
            var caps = mask.Caps;
            var raw = new List<ZoneStrip>();
            for (int i = 0; i < caps.Count; i++)
                Band(caps, i, segment, raw);
            // The map shows a smoothed outline of the joined circles (looks only; the zones stay circles). When the edge pieces do
            // not chain into closed loops, the plain circle edges are drawn instead.
            var loops = SmoothOutline(raw);
            if (loops != null)
            {
                Outline(loops, segment, bands);
                if (fillStep > 0)
                    LoopFill(loops, fillStep, fill);
                LoopHatch(loops, spacing, hatch);
                return;
            }
            if (fillStep > 0)
                Fill(caps, fillStep, fill);
            bands.AddRange(raw);
            Hatch(caps, spacing, fill, hatch);
        }

        // ---------------- smoothed outline ----------------

        // Smoothing width along the edge, in map X units (about 14 px of a 2400 px picture): moves the line by 0.5 km at most.
        private const double Sigma = 0.0058;
        private const double JoinTolerance = 0.0005;

        // Chains the edge pieces into closed loops and smooths each; null when any loop does not close.
        internal static List<List<double[]>> SmoothOutline(List<ZoneStrip> raw)
        {
            if (raw.Count == 0)
                return null;
            var chained = Chain(raw);
            if (chained == null)
                return null;
            var result = new List<List<double[]>>();
            foreach (var loop in chained)
            {
                var smooth = SmoothLoop(loop);
                if (smooth != null)
                    result.Add(smooth);
            }
            return result.Count > 0 ? result : null;
        }

        private static bool Near(double[] a, double x, double y)
        {
            return Math.Abs(a[0] - x) < JoinTolerance && Math.Abs(a[1] - y) < JoinTolerance;
        }

        private static List<List<double[]>> Chain(List<ZoneStrip> strips)
        {
            int n = strips.Count;
            var used = new bool[n];
            var loops = new List<List<double[]>>();
            for (int i = 0; i < n; i++)
            {
                if (used[i])
                    continue;
                used[i] = true;
                var pts = new List<double[]> { new[] { (double)strips[i].X0, (double)strips[i].Y0 }, new[] { (double)strips[i].X1, (double)strips[i].Y1 } };
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    for (int j = 0; j < n; j++)
                    {
                        if (used[j])
                            continue;
                        double ax = strips[j].X0, ay = strips[j].Y0, bx = strips[j].X1, by = strips[j].Y1;
                        var head = pts[0];
                        var tail = pts[pts.Count - 1];
                        if (Near(tail, ax, ay)) pts.Add(new[] { bx, by });
                        else if (Near(tail, bx, by)) pts.Add(new[] { ax, ay });
                        else if (Near(head, ax, ay)) pts.Insert(0, new[] { bx, by });
                        else if (Near(head, bx, by)) pts.Insert(0, new[] { ax, ay });
                        else continue;
                        used[j] = true;
                        grew = true;
                    }
                }
                if (pts.Count < 4 || !Near(pts[0], pts[pts.Count - 1][0], pts[pts.Count - 1][1]))
                    return null;
                pts.RemoveAt(pts.Count - 1);
                loops.Add(pts);
            }
            return loops;
        }

        // Evenly spaced points along the closed loop, then a wrap-around Gaussian average. Done in a picture-shaped space
        // (X times the map's aspect) so the width is the same in every direction. Null for a loop too small to matter.
        private static List<double[]> SmoothLoop(List<double[]> loop)
        {
            double aspect = WarMapZones.Aspect;
            int count = loop.Count;
            var cum = new double[count + 1];
            for (int i = 0; i < count; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % count];
                cum[i + 1] = cum[i] + Math.Sqrt(Math.Pow((b[0] - a[0]) * aspect, 2) + Math.Pow(b[1] - a[1], 2));
            }
            double perimeter = cum[count];
            double sigma = Sigma * aspect;
            if (perimeter < 4 * sigma)
                return null;
            int n = Math.Max(24, (int)(perimeter / (sigma / 6)));
            double step = perimeter / n;
            var xs = new double[n];
            var ys = new double[n];
            int seg = 0;
            for (int k = 0; k < n; k++)
            {
                double d = k * step;
                while (seg < count - 1 && cum[seg + 1] < d)
                    seg++;
                var a = loop[seg];
                var b = loop[(seg + 1) % count];
                double len = cum[seg + 1] - cum[seg], t = len > 1e-12 ? (d - cum[seg]) / len : 0;
                xs[k] = a[0] + (b[0] - a[0]) * t;
                ys[k] = a[1] + (b[1] - a[1]) * t;
            }
            double sd = sigma / step;
            int radius = (int)Math.Ceiling(3 * sd);
            var weight = new double[radius + 1];
            double total = 0;
            for (int k = 0; k <= radius; k++)
            {
                weight[k] = Math.Exp(-0.5 * k * k / (sd * sd));
                total += k == 0 ? weight[k] : 2 * weight[k];
            }
            var result = new List<double[]>(n);
            for (int i = 0; i < n; i++)
            {
                double sx = 0, sy = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int at = ((i + k) % n + n) % n;
                    double w = weight[Math.Abs(k)];
                    sx += xs[at] * w;
                    sy += ys[at] * w;
                }
                result.Add(new[] { sx / total, sy / total });
            }
            return result;
        }

        // The smoothed loops as edge pieces about `segment` long (a loop gets at least 24 pieces).
        private static void Outline(List<List<double[]>> loops, double segment, List<ZoneStrip> output)
        {
            double aspect = WarMapZones.Aspect;
            foreach (var loop in loops)
            {
                double perimeter = 0;
                for (int i = 0; i < loop.Count; i++)
                {
                    var a = loop[i];
                    var b = loop[(i + 1) % loop.Count];
                    perimeter += Math.Sqrt(Math.Pow((b[0] - a[0]) * aspect, 2) + Math.Pow(b[1] - a[1], 2));
                }
                int pieces = (int)Math.Max(24, Math.Ceiling(perimeter / (segment * aspect)));
                int every = Math.Max(1, loop.Count / pieces);
                int from = 0;
                while (from < loop.Count)
                {
                    int to = from + every;
                    if (loop.Count - to < every)
                        to = loop.Count;
                    var a = loop[from];
                    var b = loop[to % loop.Count];
                    output.Add(new ZoneStrip { X0 = (float)a[0], Y0 = (float)a[1], X1 = (float)b[0], Y1 = (float)b[1] });
                    from = to;
                }
            }
        }

        // Tint rows: on each row the loops' edges are crossed in pairs (inside, outside, ...).
        private static void LoopFill(List<List<double[]>> loops, double step, List<ZoneStrip> output)
        {
            int rows = Math.Max(1, (int)Math.Round(1 / step));
            var hits = new List<double>();
            for (int r = 0; r < rows; r++)
            {
                double y = (r + 0.5) / rows;
                hits.Clear();
                foreach (var loop in loops)
                    for (int i = 0; i < loop.Count; i++)
                    {
                        var a = loop[i];
                        var b = loop[(i + 1) % loop.Count];
                        if ((a[1] <= y) != (b[1] <= y))
                            hits.Add(a[0] + (y - a[1]) / (b[1] - a[1]) * (b[0] - a[0]));
                    }
                hits.Sort();
                for (int i = 0; i + 1 < hits.Count; i += 2)
                    output.Add(new ZoneStrip { X0 = (float)hits[i], Y0 = (float)y, X1 = (float)hits[i + 1], Y1 = (float)y });
            }
        }

        // Vertical hatch lines on a grid fixed to the map, cut at the loops' edges.
        private static void LoopHatch(List<List<double[]>> loops, double spacing, List<ZoneStrip> output)
        {
            double pitch = spacing / WarMapZones.Aspect;
            double x0 = 1, x1 = 0;
            foreach (var loop in loops)
                foreach (var p in loop)
                {
                    x0 = Math.Min(x0, p[0]);
                    x1 = Math.Max(x1, p[0]);
                }
            var hits = new List<double>();
            for (double x = Math.Ceiling(x0 / pitch) * pitch; x <= x1; x += pitch)
            {
                hits.Clear();
                foreach (var loop in loops)
                    for (int i = 0; i < loop.Count; i++)
                    {
                        var a = loop[i];
                        var b = loop[(i + 1) % loop.Count];
                        if ((a[0] <= x) != (b[0] <= x))
                            hits.Add(a[1] + (x - a[0]) / (b[0] - a[0]) * (b[1] - a[1]));
                    }
                hits.Sort();
                for (int i = 0; i + 1 < hits.Count; i += 2)
                    Run(output, x, hits[i], hits[i + 1]);
            }
        }

        // ---------------- shape tests ----------------

        private static bool Inside(Cap c, double dx, double dy, double dz)
        {
            return dx * c.X + dy * c.Y + dz * c.Z > Math.Cos(c.Half);
        }

        // In Spain: inside an include circle and in no exclude circle.
        internal static bool Covered(List<Cap> caps, double dx, double dy, double dz)
        {
            bool inside = false;
            foreach (var c in caps)
            {
                if (!Inside(c, dx, dy, dz))
                    continue;
                if (c.Exclude)
                    return false;
                inside = true;
            }
            return inside;
        }

        private static bool CoveredAt(List<Cap> caps, double x, double y)
        {
            double dx, dy, dz;
            WarMapZones.FromMap(x, y, out dx, out dy, out dz);
            return Covered(caps, dx, dy, dz);
        }

        private static void OnEdge(Cap zone, double theta, out double dx, out double dy, out double dz)
        {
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

        // Is this point of circle i's edge on the edge of the finished shape? An include edge counts where no other include
        // circle covers it and no exclude circle does; an exclude edge counts only inside an include circle and in no other exclude.
        private static bool Shown(List<Cap> caps, int i, double theta)
        {
            double dx, dy, dz;
            OnEdge(caps[i], theta, out dx, out dy, out dz);
            bool inInclude = false;
            for (int j = 0; j < caps.Count; j++)
            {
                if (j == i || !Inside(caps[j], dx, dy, dz))
                    continue;
                if (caps[j].Exclude)
                    return false;
                inInclude = true;
            }
            return caps[i].Exclude ? inInclude : !inInclude;
        }

        // ---------------- edge band ----------------

        private static void Band(List<Cap> caps, int i, double segment, List<ZoneStrip> output)
        {
            double top = Math.Abs(Top());
            double radius = 2 * caps[i].Half / (2 * top);
            int points = (int)Math.Min(4000, Math.Max(24, Math.Ceiling(2 * Math.PI * radius / segment)));
            double step = 2 * Math.PI / points;
            bool shown = Shown(caps, i, 0), first = shown;
            for (int k = 0; k < points; k++)
            {
                double a = k * step, b = a + step;
                bool shownB = k == points - 1 ? first : Shown(caps, i, b);
                if (shown || shownB)
                {
                    double from = a, to = b;
                    if (!shown) from = Cross(caps, i, a, b);
                    if (!shownB) to = Cross(caps, i, b, a);
                    Add(caps[i], from, to, output);
                }
                shown = shownB;
            }
        }

        // Where the edge changes between hidden (first argument side) and shown (second), by bisection.
        private static double Cross(List<Cap> caps, int i, double hidden, double shown)
        {
            for (int n = 0; n < 12; n++)
            {
                double mid = (hidden + shown) * 0.5;
                if (Shown(caps, i, mid)) shown = mid; else hidden = mid;
            }
            return shown;
        }

        private static void Add(Cap zone, double from, double to, List<ZoneStrip> output)
        {
            double dx, dy, dz, x0, y0, x1, y1;
            OnEdge(zone, from, out dx, out dy, out dz);
            WarMapZones.ToMap(dx, dy, dz, out x0, out y0);
            OnEdge(zone, to, out dx, out dy, out dz);
            WarMapZones.ToMap(dx, dy, dz, out x1, out y1);
            if (Math.Abs(x1 - x0) > 0.5 || y0 < 0 || y0 > 1 || y1 < 0 || y1 > 1)
                return;
            output.Add(new ZoneStrip { X0 = (float)x0, Y0 = (float)y0, X1 = (float)x1, Y1 = (float)y1 });
        }

        private static double Top()
        {
            return WarMapZones.MillerY(WarMapZones.LatLimit * Math.PI / 180);
        }

        // ---------------- tint rows ----------------

        // Row at constant latitude: each circle covers one span of longitude; include spans are joined, exclude spans cut out.
        private static void Fill(List<Cap> caps, double step, List<ZoneStrip> output)
        {
            int rows = Math.Max(1, (int)Math.Round(1 / step));
            double top = Top();
            var include = new List<double>();
            var exclude = new List<double>();
            for (int r = 0; r < rows; r++)
            {
                double y = (r + 0.5) / rows;
                double lat = 2 / WarMapZones.Miller * (Math.Atan(Math.Exp(WarMapZones.Miller * (top - y * 2 * top))) - Math.PI / 4);
                include.Clear();
                exclude.Clear();
                foreach (var c in caps)
                    Span(c, lat, c.Exclude ? exclude : include);
                foreach (var s in Subtract(Merge(include), Merge(exclude)))
                    output.Add(new ZoneStrip { X0 = (float)s[0], Y0 = (float)y, X1 = (float)s[1], Y1 = (float)y });
            }
        }

        // The cap's longitude span on a row at latitude lat, as start/end pairs in map X (0..1), split at the picture's edges.
        internal static void Span(Cap z, double lat, List<double> spans)
        {
            double lat0 = -Math.Asin(Math.Max(-1, Math.Min(1, z.Y))), lon0 = Math.Atan2(z.Z, z.X);
            double across = Math.Cos(lat) * Math.Cos(lat0), k;
            k = Math.Abs(across) < 1e-12 ? (Math.Sin(lat) * Math.Sin(lat0) > Math.Cos(z.Half) ? -2 : 2)
                : (Math.Cos(z.Half) - Math.Sin(lat) * Math.Sin(lat0)) / across;
            if (k >= 1)
                return;
            double half = k <= -1 ? Math.PI : Math.Acos(k);
            double x = ((lon0 - half) * 180 / Math.PI + WarMapZones.LonOffset - WarMapZones.LonLeft) / 360, w = half / Math.PI;
            x -= Math.Floor(x);
            if (w >= 1) { spans.Add(0); spans.Add(1); }
            else if (x + w > 1) { spans.Add(x); spans.Add(1); spans.Add(0); spans.Add(x + w - 1); }
            else { spans.Add(x); spans.Add(x + w); }
        }

        internal static List<double[]> Merge(List<double> spans)
        {
            var result = new List<double[]>();
            int n = spans.Count / 2;
            if (n == 0)
                return result;
            var starts = new double[n];
            var ends = new double[n];
            for (int i = 0; i < n; i++) { starts[i] = spans[2 * i]; ends[i] = spans[2 * i + 1]; }
            Array.Sort(starts, ends);
            double a = starts[0], b = ends[0];
            for (int i = 1; i < n; i++)
            {
                if (starts[i] <= b) { b = Math.Max(b, ends[i]); continue; }
                result.Add(new[] { a, b });
                a = starts[i];
                b = ends[i];
            }
            result.Add(new[] { a, b });
            return result;
        }

        internal static List<double[]> Subtract(List<double[]> from, List<double[]> cut)
        {
            var result = new List<double[]>();
            foreach (var s in from)
            {
                double a = s[0], b = s[1];
                foreach (var c in cut)
                {
                    if (c[1] <= a || c[0] >= b)
                        continue;
                    if (c[0] > a)
                        result.Add(new[] { a, c[0] });
                    a = Math.Max(a, c[1]);
                    if (a >= b)
                        break;
                }
                if (a < b)
                    result.Add(new[] { a, b });
            }
            return result;
        }

        // ---------------- hatching ----------------

        // Vertical lines on a grid fixed to the map, over the shape's bounding box taken from the tint rows (or the band when
        // there is no tint): each is cut into the runs that lie in Spain, ends found by bisection.
        private static void Hatch(List<Cap> caps, double spacing, List<ZoneStrip> fill, List<ZoneStrip> output)
        {
            double aspect = WarMapZones.Aspect, pitch = spacing / aspect;
            double x0 = 1, x1 = 0, y0 = 1, y1 = 0;
            if (fill.Count > 0)
            {
                foreach (var s in fill)
                {
                    x0 = Math.Min(x0, s.X0); x1 = Math.Max(x1, s.X1);
                    y0 = Math.Min(y0, s.Y0); y1 = Math.Max(y1, s.Y0);
                }
                double row = 1.0 / Math.Max(1, (int)Math.Round(1 / Math.Max(1e-4, RowStep(fill))));
                y0 = Math.Max(0, y0 - row); y1 = Math.Min(1, y1 + row);
            }
            else
            {
                x0 = 0; x1 = 1; y0 = 0; y1 = 1;
            }
            const double sample = 0.004;
            for (double x = Math.Ceiling(x0 / pitch) * pitch; x <= x1; x += pitch)
            {
                bool inside = false;
                double start = 0, last = y0;
                for (double y = y0; ; y += sample)
                {
                    double at = Math.Min(y, y1);
                    bool now = CoveredAt(caps, x, at);
                    if (now && !inside) { start = at == y0 ? y0 : EdgeY(caps, x, last, at); inside = true; }
                    if (!now && inside) { Run(output, x, start, EdgeY(caps, x, at, last)); inside = false; }
                    last = at;
                    if (at >= y1)
                        break;
                }
                if (inside)
                    Run(output, x, start, last);
            }
        }

        private static double RowStep(List<ZoneStrip> fill)
        {
            // The spacing between two different rows' Y values (the rows tile the map exactly).
            double first = fill[0].Y0;
            foreach (var s in fill)
                if (s.Y0 > first + 1e-9)
                    return s.Y0 - first;
            return 1;
        }

        private static double EdgeY(List<Cap> caps, double x, double outside, double inside)
        {
            for (int n = 0; n < 12; n++)
            {
                double mid = (outside + inside) * 0.5;
                if (CoveredAt(caps, x, mid)) inside = mid; else outside = mid;
            }
            return inside;
        }

        private static void Run(List<ZoneStrip> output, double x, double ya, double yb)
        {
            if (yb - ya < 1e-4)
                return;
            output.Add(new ZoneStrip { X0 = (float)x, Y0 = (float)ya, X1 = (float)x, Y1 = (float)yb });
        }
    }
}
