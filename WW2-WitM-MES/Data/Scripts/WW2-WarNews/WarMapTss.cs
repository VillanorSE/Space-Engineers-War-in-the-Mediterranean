using System;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // "War Map" LCD script (#94). Only the app is here, so that this mod alone registers it and placed screens keep their setting;
    // the Framework draws it and has its textures (WarMenu/MapLcd.cs there, through MenuLink.cs).
    [MyTextSurfaceScript("WW2WitM_Map", "War Map")]
    public class WarMapTss : MyTSSCommon
    {
        private readonly IMyTerminalBlock terminalBlock;

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update100; } }

        public WarMapTss(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size)
        {
            terminalBlock = (IMyTerminalBlock)block;
            terminalBlock.OnMarkForClose += BlockMarkedForClose;
        }

        public override void Dispose()
        {
            base.Dispose();
            terminalBlock.OnMarkForClose -= BlockMarkedForClose;
        }

        private void BlockMarkedForClose(IMyEntity ent)
        {
            Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();
                if (MyAPIGateway.Utilities.IsDedicated)
                    return;
                if (MenuLink.DrawMap != null)
                {
                    MenuLink.DrawMap(Surface, Block);
                    return;
                }
                using (var frame = Surface.DrawFrame())
                {
                    var text = MySprite.CreateText("The map needs the newest\nWW2-WitM-Framework mod.", "White", Color.White, 0.8f, TextAlignment.CENTER);
                    text.Position = Surface.TextureSize * 0.5f;
                    frame.Add(text);
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Map LCD: " + e);
            }
        }
    }
}
