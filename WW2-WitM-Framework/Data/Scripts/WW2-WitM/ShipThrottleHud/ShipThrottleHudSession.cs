using System.Text;
using Draygo.API;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;
using IngameSurfaceProvider = Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace WW2WitM.ShipThrottleHud
{
    // The throttle on the HUD and the W/S taps for a player at a ship's helm, client only. Ships with Ship Control script
    // 2.0 or later are run by the Framework (ShipControl/ShipControlSession): taps and text go through it. The rest of this
    // is for ships that still carry a 1.x script, which does the throttle and turning itself:
    // - the script writes its throttle to the PB's own screen (first line "THROTTLE"); this copies it to the HUD of a
    //   player seated at a helm on that grid, with Text HUD API (nothing shows without it);
    // - throttle taps: a PB cannot tell when chat or a menu is open, so W/S are read here instead and sent as
    //   pb.Run("key_up"/"key_down"), which a client forwards to the server like a toolbar Run. "keys_mod" tells the
    //   script to stop reading W/S from the helm itself.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ShipThrottleHudSession : MySessionComponentBase
    {
        const string Marker = "THROTTLE";
        static readonly Vector2D Origin = new Vector2D(-0.62, -0.40); // top left of the text, screen -1..1
        const double Scale = 0.8;
        const string DockingAlone = "DOCKING\nMouse turns slowly";

        HudAPIv2 hud;
        HudAPIv2.HUDMessage msg;
        readonly StringBuilder text = new StringBuilder();
        string lastText;
        IMyShipController seat;
        IngameTextSurface source;
        IMyProgrammableBlock sourcePb;
        int tick;
        bool dockSent, seated;

        public override void LoadData()
        {
            if (MyAPIGateway.Utilities.IsDedicated) return;
            hud = new HudAPIv2(OnHudReady);
        }

        void OnHudReady()
        {
            msg = new HudAPIv2.HUDMessage(text, Origin, Scale: Scale, Font: "monospace");
            msg.Visible = false;
        }

        public override void UpdateAfterSimulation()
        {
            if (MyAPIGateway.Utilities.IsDedicated || MyAPIGateway.Session == null) return;
            tick++;

            var c = MyAPIGateway.Session.ControlledObject as IMyShipController;
            if (c == null || !c.CanControlShip)
            {
                if (seated) ShipControl.ShipControlSession.LeftSeat();
                seated = false;
                seat = null;
                Hide();
                return;
            }
            seated = true;

            // A plane shows its thrust (percent of thrust override) in the same place and style as the ship throttle.
            int plane = FlightAssist.PlaneThrottleReadout.Percent;
            if (plane >= 0)
            {
                seat = null;
                sourcePb = null;
                source = null;
                if (msg == null || tick % 10 != 0) return;
                string pt = "THROTTLE\n\nThrust " + plane + "%";
                if (pt != lastText) { lastText = pt; text.Clear().Append(pt); }
                msg.Visible = true;
                return;
            }

            // A ship the Framework runs itself.
            string helm = ShipControl.ShipControlSession.HudFor(c.CubeGrid);
            if (helm != null)
            {
                seat = null;
                sourcePb = null;
                source = null;
                dockSent = false;
                if (FlightAssist.PilotPrefsClient.Current.ShipWs && InputAllowed())
                {
                    if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.FORWARD)) ShipControl.ShipControlSession.Tap(1);
                    else if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.BACKWARD)) ShipControl.ShipControlSession.Tap(-1);
                }
                if (msg == null || tick % 10 != 0) return;
                if (helm != lastText) { lastText = helm; text.Clear().Append(helm); }
                msg.Visible = true;
                return;
            }

            // Find the Ship Control PB on the helm's grid when the seat changes, or retry every 2 s.
            if (c != seat || (sourcePb == null && tick % 120 == 0))
            {
                seat = c;
                FindSource(c.CubeGrid);
            }
            bool docking = ShipHandling.ShipHandlingSession.Docking(c.CubeGrid.EntityId);
            if (sourcePb == null)
            {
                // A ship without the script has no throttle to show, only docking mode.
                if (!docking || msg == null) { Hide(); return; }
                if (lastText != DockingAlone) { lastText = DockingAlone; text.Clear().Append(DockingAlone); }
                msg.Visible = true;
                return;
            }
            if (sourcePb.Closed || !sourcePb.IsWorking) { sourcePb = null; source = null; Hide(); return; }

            if (tick % 120 == 0) sourcePb.Run("keys_mod"); // again after a recompile, which resets the script

            // Owner 2026-12-22: A/D turning off in the player's Settings tab. The script's docking mode is that: A/D left to the
            // side thrusters, no turning. Sent when the choice changes and every 2 s while off (a recompile resets the script);
            // back on, "dock_off" once. A toolbar dock toggle is left alone while the choice stays on.
            bool turnOff = !FlightAssist.PilotPrefsClient.Current.ShipAd;
            if (turnOff && (!dockSent || tick % 120 == 0)) { sourcePb.Run("dock_on"); dockSent = true; }
            else if (!turnOff && dockSent) { sourcePb.Run("dock_off"); dockSent = false; }

            // Throttle taps, every tick so none are missed. With W/S off the game's own W/S thrust applies (the script still ignores W/S).
            if (FlightAssist.PilotPrefsClient.Current.ShipWs && InputAllowed())
            {
                if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.FORWARD)) sourcePb.Run("key_up");
                else if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.BACKWARD)) sourcePb.Run("key_down");
            }

            if (msg == null || tick % 10 != 0) return;
            string t = source.GetText();
            if (!t.StartsWith(Marker)) { sourcePb = null; source = null; Hide(); return; }
            // An old script can only leave A/D to the side thrusters by docking mode; the player chose A/D off, not docking.
            if (dockSent) t = t.Replace("DOCKING: A/D strafe only", "A/D TURNING OFF");
            if (docking && !t.Contains("DOCKING")) t += "\n" + DockingAlone;
            if (t != lastText) { lastText = t; text.Clear().Append(t); }
            msg.Visible = true;
        }

        static bool InputAllowed()
        {
            return !MyAPIGateway.Gui.ChatEntryVisible && !MyAPIGateway.Gui.IsCursorVisible
                && MyAPIGateway.Gui.GetCurrentScreen == MyTerminalPageEnum.None
                && !MyAPIGateway.Session.IsCameraUserControlledSpectator;
        }

        void FindSource(IMyCubeGrid grid)
        {
            source = null;
            sourcePb = null;
            var g = grid as MyCubeGrid;
            if (g == null) return;
            foreach (var b in g.GetFatBlocks())
            {
                var pb = b as IMyProgrammableBlock;
                if (pb == null || !pb.IsWorking) continue;
                var surface = ((IngameSurfaceProvider)pb).GetSurface(0);
                if (surface == null || !surface.GetText().StartsWith(Marker)) continue;
                source = surface;
                sourcePb = pb;
                pb.Run("keys_mod");
                return;
            }
        }

        void Hide()
        {
            if (msg != null && msg.Visible) msg.Visible = false;
        }

        protected override void UnloadData()
        {
            if (hud != null) hud.Unload();
            hud = null;
            msg = null;
        }
    }
}
