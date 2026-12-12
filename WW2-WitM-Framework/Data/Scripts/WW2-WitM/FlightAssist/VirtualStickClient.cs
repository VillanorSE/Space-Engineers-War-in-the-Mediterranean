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
    // The pilot's side of the virtual stick: the mouse moves an offset that holds until moved back (or the re-center
    // key), and the offset goes to the server as the stick. Runs only while the server says the stick is in use.
    // Reads the cockpit's own rotation input, so Alt look-around (which zeroes it) and camera plugins that rework it
    // feed the stick the same way they would feed the plane.
    public class VirtualStickClient
    {
        const double MarkerDistance = 300.0;
        const int HeartbeatTicks = 30;

        public bool Active;

        Vector2D offset;
        Vector2 sent;
        int tick, sendTick;
        AssistSettings settings = AssistSettings.Default;
        long settingsId;
        string settingsText;
        MyKeys recenterKey = MyKeys.X;
        readonly MyIni ini = new MyIni();

        static readonly MyStringId Dot = MyStringId.GetOrCompute("WhiteDot");
        static readonly MyStringId Line = MyStringId.GetOrCompute("Square");
        // The vanilla HUD's grey (MyHudConstants.HUD_COLOR, as GPS markers); half as strong inside the dead zone.
        static readonly Vector4 HudColor = new Color(180, 180, 180, 180).ToVector4();
        static readonly Vector4 HudDim = HudColor * 0.5f;

        public void SetActive(bool on)
        {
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
            var s = settings;
            tick++;

            var input = MyAPIGateway.Input;
            if (InputFree())
            {
                // Only real mouse movement adds: a rotation input left over from an open screen never piles up.
                if (input.GetMouseXForGamePlay() != 0 || input.GetMouseYForGamePlay() != 0)
                {
                    Vector2 r = c.RotationIndicator;
                    offset += new Vector2D(r.X, r.Y) / s.StickTravel;
                }
                if (input.IsNewKeyPressed(recenterKey))
                    offset = Vector2D.Zero;
            }
            if (s.StickReturn > 0f)
                offset *= Math.Max(0.0, 1.0 - s.StickReturn * Plane.Dt);
            double len = offset.Length();
            if (len > 1.0)
                offset /= len;

            Vector2 output = Output(s);
            if (Vector2.DistanceSquared(output, sent) < 1e-5f && tick - sendTick < HeartbeatTicks)
                return null;
            sent = output;
            sendTick = tick;
            var packet = new byte[9];
            packet[0] = 3;
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 1, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 5, 4);
            return packet;
        }

        // The offset past a round dead zone, rescaled so the edge of the dead zone is zero.
        Vector2 Output(AssistSettings s)
        {
            double len = offset.Length();
            if (len <= s.StickDeadZone || len < 1e-9)
                return Vector2.Zero;
            double scaled = (len - s.StickDeadZone) / Math.Max(1.0 - s.StickDeadZone, 1e-3);
            return new Vector2((float)(offset.X / len * scaled), (float)(offset.Y / len * scaled));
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

        // A dot where the stick points (up to the marker angle off the nose) and a thin line back to the nose.
        public void Draw()
        {
            if (!Active)
                return;
            var c = Cockpit;
            var camera = MyAPIGateway.Session.Camera;
            if (c == null || camera == null || (MyAPIGateway.Session.Config != null && MyAPIGateway.Session.Config.HudState == 0))
                return;
            var s = settings;
            MatrixD m = c.WorldMatrix;
            double deg = s.StickMarkerDeg;
            // Pitch + is nose down, so the marker sits below the nose; yaw + is right.
            Vector3D dir = Vector3D.Normalize(m.Forward
                + m.Down * Math.Tan(MathHelper.ToRadians(offset.X * deg))
                + m.Right * Math.Tan(MathHelper.ToRadians(offset.Y * deg)));
            Vector3D origin = c.GetPosition();
            Vector3D nose = origin + m.Forward * MarkerDistance;
            Vector3D marker = origin + dir * MarkerDistance;
            Vector3D eye = camera.WorldMatrix.Translation;
            float scale = (float)Vector3D.Distance(eye, marker);

            bool inDeadZone = offset.Length() <= s.StickDeadZone;
            Vector4 color = inDeadZone ? HudDim : HudColor;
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
