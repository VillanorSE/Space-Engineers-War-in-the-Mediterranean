using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WW2WitM.GearGuard
{
    // Keeps plane landing gear inside its real limits. The plane PB script (Villanor's Plane Control, "[Gear]" in its
    // Storage) treats a gear motor that moves slowly as jammed: it moves the limit to 3 degrees behind where the gear
    // stopped and locks it there. That leaves the gear outside its own limits, and the game switches a rotor's limits
    // off when it is more than 2 degrees outside them, so the gear is free to swing past its stops. In the owner's saves
    // (2026-12-13) 6 of 14 plane scripts had narrowed their gear limits (e.g. 0..100 became 8..100).
    // The script keeps the original limits in its Storage ("<motor id>.Limits=lower;upper", radians); this puts them
    // back whenever they differ. Server only (PB Storage is server only; limits sync to clients).
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class GearGuardSession : MySessionComponentBase
    {
        const string LogPrefix = "WW2-WitM gear guard: ";
        const int ScanTicks = 600;       // look for plane scripts every 10 s
        const int CheckTicks = 30;       // compare the limits twice a second
        const float Tolerance = 0.001f;  // rad

        readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();
        readonly List<IMySlimBlock> blocks = new List<IMySlimBlock>();
        readonly List<IMyProgrammableBlock> scripts = new List<IMyProgrammableBlock>();
        int tick;

        public override void UpdateAfterSimulation()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;
            tick++;
            try
            {
                if (tick % ScanTicks == 1)
                    Scan();
                if (tick % CheckTicks == 0)
                    for (int i = scripts.Count - 1; i >= 0; i--)
                    {
                        var pb = scripts[i];
                        if (pb.Closed || pb.MarkedForClose)
                            scripts.RemoveAtFast(i);
                        else
                            Check(pb);
                    }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole(LogPrefix + "error: " + e);
            }
        }

        void Scan()
        {
            scripts.Clear();
            entities.Clear();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            foreach (var e in entities)
            {
                var grid = (IMyCubeGrid)e;
                if (grid.Physics == null || grid.MarkedForClose)
                    continue;
                blocks.Clear();
                grid.GetBlocks(blocks, b => b.FatBlock is IMyProgrammableBlock);
                foreach (var b in blocks)
                {
                    var pb = (IMyProgrammableBlock)b.FatBlock;
                    string data = pb.StorageData;
                    if (data != null && data.StartsWith("[Gear]") && data.Contains(".Limits="))
                        scripts.Add(pb);
                }
            }
            entities.Clear();
            blocks.Clear();
        }

        void Check(IMyProgrammableBlock pb)
        {
            string data = pb.StorageData;
            if (data == null || !data.StartsWith("[Gear]"))
                return;
            foreach (string raw in data.Split('\n'))
            {
                string line = raw.Trim();
                int dot = line.IndexOf(".Limits=", StringComparison.Ordinal);
                if (dot <= 0)
                    continue;
                long id;
                if (!long.TryParse(line.Substring(0, dot), out id))
                    continue;
                string[] lim = line.Substring(dot + 8).Split(';');
                float lower, upper;
                if (lim.Length != 2 || !TryParse(lim[0], out lower) || !TryParse(lim[1], out upper) || lower > upper)
                    continue;
                var motor = MyAPIGateway.Entities.GetEntityById(id) as IMyMotorStator;
                if (motor == null || motor.Closed || !motor.IsSameConstructAs(pb))
                    continue;
                if (Math.Abs(motor.LowerLimitRad - lower) <= Tolerance && Math.Abs(motor.UpperLimitRad - upper) <= Tolerance)
                    continue;
                string was = Deg(motor.LowerLimitRad) + ".." + Deg(motor.UpperLimitRad);
                // Widen first, so the lower limit never passes the upper one on the way.
                if (lower < motor.LowerLimitRad) motor.LowerLimitRad = lower;
                if (upper > motor.UpperLimitRad) motor.UpperLimitRad = upper;
                motor.LowerLimitRad = lower;
                motor.UpperLimitRad = upper;
                MyLog.Default.WriteLineAndConsole(LogPrefix + motor.CubeGrid.DisplayName + " / " + motor.CustomName
                    + ": limits " + was + " put back to " + Deg(lower) + ".." + Deg(upper) + " deg");
            }
        }

        static bool TryParse(string s, out float v)
        {
            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                || double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d))
            {
                v = (float)d;
                return !float.IsNaN(v) && Math.Abs(v) < 100f;
            }
            v = 0;
            return false;
        }

        static string Deg(float rad)
        {
            return (rad * 180.0 / Math.PI).ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
