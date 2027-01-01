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
    // (measured along the ship core's forward and up), low on the hull, and with open space behind or below them, so a rudder cannot
    // be buried inside the hull for its turning force (a rudder is a gyro to SE; the Ship Control PB drives it).
    // Rudders work out of the water too: players need them to free a beached ship (owner 2026-12-30).
    // A rudder that fails is switched off and says why in its terminal info; it is switched on again once it passes,
    // unless the player switched it off. The check runs on every machine (for the terminal text); only the server
    // switches blocks.
    // Seats are not used: couches and desks face any way. Without a usable core everything is left on: no core on this
    // grid, cores that disagree, a core not upright, or more screw propellers pushing some other way than core forward
    // (the core is turned). A damaged or switched-off core still counts: its direction does not change.
    // Forward screw propellers (water atmospheric thrusters whose wash points astern) follow the same rule (issue 132),
    // but must be in the water instead of low on the hull.
    // Reverse, sideways and TT maneuvering propellers are not checked.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class RudderPlacementSession : MySessionComponentBase
    {
        static readonly HashSet<string> RudderSubtypes = new HashSet<string> { "TTRudder1shiprudder" };
        static readonly HashSet<string> ScrewSubtypes = new HashSet<string>
        {
            "BoatProp3Blade", "BoatProp4Blade", "BoatProp3BladeYellow", "BoatProp4BladeYellow", "BoatProp3BladeYellowPower",
            "BoatPropellor3x3Huge", "BoatPropellor3x3HugeDualEven"
        };
        const string OffVariable = "WitM-PlacementOff"; // saved with the world, so a reload still switches them back on
        const string CorePrefix = "WW2-Core-";
        const double SternFraction = 0.25; // rudder's aft end within the rear 25% of the hull length (owner 2026-12-01)
        const double LowFraction = 1 / 3.0; // rudder's lower end within the lowest third of the ship's height (owner 2026-12-30)
        const int LowLayers = 2;           // and always in the bottom layers of blocks, on however low a hull
        const int CheckTicks = 300;        // 5 s
        const string RudderWhere = "Rudders work in the rear 25% and the lowest third of the ship (the ship core faces the bow), with open space behind or below.";
        const string ScrewWhere = "Forward propellers work in the rear 25% of the hull (the ship core faces the bow), in the water, with open water behind or below.";

        class Rudder
        {
            public IMyTerminalBlock Block;
            public string Problem;          // null = placement OK
            public bool SwitchedOffByUs;
            public bool Screw;              // a propeller: only checked while it pushes the ship forward
            public string NotChecked;       // why there is no usable core, else null
        }

        class Ship
        {
            public IMyCubeGrid Grid;
            public bool Dirty = true;
            public readonly List<IMyCubeBlock> Cores = new List<IMyCubeBlock>();
            public readonly List<Rudder> Rudders = new List<Rudder>();
        }

        readonly Dictionary<long, Ship> ships = new Dictionary<long, Ship>();
        readonly Dictionary<long, Rudder> byBlock = new Dictionary<long, Rudder>();
        readonly List<Ship> work = new List<Ship>();
        readonly List<Rudder> keep = new List<Rudder>();
        readonly List<IMySlimBlock> slims = new List<IMySlimBlock>();
        readonly HashSet<long> offIds = new HashSet<long>();
        bool isServer, offChanged;
        int tick;

        public override void BeforeStart()
        {
            isServer = MyAPIGateway.Session.IsServer;
            string saved;
            if (isServer && MyAPIGateway.Utilities.GetVariable(OffVariable, out saved) && saved != null)
                foreach (var part in saved.Split(','))
                {
                    long id;
                    if (long.TryParse(part, out id)) offIds.Add(id);
                }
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
            if (b.FatBlock is IMyGyro || b.FatBlock is IMyThrust || IsCore(b.FatBlock)) ship.Dirty = true;
        }

        static bool IsCore(IMyCubeBlock b)
        {
            return b != null && b.BlockDefinition.SubtypeId.StartsWith(CorePrefix);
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
            if (offChanged)
            {
                offChanged = false;
                MyAPIGateway.Utilities.SetVariable(OffVariable, string.Join(",", offIds));
            }
        }

        void Rebuild(Ship ship)
        {
            ship.Dirty = false;
            ship.Cores.Clear();
            keep.Clear();
            slims.Clear();
            ship.Grid.GetBlocks(slims, s => s.FatBlock is IMyGyro || s.FatBlock is IMyThrust || IsCore(s.FatBlock));
            foreach (var s in slims)
            {
                var fb = s.FatBlock;
                if (IsCore(fb)) { ship.Cores.Add(fb); continue; }
                var t = fb as IMyTerminalBlock;
                if (t == null) continue;
                bool screw = fb is IMyThrust && ScrewSubtypes.Contains(fb.BlockDefinition.SubtypeId);
                if (!screw && !(fb is IMyGyro && RudderSubtypes.Contains(fb.BlockDefinition.SubtypeId))) continue;
                Rudder r;
                if (!byBlock.TryGetValue(t.EntityId, out r))
                {
                    r = new Rudder { Block = t, Screw = screw, SwitchedOffByUs = offIds.Contains(t.EntityId) };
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

        // The direction the hull is measured in, from the ship core; returns why not when there is no usable core.
        static string Reference(Ship ship, out Vector3I f, out Vector3I down)
        {
            f = Vector3I.Zero;
            down = Vector3I.Zero;
            IMyCubeBlock core = null;
            foreach (var c in ship.Cores)
            {
                if (c.Closed) continue;
                if (core == null) core = c;
                else if (c.Orientation.Forward != core.Orientation.Forward || c.Orientation.Up != core.Orientation.Up)
                    return "the ship cores face different ways";
            }
            if (core == null) return "no ship core on this grid";

            float interference;
            var gravity = MyAPIGateway.Physics.CalculateNaturalGravityAt(core.GetPosition(), out interference);
            if (gravity.LengthSquared() > 0.01f && Vector3D.Dot(core.WorldMatrix.Up, -Vector3D.Normalize(gravity)) < 0.7)
                return "the ship core is not upright";

            f = Base6Directions.GetIntVector(core.Orientation.Forward);
            down = -Base6Directions.GetIntVector(core.Orientation.Up);

            // A turned core shows in the screws: fewer push along its forward than along some other way.
            int ahead = 0, screws = 0, most = 0;
            foreach (var r in ship.Rudders)
            {
                if (!r.Screw) continue;
                screws++;
                var push = -Base6Directions.GetIntVector(r.Block.Orientation.Forward);
                if (push == f) { ahead++; continue; }
                int same = 0;
                foreach (var o in ship.Rudders)
                    if (o.Screw && -Base6Directions.GetIntVector(o.Block.Orientation.Forward) == push) same++;
                if (same > most) most = same;
            }
            if (screws > 0 && (ahead == 0 || ahead < most)) return "the ship core does not face the way the propellers push";
            return null;
        }

        void Check(Ship ship)
        {
            var grid = ship.Grid;
            Vector3I f, down;
            var notChecked = Reference(ship, out f, out down);
            int lo = 0, len = 1, keel = 0, height = 1;
            if (notChecked == null)
            {
                int a = Vector3I.Dot(grid.Min, f), b = Vector3I.Dot(grid.Max, f);
                lo = System.Math.Min(a, b);
                len = System.Math.Abs(b - a) + 1;
                a = -Vector3I.Dot(grid.Min, down);
                b = -Vector3I.Dot(grid.Max, down);
                keel = System.Math.Min(a, b);
                height = System.Math.Abs(b - a) + 1;
            }

            foreach (var r in ship.Rudders)
            {
                string problem = null;
                var block = r.Block;
                // A thruster's Forward is its wash: a propeller pushes the ship forward when that points astern.
                bool applies = !r.Screw || Base6Directions.GetIntVector(block.Orientation.Forward) == -f;
                if (applies && notChecked == null && block.IsFunctional)
                {
                    int ra = Vector3I.Dot(block.Min, f), rb = Vector3I.Dot(block.Max, f);
                    double aft = (System.Math.Min(ra, rb) - lo + 0.5) / len; // 0 = stern, 1 = bow
                    if (aft > SternFraction) problem = "not at the stern";
                    else if (!r.Screw && TooHigh(System.Math.Min(-Vector3I.Dot(block.Min, down), -Vector3I.Dot(block.Max, down)) - keel, height))
                        problem = "too high on the hull";
                    else if (r.Screw && WaterModAPI.Registered && !WaterModAPI.IsUnderwater(block.GetPosition())) problem = "not in the water";
                    else if (!Open(grid, block, -f) && !Open(grid, block, down)) problem = "enclosed by the hull";
                }

                if (problem != r.Problem || notChecked != r.NotChecked)
                {
                    r.Problem = problem;
                    r.NotChecked = notChecked;
                    block.RefreshCustomInfo();
                }
                if (!isServer) continue;
                var fb = (IMyFunctionalBlock)block;
                if (problem != null && fb.Enabled) { fb.Enabled = false; r.SwitchedOffByUs = true; offChanged |= offIds.Add(block.EntityId); }
                else if (problem == null && r.SwitchedOffByUs)
                {
                    if (!fb.Enabled) fb.Enabled = true;
                    r.SwitchedOffByUs = false;
                    offChanged |= offIds.Remove(block.EntityId);
                }
            }
        }

        // layer: of the rudder's lower end, 0 = the ship's lowest; height: of the ship, in blocks.
        public static bool TooHigh(int layer, int height)
        {
            return layer >= LowLayers && (layer + 0.5) / height > LowFraction;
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
            var name = r.Screw ? "Propeller" : "Rudder";
            if (r.NotChecked != null) sb.Append('\n').Append(name).Append(" placement not checked: ").Append(r.NotChecked).Append(".\n");
            else if (r.Problem == null) sb.Append('\n').Append(name).Append(" placement: OK\n");
            else sb.Append('\n').Append(name).Append(" switched off: ").Append(r.Problem).Append(".\n")
                .Append(r.Screw ? ScrewWhere : RudderWhere).Append('\n');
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
