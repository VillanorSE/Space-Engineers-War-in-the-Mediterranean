using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace WW2WitM.SpainZone
{
    class Circle
    {
        public string Name;
        public bool Exclude;
        public Vector3D Centre;      // GPS point on the surface
        public double Radius;        // metres along the surface
    }

    // Neutral Spain: a list of circles on the planet surface (centre GPS plus radius), minus exclusion circles (Gibraltar).
    // The owner edits Data/Spain/SpainZone.txt; this class only reads and tests it. A point is tested by its direction
    // from the planet centre, so height does not matter.
    public static class Spain
    {
        public const string File = "Data/Spain/SpainZone.txt";
        public const int DefaultGraceSeconds = 600;
        public const int DefaultSweepSeconds = 60;

        internal static readonly List<Circle> Circles = new List<Circle>();
        public static int GraceSeconds = DefaultGraceSeconds;
        public static int SweepSeconds = DefaultSweepSeconds;
        static Vector3D? planetCentre;

        // True when the position is inside an include circle and outside every exclude circle.
        public static bool Contains(Vector3D position)
        {
            if (Circles.Count == 0)
                return false;
            Vector3D centre;
            if (!PlanetCentre(position, out centre))
                return false;
            return Contains(position, centre, Circles);
        }

        internal static bool Contains(Vector3D position, Vector3D planet, List<Circle> circles)
        {
            bool inside = false;
            foreach (Circle c in circles)
            {
                if (!Within(position, planet, c))
                    continue;
                if (c.Exclude)
                    return false;
                inside = true;
            }
            return inside;
        }

        internal static bool Within(Vector3D position, Vector3D planet, Circle c)
        {
            Vector3D a = position - planet, b = c.Centre - planet;
            double la = a.Length(), lb = b.Length();
            if (la < 1 || lb < 1)
                return false;
            double cos = Vector3D.Dot(a, b) / (la * lb);
            double angle = Math.Acos(Math.Max(-1, Math.Min(1, cos)));
            return angle * lb <= c.Radius;
        }

        static bool PlanetCentre(Vector3D near, out Vector3D centre)
        {
            if (planetCentre.HasValue)
            {
                centre = planetCentre.Value;
                return true;
            }
            var planet = MyGamePruningStructure.GetClosestPlanet(near);
            if (planet == null)
            {
                centre = Vector3D.Zero;
                return false;
            }
            centre = planet.PositionComp.GetPosition();
            planetCentre = centre;
            return true;
        }

        public static void Unload()
        {
            Circles.Clear();
            planetCentre = null;
        }

        // Reads the file. Lines: GRACE <seconds>, SWEEP <seconds>, INCLUDE|EXCLUDE <radius> <GPS string>. # starts a comment.
        // Returns a list of problems (empty when all lines were fine); bad lines are skipped.
        internal static List<string> Load(IMyModContext context)
        {
            var problems = new List<string>();
            Circles.Clear();
            GraceSeconds = DefaultGraceSeconds;
            SweepSeconds = DefaultSweepSeconds;
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(File, context.ModItem))
            {
                problems.Add(File + " not found: Spain has no border");
                return problems;
            }
            var lines = new List<string>();
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(File, context.ModItem))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                    lines.Add(raw);
            }
            Parse(lines, Circles, problems);
            return problems;
        }

        internal static void Parse(List<string> lines, List<Circle> into, List<string> problems)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                // '#' also starts the colour in a GPS string, so only a '#' at the start of the line is a comment
                if (line.TrimStart().StartsWith("#"))
                    line = "";
                else if (hash > 0 && line.IndexOf("GPS:", StringComparison.OrdinalIgnoreCase) < 0)
                    line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                string at = "line " + (i + 1) + ": ";
                string[] w = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                string kind = w[0].ToUpperInvariant();
                string rest = w.Length > 1 ? w[1].Trim() : "";
                int n;
                if (kind == "GRACE" || kind == "SWEEP")
                {
                    if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 1)
                    {
                        problems.Add(at + kind + " needs a number of seconds");
                        continue;
                    }
                    if (kind == "GRACE") GraceSeconds = n; else SweepSeconds = n;
                    continue;
                }
                if (kind != "INCLUDE" && kind != "EXCLUDE")
                {
                    problems.Add(at + "unknown word '" + w[0] + "'");
                    continue;
                }
                string[] parts = rest.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                double radius;
                if (parts.Length < 2 || !ParseRadius(parts[0], out radius))
                {
                    problems.Add(at + "needs a radius (like 150km or 5000m) and then a GPS string");
                    continue;
                }
                string name;
                Vector3D pos;
                if (!ParseGps(parts[1], out name, out pos))
                {
                    problems.Add(at + "the GPS string is not valid (expected GPS:Name:X:Y:Z:#colour:)");
                    continue;
                }
                into.Add(new Circle { Name = name, Exclude = kind == "EXCLUDE", Centre = pos, Radius = radius });
            }
        }

        internal static bool ParseRadius(string s, out double metres)
        {
            metres = 0;
            double mult = 1;
            s = s.Trim().ToLowerInvariant();
            if (s.EndsWith("km")) { mult = 1000; s = s.Substring(0, s.Length - 2); }
            else if (s.EndsWith("m")) s = s.Substring(0, s.Length - 1);
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v <= 0)
                return false;
            metres = v * mult;
            return true;
        }

        // GPS:Name:X:Y:Z:#FFRRGGBB:  (the colour part is optional)
        internal static bool ParseGps(string s, out string name, out Vector3D pos)
        {
            name = null;
            pos = Vector3D.Zero;
            string[] f = s.Trim().Split(':');
            if (f.Length < 5 || !f[0].Equals("GPS", StringComparison.OrdinalIgnoreCase))
                return false;
            double x, y, z;
            if (!double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                !double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y) ||
                !double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                return false;
            name = f[1].Trim();
            pos = new Vector3D(x, y, z);
            return true;
        }
    }
}
