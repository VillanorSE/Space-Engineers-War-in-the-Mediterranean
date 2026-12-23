using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace WW2WitM.FlightAssist
{
    // The virtual stick (brought back from before mouse aim, 2026-12-11, as the Settings tab's second mouse choice): the
    // mouse moves an offset that holds until moved back (or the re-center key), and the offset goes to the server as the
    // stick, a turn rate. Reads the cockpit's own rotation input, as mouse aim does, so Rover Camera feeds it the same way.
    public class VirtualStickClient
    {
        const double MarkerDistance = 300.0;
        const int HeartbeatTicks = 30;
        // Mouse travel to a full turn at 100% sensitivity (half as sensitive as first made, owner 2026-12-11).
        public const float StickTravel = 600f;
        public const float DeadZone = 0.05f;
        const float MarkerDeg = 8f;

        public bool Active;
        public bool Keys;

        Vector2D offset;
        Vector2 sent;
        float sentRoll;
        int tick, sendTick;
        long settingsId;
        string settingsText;
        MyKeys recenterKey = MyKeys.X;
        readonly MyIni ini = new MyIni();

        static readonly MyStringId Dot = MyStringId.GetOrCompute("WhiteDot");
        static readonly MyStringId Line = MyStringId.GetOrCompute("Square");
        static readonly Vector4 HudColor = new Color(180, 180, 180, 180).ToVector4();
        static readonly Vector4 HudDim = HudColor * 0.5f;

        public void SetActive(bool on, bool keys = false)
        {
            Keys = on && keys;
            if (on != Active)
            {
                offset = Vector2D.Zero;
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
            tick++;

            var input = MyAPIGateway.Input;
            var prefs = PilotPrefsClient.Current;
            float roll = 0f;
            if (MouseAimClient.InputFree())
            {
                // Keys or gamepad only, as mouse aim (Rover Camera adds roll to the cockpit's input on mouse moves).
                roll = MathHelper.Clamp(input.GetRoll(), -1f, 1f);
                if (input.GetMouseXForGamePlay() != 0 || input.GetMouseYForGamePlay() != 0)
                {
                    Vector2 r = c.RotationIndicator;
                    offset += new Vector2D(r.X, r.Y) * prefs.Sensitivity / StickTravel;
                }
                if (input.IsNewKeyPressed(recenterKey))
                    offset = Vector2D.Zero;
            }
            // A key flying an axis centres the stick in that axis, so letting go does not carry on the old turn.
            if (Keys)
            {
                Vector3 move = c.MoveIndicator;
                if (prefs.Ws == PilotPrefs.WsPitch && Math.Abs(move.Z) > 0.1f)
                    offset.X = 0;
                if (prefs.Ad == PilotPrefs.AdYaw ? Math.Abs(move.X) > 0.1f : Math.Abs(roll) > 0.1f)
                    offset.Y = 0;
            }
            double len = offset.Length();
            if (len > 1.0)
                offset /= len;

            Vector2 output = Output();
            if (Vector2.DistanceSquared(output, sent) < 1e-5f && Math.Abs(roll - sentRoll) < 0.003f && tick - sendTick < HeartbeatTicks)
                return null;
            sent = output;
            sentRoll = roll;
            sendTick = tick;
            // The mouse aim packet's layout; the server reads only the stick and roll in this mode.
            var packet = new byte[25];
            packet[0] = 3;
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 1, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 5, 4);
            Array.Copy(BitConverter.GetBytes(roll), 0, packet, 9, 4);
            Array.Copy(BitConverter.GetBytes(0f), 0, packet, 13, 4);
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 17, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 21, 4);
            return packet;
        }

        // The offset past a round dead zone, rescaled so the edge of the dead zone is zero.
        Vector2 Output()
        {
            double len = offset.Length();
            if (len <= DeadZone || len < 1e-9)
                return Vector2.Zero;
            double scaled = (len - DeadZone) / (1.0 - DeadZone);
            return new Vector2((float)(offset.X / len * scaled), (float)(offset.Y / len * scaled));
        }

        void ReadSettings(IMyShipController c)
        {
            string text = c.CustomData ?? "";
            if (c.EntityId == settingsId && string.Equals(text, settingsText))
                return;
            settingsId = c.EntityId;
            settingsText = text;
            var settings = AssistSettings.Default;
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

        // A dot where the stick points (up to 8 degrees off the nose) and a thin line back to the nose.
        public void Draw()
        {
            if (!Active)
                return;
            var c = Cockpit;
            var camera = MyAPIGateway.Session.Camera;
            if (c == null || camera == null || (MyAPIGateway.Session.Config != null && MyAPIGateway.Session.Config.HudState == 0))
                return;
            MatrixD m = c.WorldMatrix;
            // Pitch + is nose down, so the marker sits below the nose; yaw + is right.
            Vector3D dir = Vector3D.Normalize(m.Forward
                + m.Down * Math.Tan(MathHelper.ToRadians(offset.X * MarkerDeg))
                + m.Right * Math.Tan(MathHelper.ToRadians(offset.Y * MarkerDeg)));
            Vector3D origin = c.GetPosition();
            Vector3D nose = origin + m.Forward * MarkerDistance;
            Vector3D marker = origin + dir * MarkerDistance;
            float scale = (float)Vector3D.Distance(camera.WorldMatrix.Translation, marker);

            Vector4 color = offset.Length() <= DeadZone ? HudDim : HudColor;
            MyTransparentGeometry.AddPointBillboard(Dot, color, marker, scale * 0.005f, 0f, blendType: BlendTypeEnum.PostPP);
            Vector3D span = marker - nose;
            double length = span.Length();
            if (length > 0.5)
                MyTransparentGeometry.AddLineBillboard(Line, color, nose, (Vector3)(span / length), (float)length, scale * 0.0005f, BlendTypeEnum.PostPP);
        }
    }
}
