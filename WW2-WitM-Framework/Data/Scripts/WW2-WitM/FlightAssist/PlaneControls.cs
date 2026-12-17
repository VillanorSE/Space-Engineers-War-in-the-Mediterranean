using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRageMath;

namespace WW2WitM.FlightAssist
{
    // Plane keys and throttle (owner 2026-12-16): the [Flight Assist] section of the air core's Custom Data (the cockpit's
    // section on a plane without a core). Missing lines are written into the core with their defaults.
    public class ControlSettings
    {
        public const string Section = AssistSettings.Section;
        public const string ScrollKey = "Scroll wheel throttle";
        public const string KeysKey = "W/S pitch, A/D yaw";
        public const string NoseDownKey = "W pitches nose down";
        public const string StrengthKey = "W/S/A/D turn strength (0.1-1)";
        public const string StepKey = "Throttle step per wheel notch (%)";

        public bool ScrollThrottle = true;
        public bool KeyPitchYaw = true;
        // Flight-sim convention: W (stick forward) is nose down.
        public bool WNoseDown = true;
        // Share of the full mouse turn rate a held key gives (0.5: 30 deg/s pitch, 15 deg/s yaw at the default rates).
        public float KeyStrength = 0.5f;
        public float ThrottleStep = 5f;

        public static readonly ControlSettings Default = Build(null);

        public static ControlSettings Build(MyIni ini)
        {
            var s = new ControlSettings();
            if (ini != null && ini.ContainsSection(Section))
            {
                s.ScrollThrottle = ini.Get(Section, ScrollKey).ToBoolean(s.ScrollThrottle);
                s.KeyPitchYaw = ini.Get(Section, KeysKey).ToBoolean(s.KeyPitchYaw);
                s.WNoseDown = ini.Get(Section, NoseDownKey).ToBoolean(s.WNoseDown);
                s.KeyStrength = Clamp(ini.Get(Section, StrengthKey).ToSingle(s.KeyStrength), 0.1f, 1f);
                s.ThrottleStep = Clamp(ini.Get(Section, StepKey).ToSingle(s.ThrottleStep), 1f, 25f);
            }
            return s;
        }

        // Adds the lines a core is missing, with their defaults; true when something was added.
        public static bool AddMissing(MyIni ini)
        {
            var d = Default;
            bool added = false;
            if (!ini.ContainsSection(Section))
            {
                ini.AddSection(Section);
                ini.SetSectionComment(Section, " Plane controls while Flight Assist flies this plane.");
                added = true;
            }
            added |= Add(ini, ScrollKey, d.ScrollThrottle ? "true" : "false");
            added |= Add(ini, KeysKey, d.KeyPitchYaw ? "true" : "false");
            added |= Add(ini, NoseDownKey, d.WNoseDown ? "true" : "false");
            added |= Add(ini, StrengthKey, d.KeyStrength.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture));
            added |= Add(ini, StepKey, d.ThrottleStep.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            return added;
        }

        static bool Add(MyIni ini, string key, string value)
        {
            if (ini.ContainsKey(Section, key))
                return false;
            ini.Set(Section, key, value);
            return true;
        }

        static float Clamp(float v, float lo, float hi)
        {
            if (float.IsNaN(v)) return lo;
            return v < lo ? lo : v > hi ? hi : v;
        }
    }

    // The plane's propellers on the scroll wheel: forward-pushing thrusters take the throttle as their thrust override.
    // An overridden thruster ignores W/S and the dampeners (MyThrusterBlockThrustComponent.UpdateThrustStrength), so while
    // W/S pitch the plane every thruster pushing forward, back or sideways is held at a tiny override (Hold) that gives no
    // thrust; those holds are cleared when the pilot leaves.
    public class PlaneThrottle
    {
        public const float Hold = 1e-5f;

        public readonly List<IMyThrust> Forward = new List<IMyThrust>();
        public readonly List<IMyThrust> Flat = new List<IMyThrust>();
        public readonly List<IMyThrust> Touched = new List<IMyThrust>();
        // 0-1; read from the propellers when the pilot sits down.
        public double Level;
        public bool Known;

        public static bool IsHold(float v)
        {
            return v > 0f && v <= Hold * 2f;
        }

        public void BeginCollect()
        {
            Forward.Clear();
            Flat.Clear();
        }

        // A thruster pushes the grid toward its own Backward (the flame comes out of its Forward side).
        public void Collect(IMyThrust t, MatrixD cockpit)
        {
            Vector3D push = t.WorldMatrix.Backward;
            if (Vector3D.Dot(push, cockpit.Forward) > 0.7)
                Forward.Add(t);
            else if (Math.Abs(Vector3D.Dot(push, cockpit.Up)) < 0.7)
                Flat.Add(t);
        }

        public void EndCollect()
        {
            if (Known)
                return;
            Known = true;
            Level = 0;
            foreach (var t in Forward)
            {
                float v = t.ThrustOverridePercentage;
                if (!IsHold(v) && v > Level)
                    Level = v;
            }
        }

        // Wheel notches (+ = up, more thrust), snapped to the step; returns the new level in percent.
        public int Nudge(int notches, float stepPercent)
        {
            double pct = Math.Round((Level * 100.0 + notches * stepPercent) / stepPercent) * stepPercent;
            Level = Math.Max(0.0, Math.Min(100.0, pct)) / 100.0;
            return (int)Math.Round(Level * 100.0);
        }

        public void Apply(ControlSettings s)
        {
            for (int i = Forward.Count - 1; i >= 0; i--)
            {
                var t = Forward[i];
                if (Gone(t)) { Forward.RemoveAtFast(i); continue; }
                float cur = t.ThrustOverridePercentage;
                float target = cur;
                if (s.ScrollThrottle)
                    target = Level > 0 ? (float)Level : s.KeyPitchYaw ? Hold : 0f;
                else if (s.KeyPitchYaw)
                    target = Math.Max(cur, Hold);
                else if (IsHold(cur))
                    target = 0f;
                Write(t, cur, target);
            }
            for (int i = Flat.Count - 1; i >= 0; i--)
            {
                var t = Flat[i];
                if (Gone(t)) { Flat.RemoveAtFast(i); continue; }
                float cur = t.ThrustOverridePercentage;
                Write(t, cur, s.KeyPitchYaw ? Math.Max(cur, Hold) : IsHold(cur) ? 0f : cur);
            }
        }

        // Clears the holds (the throttle itself stays set, as a thrust override does when a pilot leaves).
        public void Release()
        {
            foreach (var t in Touched)
            {
                if (!Gone(t) && IsHold(t.ThrustOverridePercentage))
                    t.ThrustOverridePercentage = 0f;
            }
            Touched.Clear();
        }

        void Write(IMyThrust t, float cur, float target)
        {
            if (Math.Abs(cur - target) <= Hold * 0.5f)
                return;
            t.ThrustOverridePercentage = target;
            if (!Touched.Contains(t))
                Touched.Add(t);
        }

        static bool Gone(IMyThrust t)
        {
            return t == null || t.Closed || t.MarkedForClose;
        }
    }
}
