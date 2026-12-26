using System;

namespace WW2WitM.FlightAssist
{
    // Mouse aim over a slow or lossy line (2026-12-24). The pilot's PC sends where the aim point is in the world, and the
    // server steers its own plane's nose to it. Before, the pilot's PC sent the angle to the nose it saw, which is the
    // server's nose of a round trip ago: at 200 ms the plane swung past the aim and back. Plain numbers only (no game
    // types), so all of it can be flown in a test outside the game.

    // Server: the aim point as a stick, from its direction in the cockpit's own axes.
    public class AimStick
    {
        // Filter on the offset's rate of change for the damping (mouse steps and packets).
        const double DampFilterSec = 0.05;

        // + = nose down / right, at most 1 long; Rate is the same with the damping. OffDeg: the aim's angle off the nose.
        public double Pitch, Yaw, RatePitch, RateYaw, OffDeg;
        double lastDown, lastRight, rateDown, rateRight;
        bool hasLast;

        public void Reset()
        {
            Pitch = Yaw = RatePitch = RateYaw = OffDeg = 0;
            rateDown = rateRight = 0;
            hasLast = false;
        }

        // ridePitch, rideYaw: the aim stays on the nose in that axis (a key flies it, or did a moment ago).
        public void Step(double down, double right, double fwd, bool ridePitch, bool rideYaw, double maxDeg, double fullRateDeg,
            double deadZone, double dampingSec, double dt)
        {
            if (ridePitch) down = 0;
            if (rideYaw) right = 0;
            // Never further off the nose than the pilot's own PC allows.
            double side = Math.Sqrt(down * down + right * right);
            OffDeg = Deg(Math.Atan2(side, fwd));
            if (OffDeg > maxDeg && side > 1e-9)
            {
                double k = Math.Sin(maxDeg * Math.PI / 180.0) / side;
                down *= k;
                right *= k;
                fwd = Math.Cos(maxDeg * Math.PI / 180.0);
                OffDeg = maxDeg;
            }
            else if (side <= 1e-9)
            {
                fwd = 1;
                OffDeg = 0;
            }
            double d = Deg(Math.Atan2(down, fwd)) / fullRateDeg, r = Deg(Math.Atan2(right, fwd)) / fullRateDeg;
            // Damping (owner 2026-12-19): the offset as it will be a moment ahead, from how fast it is closing, so the turn
            // eases off before the nose reaches the aim.
            if (hasLast)
            {
                double share = 1.0 - Math.Exp(-dt / DampFilterSec);
                rateDown = ridePitch ? 0 : rateDown + ((d - lastDown) / dt - rateDown) * share;
                rateRight = rideYaw ? 0 : rateRight + ((r - lastRight) / dt - rateRight) * share;
            }
            lastDown = d;
            lastRight = r;
            hasLast = true;
            Soften(d, r, deadZone, out Pitch, out Yaw);
            Soften(d + rateDown * dampingSec, r + rateRight * dampingSec, deadZone, out RatePitch, out RateYaw);
        }

        // At most 1 long, softened only inside a small round zone around the nose, so the nose settles without twitching.
        static void Soften(double x, double y, double deadZone, out double a, out double b)
        {
            double len = Math.Sqrt(x * x + y * y);
            double k = len < 1e-9 ? 0 : (len >= deadZone ? Math.Min(len, 1.0) : len * len / deadZone) / len;
            a = x * k;
            b = y * k;
        }

        static double Deg(double rad)
        {
            return rad * 180.0 / Math.PI;
        }
    }

    // Pilot's PC: one axis a key flies. The aim point rides on the nose while the key is held and until the nose the pilot
    // sees has stopped turning: on a slow line that is a moment after the key is let go, and an aim left behind there would
    // swing the plane back.
    public class AimRide
    {
        const double MovingDeg = 3.0, StillDeg = 2.0;
        const int MaxTicksAfter = 48;

        public bool On;
        bool moved;
        int after;

        public void Reset()
        {
            On = false;
        }

        // Rides until the nose is still (the re-center key).
        public void Start()
        {
            On = true;
            moved = true;
            after = 0;
        }

        // noseDegPerSec: how fast the nose the pilot sees turns in this axis; mouse: the mouse moved the aim in it.
        public void Step(bool key, double noseDegPerSec, bool mouse)
        {
            if (key)
            {
                if (!On)
                    moved = false;
                On = true;
                after = 0;
            }
            if (!On)
                return;
            double rate = Math.Abs(noseDegPerSec);
            if (rate > MovingDeg)
                moved = true;
            if (!key && (mouse || (moved && rate < StillDeg) || ++after > MaxTicksAfter))
                On = false;
        }
    }

    // Pilot's PC: when to send. Every other tick while something changes, three more times after the last change (a lost
    // packet then costs nothing), and four times a second when all is quiet.
    public class SendPacer
    {
        const int GapTicks = 2, QuietTicks = 15, Repeats = 3;
        int since = QuietTicks, left;

        public void Reset()
        {
            since = QuietTicks;
            left = 0;
        }

        public bool Due(bool changed)
        {
            since++;
            if (changed)
                left = Repeats + 1;
            if (since < (left > 0 ? GapTicks : QuietTicks))
                return false;
            since = 0;
            if (left > 0)
                left--;
            return true;
        }
    }

    // Server: takes packets in order (a late one never undoes a newer one) and counts the lost ones for /assist status.
    public class PacketOrder
    {
        const int ForgetTicks = 60;
        byte last;
        bool any;
        int lastTick;
        public int Got, Lost, LongestGapTicks;

        public void Reset()
        {
            any = false;
            ClearCounts();
        }

        public void ClearCounts()
        {
            Got = Lost = LongestGapTicks = 0;
        }

        public bool Take(byte number, int tick)
        {
            int ahead = (sbyte)(byte)(number - last);
            // After a long silence the count may have gone round: start again from this one.
            if (any && tick - lastTick <= ForgetTicks)
            {
                if (ahead <= 0)
                {
                    // Late, so it was counted as lost.
                    if (ahead < 0 && Lost > 0)
                        Lost--;
                    return false;
                }
                Lost += ahead - 1;
            }
            if (any)
                LongestGapTicks = Math.Max(LongestGapTicks, tick - lastTick);
            any = true;
            last = number;
            lastTick = tick;
            Got++;
            return true;
        }
    }
}
