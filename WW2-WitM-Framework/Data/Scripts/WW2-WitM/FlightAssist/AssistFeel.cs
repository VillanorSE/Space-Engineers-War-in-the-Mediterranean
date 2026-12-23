using System;

namespace WW2WitM.FlightAssist
{
    // The handoff to the assist and the side grip (owner 2026-12-23). Plain numbers only (no game types), so both can be
    // run in a test outside the game.
    public static class AssistFeel
    {
        // The assist fades in over this long after it engages; it used to take the gyros at full strength in one tick.
        public const double HandoffSec = 1.0;
        // Share of the gap to the asked turn rate closed per tick at the start: the game's own gyro damping (5 per s,
        // MyFakes.SLOWDOWN_FACTOR_TORQUE_MULTIPLIER), so nothing changes at the moment of the switch.
        public const double StartGain = 5.0 / 60.0;

        // Side speed lost per second at GripFullSpeed and up, on top of the plane's own fins (0.0 V-156, 0.07 SM.79, 0.8 D.520).
        public const double GripPerSec = 0.8;
        // Most sideways push, m/s2.
        public const double GripMaxAccel = 15.0;
        // Grows with speed squared up to here, as the wings' lift does (Wing.cs).
        public const double GripFullSpeed = 70.7;

        // How far the assist has taken over (0-1), this many seconds after it engaged.
        public static double Share(double seconds)
        {
            double t = Math.Max(0.0, Math.Min(1.0, seconds / HandoffSec));
            return t * t * (3.0 - 2.0 * t);
        }

        // The turn rate to ask for on one axis: from the plane's present rate toward the assist's.
        public static double Blend(double current, double asked, double share)
        {
            return current + (asked * share - current) * (StartGain + (1.0 - StartGain) * share);
        }

        // Acceleration against a sideways slide (sideSpeed + = sliding right, result + = pushed right).
        public static double SideAccel(double sideSpeed, double speed, double share)
        {
            double q = Math.Min(speed * speed / (GripFullSpeed * GripFullSpeed), 1.0);
            double a = -sideSpeed * GripPerSec * q * share;
            return Math.Max(-GripMaxAccel, Math.Min(GripMaxAccel, a));
        }
    }
}
