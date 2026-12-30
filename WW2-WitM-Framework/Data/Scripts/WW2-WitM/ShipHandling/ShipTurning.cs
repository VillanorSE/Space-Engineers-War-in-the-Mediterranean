using System;
using VRageMath;

namespace WW2WitM.ShipHandling
{
    // Every number for how ships turn and dock (owner 2026-12-29: "less agile, and moving to turn"). To tune, change them here;
    // an admin can also try all turn rates at once in the game with /keel turn 1.2 (times these).
    // The strength of the gyros themselves is <GyroForce> in Data/Cores/*Naval*.xml and Destroyer_core.xml: it decides how
    // hard a ship levels and how quickly she swings, not the fastest turn.
    public class ShipTurning
    {
        // ---- For all ships ----
        public const double StandstillShare = 0.03; // of the full turn rate, lying still
        public const double AsternShare = 0.5;      // of the full turn rate, going backwards
        public const double TurnDrag = 0.03;        // speed lost in a full turn, share per second
        public const double DockSpeed = 4;          // m/s; docking mode works below this and ends above it
        public const double AgroundGap = 2;         // m of water under the hull; with less, below DockSpeed, she turns as strongly as her gyros can
        public const double HintShare = 0.2;        // "too slow to steer" shows while the rudder has less than this share
        public const double HintHold = 1;           // s a turn key is held before it shows
        public const double HintPause = 90;         // s before it shows again

        // ---- For each ship core ----
        public string Core;       // the core block, after WW2-Core-Naval-
        public double Rate;       // full turn, degrees a second
        public double FullSpeed;  // m/s ahead at which the full turn is there
        public double Swing;      // s from straight ahead to the full turn
        public double DockRate;   // docking mode, degrees a second on the spot
        public double UpToLength; // m; a ship without a naval core counts as the first class she fits

        public static readonly ShipTurning[] Classes =
        {
            new ShipTurning { Core = "Corvette",     Rate = 10,  FullSpeed = 7,  Swing = 1.5, DockRate = 4,   UpToLength = 75 },
            new ShipTurning { Core = "Destroyer",    Rate = 7.5, FullSpeed = 10, Swing = 2,   DockRate = 3,   UpToLength = 130 },
            new ShipTurning { Core = "Utility",      Rate = 5,   FullSpeed = 6,  Swing = 3,   DockRate = 3,   UpToLength = 0 },
            new ShipTurning { Core = "Cruiser",      Rate = 5,   FullSpeed = 10, Swing = 3,   DockRate = 2.5, UpToLength = 180 },
            new ShipTurning { Core = "HeavyCruiser", Rate = 4,   FullSpeed = 10, Swing = 4,   DockRate = 2,   UpToLength = 200 },
            new ShipTurning { Core = "Carrier",      Rate = 2.5, FullSpeed = 9,  Swing = 6,   DockRate = 1.5, UpToLength = 0 },
            new ShipTurning { Core = "Battleship",   Rate = 2.8, FullSpeed = 10, Swing = 6,   DockRate = 1.5, UpToLength = 1e9 },
        };

        public static ShipTurning For(string core, double length)
        {
            foreach (var c in Classes)
                if (core != null ? c.Core == core : length <= c.UpToLength) return c;
            return core != null ? For(null, length) : Classes[Classes.Length - 1];
        }

        // How much of the full turn the rudder gives at this speed ahead (minus = astern): steep at first, level at FullSpeed.
        public double Share(double ahead)
        {
            double x = Math.Min(1, Math.Abs(ahead) / FullSpeed);
            return Math.Max(StandstillShare, x * (2 - x) * (ahead < 0 ? AsternShare : 1));
        }

        // Radians a second.
        public double Limit(double ahead, bool docking)
        {
            double sailing = Rate * Share(ahead);
            return MathHelper.ToRadians(docking ? Math.Max(DockRate, sailing) : sailing);
        }

        // Radians a second, each second.
        public double Gain { get { return MathHelper.ToRadians(Rate) / Swing; } }
    }
}
