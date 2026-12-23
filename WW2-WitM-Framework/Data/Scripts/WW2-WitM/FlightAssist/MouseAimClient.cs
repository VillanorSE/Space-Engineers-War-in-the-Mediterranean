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

    // The pilot's side of mouse aim (as War Thunder): the mouse moves an aim point fixed in the world, and its angle off
    // the nose goes to the server as the stick, so the plane turns until the nose reaches the point, then steadies.
    // Runs only while the server says mouse aim is in use. Reads the cockpit's own rotation input, so Alt look-around
    // (which zeroes it) and camera plugins that rework it move the aim the same way they would move the plane.
    public class MouseAimClient
    {
        const double MarkerDistance = 300.0;
        const int HeartbeatTicks = 30;

        public bool Active;
        // W/S/A/D fly the plane (from the server): a keyed axis keeps the aim point on the nose.
        public bool Keys;

        Vector3D aim;
        bool hasAim;
        Vector2 offset;
        Vector2 lastOffset, offsetRate;
        bool hasLastOffset;
        Vector2 sent, sentDamped;
        // Filter on the offset's rate of change for the damping (mouse steps and network jitter).
        const double DampFilterSec = 0.05;
        float sentRoll, sentOffDeg;
        int tick, sendTick;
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
                offset = Vector2.Zero;
                offsetRate = Vector2.Zero;
                hasLastOffset = false;
                sent = new Vector2(9f, 9f);
            }
            Active = on;
        }

        static IMyShipController Cockpit
        {
            get { return MyAPIGateway.Session != null ? MyAPIGateway.Session.ControlledObject as IMyShipController : null; }
        }

        // Returns a stick packet to send, or null.
        public byte[] Update()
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
            tick++;
            MatrixD m = c.WorldMatrix;
            if (!hasAim)
            {
                aim = m.Forward;
                hasAim = true;
            }

            var input = MyAPIGateway.Input;
            float roll = 0f;
            if (InputFree())
            {
                // Keys or gamepad only (MyInputExtensions.GetRoll, + = right), not the cockpit's roll input, which camera
                // plugins add to.
                roll = MathHelper.Clamp(input.GetRoll(), -1f, 1f);
                // Only real mouse movement moves the aim: a rotation input left over from an open screen never piles up.
                if (input.GetMouseXForGamePlay() != 0 || input.GetMouseYForGamePlay() != 0)
                {
                    Vector2 r = c.RotationIndicator;
                    double step = MathHelper.ToRadians(s.AimDegPerMouse * PilotPrefsClient.Current.Sensitivity);
                    // Rotation input X + is nose down (a negative turn about Right), Y + is nose right (negative about Up).
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Right, -r.X * step));
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Up, -r.Y * step));
                    aim = Vector3D.Normalize(aim);
                }
                if (input.IsNewKeyPressed(recenterKey))
                    aim = m.Forward;
            }

            // A held pitch or yaw key (the pilot's choice: W/S pitch; A/D yaw, or Q/E when A/D roll) flies that axis on the
            // server: the aim keeps to the nose in that axis meanwhile.
            if (Keys)
            {
                Vector3 move = c.MoveIndicator;
                var prefs = PilotPrefsClient.Current;
                bool pitchKey = prefs.Ws == PilotPrefs.WsPitch && Math.Abs(move.Z) > 0.1f;
                bool yawKey = prefs.Ad == PilotPrefs.AdYaw ? Math.Abs(move.X) > 0.1f : Math.Abs(roll) > 0.1f;
                if (pitchKey || yawKey)
                {
                    double f = Math.Max(Vector3D.Dot(aim, m.Forward), 1e-3);
                    double down = pitchKey ? 0.0 : Vector3D.Dot(aim, m.Down) / f;
                    double right = yawKey ? 0.0 : Vector3D.Dot(aim, m.Right) / f;
                    aim = Vector3D.Normalize(m.Forward + m.Down * down + m.Right * right);
                }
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

            // The aim's angle off the nose: down and right, in degrees, over the full-rate angle.
            double fwd = Vector3D.Dot(aim, m.Forward);
            double downDeg = MathHelper.ToDegrees(Math.Atan2(Vector3D.Dot(aim, m.Down), fwd));
            double rightDeg = MathHelper.ToDegrees(Math.Atan2(Vector3D.Dot(aim, m.Right), fwd));
            offset = new Vector2((float)(downDeg / s.AimFullRateDeg), (float)(rightDeg / s.AimFullRateDeg));
            // The whole angle off the nose (the stick stops growing at the full-rate angle): the bank fades with it.
            float offDeg = (float)MathHelper.ToDegrees(Math.Acos(MathHelper.Clamp(fwd, -1.0, 1.0)));

            // Damping (owner 2026-12-19, small corrections firm without overshoot): the offset as it will be a moment ahead,
            // from how fast it is closing (filtered), so the turn eases off before the nose reaches the aim. Its own change,
            // not the nose's swing, so a moving target is followed with no extra lag.
            if (hasLastOffset)
            {
                Vector2 rate = (offset - lastOffset) / (float)Plane.Dt;
                offsetRate += (rate - offsetRate) * (float)(1.0 - Math.Exp(-Plane.Dt / DampFilterSec));
            }
            lastOffset = offset;
            hasLastOffset = true;

            Vector2 output = Output(offset, s);
            Vector2 damped = Output(offset + offsetRate * s.AimDampingSec, s);
            if (Vector2.DistanceSquared(output, sent) < 1e-5f && Vector2.DistanceSquared(damped, sentDamped) < 1e-5f
                && Math.Abs(roll - sentRoll) < 0.003f && Math.Abs(offDeg - sentOffDeg) < 0.1f && tick - sendTick < HeartbeatTicks)
                return null;
            sent = output;
            sentDamped = damped;
            sentRoll = roll;
            sentOffDeg = offDeg;
            sendTick = tick;
            var packet = new byte[25];
            packet[0] = 3;
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 1, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 5, 4);
            Array.Copy(BitConverter.GetBytes(roll), 0, packet, 9, 4);
            Array.Copy(BitConverter.GetBytes(offDeg), 0, packet, 13, 4);
            Array.Copy(BitConverter.GetBytes(damped.X), 0, packet, 17, 4);
            Array.Copy(BitConverter.GetBytes(damped.Y), 0, packet, 21, 4);
            return packet;
        }

        // The offset itself, at most 1 long, softened only inside a small round zone around the nose (it fades to zero there,
        // so the nose settles without twitching). Owner 2026-12-19, small corrections sluggish: the zone used to be taken
        // off every offset, so a 1 deg aim turned at a quarter of the rate and the nose stopped 0.75 deg short.
        static Vector2 Output(Vector2 offset, AssistSettings s)
        {
            double len = offset.Length();
            if (len < 1e-9)
                return Vector2.Zero;
            double dz = s.StickDeadZone;
            double scaled = len >= dz ? Math.Min(len, 1.0) : len * len / dz;
            return new Vector2((float)(offset.X / len * scaled), (float)(offset.Y / len * scaled));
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
                if (assist && PilotPrefsClient.Current.Ws == PilotPrefs.WsThrottle)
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

            Vector4 color = offset.Length() <= settings.StickDeadZone ? HudDim : HudColor;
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
