using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace WW2WitM.FlightAssist
{
    // The pilot's side of mouse aim (as War Thunder): the mouse moves an aim point fixed in the world, and its angle off
    // the reference line goes to the server as the stick, so the plane turns until the reference reaches the point, then
    // steadies. The reference is WeaponCore's dot when WeaponCore is loaded (owner 2026-12-12), else the screen centre.
    // Runs only while the server says mouse aim is in use. Reads the cockpit's own rotation input, so Alt look-around
    // (which zeroes it) and camera plugins that rework it move the aim the same way they would move the plane.
    public class MouseAimClient
    {
        const double MarkerDistance = 300.0;
        const int HeartbeatTicks = 30;
        const double ReferenceMaxCameraDistance = 300.0;
        // WeaponCore's API channel: it answers "ApiEndpointRequest" with its method table, and sends an empty one on unload.
        const long WeaponCoreApiChannel = 67549756549;
        // WeaponCore's third-person dot (TargetUiFields _3RdPersonPos, TargetUiSelect InitPointerOffset): screen offset 0.5
        // up, times 0.075 x tan(half the zoomed FOV), at 0.1 in front of the camera. Ctrl + wheel moves WeaponCore's own dot
        // and is not readable; first person, camera blocks and turrets use the centre.
        const double WeaponCoreDotY = 0.5, WeaponCoreDotScale = 0.075, WeaponCoreDotDepth = 0.1;

        public bool Active;
        public static bool WeaponCoreLoaded;

        Vector3D aim;
        bool hasAim;
        Vector3D referenceLocal = Vector3D.Forward;
        Vector2 offset;
        Vector2 sent;
        float sentRoll;
        int tick, sendTick;
        bool apiRegistered;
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

        public void Load()
        {
            MyAPIGateway.Utilities.RegisterMessageHandler(WeaponCoreApiChannel, OnWeaponCoreApi);
            apiRegistered = true;
            MyAPIGateway.Utilities.SendModMessage(WeaponCoreApiChannel, "ApiEndpointRequest");
        }

        public void Unload()
        {
            if (apiRegistered)
                MyAPIGateway.Utilities.UnregisterMessageHandler(WeaponCoreApiChannel, OnWeaponCoreApi);
            apiRegistered = false;
            WeaponCoreLoaded = false;
        }

        // Our own request comes back here too (a string); only WeaponCore's method table counts.
        static void OnWeaponCoreApi(object message)
        {
            var methods = message as IReadOnlyDictionary<string, Delegate>;
            if (methods != null)
                WeaponCoreLoaded = methods.Count > 0;
        }

        public void SetActive(bool on)
        {
            if (on != Active)
            {
                hasAim = false;
                referenceLocal = Vector3D.Forward;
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
            var input = MyAPIGateway.Input;
            UpdateReference(m, !input.IsAnyAltKeyPressed());
            Vector3D reference = Vector3D.TransformNormal(referenceLocal, m);
            if (!hasAim)
            {
                aim = reference;
                hasAim = true;
            }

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
                    aim = reference;
            }

            // Keep the aim within the max angle of the reference: it rides along at the edge when the plane lags behind.
            double maxRad = MathHelper.ToRadians(s.AimMaxDeg);
            double cos = Vector3D.Dot(aim, reference);
            if (cos < Math.Cos(maxRad))
            {
                Vector3D side = aim - reference * cos;
                side = side.LengthSquared() > 1e-12 ? Vector3D.Normalize(side) : m.Up;
                aim = reference * Math.Cos(maxRad) + side * Math.Sin(maxRad);
            }

            // The aim's angle off the reference, down and right in the plane's axes, over the full-rate angle.
            double downDeg = DownDeg(aim, m) - DownDeg(reference, m);
            double rightDeg = RightDeg(aim, m) - RightDeg(reference, m);
            offset = new Vector2((float)(downDeg / s.AimFullRateDeg), (float)(rightDeg / s.AimFullRateDeg));

            Vector2 output = Output(s);
            if (Vector2.DistanceSquared(output, sent) < 1e-5f && Math.Abs(roll - sentRoll) < 0.003f && tick - sendTick < HeartbeatTicks)
                return null;
            sent = output;
            sentRoll = roll;
            sendTick = tick;
            var packet = new byte[13];
            packet[0] = 3;
            Array.Copy(BitConverter.GetBytes(output.X), 0, packet, 1, 4);
            Array.Copy(BitConverter.GetBytes(output.Y), 0, packet, 5, 4);
            Array.Copy(BitConverter.GetBytes(roll), 0, packet, 9, 4);
            return packet;
        }

        static double DownDeg(Vector3D v, MatrixD m)
        {
            return MathHelper.ToDegrees(Math.Atan2(Vector3D.Dot(v, m.Down), Vector3D.Dot(v, m.Forward)));
        }

        static double RightDeg(Vector3D v, MatrixD m)
        {
            return MathHelper.ToDegrees(Math.Atan2(Vector3D.Dot(v, m.Right), Vector3D.Dot(v, m.Forward)));
        }

        // The reference line from the camera: through WeaponCore's dot, or the screen centre without WeaponCore. Kept in
        // the plane's axes, and not updated while Alt looks around or the camera is away from the plane.
        void UpdateReference(MatrixD m, bool measure)
        {
            var camera = MyAPIGateway.Session.Camera;
            if (!measure || camera == null)
                return;
            MatrixD cm = camera.WorldMatrix;
            if (Vector3D.DistanceSquared(cm.Translation, m.Translation) > ReferenceMaxCameraDistance * ReferenceMaxCameraDistance)
                return;
            Vector3D dir = cm.Forward;
            var cameraController = MyAPIGateway.Session.CameraController;
            bool firstPerson = cameraController != null && cameraController.IsInFirstPersonView;
            if (WeaponCoreLoaded && !firstPerson)
            {
                double up = WeaponCoreDotY * WeaponCoreDotScale * Math.Tan(camera.FovWithZoom * 0.5);
                dir = Vector3D.Normalize(cm.Forward * WeaponCoreDotDepth + cm.Up * up);
            }
            if (Vector3D.Dot(dir, m.Forward) < 0.5)
                return;
            referenceLocal = Vector3D.TransformNormal(dir, MatrixD.Transpose(m));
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

        // A dot at the aim point and a thin line back to the reference, both seen from the camera: with WeaponCore the line
        // starts on WeaponCore's dot.
        public void Draw()
        {
            if (!Active || !hasAim)
                return;
            var c = Cockpit;
            var camera = MyAPIGateway.Session.Camera;
            if (c == null || camera == null || (MyAPIGateway.Session.Config != null && MyAPIGateway.Session.Config.HudState == 0))
                return;
            MatrixD m = c.WorldMatrix;
            Vector3D eye = camera.WorldMatrix.Translation;
            Vector3D start = eye + Vector3D.TransformNormal(referenceLocal, m) * MarkerDistance;
            Vector3D marker = eye + aim * MarkerDistance;
            float scale = (float)MarkerDistance;

            Vector4 color = offset.Length() <= settings.StickDeadZone ? HudDim : HudColor;
            MyTransparentGeometry.AddPointBillboard(Dot, color, marker, scale * 0.005f, 0f, blendType: BlendTypeEnum.PostPP);

            Vector3D span = marker - start;
            double length = span.Length();
            if (length > 0.5)
            {
                MyTransparentGeometry.AddLineBillboard(Line, color, start, (Vector3)(span / length), (float)length,
                    scale * 0.0005f, BlendTypeEnum.PostPP);
            }
        }
    }
}
