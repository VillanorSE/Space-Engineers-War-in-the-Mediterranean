using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRageMath;
using IngameSurfaceProvider = Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;

namespace WW2WitM.ShipControl
{
    // The throttle and turn settings: the [Ship Control] section of the script block's Custom Data, the same lines as
    // before the move into the Framework (the script writes the missing ones with these defaults).
    public class ShipSettings
    {
        const string Section = "Ship Control";
        public string GroupSuffix = "Propellers", ExcludeTag = "Exclude";
        public double Ramp = 0.3, Reverse = 1, YawRate = 0.5, YawRamp = 1;
        public bool DampenersAtStop = true, BrakeAtStop = true;

        public static ShipSettings Read(MyIni ini, string text)
        {
            var s = new ShipSettings();
            ini.Clear();
            if (!string.IsNullOrEmpty(text) && ini.TryParse(text))
            {
                s.GroupSuffix = ini.Get(Section, "Thruster group suffix").ToString(s.GroupSuffix);
                s.ExcludeTag = ini.Get(Section, "Exclude name tag").ToString(s.ExcludeTag);
                s.Ramp = ini.Get(Section, "Throttle ramp per second").ToDouble(s.Ramp);
                s.Reverse = MathHelper.Clamp(ini.Get(Section, "Reverse thrust").ToDouble(s.Reverse), 0.0, 1.0);
                s.YawRate = ini.Get(Section, "Yaw rate").ToDouble(s.YawRate);
                s.YawRamp = ini.Get(Section, "Yaw ramp per second").ToDouble(s.YawRamp);
                s.DampenersAtStop = ini.Get(Section, "Dampeners on at Stop").ToBoolean(s.DampenersAtStop);
                s.BrakeAtStop = ini.Get(Section, "Brake at Stop").ToBoolean(s.BrakeAtStop);
            }
            ini.Clear();
            return s;
        }
    }

    // One ship under Framework control, on the server: throttle, braking at Stop, turning and docking mode, with the
    // numbers of Villanor's Ship Control Script 1.14. The script (2.0 and later) levels, and asks for the turn rate and
    // the throttle text; it is the only one that writes the gyros while it runs.
    public class ShipHelm
    {
        public const string Marker = "SHIP THROTTLE"; // not "THROTTLE", which marks an old script that does it all itself
        const string OldMarker = "THROTTLE";
        const int StepTicks = 10, ScanTicks = 300, ScriptLostTicks = 120;
        const double Dt = StepTicks / 60.0;
        const double BrakeFullMps = 5;    // full braking thrust at or above this speed, less below
        const double BrakeDoneMps = 0.2;  // below this the dampeners finish the stop
        const double BrakeRamp = 1;       // thrust change per second at Stop
        const double DockYaw = 0.05;      // rad/s, docking mode out of the water
        const double MouseFull = 10;      // mouse movement per tick that asks for the full turn rate
        const double MouseSmooth = 0.15;  // share of the newest movement per tick: a mouse moves in jerks
        const int MouseSteps = 20;        // steps from zero to the full rate: each new gyro value restarts the game's ramp
        static readonly string[] Steps = { "FULL REVERSE", "STOP", "1/4", "1/2", "3/4", "FULL" };

        public readonly IMyCubeGrid Grid;
        public IMyShipController Helm;
        public ulong Pilot;               // who holds the helm, 0 = nobody
        public bool Npc;                  // MES steers it: hands off
        public bool OldScript;            // a 1.x script runs on it and does everything itself: hands off
        public bool Broken;
        public int Errors;
        public string Text = Marker;      // throttle lines, for the script's screens
        public string Notes = "";         // the script's own lines (leveling, warnings)
        public int State;                 // -1 reverse, 0 stop, 1..4 quarters
        // Docking mode (ShipHandling keeps it): A/D slide sideways with the side thrusters, Q/E turn slowly on the spot.
        public bool Dock { get { return ShipHandling.ShipHandlingSession.Docking(Grid.EntityId); } }
        bool dockShown;
        public double Yaw;
        double heldYaw, mouse;
        public int Stepped;               // throttle changes the pilot has yet to hear
        public bool HudDue = true;

        IMyProgrammableBlock script;
        int scriptSeen, nextScan;
        readonly int phase;
        ShipSettings settings = new ShipSettings();
        string settingsText;
        float fwd, rev;
        bool braking, dirty = true, wsOn = true, adOn = true;
        bool lost, gyrosHeld;
        readonly List<IMyThrust> fwdThr = new List<IMyThrust>(), revThr = new List<IMyThrust>();
        readonly List<IMyGyro> gyros = new List<IMyGyro>();
        readonly List<IMyShipController> helms = new List<IMyShipController>();

