using System;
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
        Vector2 sent;
        float sentRoll, sentOffDeg;
        int tick, sendTick;
        AssistSettings settings = AssistSettings.Default;
        long settingsId;
        string settingsText;
        MyKeys recenterKey = MyKeys.X;
        readonly MyIni ini = new MyIni();
        int wheelLeft;
        IMyHudNotification throttleNote;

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
                    double step = MathHelper.ToRadians(s.AimDegPerMouse);
                    // Rotation input X + is nose down (a negative turn about Right), Y + is nose right (negative about Up).
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Right, -r.X * step));
                    aim = Vector3D.TransformNormal(aim, MatrixD.CreateFromAxisAngle(m.Up, -r.Y * step));
                    aim = Vector3D.Normalize(aim);
                }
                if (input.IsNewKeyPressed(recenterKey))
                    aim = m.Forward;
            }

            // A held W/S (A/D) flies pitch (yaw) on the server: the aim keeps to the nose in that axis meanwhile.
            if (Keys)
            {
                Vector3 move = c.MoveIndicator;
                bool pitchKey = Math.Abs(move.Z) > 0.1f, yawKey = Math.Abs(move.X) > 0.1f;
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

            Vector2 output = Output(s);
            if (Vector2.DistanceSquared(output, sent) < 1e-5f && Math.Abs(roll - sentRoll) < 0.003f
                && Math.Abs(offDeg - sentOffDeg) < 0.1f && tick - sendTick < HeartbeatTicks)
                return null;
            sent = output;
            sentRoll = roll;
            sentOffDeg = offDeg;
            sendTick = tick;
            var packet = new byte[17];
            packet[0] = 3;
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 1, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 5, 4);
            Array.Copy(BitConverter.GetBytes(roll), 0, packet, 9, 4);
            Array.Copy(BitConverter.GetBytes(offDeg), 0, packet, 13, 4);
            return packet;
        }

        // The offset past a round dead zone, rescaled so the edge of the dead zone is zero, at most 1 long.
        Vector2 Output(AssistSettings s)
        {
            double len = offset.Length();
            if (len <= s.StickDeadZone || len < 1e-9)
                return Vector2.Zero;
            double scaled = Math.Min((len - s.StickDeadZone) / Math.Max(1.0 - s.StickDeadZone, 1e-3), 1.0);
            return new Vector2((float)(offset.X / len * scaled), (float)(offset.Y / len * scaled));
        }

        // Scroll wheel notches for the throttle (+ = wheel up), while flying a cockpit and not zooming: Alt (look around)
        // + wheel zooms the third-person camera, and a camera block's view zooms on the wheel alone.
        public int ReadWheel()
        {
            var input = MyAPIGateway.Input;
            int delta = input.DeltaMouseScrollWheelValue();
            var c = Cockpit;
            if (c == null || !InputFree() || input.IsAnyAltKeyPressed() || input.IsGameControlPressed(LookAround)
                || MyAPIGateway.Session.CameraController is IMyCameraBlock)
            {
                wheelLeft = 0;
                return 0;
            }
            if (delta == 0)
                return 0;
            wheelLeft += delta;
            int notches = wheelLeft / WheelNotch;
            wheelLeft -= notches * WheelNotch;
            return Math.Max(-10, Math.Min(10, notches));
        }

        public void ShowThrottle(int percent)
        {
            string text = "Throttle " + percent + "%";
            if (throttleNote == null)
                throttleNote = MyAPIGateway.Utilities.CreateNotification(text, 1500, MyFontEnum.White);
            throttleNote.Hide();
            throttleNote.Text = text;
            throttleNote.AliveTime = 1500;
            throttleNote.Show();
        }

        static bool InputFree()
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
