using System;

namespace WW2WitM.FlightAssist
{
    // Mouse aim turn mix (owner 2026-12-15): every turn blends yaw, roll and pull. The bank fades in and out with how far the
    // aim still is from the nose, so the plane is rolling back to level before the nose arrives. Plain numbers only (no game
    // types), so the turn can be flown in a test outside the game.
    public class MouseAimTurn
    {
        // The bank starts once the aim is this far off the nose (closer aims are mostly yaw) and is full this far off.
        public const double BankStartDeg = 1.0;
        public const double BankFullDeg = 30.0;
        // ... and only while the nose, at its present turn rate, is more than this many seconds from the aim: the roll-out
        // starts early enough for the wings to be near level when the nose arrives.
        public const double BankLeadSec = 1.8;
        // Yaw's share of the turn rate: for small aims, and once fully banked (the pull then does most of the turning).
        public const double YawAtSmall = 0.8;
        public const double YawAtFull = 0.35;
        // Share of the pull that eases off with the bank in a sideways turn, so the turn slows while the wings level.
        public const double PullFadesWithBank = 0.7;
        // Share of the pull kept while the plane still has to roll through level to reach the aim.
        public const double PullOnWrongSide = 0.0;
        // Full roll rate this many degrees short of the wanted bank ("Roll into turns" scales the roll into the aim), and this
        // much faster while the bank is on the wrong side of level.
        public const double RollFullErrDeg = 30.0;
        public const double ReversalRollBoost = 1.7;
        // How fast the roll command may change (per second): no jerks, still quick enough for a reversal.
        public const double RollSlewPerSec = 3.0;
        // Quicker roll into a turn (owner 2026-12-24, "a tad too slow to start rolling"): while the aim still pulls away from
        // the nose, the bank fades in this much sooner and the roll command grows this much faster. 1 = as before. The
        // roll-out, held turns, reversals (until past level) and the top roll rate stay as they were.
        // 2026-12-26 (a player: too much yaw, too little roll in small turns): 1.5 to 3, with the bank from 1 degree and yaw at 0.8.
        public const double EarlyRoll = 3.0;
        // The start of a turn: the aim is ahead of where it was about this long ago, fully so from this many degrees, and the
        // plane has not banked this far yet.
        const double EarlySec = 0.4, EarlyDeg = 5.0, EarlyBankDeg = 30.0;

        // Results of the last Step.
        public double Roll, YawScale, PitchScale, BankShare;
        double slowOffDeg;

        public void Reset()
        {
            Roll = 0;
            slowOffDeg = 0;
        }