        static readonly List<IMyBlockGroup> groups = new List<IMyBlockGroup>();
        static readonly List<IMyTerminalBlock> grouped = new List<IMyTerminalBlock>();
        static readonly List<IMyThrust> thrusts = new List<IMyThrust>(), inGroups = new List<IMyThrust>();
        static readonly MyIni ini = new MyIni();
        static readonly StringBuilder sb = new StringBuilder();

        public bool Active { get { return !Npc && !OldScript && !Broken; } }

        // A ship starts at Stop (paste, spawn, world load), so overrides from a save are cleared.
        public ShipHelm(IMyCubeGrid grid, IMyProgrammableBlock pb, int tick)
        {
            Grid = grid;
            phase = (int)((ulong)grid.EntityId % StepTicks);
            Seen(pb, tick);
            Scan(tick);
            if (Active) ClearThrust();
            Compose();
        }

        // The script asked for something: it is there and running.
        public void Seen(IMyProgrammableBlock pb, int tick)
        {
            script = pb;
            scriptSeen = tick;
        }

        // Every tick on the server. false = forget this ship.
        public bool Tick(int tick, ShipControlSession session)
        {
            if (Grid.Closed || Grid.MarkedForClose) return false;
            if (tick >= nextScan)
            {
                bool was = Active;
                Scan(tick);
                if (was && !Active) StandDown();
                else if (!was && Active) { ClearThrust(); dirty = true; }
                HudDue = true; // now and then again, for a pilot who missed one
            }
            if (!Active || Helm == null) return true;

            // Turning, every tick; the script samples it.
            bool dock = Dock;
            if (dock != dockShown) { dockShown = dock; dirty = true; }
            double rate = 0, gain = 0, turn = 0;
            if (Pilot != 0)
            {
                turn = dock ? MathHelper.Clamp(Helm.RollIndicator, -1f, 1f) : adOn ? Helm.MoveIndicator.X : 0;
                if (!adOn) turn = MathHelper.Clamp(turn + MouseTurn(), -1.0, 1.0);
            }
            if (adOn || Pilot == 0) mouse = 0;
            // In the water the speed, the ship core and docking mode set the rate (ShipHandling/ShipTurning.cs).
            if ((Pilot != 0 || Yaw != 0) && ShipHandling.ShipHandlingSession.TurnLimit(Grid, out rate, out gain))
            {
                rate = Math.Min(rate, settings.YawRate);
                gain = Math.Min(gain, settings.YawRamp);
            }
            else
            {
                rate = dock ? Math.Min(DockYaw, settings.YawRate) : settings.YawRate;
                gain = settings.YawRamp;
            }
            Yaw = Approach(Yaw, turn * rate, (turn * Yaw <= 0 && Yaw != 0 ? settings.YawRamp : gain) / 60.0);

            if ((tick + phase) % StepTicks != 0) return true;
            PickHelm(session);
            if (Helm == null) return true;
            Throttle();
            GyrosWithoutScript(tick);
            if (dirty) Compose();
            return true;
        }

        // With A/D turning off the mouse turns the ship, at most as fast as A/D do. The leveling holds every gyro, so the
        // game's own mouse turning gets none; where the script lets go of them (leveling off, no gravity, script off) the
        // game's works and this stays out of its way.
        double MouseTurn()
        {
            bool held = !lost && !Notes.Contains("Leveling off") && Helm.GetNaturalGravity().LengthSquared() > 1e-6;
            double now = held ? MathHelper.Clamp(Helm.RotationIndicator.Y / MouseFull, -1.0, 1.0) : 0;
            mouse += (now - mouse) * MouseSmooth;
            return Math.Round(mouse * MouseSteps) / MouseSteps;
        }

        public void Command(string a)
        {
            switch (a)
            {
                case "up": SetState(State + 1); break;
                case "down": SetState(State - 1); break;
                case "stop": SetState(0); break;
                case "full": SetState(4); break;
                case "reverse": SetState(-1); break;
                case "dock": SetDock(-1); break;
                case "dock_on": SetDock(1); break;
                case "dock_off": SetDock(0); break;
                case "rescan": nextScan = 0; break;
            }
        }

        void SetDock(int way)
        {
            string answer = ShipHandling.ShipHandlingSession.SetDocking(Grid, way);
            if (answer.Length > 0 && Pilot != 0) ShipHandling.ShipHandlingSession.Tell(Pilot, answer);
            dirty = true;
        }

        // W or S tapped by the player at the helm. With their W/S throttle off, the keys are the game's own thrust.
        public void Tap(int step)
        {
            if (Active && wsOn) SetState(State + step);
        }

        void SetState(int n)
        {
            n = MathHelper.Clamp(n, -1, 4);
            if (n == State) return;
            bool wasStop = State == 0;
            State = n;
            Stepped++;
            dirty = true;
            if (settings.DampenersAtStop && Helm != null && wasStop != (State == 0)) Helm.DampenersOverride = State == 0;
        }

