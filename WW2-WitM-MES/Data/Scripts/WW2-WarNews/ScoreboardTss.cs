using System;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarNewsSystem
{
    // "Campaign Scoreboard" LCD script: the two sides' totals, then the player factions ranked, as many as fit.
    [MyTextSurfaceScript("WW2WitM_Scoreboard", "Campaign Scoreboard")]
    public class ScoreboardTss : MyTSSCommon
    {
        private const string Font = "White";
        private const float TitleScale = 0.9f;
        private const float TextScale = 0.8f;
        private const float Margin = 12f;

        private readonly IMyTerminalBlock terminalBlock;
        private readonly StringBuilder measure = new StringBuilder();

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update100; } }

        public ScoreboardTss(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size)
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
                Draw();
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Scoreboard LCD: " + e);
            }
        }

        private void Draw()
        {
            var screen = Surface.SurfaceSize;
            var corner = (Surface.TextureSize - screen) * 0.5f;
            var fg = Surface.ScriptForegroundColor;
            float y = Margin;
            using (var frame = Surface.DrawFrame())
            {
                Text(frame, "CAMPAIGN SCOREBOARD", corner + new Vector2(Margin, y), fg, TitleScale, TextAlignment.LEFT);
                y += Height(TitleScale) * 1.3f;
                foreach (var side in new[] { "Gray", "Green" })
                    Row(frame, WarNewsText.Nation(side), side == "Gray" ? Scoreboard.State.Gray : Scoreboard.State.Green, WarNewsTss.FactionColor(side, fg), corner, screen.X, ref y);
                y += Height(TextScale) * 0.5f;
                var rows = Scoreboard.Ranked(Scoreboard.State.Factions);
                if (rows.Count == 0)
                    Text(frame, "No player faction has points yet.", corner + new Vector2(Margin, y), fg * 0.6f, TextScale, TextAlignment.LEFT);
                for (int i = 0; i < rows.Count && y + Height(TextScale) <= screen.Y - Margin; i++)
                    Row(frame, (i + 1) + ". " + rows[i].Name, rows[i].Total, fg, corner, screen.X, ref y);
            }
        }

        private void Row(MySpriteDrawFrame frame, string name, int points, Color color, Vector2 corner, float width, ref float y)
        {
            Text(frame, name, corner + new Vector2(Margin, y), color, TextScale, TextAlignment.LEFT);
            Text(frame, points.ToString(), corner + new Vector2(width - Margin, y), color, TextScale, TextAlignment.RIGHT);
            y += Height(TextScale);
        }

        private static void Text(MySpriteDrawFrame frame, string text, Vector2 position, Color color, float scale, TextAlignment align)
        {
            var sprite = MySprite.CreateText(text, Font, color, scale, align);
            sprite.Position = position;
            frame.Add(sprite);
        }

        private float Height(float scale)
        {
            measure.Clear().Append("Ag");
            return Surface.MeasureStringInPixels(measure, Font, scale).Y;
        }
    }
}
