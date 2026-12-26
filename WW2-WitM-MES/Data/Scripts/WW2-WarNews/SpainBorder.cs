using System;
using System.Collections.Generic;
using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // Neutral Spain (the Framework's Data/Spain/SpainZone.txt, handed over by mod message, see WarMap.SpainMessageId). Server only.
    // Inside Spain a position belongs to no side's territory: SupplySites.InZone and InSideZone answer false there, the map
    // draws the territories with Spain cut out, and code that places war activity (bounties, recon wrecks) keeps out of it.
    public static class SpainBorder
    {
        // Same maths as the Framework's Spain.Contains (direction from the planet's centre, so height does not matter).
        public static bool Contains(Vector3D position)
        {
            var mask = WarMap.SpainMask;
            if (mask == null)
                return false;
            double length = position.Length();
            return length >= 1 && mask.Covered(position.X / length, position.Y / length, position.Z / length);
        }
    }

    // Neutral Spain as a test: inside an include circle and in no exclude circle (Gibraltar). The map's drawing has its own, larger
    // copy in the Framework (WarMenu/WarMapSpain.cs).
    public sealed class SpainMask
    {
        private struct Cap
        {
            public double X, Y, Z, Edge;
            public bool Exclude;
        }

        private readonly List<Cap> caps = new List<Cap>();

        public SpainMask(List<MapCircle> circles)
        {
            foreach (var c in circles)
            {
                double length = Math.Sqrt(c.X * c.X + c.Y * c.Y + c.Z * c.Z);
                if (length < 1 || c.Radius <= 0)
                    continue;
                // A radius is distance along the ground (the Framework's Spain.Contains), so the half angle is radius / planet radius.
                caps.Add(new Cap { X = c.X / length, Y = c.Y / length, Z = c.Z / length,
                    Edge = Math.Cos(Math.Min(Math.PI, c.Radius / length)), Exclude = c.Exclude });
            }
        }

        // dx, dy, dz: unit vector from the planet's centre.
        public bool Covered(double dx, double dy, double dz)
        {
            bool inside = false;
            foreach (var c in caps)
            {
                if (dx * c.X + dy * c.Y + dz * c.Z <= c.Edge)
                    continue;
                if (c.Exclude)
                    return false;
                inside = true;
            }
            return inside;
        }
    }
}