        // Who steers: the main cockpit if someone sits in it, else the seat the game lets steer, else the last one or
        // any other helm in use. With nobody at a helm the last one stays, and so does the throttle.
        void PickHelm(ShipControlSession session)
        {
            var flying = Grid.ControlSystem != null && Grid.ControlSystem.CurrentShipController != null
                ? Grid.ControlSystem.CurrentShipController.Entity : null;
            IMyShipController pick = null;
            int best = 0;
            foreach (var c in helms)
            {
                if (c.Closed || !c.IsUnderControl) continue;
                int rank = c.IsMainCockpit ? 4 : flying != null && flying.EntityId == c.EntityId ? 3 : c == Helm ? 2 : 1;
                if (rank > best) { best = rank; pick = c; }
            }
            if (pick != null) Helm = pick;
            else if (Helm != null && Helm.Closed) { Helm = null; nextScan = 0; }

            var player = pick != null ? MyAPIGateway.Players.GetPlayerControllingEntity(pick) : null;
            ulong pilot = player != null ? player.SteamUserId : 0;
            bool ws = true, ad = true;
            if (pilot != 0) session.Prefs(pilot, out ws, out ad);
            if (pilot != Pilot) { Pilot = pilot; HudDue = true; }
            if (ws != wsOn)
            {
                wsOn = ws;
                dirty = true;
                if (!ws) SetState(0); // their W/S could not take a set throttle off
            }
            if (ad != adOn) { adOn = ad; dirty = true; }
        }

        void Throttle()
        {
            float tf = State > 0 ? State * 0.25f : 0f, tr = State < 0 ? (float)settings.Reverse : 0f;
            bool b = false;
            // No braking while W/S are plain thrust: it would push against the keys.
            if (State == 0 && settings.BrakeAtStop && wsOn && Grid.Physics != null)
            {
                double v = Vector3D.Dot(Helm.GetShipVelocities().LinearVelocity, Helm.WorldMatrix.Forward); // + = moving ahead
                if (Math.Abs(v) > BrakeDoneMps)
                {
                    float t = (float)MathHelper.Clamp(Math.Abs(v) / BrakeFullMps, 0.05, 1.0);
                    if (v > 0) tr = t; else tf = t;
                    b = true;
                }
            }
            if (b != braking) { braking = b; dirty = true; }
            float step = (float)((State == 0 ? BrakeRamp : settings.Ramp) * Dt);
            float nf = Approach(fwd, tf, step), nr = Approach(rev, tr, step);
            if (nf != fwd || nr != rev) dirty = true;
            fwd = nf;
            rev = nr;
            SetThrust(fwdThr, fwd);
            SetThrust(revThr, rev);
        }

        static void SetThrust(List<IMyThrust> list, float v)
        {
            foreach (var t in list)
                if (!t.Closed && Math.Abs(t.ThrustOverridePercentage - v) > 1e-4f) t.ThrustOverridePercentage = v;
        }

        void ClearThrust()
        {
            fwd = rev = 0;
            SetThrust(fwdThr, 0f);
            SetThrust(revThr, 0f);
        }

        // Another hand takes the ship (an old script, MES): leave nothing of ours on it.
        void StandDown()
        {
            State = 0;
            Yaw = 0;
            braking = false;
            ClearThrust();
            if (gyrosHeld) ReleaseGyros();
        }

        public void Break()
        {
            if (Broken) return;
            Broken = true;
            HudDue = true;
            StandDown();
        }

        // The script's block is off, shot or without power: first let go of the gyros it left held, then turn with them
        // here while A or D is down. Gyros someone else holds (another alignment script) are left alone.
        void GyrosWithoutScript(int tick)
        {
            bool gone = script == null || script.Closed || !script.IsWorking || tick - scriptSeen > ScriptLostTicks;
            if (gone != lost)
            {
                lost = gone;
                dirty = true;
                if (gone) ReleaseGyros();
                gyrosHeld = false;
                return;
            }
            if (!lost) return;
            // Held at zero for one step when a turn ends, which stops it; free gyros would let it drift on.
            bool turnEnds = Yaw == 0 && heldYaw != 0;
            heldYaw = Yaw;
            if (Yaw == 0 && !(turnEnds && gyrosHeld))
            {
                if (gyrosHeld) ReleaseGyros();
                return;
            }
            if (!gyrosHeld)
            {
                foreach (var g in gyros)
                    if (!g.Closed && g.GyroOverride) return;
                gyrosHeld = true;
            }
            Vector3D world = Helm.WorldMatrix.Up * Yaw;
            foreach (var g in gyros)
            {
                if (g.Closed) continue;
                if (!g.GyroOverride) g.GyroOverride = true;
                Vector3D l = Vector3D.TransformNormal(world, MatrixD.Transpose(g.WorldMatrix));
                if (Math.Abs(g.Pitch - l.X) > 1e-3) g.Pitch = (float)l.X;
                if (Math.Abs(g.Yaw - l.Y) > 1e-3) g.Yaw = (float)l.Y;
                if (Math.Abs(g.Roll - l.Z) > 1e-3) g.Roll = (float)l.Z;
            }
        }

