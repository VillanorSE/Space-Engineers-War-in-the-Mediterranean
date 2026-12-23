using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // Neutral Spain (the Framework's Data/Spain/SpainZone.txt, handed over by mod message, see WarMap.SpainMessageId).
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
}
