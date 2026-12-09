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
    // Everything is worked out when a radius changes, never per frame; drawing is one rotated sprite per strip.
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

        // circlePoints: pieces per full circle; spacing: distance between hatch lines in map heights.
        // fillStep: height of the rows of the tint fill in map heights (0 = no fill).
        public static void Build(List<ZoneShape> zones, int circlePoints, double spacing, double fillStep, List<ZoneStrip> bands, List<ZoneStrip> hatch, List<ZoneStrip> fill)
        {
            bands.Clear();
            hatch.Clear();
            fill.Clear();
            if (fillStep > 0)
            {
                Fill(zones, true, fillStep, fill);
                Fill(zones, false, fillStep, fill);
            }
            for (int i = 0; i < zones.Count; i++)
                Band(zones, i, circlePoints, bands);
            Hatch(zones, true, spacing, hatch);
            Hatch(zones, false, spacing, hatch);
        }

        private static bool Hidden(List<ZoneShape> zones, int i, double theta)
        {
            double dx, dy, dz;
            OnEdge(zones[i], theta, out dx, out dy, out dz);
            return InsideOther(zones, i, dx, dy, dz);
        }

        private static void Band(List<ZoneShape> zones, int i, int maxPoints, List<ZoneStrip> output)
        {
            // Small circles need fewer pieces than the big ones.
            int points = (int)Math.Min(maxPoints, Math.Max(24, 24 + zones[i].Half / 1.2 * (maxPoints - 24)));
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
            double aspect = Aspect, sample = 0.004, pitch = spacing * Math.Sqrt(2);
            // Green: x - y = c; gray: x + y = c. Lines are cut where they leave the picture (y 0..1).
            double from = green ? -1 : 0, to = green ? aspect : aspect + 1;
            for (double c = Math.Ceiling(from / pitch) * pitch; c <= to; c += pitch)
            {
                double x0 = green ? Math.Max(0, c) : Math.Max(0, c - 1), x1 = green ? Math.Min(aspect, c + 1) : Math.Min(aspect, c);
                bool inside = false;
                double start = 0, last = 0;
                for (double x = x0; x <= x1 + 1e-9; x += sample)
                {
                    double y = green ? x - c : c - x;
                    bool now = Covered(zones, x / aspect, y);
                    if (now && !inside) { start = x; inside = true; }
                    if (!now && inside) { Run(output, green, start, last, c, aspect); inside = false; }
                    last = x;
                }
                if (inside)
                    Run(output, green, start, last, c, aspect);
            }
        }

        // Horizontal rows covering a side's merged zones; each row is a strip a row high (the tint under the hatching).
        private static void Fill(List<ZoneShape> all, bool green, double step, List<ZoneStrip> output)
        {
            var zones = new List<ZoneShape>();
            foreach (var z in all)
                if (z.Green == green)
                    zones.Add(z);
            if (zones.Count == 0)
                return;
            double sample = 0.004 / Aspect;
            for (double y = step * 0.5; y < 1; y += step)
            {
                bool inside = false;
                double start = 0, last = 0;
                for (double x = 0; x <= 1 + 1e-9; x += sample)
                {
                    bool now = Covered(zones, x, y);
                    if (now && !inside) { start = x; inside = true; }
                    if (!now && inside) { FillRun(output, green, start, last, y); inside = false; }
                    last = x;
                }
                if (inside)
                    FillRun(output, green, start, last, y);
            }
        }

        private static void FillRun(List<ZoneStrip> output, bool green, double xa, double xb, double y)
        {
            if (xb - xa < 0.002)
                return;
            output.Add(new ZoneStrip { X0 = (float)xa, Y0 = (float)y, X1 = (float)xb, Y1 = (float)y, Green = green });
        }

        private static bool Covered(List<ZoneShape> zones, double x, double y)
        {
            double dx, dy, dz;
            FromMap(x, y, out dx, out dy, out dz);
            foreach (var zone in zones)
                if (Inside(zone, dx, dy, dz))
                    return true;
            return false;
        }

        private static void Run(List<ZoneStrip> output, bool green, double xa, double xb, double c, double aspect)
        {
            if (xb - xa < 0.006)
                return;
            double ya = green ? xa - c : c - xa, yb = green ? xb - c : c - xb;
            output.Add(new ZoneStrip { X0 = (float)(xa / aspect), Y0 = (float)ya, X1 = (float)(xb / aspect), Y1 = (float)yb, Green = green });
        }
    }
}
