using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.FlightAssist
{
    // Per-plane settings: defaults, or the [Flight Assist] section of the cockpit's Custom Data.
    public class AssistSettings
    {
        public const string Section = "Flight Assist";
        // Only an admin may turn the assist off (owner 2026-12-04): no Custom Data value may switch it or the path limit off.
        const float MaxPathLimitDeg = 25f, MaxMinSpeed = 30f;

        public float PitchRateDeg = 60f;
        public float YawRateDeg = 30f;
        // Softer roll (owner 2026-12-11, Ro43): was 100 deg/s keys and 0.8 turn roll (80 deg/s); level was 0.3.
        public float RollRateDeg = 60f;
        public float TurnRoll = 0.6f;
        public float Level = 0.7f;
        // Mouse aim, as War Thunder (owner 2026-12-11): the mouse moves an aim point; the nose turns to it and steadies.
        public bool MouseAim = true;
        // Half as sensitive (owner 2026-12-12): was 0.08.
        public float AimDegPerMouse = 0.04f;
        public float AimMaxDeg = 30f;
        // How fast every turn ramps up (owner 2026-12-19, "ramp into them faster", big turns too): full rate this far off the
        // nose, was 15. Lower = quicker.
        public float AimFullRateDeg = 10f;
        // Soft zone around the nose (owner 2026-12-19): was 0.05, and taken off every offset.
        public float StickDeadZone = 0.03f;
        // Damping (2026-12-19), needed by the quicker ramp: the turn eases off this far ahead of the nose reaching the aim.
        // More = no overshoot but a softer arrival; less = may overshoot or wobble.
        public float AimDampingSec = 0.15f;
        public string StickRecenterKey = "X";
        public float LevelDeadZoneDeg = 3f;
        public float LevelFadeEndDeg = 150f;
        public float PathLimitDeg = 25f;
        public float MinSpeed = 30f;
        public float Smoothing = 0.08f;

        public double PitchRate, YawRate, RollRate, Alpha;

        public static readonly AssistSettings Default = Build(null);

        public static AssistSettings Build(MyIni ini)
        {
            var s = new AssistSettings();
            if (ini != null)
            {
                // Slower turns only: a cockpit setting must not make a plane turn faster than the others.
                s.PitchRateDeg = Clamp(ini.Get(Section, "Pitch rate at full mouse (deg per s)").ToSingle(s.PitchRateDeg), 0f, s.PitchRateDeg);
                s.YawRateDeg = Clamp(ini.Get(Section, "Yaw rate at full mouse (deg per s)").ToSingle(s.YawRateDeg), 0f, s.YawRateDeg);
                s.RollRateDeg = Clamp(ini.Get(Section, "Roll rate at full roll (deg per s)").ToSingle(s.RollRateDeg), 0f, s.RollRateDeg);
                s.TurnRoll = Clamp(ini.Get(Section, "Roll into turns (0-1, negative reverses)").ToSingle(s.TurnRoll), -1f, 1f);
                s.MouseAim = ini.Get(Section, "Mouse aim (true/false)").ToBoolean(s.MouseAim);
                s.AimDegPerMouse = Clamp(ini.Get(Section, "Mouse aim: degrees per mouse step").ToSingle(s.AimDegPerMouse), 0.005f, 1f);
                s.AimMaxDeg = Clamp(ini.Get(Section, "Mouse aim: max aim angle off the nose (degrees)").ToSingle(s.AimMaxDeg), 5f, 60f);
                s.AimFullRateDeg = Clamp(ini.Get(Section, "Mouse aim: full turn rate this far off the nose (degrees)").ToSingle(s.AimFullRateDeg), 2f, 60f);
                s.StickDeadZone = Clamp(ini.Get(Section, "Mouse aim: dead zone (share of the full-rate angle, 0-0.5)").ToSingle(s.StickDeadZone), 0f, 0.5f);
                s.AimDampingSec = Clamp(ini.Get(Section, "Mouse aim: damping (seconds, 0 off)").ToSingle(s.AimDampingSec), 0f, 0.5f);
                s.StickRecenterKey = ini.Get(Section, "Mouse aim: re-center key").ToString(s.StickRecenterKey);
                s.Level = Clamp(ini.Get(Section, "Return to level (0-1)").ToSingle(s.Level), 0f, 1f);
                s.LevelDeadZoneDeg = Clamp(ini.Get(Section, "Level dead zone (degrees of bank)").ToSingle(s.LevelDeadZoneDeg), 0f, 45f);
                s.LevelFadeEndDeg = Clamp(ini.Get(Section, "Level fades out by (degrees of bank; 180 always rolls upright)").ToSingle(s.LevelFadeEndDeg), 90f, 180f);
                // The second name is the pre-2026-12-04 one, still read from existing cockpits.
                s.PathLimitDeg = Clamp(ini.Get(Section, "Max nose angle from flight path (degrees)").ToSingle(
                    ini.Get(Section, "Max nose angle from flight path (degrees; 180 off)").ToSingle(s.PathLimitDeg)), 5f, MaxPathLimitDeg);
                s.MinSpeed = Clamp(ini.Get(Section, "Assist above speed (m/s)").ToSingle(s.MinSpeed), 0f, MaxMinSpeed);
                s.Smoothing = Clamp(ini.Get(Section, "Mouse smoothing (seconds)").ToSingle(s.Smoothing), 0f, 1f);
            }
            s.PitchRate = MathHelper.ToRadians(s.PitchRateDeg);
            s.YawRate = MathHelper.ToRadians(s.YawRateDeg);
            s.RollRate = MathHelper.ToRadians(s.RollRateDeg);
            s.Alpha = s.Smoothing <= 0f ? 1.0 : 1.0 - Math.Exp(-Plane.Dt / s.Smoothing);
            return s;
        }

        static float Clamp(float v, float lo, float hi)
        {
            if (float.IsNaN(v)) return lo;
            return v < lo ? lo : v > hi ? hi : v;
        }
    }

    // One piloted plane: the law from the plane script (witm-plane-control.cs 1.6), on the plane's own gyros.
    public class Plane
    {
        public const double Dt = 1.0 / 60.0;
        const float MouseFullScale = 20f;
        const double MaxRateStep = 0.3;
        const double PathReturnGain = 3.0;
        const double ReleaseFraction = 0.4;
        const float WriteEpsilon = 0.002f;
        // Virtual stick (as before mouse aim, 2026-12-11): a held stick asks for a bank, up to this at full turn, and leaves
        // the bank alone once the plane is past this much (on its side or inverted).
        const double StickBankDeg = 80.0, StickBankIgnoreDeg = 120.0;
        // Keyboard-only return to level (owner 2026-12-29): not below this speed or height over the terrain (taxi, take-off,
        // flare), and not with the nose far up or down (there the bank angle means little): full to 60 deg, none from 75.
        const double LevelMinSpeed = 30.0, LevelMinHeight = 15.0;
        const double SteepStartWeight = 0.5, SteepEndWeight = 0.26;

        public IMyCubeGrid Grid;
        public IMyShipController Controller;
        public ulong PilotSteamId;
        public bool Eligible;
        public string Reason = "";
        public int NextCheckTick;
        public bool SeenThisScan;
        public AssistSettings Settings = AssistSettings.Default;
        public string SettingsSource;
        public readonly List<IMyGyro> Gyros = new List<IMyGyro>();
        public bool Engaged;
        // At flying speed: the path limit, side grip and return to level act. Keyboard-only flight engages below it too.
        public bool Flying;
        // Keys and scroll throttle: settings from the air core (or the cockpit), and the propellers.
        public IMyTerminalBlock Core;
        public ControlSettings Controls = ControlSettings.Default;
        // The pilot's own choices (Settings tab): which keys fly what, mouse aim or virtual stick.
        public PilotPrefs Prefs = PilotPrefs.Default;
        public readonly PlaneThrottle Throttle = new PlaneThrottle();
        public bool StickKeys;

        // Mouse aim from the pilot's client: the aim point's direction in the world. When packets stop, the plane flies on to
        // the last one for AimHoldTicks, so a gap in the line does not show.
        const int AimHoldTicks = 600;
        public Vector3D Aim;
        public bool RidePitch, RideYaw;
        public int AimFrame = int.MinValue / 2;
        readonly AimStick aimStick = new AimStick();
        // Virtual stick (-1..1; pitch + = nose down, yaw + = right), and the roll keys in both modes. A held stick keeps
        // turning, so after this long without a packet it counts as centred.
        const int StickStaleTicks = 60;
        public double StickPitch, StickYaw, StickRoll;
        public int StickFrame = int.MinValue / 2;
        public readonly PacketOrder Order = new PacketOrder();
        public bool StickShown;
        public bool ThrottleShown, GripShown;

        public readonly PitchStats Stats = new PitchStats();

        const double LogMinSpeed = 100.0;
        const int LogEveryTicks = 6;

        double smoothedPitch, smoothedYaw, smoothedRatePitch, smoothedRateYaw;
        readonly MouseAimTurn turn = new MouseAimTurn();
        // Ticks since the assist engaged, for the handoff.
        int engagedTicks;
        double lastAskedUp;
        bool hasLastAsked;
        int logTick;
        readonly List<IMyCubeGrid> logGroup = new List<IMyCubeGrid>();

        // Returns false when the controller can no longer be flown (the plane is then dropped). throttle: the scroll wheel
        // and throttle keys work (also with the pilot's assist off); playerWantsAssist: the gyros and the keys are flown;
        // limits: without the assist the mouse turns the plane directly, but no faster, no further off its path and with no
        // more slide than with it, so turning the assist off is no gain in a fight.
        public bool Tick(bool throttle, bool playerWantsAssist, bool limits, bool log)
        {
            var c = Controller;
            if (c == null || c.Closed || c.MarkedForClose || !c.IsUnderControl || !c.CanControlShip || Grid.Physics == null)
            {
                ReleaseAll();
                return false;
            }

            // The throttle and the W/S hold work at any speed (taxi and take-off), not only while the gyros are assisted.
            if (Eligible && throttle)
                Throttle.Apply(Controls, playerWantsAssist && Prefs.PitchKeys != PilotPrefs.WsGame, playerWantsAssist);
            else
                Throttle.Release();

            double speed = c.GetShipSpeed();
            var s = Settings;
            if (log && Eligible && speed >= LogMinSpeed && ++logTick % LogEveryTicks == 0)
                WriteLog(c, speed);
            Flying = speed >= s.MinSpeed || (Engaged && Flying && speed >= s.MinSpeed * ReleaseFraction);
            // Keyboard-only flight holds the gyros at any speed: without the override the game turns a slow plane by the mouse.
            bool keysOnly = playerWantsAssist && Prefs.FreeMouse;
            if (!Eligible || !(playerWantsAssist || limits) || !(Flying || keysOnly) || Gyros.Count == 0)
            {
                if (Engaged)
                    Release();
                return true;
            }

            double inPitch, inYaw, inRatePitch = 0, inRateYaw = 0, aimOffDeg = 0;
            double rollInput = c.RollIndicator;
            MatrixD m = c.WorldMatrix;
            // The client's stick: mouse aim (stick) or the virtual stick (vstick), as the pilot chose; off in the cockpit's
            // Custom Data, the mouse turns the plane directly.
            bool vstick = playerWantsAssist && !keysOnly && s.MouseAim && Prefs.Mouse == PilotPrefs.VirtualStickMode;
            bool stick = playerWantsAssist && !keysOnly && s.MouseAim && !vstick;
            // An aim from before the pilot switched modes never comes back.
            if (!stick)
            {
                AimFrame = int.MinValue / 2;
                aimStick.Reset();
            }
            if (stick || vstick)
            {
                int frame = MyAPIGateway.Session.GameplayFrameCounter;
                bool fresh = frame - StickFrame <= StickStaleTicks;
                if (stick)
                {
                    bool gone = frame - AimFrame > AimHoldTicks;
                    aimStick.Step(Vector3D.Dot(Aim, m.Down), Vector3D.Dot(Aim, m.Right), Vector3D.Dot(Aim, m.Forward),
                        RidePitch || gone, RideYaw || gone, s.AimMaxDeg, s.AimFullRateDeg, s.StickDeadZone, s.AimDampingSec, Dt);
                    inPitch = aimStick.Pitch;
                    inYaw = aimStick.Yaw;
                    inRatePitch = aimStick.RatePitch;
                    inRateYaw = aimStick.RateYaw;
                    aimOffDeg = aimStick.OffDeg;
                }
                else
                {
                    inPitch = fresh ? StickPitch : 0.0;
                    inYaw = fresh ? StickYaw : 0.0;
                }
                // The client's roll is the keys or gamepad only: Rover Camera adds roll to the cockpit's input on every
                // mouse move (sized for vanilla gyros, far too strong here), and mouse aim moves the mouse all the time.
                if (fresh)
                    rollInput = StickRoll;
            }
            else if (keysOnly)
            {
                // Nothing the mouse moves: not the rotation input, and not the cockpit's roll (camera plugins add to it).
                // Roll is the keys or gamepad, from the pilot's client.
                inPitch = 0;
                inYaw = 0;
                rollInput = MyAPIGateway.Session.GameplayFrameCounter - StickFrame <= StickStaleTicks ? StickRoll : 0.0;
            }
            else
            {
                Vector2 mouse = c.RotationIndicator;
                inPitch = MathHelper.Clamp(mouse.X / MouseFullScale, -1f, 1f);
                inYaw = MathHelper.Clamp(mouse.Y / MouseFullScale, -1f, 1f);
            }
            // Keys, as the pilot chose (the cockpit's move input, from the pilot's client): W/S pitch (or throttle, done on the
            // client, or the game's own thrust); A/D yaw, or A/D roll with Q/E yaw. A held pitch or yaw key flies its axis
            // directly, in place of the mouse; the pilot's client keeps the aim point on the nose in that axis, so letting go
            // holds the new heading instead of swinging back. No automatic bank while one is held: yaw is a flat rudder turn.
            bool keys = false;
            var ctl = Controls;
            var prefs = Prefs;
            Vector3 move = playerWantsAssist ? c.MoveIndicator : Vector3.Zero;
            if (prefs.PitchKeys == PilotPrefs.WsPitch && Math.Abs(move.Z) > 0.1f)
            {
                double z = MathHelper.Clamp(move.Z, -1f, 1f);
                // W is move -Z; pitch + is nose down.
                inPitch = (ctl.WNoseDown != prefs.InvertPitch ? -z : z) * ctl.KeyStrength;
                keys = true;
            }
            if (playerWantsAssist && prefs.Ad == PilotPrefs.AdRoll)
            {
                // Q/E (the roll keys) yaw; A/D roll (move X + is D, roll + is right).
                double qe = rollInput;
                rollInput = MathHelper.Clamp(move.X, -1f, 1f);
                if (Math.Abs(qe) > 0.1)
                {
                    inYaw = MathHelper.Clamp(qe, -1.0, 1.0) * ctl.KeyStrength;
                    keys = true;
                }
            }
            else if (Math.Abs(move.X) > 0.1f)
            {
                inYaw = MathHelper.Clamp(move.X, -1f, 1f) * ctl.KeyStrength;
                keys = true;
            }
            smoothedPitch += (inPitch - smoothedPitch) * s.Alpha;
            smoothedYaw += (inYaw - smoothedYaw) * s.Alpha;
            smoothedRatePitch += (inRatePitch - smoothedRatePitch) * s.Alpha;
            smoothedRateYaw += (inRateYaw - smoothedRateYaw) * s.Alpha;
            // What the turn rates are made from: the stick, or with mouse aim its damped copy (below).
            double ratePitch = smoothedPitch, rateYaw = smoothedYaw;

            // Keyboard-only: no automatic bank, and no return to level while a key is held, so a bank from Q/E stays for the pull.
            double turnRoll = playerWantsAssist && !keysOnly ? s.TurnRoll * smoothedYaw : 0.0;
            double yawScale = 1.0, pitchScale = 1.0;
            bool pilotRolling = Math.Abs(rollInput) > 0.01;
            double stickLen = Math.Sqrt(smoothedPitch * smoothedPitch + smoothedYaw * smoothedYaw);
            // With mouse aim, any aim off the nose is a turn in progress (else the return to level fights a held bank).
            bool pilotTurning = stick ? stickLen > 0.02 : Math.Abs(smoothedYaw) > 0.02;
            Vector3D gravity = c.GetNaturalGravity();
            bool hasDown = gravity.LengthSquared() > 0.01;
            double weight = 0, bankDeg = 0;
            if (hasDown)
            {
                Vector3D down = Vector3D.Normalize(gravity);
                double right = Vector3D.Dot(down, m.Right);
                double below = -Vector3D.Dot(down, m.Up);
                // weight: how far the wings are from vertical; near zero the bank angle means nothing.
                weight = Math.Sqrt(right * right + below * below);
                bankDeg = MathHelper.ToDegrees(Math.Atan2(right, below));
                if (vstick)
                {
                    // A held stick would roll forever at a rate: it asks for a bank instead, full roll 30 degrees short of it.
                    double target = smoothedYaw * StickBankDeg;
                    turnRoll = !pilotTurning || Math.Abs(bankDeg) >= StickBankIgnoreDeg ? 0.0
                        : s.TurnRoll * MathHelper.Clamp((target - bankDeg) / 30.0, -1.0, 1.0) * weight;
                }
                // On its side or inverted the hull's yaw no longer says which way the turn is (e.g. Rover Camera).
                else if (!stick && Math.Abs(bankDeg) >= 90.0)
                    turnRoll *= 1.0 - weight;
            }
            else if (vstick)
                turnRoll = 0.0;
            if (keysOnly)
            {
                // With no pitch, yaw or roll key held the wings roll back to level, from any bank (inverted too: there is no
                // mouse to nudge it upright), by mouse aim's own leveling. The pitch is left alone.
                if (!keys && !pilotRolling && hasDown && speed >= LevelMinSpeed && ClearOfGround(c))
                {
                    double flat = MathHelper.Clamp((weight - SteepEndWeight) / (SteepStartWeight - SteepEndWeight), 0.0, 1.0);
                    turn.Step(0, 0, 0, 0, true, bankDeg, weight * flat, false, s.TurnRoll, s.Level, s.LevelDeadZoneDeg, 180.0, Dt);
                    turnRoll = turn.Roll;
                }
                else
                    turn.Reset();
            }
            else if (keys)
            {
                turnRoll = 0;
                // Mouse aim takes over again from the roll the pilot is giving now.
                turn.Roll = MathHelper.Clamp(rollInput, -1.0, 1.0);
            }
            else if (stick)
            {
                // Yaw, roll and pull blended by how far the aim still is from the nose; the bank fades in and out with it,
                // and the return to level is part of the same blend (MouseAimTurn). The nose's swing rate (roll left out)
                // sets how early the roll-out starts.
                Vector3D spin = c.GetShipVelocities().AngularVelocity;
                double noseRateDeg = MathHelper.ToDegrees((spin - m.Forward * Vector3D.Dot(spin, m.Forward)).Length());
                turn.Step(smoothedPitch, smoothedYaw, aimOffDeg, noseRateDeg, hasDown, bankDeg, weight, pilotRolling,
                    s.TurnRoll, s.Level, s.LevelDeadZoneDeg, s.LevelFadeEndDeg, Dt);
                turnRoll = turn.Roll;
                yawScale = turn.YawScale;
                pitchScale = turn.PitchScale;
                ratePitch = smoothedRatePitch;
                rateYaw = smoothedRateYaw;
            }
            double roll = rollInput + turnRoll;
            // With keys held the wings are kept level (unless the pilot rolls), so a rudder turn stays flat.
            if (playerWantsAssist && !keysOnly && (keys || (!stick && !pilotTurning)) && !pilotRolling && hasDown)
            {
                double absBank = Math.Abs(bankDeg);
                double fade = absBank <= 90.0 || s.LevelFadeEndDeg >= 180f ? 1.0
                    : MathHelper.Clamp((s.LevelFadeEndDeg - absBank) / Math.Max(s.LevelFadeEndDeg - 90.0, 1.0), 0.0, 1.0);
                if (absBank > s.LevelDeadZoneDeg)
                    roll -= s.Level * MathHelper.Clamp(bankDeg / 90.0, -1.0, 1.0) * weight * fade;
            }
            roll = MathHelper.Clamp(roll, -1.0, 1.0);

            // Same axes and signs as the game's cockpit gyro control (MyShipController.MoveAndRotate: -X, -Y, -roll).
            Vector3D worldRate = m.Right * (-ratePitch * pitchScale * s.PitchRate)
                + m.Up * (-rateYaw * yawScale * s.YawRate)
                + m.Backward * (-roll * s.RollRate);

            var velocities = c.GetShipVelocities();
            Vector3D velocity = velocities.LinearVelocity;
            if (Flying && velocity.LengthSquared() > 1.0)
            {
                Vector3D forward = m.Forward;
                Vector3D flight = Vector3D.Normalize(velocity);
                double offDeg = MathHelper.ToDegrees(Math.Acos(MathHelper.Clamp(Vector3D.Dot(forward, flight), -1.0, 1.0)));
                Vector3D away = Vector3D.Cross(flight, forward);
                if (offDeg > 0.5 && away.LengthSquared() > 1e-8)
                {
                    away = Vector3D.Normalize(away);
                    double softStart = s.PathLimitDeg * 0.6;
                    double keep = MathHelper.Clamp((s.PathLimitDeg - offDeg) / Math.Max(s.PathLimitDeg - softStart, 1.0), 0.0, 1.0);
                    double outward = Vector3D.Dot(worldRate, away);
                    if (outward > 0)
                        worldRate -= away * outward * (1.0 - keep);
                    if (offDeg > s.PathLimitDeg)
                        worldRate -= away * MathHelper.ToRadians(offDeg - s.PathLimitDeg) * PathReturnGain;
                }
            }

            // Handoff: from the turn rates the plane has now, with the game's own gyro damping, to the full assist.
            Vector3D current = velocities.AngularVelocity;
            double share = AssistFeel.Share(engagedTicks * Dt);
            engagedTicks++;
            if (share < 1.0)
                worldRate = new Vector3D(AssistFeel.Blend(current.X, worldRate.X, share),
                    AssistFeel.Blend(current.Y, worldRate.Y, share), AssistFeel.Blend(current.Z, worldRate.Z, share));
            if (hasDown && Flying)
                SideGrip(Grid, m, velocity, share);

            // Ramp-safe step (MyGridGyroSystem.UpdateOverrideAccelerationRampFrames; knowledge se-gyro-override-ramp).
            Vector3D step = worldRate - current;
            double stepSq = step.LengthSquared();
            if (stepSq > MaxRateStep * MaxRateStep)
                worldRate = current + step * (MaxRateStep / Math.Sqrt(stepSq));

            // Pitch readout (/assist status): the rate asked last tick against the rate the plane has now.
            if (hasLastAsked)
                Stats.Add(NoseUpDeg(m.Right * (-smoothedPitch * s.PitchRate), m), lastAskedUp, NoseUpDeg(current, m), speed);
            lastAskedUp = NoseUpDeg(worldRate, m);
            hasLastAsked = true;

            // Set before the first override write so Release() always clears it, even if a write throws.
            Engaged = true;
            for (int i = Gyros.Count - 1; i >= 0; i--)
            {
                var gyro = Gyros[i];
                if (gyro.Closed || gyro.MarkedForClose)
                {
                    Gyros.RemoveAtFast(i);
                    continue;
                }
                if (!gyro.IsFunctional)
                    continue;
                if (!gyro.GyroOverride)
                    gyro.GyroOverride = true;
                MatrixD gm = gyro.WorldMatrix;
                // IMyGyro Pitch/Yaw/Roll are the negated override velocity in the gyro's frame (MyGyro).
                float pitch = (float)-Vector3D.Dot(worldRate, gm.Right);
                float yaw = (float)-Vector3D.Dot(worldRate, gm.Up);
                float rollRate = (float)-Vector3D.Dot(worldRate, gm.Backward);
                if (Math.Abs(gyro.Pitch - pitch) > WriteEpsilon) gyro.Pitch = pitch;
                if (Math.Abs(gyro.Yaw - yaw) > WriteEpsilon) gyro.Yaw = yaw;
                if (Math.Abs(gyro.Roll - rollRate) > WriteEpsilon) gyro.Roll = rollRate;
            }
            return true;
        }

        // Height of the cockpit over the planet's ground (or sea floor); true away from any planet.
        static bool ClearOfGround(IMyShipController c)
        {
            double height;
            return !c.TryGetPlanetElevation(Sandbox.ModAPI.Ingame.MyPlanetElevation.Surface, out height) || height > LevelMinHeight;
        }

        // Makes the flight path follow the nose: most planes' fins are far too weak for their weight, so a yaw turned the
        // nose and the plane kept sliding the old way (owner 2026-12-22: V-156, SM.79). Through the whole plane's centre of
        // mass, as the wings' lift, so it never turns the plane. The pilot's client calls it too: it flies planes with
        // fixed gear itself (MyCubeGrid.UpdatePredictionFlag), and would be pulled back without the same force.
        public static void SideGrip(IMyCubeGrid plane, MatrixD m, Vector3D velocity, double share)
        {
            double accel = AssistFeel.SideAccel(Vector3D.Dot(velocity, m.Right), velocity.Length(), share);
            var grid = plane as MyCubeGrid;
            if (Math.Abs(accel) < 0.01 || grid == null || plane.Physics == null)
                return;
            var whole = MyGridPhysicalGroupData.GetGroupSharedProperties(grid);
            plane.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, m.Right * (accel * whole.Mass), whole.CoMWorld, null);
        }

        public void Release()
        {
            if (Engaged)
            {
                foreach (var gyro in Gyros)
                    ReleaseGyro(gyro);
            }
            Engaged = false;
            Flying = false;
            engagedTicks = 0;
            // The aim of an earlier flight never carries over into the next handoff.
            StickFrame = int.MinValue / 2;
            AimFrame = int.MinValue / 2;
            aimStick.Reset();
            Order.Reset();
            hasLastAsked = false;
            smoothedPitch = 0;
            smoothedYaw = 0;
            smoothedRatePitch = 0;
            smoothedRateYaw = 0;
            turn.Reset();
        }

        // Also clears the propellers' W/S holds: the pilot has left, or the plane is no longer flown with the assist.
        public void ReleaseAll()
        {
            Release();
            Throttle.Release();
        }

        // One /assist log line: flight state, rotation per axis, wing lift and its moment about the whole plane's centre of
        // mass (from where the wing script applied it), the gyro budget, and the subgrid moving most
        // against the main grid (slip = its velocity minus the velocity it would have if bolted rigidly to the main grid).
        void WriteLog(IMyShipController c, double speed)
        {
            MatrixD m = c.WorldMatrix;
            var v = c.GetShipVelocities();
            Vector3D vel = v.LinearVelocity;
            Vector3D w = v.AngularVelocity;
            double fwd = Vector3D.Dot(vel, m.Forward);
            double aoa = MathHelper.ToDegrees(Math.Atan2(-Vector3D.Dot(vel, m.Up), fwd));
            double side = MathHelper.ToDegrees(Math.Atan2(Vector3D.Dot(vel, m.Right), fwd));

            var main = Grid.Physics;
            Vector3D mainCom = main.CenterOfMassWorld;
            Vector3D mainVel = main.LinearVelocity;
            Vector3D mainRate = main.AngularVelocity;
            double maxSlip = 0, maxSpin = 0, groupMass = 0;
            Vector3D groupMoment = Vector3D.Zero;
            string slipGrid = "-", spinGrid = "-";
            logGroup.Clear();
            MyAPIGateway.GridGroups.GetGroup(Grid, GridLinkTypeEnum.Physical, logGroup);
            foreach (var g in logGroup)
            {
                if (g.Physics == null)
                    continue;
                Vector3D com = g.Physics.CenterOfMassWorld;
                groupMass += g.Physics.Mass;
                groupMoment += com * g.Physics.Mass;
                if (g == Grid)
                    continue;
                Vector3D rigid = mainVel + Vector3D.Cross(mainRate, com - mainCom);
                double slip = (g.Physics.LinearVelocity - rigid).Length();
                double spin = ((Vector3D)g.Physics.AngularVelocity - mainRate).Length();
                string id = g.DisplayName + "#" + (g.EntityId % 10000);
                if (slip > maxSlip) { maxSlip = slip; slipGrid = id; }
                if (spin > maxSpin) { maxSpin = spin; spinGrid = id; }
            }
            int subs = logGroup.Count - 1;
            logGroup.Clear();

            // Offset of the main grid's centre of mass from the whole plane's, in cm along forward/up/right.
            Vector3D groupCom = groupMass > 0 ? groupMoment / groupMass : mainCom;
            Vector3D offset = mainCom - groupCom;
            Vector3D lift = Vector3D.Zero, liftAt = groupCom;
            WW2WitM.Aerodynamics.Wing.LiftTotal total;
            if (WW2WitM.Aerodynamics.Wing.GridLift.TryGetValue(Grid.EntityId, out total)
                && MyAPIGateway.Session.GameplayFrameCounter - total.Frame <= 2)
            {
                lift = total.Force;
                liftAt = total.At;
            }
            // Twist from lift about the whole plane's centre of mass, from where the wing script applied it.
            Vector3D moment = Vector3D.Cross(liftAt - groupCom, lift);

            // Approximate override torque the gyros can give: ForceMagnitude x strength (Ship Core) x power.
            double gyroMax = 0;
            foreach (var gyro in Gyros)
            {
                if (gyro.Closed || !gyro.IsFunctional)
                    continue;
                var def = MyDefinitionManager.Static.GetCubeBlockDefinition(gyro.BlockDefinition) as MyGyroDefinition;
                if (def != null)
                    gyroMax += def.ForceMagnitude * gyro.GyroStrengthMultiplier * gyro.GyroPower;
            }

            MyLog.Default.WriteLine(string.Format(
                "WW2-WitM Flight Assist log: grid={0} v={1:0.0} aoa={2:+0.0;-0.0} side={3:+0.0;-0.0}" +
                " inUp={4:+0.0;-0.0} askUp={5:+0.0;-0.0} gotUp={6:+0.0;-0.0} gotRight={7:+0.0;-0.0} gotRoll={8:+0.0;-0.0}" +
                " inYaw={9:+0.00;-0.00} inRoll={10:+0.00;-0.00} eng={11}" +
                " liftUp={12:+0;-0} liftSide={13:+0;-0} liftFwd={14:+0;-0} comOff={15:+0.0;-0.0}/{16:+0.0;-0.0}/{17:+0.0;-0.0}" +
                " liftMomUp={18:+0.0;-0.0} liftMomRight={19:+0.0;-0.0} liftMomRoll={20:+0.0;-0.0} gyroMax={21:0}" +
                " subs={22} slip={23:0.00}@{24} spin={25:0.0}@{26}",
                Grid.EntityId % 10000, speed, aoa, side,
                NoseUpDeg(m.Right * (-smoothedPitch * Settings.PitchRate), m), hasLastAsked ? lastAskedUp : 0.0,
                NoseUpDeg(w, m), MathHelper.ToDegrees(Vector3D.Dot(Vector3D.Cross(w, m.Forward), m.Right)),
                MathHelper.ToDegrees(Vector3D.Dot(w, m.Forward)),
                smoothedYaw, c.RollIndicator, Engaged ? 1 : 0,
                Vector3D.Dot(lift, m.Up) / 1000, Vector3D.Dot(lift, m.Right) / 1000, Vector3D.Dot(lift, m.Forward) / 1000,
                Vector3D.Dot(offset, m.Forward) * 100, Vector3D.Dot(offset, m.Up) * 100, Vector3D.Dot(offset, m.Right) * 100,
                Vector3D.Dot(moment, m.Right) / 1000, -Vector3D.Dot(moment, m.Up) / 1000, Vector3D.Dot(moment, m.Forward) / 1000,
                gyroMax / 1000, subs, maxSlip, slipGrid, MathHelper.ToDegrees(maxSpin), spinGrid));
        }

        // Nose-up rate in degrees per second for an angular velocity (negative = nose down).
        static double NoseUpDeg(Vector3D rate, MatrixD m)
        {
            return MathHelper.ToDegrees(Vector3D.Dot(Vector3D.Cross(rate, m.Forward), m.Up));
        }

        public static void ReleaseGyro(IMyGyro gyro)
        {
            if (gyro == null || gyro.Closed || !gyro.GyroOverride)
                return;
            gyro.Pitch = 0f;
            gyro.Yaw = 0f;
            gyro.Roll = 0f;
            gyro.GyroOverride = false;
        }
    }

    // Assisted-flight pitch since the last /assist status, split by the pilot's pitch input.
    // A gyro on override closes a small rate gap within a few ticks, so a lasting shortfall means it is at full torque.
    public class PitchStats
    {
        const double InputDeg = 0.5;
        const double ShortDeg = 1.0;
        static readonly string[] Names = { "Hands off", "Pitching up", "Pitching down" };

        readonly int[] ticks = new int[3];
        readonly int[] shortTicks = new int[3];
        readonly double[] asked = new double[3];
        readonly double[] got = new double[3];
        double speedSum;

        public void Add(double pilotUp, double askedUp, double gotUp, double speed)
        {
            int k = Math.Abs(pilotUp) < InputDeg ? 0 : pilotUp > 0 ? 1 : 2;
            ticks[k]++;
            asked[k] += askedUp;
            got[k] += gotUp;
            if (Math.Abs(askedUp - gotUp) > ShortDeg)
                shortTicks[k]++;
            speedSum += speed;
        }

        // Builds the report and starts a new period.
        public string Report()
        {
            int total = ticks[0] + ticks[1] + ticks[2];
            if (total == 0)
                return " Pitch: no assisted flight since the last status.";
            var sb = new System.Text.StringBuilder();
            sb.Append(" Pitch since the last status (").Append((total * Plane.Dt).ToString("0.0")).Append(" s, avg ")
                .Append((speedSum / total).ToString("0")).Append(" m/s; + = nose up, deg/s):");
            for (int k = 0; k < 3; k++)
            {
                if (ticks[k] == 0)
                    continue;
                double a = asked[k] / ticks[k], g = got[k] / ticks[k];
                sb.Append(' ').Append(Names[k]).Append(' ').Append((ticks[k] * Plane.Dt).ToString("0.0")).Append(" s: asked ")
                    .Append(a.ToString("+0.0;-0.0")).Append(", got ").Append(g.ToString("+0.0;-0.0"));
                if (Math.Abs(a) >= InputDeg)
                    sb.Append(" (").Append((g / a * 100).ToString("0")).Append("%)");
                sb.Append(", gyro short ").Append((100.0 * shortTicks[k] / ticks[k]).ToString("0")).Append("% of the time.");
            }
            for (int k = 0; k < 3; k++)
            {
                ticks[k] = shortTicks[k] = 0;
                asked[k] = got[k] = 0;
            }
            speedSum = 0;
            return sb.ToString();
        }
    }
}
