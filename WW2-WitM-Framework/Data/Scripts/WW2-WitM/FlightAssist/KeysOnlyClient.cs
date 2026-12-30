using System;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Interfaces;
using VRage.Input;
using VRageMath;

namespace WW2WitM.FlightAssist
{
    // Keyboard-only flight, the pilot's side (owner 2026-12-29): the mouse turns the view, as with Alt held, and only the
    // roll keys go to the server (W/S and A/D reach it as the cockpit's own move input; mouse aim and the stick are off).
    public class KeysOnlyClient
    {
        public bool Active;
        byte number;
        float sentRoll;
        readonly SendPacer pacer = new SendPacer();

        // Returns a virtual stick packet with a centred stick, or null; local as in MouseAimClient.
        public byte[] Update(bool local)
        {
            if (!Active)
                return null;
            var c = MyAPIGateway.Session != null ? MyAPIGateway.Session.ControlledObject as IMyShipController : null;
            if (c == null)
            {
                Active = false;
                return null;
            }
            float roll = 0f;
            if (MouseAimClient.InputFree())
            {
                roll = MathHelper.Clamp(MyAPIGateway.Input.GetRoll(), -1f, 1f);
                LookAround(c);
            }
            if (!pacer.Due(Math.Abs(roll - sentRoll) > 0.003f) && !local)
                return null;
            sentRoll = roll;
            var packet = new byte[VirtualStickClient.PacketLength];
            packet[0] = VirtualStickClient.PacketStick;
            packet[1] = ++number;
            Array.Copy(BitConverter.GetBytes(roll), 0, packet, 10, 4);
            return packet;
        }

        // Only in the cockpit's own view (a camera block's view is left to the game and Camera Panning). Takes the cockpit's
        // rotation input: empty while Alt is held (the game is already looking around) and after Rover Camera has taken the
        // mouse for its camera, so the view never turns twice.
        static void LookAround(IMyShipController c)
        {
            var view = c as IMyCameraController;
            if (view == null || !ReferenceEquals(MyAPIGateway.Session.CameraController, view))
                return;
            Vector2 turn = c.RotationIndicator;
            if (turn != Vector2.Zero)
                view.Rotate(turn, 0f);
        }
    }
}