        void ReleaseGyros()
        {
            gyrosHeld = false;
            foreach (var g in gyros)
            {
                if (g.Closed || !g.GyroOverride) continue;
                g.Pitch = 0;
                g.Yaw = 0;
                g.Roll = 0;
                g.GyroOverride = false;
            }
        }

        void Scan(int tick)
        {
            nextScan = tick + ScanTicks;
            if (script != null && !script.Closed && script.CustomData != settingsText)
            {
                settingsText = script.CustomData;
                settings = ShipSettings.Read(ini, settingsText);
            }

            Npc = false;
            foreach (var owner in Grid.BigOwners)
                if (owner != 0 && MyAPIGateway.Players.TryGetSteamId(owner) == 0) Npc = true;

            OldScript = false;
            helms.Clear();
            gyros.Clear();
            thrusts.Clear();
            IMyShipController first = null, main = null;
            foreach (var fb in ((MyCubeGrid)Grid).GetFatBlocks())
            {
                var c = fb as IMyShipController;
                if (c != null)
                {
                    if (!c.CanControlShip) continue;
                    helms.Add(c);
                    if (first == null) first = c;
                    if (main == null && c.IsMainCockpit) main = c;
                    continue;
                }
                var t = fb as IMyThrust;
                if (t != null) { thrusts.Add(t); continue; }
                var g = fb as IMyGyro;
                if (g != null) { if (!g.CustomName.Contains(settings.ExcludeTag)) gyros.Add(g); continue; }
                // An old script keeps its throttle on its block's own screen; a switched-off one leaves the text there.
                var pb = fb as IMyProgrammableBlock;
                if (pb != null && pb.IsWorking && ((IngameSurfaceProvider)pb).GetSurface(0).GetText().StartsWith(OldMarker))
                    OldScript = true;
            }
            if (Helm == null || Helm.Closed || !helms.Contains(Helm)) Helm = main ?? first;

            // Propulsion: "...Propellers" groups first, else every thruster on the grid that faces forward or back.
            fwdThr.Clear();
            revThr.Clear();
            if (Helm != null)
            {
                inGroups.Clear();
                groups.Clear();
                var terminal = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(Grid);
                if (terminal != null) terminal.GetBlockGroups(groups);
                foreach (var gr in groups)
                {
                    if (!gr.Name.EndsWith(settings.GroupSuffix)) continue;
                    grouped.Clear();
                    gr.GetBlocks(grouped, b => b is IMyThrust && b.CubeGrid == Grid);
                    foreach (var b in grouped)
                        if (!inGroups.Contains((IMyThrust)b)) inGroups.Add((IMyThrust)b);
                }
                grouped.Clear();
                groups.Clear();
                Vector3D f = Helm.WorldMatrix.Forward;
                foreach (var t in inGroups.Count > 0 ? inGroups : thrusts)
                {
                    if (t.CustomName.Contains(settings.ExcludeTag)) continue;
                    double d = Vector3D.Dot(t.WorldMatrix.Forward, f); // a thruster's Forward is its exhaust direction
                    if (d < -0.9) fwdThr.Add(t); else if (d > 0.9) revThr.Add(t);
                }
                inGroups.Clear();
            }
            thrusts.Clear();
        }

        void Compose()
        {
            dirty = false;
            sb.Clear();
            sb.Append(Marker).Append('\n');
            for (int i = 4; i >= -1; i--)
                sb.Append(i == State ? "> " : "  ").Append(Steps[i + 1].PadRight(12)).Append(i == State ? " <\n" : "  \n");
            if (braking) sb.Append("\nBraking");
            else sb.Append("\nThrust ").Append(Math.Round((State < 0 ? -rev : fwd) * 100)).Append('%');
            if (!wsOn) sb.Append("\nW/S THROTTLE OFF");
            if (!adOn) sb.Append("\nA/D TURNING OFF");
            if (Dock) sb.Append("\nDOCKING\nA/D slide, Q/E turn");
            if (lost) sb.Append("\n! Ship script off:\nno leveling");
            string text = sb.ToString();
            if (text == Text) return;
            Text = text;
            HudDue = true;
        }

        public string HudText()
        {
            return !Active || Helm == null ? "" : lost ? Text : Text + Notes;
        }

        static float Approach(float v, float t, float step) { return v < t ? Math.Min(v + step, t) : Math.Max(v - step, t); }
        static double Approach(double v, double t, double step) { return v < t ? Math.Min(v + step, t) : Math.Max(v - step, t); }
    }
}
