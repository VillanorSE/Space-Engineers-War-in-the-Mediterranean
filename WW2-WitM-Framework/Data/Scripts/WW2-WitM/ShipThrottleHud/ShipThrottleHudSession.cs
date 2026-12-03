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
    // Helm support for Villanor's Ship Control PB script (se-mod-production tools/pb/witm-ship-control.cs), client only:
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

        HudAPIv2 hud;
        HudAPIv2.HUDMessage msg;
        readonly StringBuilder text = new StringBuilder();
        string lastText;
        IMyShipController seat;
        IngameTextSurface source;
        IMyProgrammableBlock sourcePb;
        int tick;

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
            if (c == null || !c.CanControlShip) { seat = null; Hide(); return; }

            // Find the Ship Control PB on the helm's grid when the seat changes, or retry every 2 s.
            if (c != seat || (sourcePb == null && tick % 120 == 0))
            {
                seat = c;
                FindSource(c.CubeGrid);
            }
            if (sourcePb == null) { Hide(); return; }
            if (sourcePb.Closed || !sourcePb.IsWorking) { sourcePb = null; source = null; Hide(); return; }

            if (tick % 120 == 0) sourcePb.Run("keys_mod"); // again after a recompile, which resets the script

            // Throttle taps, every tick so none are missed.
            if (InputAllowed())
            {
                if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.FORWARD)) sourcePb.Run("key_up");
                else if (MyAPIGateway.Input.IsNewGameControlPressed(MyControlsSpace.BACKWARD)) sourcePb.Run("key_down");
            }

            if (msg == null || tick % 10 != 0) return;
            string t = source.GetText();
            if (!t.StartsWith(Marker)) { sourcePb = null; source = null; Hide(); return; }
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