        // pitch/yaw: the smoothed stick (+ = nose down / right); offDeg: the aim's angle off the nose; bankDeg: + = right wing
        // down, with weight (0-1) how far the wings are from vertical; hasDown false in space (no bank, no level); noseRateDeg:
        // how fast the nose is swinging (deg per s, roll left out).
        public void Step(double pitch, double yaw, double offDeg, double noseRateDeg, bool hasDown, double bankDeg, double weight,
            bool pilotRolling, double turnRoll, double level, double levelDeadZoneDeg, double levelFadeEndDeg, double dt)
        {
            // Roll that brings the aim above the canopy (no bank cap: the pull then turns to it).
            double errAim = 0, wrongSide = 0, sideways = 0;
            double len = Math.Sqrt(pitch * pitch + yaw * yaw);
            if (len > 1e-3)
            {
                double around = Deg(Math.Atan2(yaw, -pitch));
                double absAround = Math.Abs(around);
                double aimBank = hasDown ? Wrap(bankDeg + around) : around;
                // How much the aim is off to the side of the world (1) rather than straight above or below the nose (0).
                sideways = Math.Abs(Math.Sin(aimBank * Math.PI / 180.0));
                // Aim below the floor: roll to it when it is off to the side (a reversal), push when it is straight below
                // (a dive), so a dive never flips the plane over.
                double lower = Clamp((absAround - 90.0) / 90.0, 0.0, 1.0);
                double k = 1.0 - lower * (1.0 - sideways);
                double dir = around >= 0 ? 1.0 : -1.0;
                // Banked one way with the aim swung to the other side: always roll back through level, never over the top,
                // and keep that way while the aim passes straight below the floor.
                if (lower > 0 && hasDown && Math.Abs(bankDeg) < 120.0 && Math.Abs(aimBank - bankDeg) > 1.0)
                    dir = aimBank - bankDeg >= 0 ? 1.0 : -1.0;
                errAim = Math.Abs(turnRoll) * dir * absAround * k;
                // Wrong side: the aim below the floor and rolled to, or the bank leaning away from the aim's side.
                wrongSide = lower * k;
                if (hasDown && bankDeg * aimBank < 0 && Math.Abs(aimBank) < 170.0)
                    wrongSide = Math.Max(wrongSide, sideways * Clamp(Math.Abs(bankDeg) / 15.0, 0.0, 1.0));
            }

            // How much the bank counts, by the aim's distance and the time until the nose gets there; sooner at the start.
            slowOffDeg += (offDeg - slowOffDeg) * Math.Min(dt / EarlySec, 1.0);
            double start = Clamp((offDeg - slowOffDeg) / EarlyDeg, 0.0, 1.0) * (1.0 - wrongSide);
            if (hasDown)
                start *= Clamp(1.0 - Math.Abs(bankDeg) / EarlyBankDeg, 0.0, 1.0);
            double sooner = 1.0 + (EarlyRoll - 1.0) * start;
            double t = Clamp((offDeg - BankStartDeg) * sooner / (BankFullDeg - BankStartDeg), 0.0, 1.0);
            double lead = Clamp(offDeg * sooner / Math.Max(noseRateDeg, 1.0) / BankLeadSec, 0.0, 1.0);
            double f = Smooth(Math.Min(t, lead));
            BankShare = f;

            // Blend: roll to the aim while it is far, back to level as the nose closes on it.
            double err = f * errAim;
            if (hasDown && !pilotRolling)
            {
                double absBank = Math.Abs(bankDeg);
                double fade = absBank <= 90.0 || levelFadeEndDeg >= 180.0 ? 1.0
                    : Clamp((levelFadeEndDeg - absBank) / Math.Max(levelFadeEndDeg - 90.0, 1.0), 0.0, 1.0);
                double beyond = Math.Max(absBank - levelDeadZoneDeg, 0.0) * (bankDeg >= 0 ? 1.0 : -1.0);
                err -= (1.0 - f) * level * beyond * weight * fade;
            }

            // Roll faster while the bank and the wanted bank are on opposite sides of level.
            double boost = 1.0;
            if (hasDown && bankDeg * (bankDeg + err) < 0)
                boost += (ReversalRollBoost - 1.0) * Clamp(Math.Abs(bankDeg) / 15.0, 0.0, 1.0);

            double target = Clamp(boost * err / RollFullErrDeg, -1.0, 1.0);
            double maxStep = RollSlewPerSec * sooner * dt;
            Roll += Clamp(target - Roll, -maxStep, maxStep);

            YawScale = YawAtSmall + (YawAtFull - YawAtSmall) * f;
            PitchScale = (1.0 - wrongSide * (1.0 - PullOnWrongSide)) * (1.0 - PullFadesWithBank * (1.0 - f) * sideways);
        }

        static double Smooth(double t)
        {
            return t * t * (3.0 - 2.0 * t);
        }

        static double Deg(double rad)
        {
            return rad * 180.0 / Math.PI;
        }

        static double Wrap(double deg)
        {
            while (deg > 180.0) deg -= 360.0;
            while (deg <= -180.0) deg += 360.0;
            return deg;
        }

        static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : v > hi ? hi : v;
        }
    }
}
