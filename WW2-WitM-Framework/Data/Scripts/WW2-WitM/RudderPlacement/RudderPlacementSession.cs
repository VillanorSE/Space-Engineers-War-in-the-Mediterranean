using System.Collections.Generic;
using System.Text;
using Jakaria.API;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace WW2WitM.RudderPlacement
{
    // Ship rudders only work where a rudder belongs (GAMEPLAY_DECISION, owner 2026-11-21): in the rear part of the hull
    // (measured along the ship's helm), in the water, and with open water behind or below them, so a rudder cannot be
    // buried inside the hull for its turning force (a rudder is a gyro to SE; the Ship Control PB drives it).
    // A rudder that fails is switched off and says why in its terminal info; it is switched on again once it passes,
    // unless the player switched it off. The check runs on every machine (for the terminal text); only the server
    // switches blocks. Grids without a helm are left alone.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class RudderPlacementSession : MySessionComponentBase
    {
        static readonly HashSet<string> RudderSubtypes = new HashSet<string> { "TTRudder1shiprudder" };
        const double SternFraction = 0.25; // rudder's aft end within the rear 25% of the hull length (owner 2026-12-01)
        const int CheckTicks = 300;        // 5 s
        const string Rule = "Rudders work in the rear 25% of the hull, in the water, with open water behind or below.";

        class Rudder
        {
            public IMyTerminalBlock Block;
            public string Problem;          // null = placement OK
            public bool SwitchedOffByUs;
        }

        class Ship
        {
            public IMyCubeGrid Grid;
            public bool Dirty = true;
            public IMyShipController Helm;
            public readonly List<Rudder> Rudders = new List<Rudder>();
        }

        readonly Dictionary<long, Ship> ships = new Dictionary<long, Ship>();
        readonly Dictionary<long, Rudder> byBlock = new Dictionary<long, Rudder>();
        readonly List<Ship> work = new List<Ship>();
        readonly List<Rudder> keep = new List<Rudder>();
        readonly List<IMySlimBlock> slims = new List<IMySlimBlock>();
        bool isServer;
        int tick;

        public override void BeforeStart()
        {
            isServer = MyAPIGateway.Session.IsServer;
            MyAPIGateway.Entities.GetEntities(null, e => { Track(e); return false; });
            MyAPIGateway.Entities.OnEntityAdd += Track;
        }

        void Track(IMyEntity e)
        {
            var grid = e as IMyCubeGrid;
            if (grid == null || grid.GridSizeEnum != MyCubeSize.Large || ships.ContainsKey(grid.EntityId)) return;
            var ship = new Ship { Grid = grid };
            ships[grid.EntityId] = ship;
            grid.OnBlockAdded += b => BlockChanged(ship, b);
            grid.OnBlockRemoved += b => BlockChanged(ship, b);
            grid.OnClose += g => Untrack(ship);
        }

        static void BlockChanged(Ship ship, IMySlimBlock b)
        {
            if (b.FatBlock is IMyGyro || b.FatBlock is IMyShipController) ship.Dirty = true;
        }

        void Untrack(Ship ship)
        {
            foreach (var r in ship.Rudders) Forget(r);
            ship.Rudders.Clear();
            ships.Remove(ship.Grid.EntityId);
        }

        public override void UpdateAfterSimulation()
        {
            if (++tick % CheckTicks != 0) return;
            work.Clear();
            work.AddRange(ships.Values);
            foreach (var ship in work)
            {
                if (ship.Grid.Closed) { Untrack(ship); continue; }
                if (ship.Dirty) Rebuild(ship);
                if (ship.Rudders.Count > 0) Check(ship);
            }
        }

        void Rebuild(Ship ship)
        {
            ship.Dirty = false;
            ship.Helm = null;
            keep.Clear();
            slims.Clear();
            ship.Grid.GetBlocks(slims, s => s.FatBlock is IMyGyro || s.FatBlock is IMyShipController);
            foreach (var s in slims)
            {
                var fb = s.FatBlock;
                var c = fb as IMyShipController;
                if (c != null && c.CanControlShip && (ship.Helm == null || c.IsMainCockpit)) ship.Helm = c;
                var t = fb as IMyTerminalBlock;
                if (t == null || !(fb is IMyGyro) || !RudderSubtypes.Contains(fb.BlockDefinition.SubtypeId)) continue;
                Rudder r;
                if (!byBlock.TryGetValue(t.EntityId, out r))
                {
                    r = new Rudder { Block = t };
                    byBlock[t.EntityId] = r;
                    t.AppendingCustomInfo += AppendInfo;
                }
                keep.Add(r);
            }
            foreach (var r in ship.Rudders) if (!keep.Contains(r)) Forget(r);
            ship.Rudders.Clear();
            ship.Rudders.AddRange(keep);
        }

        void Forget(Rudder r)
        {
            r.Block.AppendingCustomInfo -= AppendInfo;
            byBlock.Remove(r.Block.EntityId);
        }

        void Check(Ship ship)
        {
            var grid = ship.Grid;
            var helm = ship.Helm;
            Vector3I f = Vector3I.Zero, down = Vector3I.Zero;
            int lo = 0, len = 1;
            if (helm != null && !helm.Closed)
            {
                f = Base6Directions.GetIntVector(helm.Orientation.Forward);
                down = -Base6Directions.GetIntVector(helm.Orientation.Up);
                int a = Vector3I.Dot(grid.Min, f), b = Vector3I.Dot(grid.Max, f);
                lo = System.Math.Min(a, b);
                len = System.Math.Abs(b - a) + 1;
            }

            foreach (var r in ship.Rudders)
            {
                string problem = null;
                var block = r.Block;
                if (helm != null && !helm.Closed && block.IsFunctional)
                {
                    int ra = Vector3I.Dot(block.Min, f), rb = Vector3I.Dot(block.Max, f);
                    double aft = (System.Math.Min(ra, rb) - lo + 0.5) / len; // 0 = stern, 1 = bow
                    if (aft > SternFraction) problem = "not at the stern";
                    else if (WaterModAPI.Registered && !WaterModAPI.IsUnderwater(block.GetPosition())) problem = "not in the water";
                    else if (!Open(grid, block, -f) && !Open(grid, block, down)) problem = "enclosed by the hull";
                }

                if (problem != r.Problem)
                {
                    r.Problem = problem;
                    block.RefreshCustomInfo();
                }
                if (!isServer) continue;
                var fb = (IMyFunctionalBlock)block;
                if (problem != null && fb.Enabled) { fb.Enabled = false; r.SwitchedOffByUs = true; }
                else if (problem == null && r.SwitchedOffByUs) { if (!fb.Enabled) fb.Enabled = true; r.SwitchedOffByUs = false; }
            }
        }

        // True when some cell of the block has no other block between it and the grid's edge in direction d.
        static bool Open(IMyCubeGrid grid, IMyTerminalBlock block, Vector3I d)
        {
            if (d == Vector3I.Zero) return true;
            Vector3I min = block.Min, max = block.Max, gmin = grid.Min, gmax = grid.Max;
            for (int x = min.X; x <= max.X; x++)
            for (int y = min.Y; y <= max.Y; y++)
            for (int z = min.Z; z <= max.Z; z++)
            {
                var p = new Vector3I(x, y, z) + d;
                bool clear = true;
                while (p.X >= gmin.X && p.Y >= gmin.Y && p.Z >= gmin.Z && p.X <= gmax.X && p.Y <= gmax.Y && p.Z <= gmax.Z)
                {
                    var s = grid.GetCubeBlock(p);
                    if (s != null && s.FatBlock != block) { clear = false; break; }
                    p += d;
                }
                if (clear) return true;
            }
            return false;
        }

        void AppendInfo(IMyTerminalBlock block, StringBuilder sb)
        {
            Rudder r;
            if (!byBlock.TryGetValue(block.EntityId, out r)) return;
            if (r.Problem == null) sb.Append("\nRudder placement: OK\n");
            else sb.Append("\nRudder switched off: ").Append(r.Problem).Append(".\n").Append(Rule).Append('\n');
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Entities.OnEntityAdd -= Track;
            foreach (var r in byBlock.Values) r.Block.AppendingCustomInfo -= AppendInfo;
            byBlock.Clear();
            ships.Clear();
        }
    }
}
