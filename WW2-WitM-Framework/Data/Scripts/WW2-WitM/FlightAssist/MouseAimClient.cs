using System;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace WW2WitM.FlightAssist
{
    // The plane's thrust in percent for the throttle HUD; -1 shows nothing. Set by the session, drawn by ShipThrottleHudSession.
    public static class PlaneThrottleReadout
    {
        public static int Percent = -1;
    }

    // The pilot's side of mouse aim (as War Thunder): the mouse moves an aim point fixed in the world, and its direction
    // goes to the server, which turns the plane until the nose reaches the point, then steadies (AimLink.cs).
    // Runs only while the server says mouse aim is in use. Reads the cockpit's own rotation input, so Alt look-around
    // (which zeroes it) and camera plugins that rework it move the aim the same way they would move the plane.
    public class MouseAimClient
    {
        const double MarkerDistance = 300.0;
        // Aim packet: [PacketAim][number][flags: 1 aim on the nose in pitch, 2 in yaw][direction, 3 floats][roll, signed byte %].
        public const byte PacketAim = 8;
        public const int PacketLength = 16;
        // Aim changes under 0.02 degrees are not worth a packet.
        const double SentAimSq = 0.00035 * 0.00035;
        const double NoseFilterSec = 0.08;

        public bool Active;
        // W/S/A/D fly the plane (from the server): a keyed axis keeps the aim point on the nose.
        public bool Keys;

        Vector3D aim;
        bool hasAim;
        double offDeg;
        Vector3D lastNose;
        bool hasNose;
        double noseDown, noseRight;
        readonly AimRide ridePitch = new AimRide(), rideYaw = new AimRide();
        readonly SendPacer pacer = new SendPacer();
        Vector3D sent;
        byte sentFlags, number;
        float sentRoll;
        AssistSettings settings = AssistSettings.Default;
        long settingsId;
        string settingsText;
        MyKeys recenterKey = MyKeys.X;
        readonly MyIni ini = new MyIni();
        int wheelLeft;

        const int WheelNotch = 120;
        static readonly MyStringId LookAround = MyStringId.GetOrCompute("LOOKAROUND");

        static readonly MyStringId Dot = MyStringId.GetOrCompute("WhiteDot");
        static readonly MyStringId Line = MyStringId.GetOrCompute("Square");
        // The vanilla HUD's grey (MyHudConstants.HUD_COLOR, as GPS markers); half as strong inside the dead zone.
        static readonly Vector4 HudColor = new Color(180, 180, 180, 180).ToVector4();
        static readonly Vector4 HudDim = HudColor * 0.5f;

        public void SetActive(bool on, bool keys = false)
        {
            Keys = on && keys;
            if (on != Active)
            {
                hasAim = false;
                offDeg = 0;
                hasNose = false;
                noseDown = noseRight = 0;
                ridePitch.Reset();
                rideYaw.Reset();
                pacer.Reset();
                sent = Vector3D.Zero;
            }
            Active = on;
        }

        static IMyShipController Cockpit
        {
            get { return MyAPIGateway.Session != null ? MyAPIGateway.Session.ControlledObject as IMyShipController : null; }
        }

        // Returns an aim packet to send, or null. local: this PC is also the server, so every tick counts and nothing is sent.
        public byte[] Update(bool local)
        {
            if (!Active)
                return null;
            var c = Cockpit;
            if (c == null)
            {
                SetActive(false);
                return null;
            }
            ReadSettings(c);
            var s = settings;
            MatrixD m = c.WorldMatrix;
            if (!hasAim)
            {
                aim = m.Forward;
                hasAim = true;
            }

            var input = MyAPIGateway.Input;
            float roll = 0f;
            Vector2 mouse = Vector2.Zero;
            if (InputFree())
            {
                // Keys or gamepad only (MyInputExtensions.GetRoll, + = right), not the cockpit's roll input, which camera
                // plugins add to.
                roll = MathHelper.Clamp(input.GetRoll(), -1f, 1f);
                // Only real mouse movement moves the aim: a rotation input left over from an open screen never piles up.
                if (input.GetMouseXForGamePlay() != 0 || input.GetMouseYForGamePlay() != 0)
                {
                    mouse = c.RotationIndicator;
                    double step = MathHelper.ToRadians(s.AimDegPerMouse * PilotPrefsClient.Current.Sensitivity);
                    // Rotation input X + is nose down (a negative turn about Right), Y + is nose right (negative about Up).
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Right, -mouse.X * step));
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Up, -mouse.Y * step));
                    aim = Vector3D.Normalize(aim);
                }
                if (input.IsNewKeyPressed(recenterKey))
                {
                    ridePitch.Start();
                    rideYaw.Start();
                    mouse = Vector2.Zero;
                }
            }

            // How fast the nose the pilot sees turns, down and right.
            if (hasNose)
            {
                Vector3D change = (m.Forward - lastNose) * (1.0 / Plane.Dt);
                double share = 1.0 - Math.Exp(-Plane.Dt / NoseFilterSec);
                noseDown += (MathHelper.ToDegrees(Vector3D.Dot(change, m.Down)) - noseDown) * share;
                noseRight += (MathHelper.ToDegrees(Vector3D.Dot(change, m.Right)) - noseRight) * share;
            }
            lastNose = m.Forward;
            hasNose = true;

            // A held pitch or yaw key (the pilot's choice: W/S pitch; A/D yaw, or Q/E when A/D roll) flies that axis on the
            // server: the aim keeps to the nose in that axis meanwhile, and until the nose has stopped (AimRide).
            Vector3 move = c.MoveIndicator;
            var prefs = PilotPrefsClient.Current;
            ridePitch.Step(Keys && prefs.Ws == PilotPrefs.WsPitch && Math.Abs(move.Z) > 0.1f, noseDown, mouse.X != 0);
            rideYaw.Step(Keys && (prefs.Ad == PilotPrefs.AdYaw ? Math.Abs(move.X) > 0.1f : Math.Abs(roll) > 0.1f), noseRight, mouse.Y != 0);
            if (ridePitch.On || rideYaw.On)
            {
                double f = Math.Max(Vector3D.Dot(aim, m.Forward), 1e-3);
                double down = ridePitch.On ? 0.0 : Vector3D.Dot(aim, m.Down) / f;
                double right = rideYaw.On ? 0.0 : Vector3D.Dot(aim, m.Right) / f;
                aim = Vector3D.Normalize(m.Forward + m.Down * down + m.Right * right);
            }

            // Keep the aim within the max angle of the nose: it rides along at the edge when the nose lags behind.
            double maxRad = MathHelper.ToRadians(s.AimMaxDeg);
            double cos = Vector3D.Dot(aim, m.Forward);
            if (cos < Math.Cos(maxRad))
            {
                Vector3D side = aim - m.Forward * cos;
                side = side.LengthSquared() > 1e-12 ? Vector3D.Normalize(side) : m.Up;
                aim = m.Forward * Math.Cos(maxRad) + side * Math.Sin(maxRad);
            }

            offDeg = MathHelper.ToDegrees(Math.Acos(MathHelper.Clamp(Vector3D.Dot(aim, m.Forward), -1.0, 1.0)));

            // The aim point's direction in the world; the server steers its own nose to it (AimStick).
            byte flags = (byte)((ridePitch.On ? 1 : 0) | (rideYaw.On ? 2 : 0));
            bool changed = Vector3D.DistanceSquared(aim, sent) > SentAimSq || flags != sentFlags || Math.Abs(roll - sentRoll) > 0.01f;
            if (!pacer.Due(changed) && !local)
                return null;
            sent = aim;
            sentFlags = flags;
            sentRoll = roll;
            var packet = new byte[PacketLength];
            packet[0] = PacketAim;
            packet[1] = ++number;
            packet[2] = flags;
            Array.Copy(BitConverter.GetBytes((float)aim.X), 0, packet, 3, 4);
            Array.Copy(BitConverter.GetBytes((float)aim.Y), 0, packet, 7, 4);
            Array.Copy(BitConverter.GetBytes((float)aim.Z), 0, packet, 11, 4);
            packet[15] = (byte)(sbyte)Math.Round(roll * 100f);
            return packet;
        }

        // Scroll wheel notches for the throttle (+ = wheel up), while flying a cockpit and not zooming: Alt (look around)
        // + wheel zooms the third-person camera, and a camera block's view zooms on the wheel alone.
        public int ReadWheel()
        {
            var input = MyAPIGateway.Input;
            int delta = input.DeltaMouseScrollWheelValue();
            var c = Cockpit;
            // Ctrl + wheel is left to WeaponCore (it moves its aim dot up and down); Ctrl alone lowers the throttle.
            if (c == null || !InputFree() || input.IsAnyAltKeyPressed() || input.IsAnyCtrlKeyPressed() || input.IsGameControlPressed(LookAround)
                || MyAPIGateway.Session.CameraController is IMyCameraBlock)
            {
                wheelLeft = 0;
                return 0;
            }
            if (delta == 0 || !PilotPrefsClient.Current.Wheel)
                return 0;
            wheelLeft += delta;
            int notches = wheelLeft / WheelNotch;
            wheelLeft -= notches * WheelNotch;
            return Math.Max(-10, Math.Min(10, notches));
        }

        // Held throttle keys (owner 2026-12-20): Shift up, Ctrl down, and W/S when the pilot chose W/S throttle; one
        // wheel notch's step at once, then one every KeyRepeatTicks while held. planeThrottle: the server says this plane
        // takes the throttle (so the keys send nothing in other vehicles). assist: W/S throttle only applies with it on.
        public int ReadThrottleKeys(bool planeThrottle, bool assist)
        {
            var input = MyAPIGateway.Input;
            var c = Cockpit;
            int dir = 0;
            if (planeThrottle && c != null && InputFree() && !input.IsAnyAltKeyPressed())
            {
                if (input.IsAnyShiftKeyPressed()) dir++;
                if (input.IsAnyCtrlKeyPressed()) dir--;
                if (assist && PilotPrefsClient.Current.PitchKeys == PilotPrefs.WsThrottle)
                {
                    float z = c.MoveIndicator.Z;
                    if (z < -0.1f) dir++;
                    else if (z > 0.1f) dir--;
                }
                dir = Math.Sign(dir);
            }
            if (dir == 0 || dir != keyDir)
            {
                keyDir = dir;
                keyTicks = 0;
                return dir;
            }
            if (++keyTicks < KeyRepeatTicks)
                return 0;
            keyTicks = 0;
            return dir;
        }

        const int KeyRepeatTicks = 8;
        int keyDir, keyTicks;

        // The plane's thrust as a percentage of thrust override, read from the propellers (the thrusters pushing the
        // plane forward) of the cockpit the pilot sits in; -1 when not in a cockpit. The throttle HUD draws it.
        public static int ThrustPercent()
        {
            var c = Cockpit;
            if (c == null)
                return -1;
            var grid = c.CubeGrid as MyCubeGrid;
            if (grid == null)
                return -1;
            var forward = c.WorldMatrix.Forward;
            float level = 0f;
            foreach (var b in grid.GetFatBlocks())
            {
                var t = b as IMyThrust;
                if (t == null || t.Closed || Vector3D.Dot(t.WorldMatrix.Backward, forward) < 0.7)
                    continue;
                float v = t.ThrustOverridePercentage;
                if (!PlaneThrottle.IsHold(v) && v > level)
                    level = v;
            }
            return (int)Math.Round(level * 100f);
        }

        public static bool InputFree()
        {
            var gui = MyAPIGateway.Gui;
            return !gui.ChatEntryVisible && !gui.IsCursorVisible && gui.GetCurrentScreen == MyTerminalPageEnum.None;
        }

        void ReadSettings(IMyShipController c)
        {
            string text = c.CustomData ?? "";
            if (c.EntityId == settingsId && string.Equals(text, settingsText))
                return;
            settingsId = c.EntityId;
            settingsText = text;
            settings = AssistSettings.Default;
            if (text.IndexOf("[" + AssistSettings.Section + "]", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ini.Clear();
                if (ini.TryParse(text) && ini.ContainsSection(AssistSettings.Section))
                    settings = AssistSettings.Build(ini);
                ini.Clear();
            }
            MyKeys key;
            recenterKey = Enum.TryParse(settings.StickRecenterKey, true, out key) ? key : MyKeys.X;
        }

        // A dot at the aim point, where the nose is turning to, and a thin line back to the nose.
        public void Draw()
        {
            if (!Active || !hasAim)
                return;
            var c = Cockpit;
            var camera = MyAPIGateway.Session.Camera;
            if (c == null || camera == null || (MyAPIGateway.Session.Config != null && MyAPIGateway.Session.Config.HudState == 0))
                return;
            MatrixD m = c.WorldMatrix;
            Vector3D origin = c.GetPosition();
            Vector3D nose = origin + m.Forward * MarkerDistance;
            Vector3D marker = origin + aim * MarkerDistance;
            float scale = (float)Vector3D.Distance(camera.WorldMatrix.Translation, marker);

            Vector4 color = offDeg <= settings.StickDeadZone * settings.AimFullRateDeg ? HudDim : HudColor;
            MyTransparentGeometry.AddPointBillboard(Dot, color, marker, scale * 0.005f, 0f, blendType: BlendTypeEnum.PostPP);

            Vector3D span = marker - nose;
            double length = span.Length();
            if (length > 0.5)
            {
                MyTransparentGeometry.AddLineBillboard(Line, color, nose, (Vector3)(span / length), (float)length,
                    scale * 0.0005f, BlendTypeEnum.PostPP);
            }
        }
    }
}
