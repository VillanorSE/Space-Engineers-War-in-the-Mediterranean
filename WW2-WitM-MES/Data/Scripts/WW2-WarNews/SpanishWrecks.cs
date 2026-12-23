using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.Supply
{
    // The wrecks of the Spanish contracts (SpanishContracts.cs): how they lie, and the document in their cargo.
    // The planes' containers sit inside the fuselage; the way in is the connector in the belly, so a crashed plane lies on its back.
    public partial class CargoContracts
    {
        // ---------------- the document ----------------

        // Each pass once the wreck stands: puts the document aboard, marks the hatch when the taker is near, and notices when it is taken.
        // False when the contract is over.
        private bool TrackDocument(SpainContract c, IMyPlayer player)
        {
            var box = c.Container != 0 ? MyAPIGateway.Entities.GetEntityById(c.Container) as IMyTerminalBlock : null;
            if (box != null && (box.MarkedForClose || !box.HasInventory))
                box = null;
            var id = ItemId(SpainItem(c.Kind));
            if (c.Container == 0 || box == null)
            {
                // The container was destroyed or ground down: the document may be with the taker, else it lies in another container.
                if (c.Container != 0 && Carries(player, id))
                {
                    DocumentTaken(c);
                    return true;
                }
                if (PlaceDocument(c))
                    return true;
                CancelSpain(c, "The wreck's cargo is destroyed. Spanish contract " + c.Number + " is cancelled; nothing is lost.");
                return false;
            }
            if (box.GetInventory().GetItemAmount(id) <= 0)
            {
                DocumentTaken(c);
                return true;
            }
            var hatch = MyAPIGateway.Entities.GetEntityById(c.Hatch) as IMyTerminalBlock ?? box;
            if (player == null || Vector3D.DistanceSquared(player.GetPosition(), hatch.GetPosition()) > MarkRange * MarkRange)
                return true;
            ShareWithAll(box);
            ShareWithAll(hatch);
            // Conveyors need power: with the wreck's battery flat the hatch no longer reaches the container, so the document moves to it.
            if (hatch != box && !hatch.GetInventory().IsConnectedTo(box.GetInventory()) && hatch.GetInventory().CanItemsBeAdded(1, id))
            {
                box.GetInventory().RemoveItemsOfType(1, id);
                hatch.GetInventory().AddItems(1, (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id));
                c.Container = c.Hatch;
                dirty = true;
            }
            if (c.Marked)
                return true;
            c.Marked = true;
            dirty = true;
            RemoveGpsNamed(c.Player, SpainGpsName(c));
            var gps = MyAPIGateway.Session.GPS.Create(SpainHatchName(c), "Spanish contract " + c.Number + ": open this and take the "
                + ItemName(c.Kind) + ".", hatch.GetPosition(), true, false);
            gps.GPSColor = new Color(214, 190, 120);
            MyAPIGateway.Session.GPS.AddGps(c.Player, gps);
            Tell(c.Player, c.Kind == "Papers" ? "You found the ship. The ship's papers are in the marked cargo container: go aboard, open it and take them."
                : "You found the wreck. The flight log is in its cargo: open the marked hatch and take it.");
            return true;
        }

        private void DocumentTaken(SpainContract c)
        {
            c.HasDocument = true;
            dirty = true;
            RemoveGpsNamed(c.Player, SpainGpsName(c));
            RemoveGpsNamed(c.Player, SpainHatchName(c));
            Tell(c.Player, "The " + ItemName(c.Kind) + (c.Kind == "Papers" ? " are" : " is") + " out of the wreck. Bring "
                + (c.Kind == "Papers" ? "them" : "it") + " to Cartagena and hand in at the Contract block, or type /deliver there.");
            Log("spain " + c.Number + ": document taken from the wreck");
        }

        private static bool Carries(IMyPlayer player, MyDefinitionId id)
        {
            var inv = player != null && player.Character != null ? player.Character.GetInventory() as IMyInventory : null;
            return inv != null && inv.GetItemAmount(id) > 0;
        }

        private static void RemoveDocument(SpainContract c)
        {
            var box = MyAPIGateway.Entities.GetEntityById(c.Container) as IMyTerminalBlock;
            if (box != null && !box.MarkedForClose && box.HasInventory)
                box.GetInventory().RemoveItemsOfType(1, ItemId(SpainItem(c.Kind)));
        }

        // Puts the document in a cargo container the player can get at, and opens that container to everyone.
        private bool PlaceDocument(SpainContract c)
        {
            var id = ItemId(SpainItem(c.Kind));
            foreach (var gridId in c.Grids)
            {
                var grid = MyAPIGateway.Entities.GetEntityById(gridId) as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose)
                    continue;
                IMyTerminalBlock box, hatch;
                if (!FindCargo(grid, id, out box, out hatch))
                    continue;
                box.GetInventory().AddItems(1, (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id));
                if (box.GetInventory().GetItemAmount(id) <= 0)
                    continue;
                box.CustomName = c.Kind == "Papers" ? "Cargo (ship's papers)" : "Cargo (flight log)";
                ShareWithAll(box);
                if (hatch != box)
                {
                    hatch.CustomName = "Cargo hatch";
                    ShareWithAll(hatch);
                }
                OpenDoors(grid);
                c.Container = box.EntityId;
                c.Hatch = hatch.EntityId;
                c.Marked = false;
                dirty = true;
                Log("spain " + c.Number + ": document in " + box.BlockDefinition.SubtypeId + ", opened at " + hatch.BlockDefinition.SubtypeId);
                return true;
            }
            return false;
        }

        // The container for the document and the block to open for it. With a belly hatch: a container it is joined to by conveyor, else
        // the hatch itself. Without one (ships): the container beside a door or passage. Public for tests.
        public static bool FindCargo(IMyCubeGrid grid, MyDefinitionId item, out IMyTerminalBlock box, out IMyTerminalBlock hatch)
        {
            box = null;
            hatch = Hatch(grid);
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyCargoContainer && s.FatBlock.HasInventory && s.FatBlock.GetInventory().CanItemsBeAdded(1, item));
            if (hatch != null)
            {
                foreach (var s in blocks)
                    if (hatch.GetInventory().IsConnectedTo(s.FatBlock.GetInventory()))
                    {
                        box = (IMyTerminalBlock)s.FatBlock;
                        return true;
                    }
                if (hatch.GetInventory().CanItemsBeAdded(1, item))
                {
                    box = hatch;
                    return true;
                }
            }
            int best = -1;
            foreach (var s in blocks)
            {
                int score = 0;
                foreach (var d in Base6Directions.IntDirections)
                {
                    var cell = s.Position;
                    while (grid.GetCubeBlock(cell) == s)
                        cell += d;
                    var next = grid.GetCubeBlock(cell);
                    score = Math.Max(score, next == null ? 1 : next.FatBlock is IMyDoor ? 3
                        : next.BlockDefinition.Id.SubtypeName.StartsWith("Corridor", StringComparison.Ordinal) ? 2 : 0);
                }
                if (score <= best)
                    continue;
                best = score;
                box = hatch = (IMyTerminalBlock)s.FatBlock;
            }
            return box != null;
        }

        // A connector with nothing in front of it, or null.
        private static IMyTerminalBlock Hatch(IMyCubeGrid grid)
        {
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyShipConnector && s.FatBlock.HasInventory);
            foreach (var s in blocks)
            {
                var d = Base6Directions.GetIntVector(s.Orientation.Forward);
                var cell = s.Position + d;
                bool clear = true;
                while (clear && Vector3I.Min(cell, grid.Min) == grid.Min && Vector3I.Max(cell, grid.Max) == grid.Max)
                {
                    var other = grid.GetCubeBlock(cell);
                    clear = other == null || other == s;
                    cell += d;
                }
                if (clear)
                    return (IMyTerminalBlock)s.FatBlock;
            }
            return null;
        }

        // Same owner, shared with everyone: a neutral player can open it.
        private static void ShareWithAll(IMyTerminalBlock block)
        {
            var b = block as MyCubeBlock;
            if (b != null && b.IDModule != null && b.OwnerId != 0 && b.IDModule.ShareMode != MyOwnershipShareModeEnum.All)
                b.ChangeBlockOwnerRequest(b.OwnerId, MyOwnershipShareModeEnum.All);
        }

        private static void OpenDoors(IMyCubeGrid grid)
        {
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyDoor);
            foreach (var s in blocks)
            {
                ShareWithAll((IMyTerminalBlock)s.FatBlock);
                ((IMyDoor)s.FatBlock).OpenDoor();
            }
        }

        // ---------------- how the wreck lies ----------------

        // Rolls a crashed plane so its cargo hatch faces the sky, 8-15 degrees off the ground's normal. Public for tests.
        public static void TurnHatchUp(IMyCubeGrid grid, Vector3D spot)
        {
            var hatch = Hatch(grid);
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (hatch == null || planet == null)
                return;
            var n = GroundNormal(planet, planet.PositionComp.WorldAABB.Center, spot);
            var m = grid.WorldMatrix;
            var face = hatch.WorldMatrix.Forward;
            var axis = hatch.WorldMatrix.Up;
            var side = Vector3D.CalculatePerpendicularVector(n);
            double turn = MyUtils.GetRandomDouble(0, Math.PI * 2), tilt = MathHelper.ToRadians(MyUtils.GetRandomDouble(8, 15));
            var lean = side * Math.Cos(turn) + Vector3D.Cross(n, side) * Math.Sin(turn);
            var target = Vector3D.Normalize(n * Math.Cos(tilt) + lean * Math.Sin(tilt));
            var axis2 = axis - target * Vector3D.Dot(axis, target);
            axis2 = axis2.Length() < 0.1 ? Vector3D.CalculatePerpendicularVector(target) : Vector3D.Normalize(axis2);
            var from = MatrixD.CreateWorld(Vector3D.Zero, face, axis);
            var to = MatrixD.CreateWorld(Vector3D.Zero, target, axis2);
            var turned = m;
            turned.Translation = Vector3D.Zero;
            turned = turned * MatrixD.Transpose(from) * to;
            // The middle of the plane stays over the spot.
            turned.Translation = spot + n * 3 - Vector3D.TransformNormal((Vector3D)grid.PositionComp.LocalAABB.Center, turned);
            grid.WorldMatrix = turned;
        }

        // Lowers (or lifts) a wreck until its real blocks rest on the ground or seabed below them, slightly sunk in. Public for tests.
        public static void SeatOnGround(IMyCubeGrid grid, Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (planet == null)
                return;
            bool large = grid.GridSize > 1;
            double drop = 0;
            var gaps = GroundGaps(grid, planet, spot);
            if (gaps.Count == 0)
                return;
            // Most of the keel on the ground, but no part deeper than 2 m (a plane: 0.5 m).
            drop = Math.Min(gaps[gaps.Count * 15 / 100], gaps[0] + (large ? 2 : 0.5)) + (large ? 0.3 : 0.1);
            var m = grid.WorldMatrix;
            m.Translation -= Vector3D.Normalize(spot - planet.PositionComp.WorldAABB.Center) * drop;
            grid.WorldMatrix = m;
        }

        // Height above the ground of the lowest block corner in each patch under the grid, lowest first. Public for tests.
        public static List<double> GroundGaps(IMyCubeGrid grid, MyPlanet planet, Vector3D spot)
        {
            var up = Vector3D.Normalize(spot - planet.PositionComp.WorldAABB.Center);
            var s1 = Vector3D.CalculatePerpendicularVector(up);
            var s2 = Vector3D.Cross(up, s1);
            double patch = Math.Max(grid.GridSize, grid.PositionComp.WorldVolume.Radius / 8);
            var lowest = new Dictionary<Vector2I, KeyValuePair<double, Vector3D>>();
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks);
            var m = grid.WorldMatrix;
            foreach (var b in blocks)
            {
                var lo = ((Vector3D)b.Min - 0.5) * grid.GridSize;
                var hi = ((Vector3D)b.Max + 0.5) * grid.GridSize;
                for (int i = 0; i < 8; i++)
                {
                    var p = Vector3D.Transform(new Vector3D((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z), m);
                    var r = p - spot;
                    double h = Vector3D.Dot(r, up);
                    var key = new Vector2I((int)Math.Floor(Vector3D.Dot(r, s1) / patch), (int)Math.Floor(Vector3D.Dot(r, s2) / patch));
                    KeyValuePair<double, Vector3D> old;
                    if (!lowest.TryGetValue(key, out old) || h < old.Key)
                        lowest[key] = new KeyValuePair<double, Vector3D>(h, p);
                }
            }
            var gaps = new List<double>();
            foreach (var x in lowest.Values)
            {
                var p = x.Value;
                gaps.Add(Vector3D.Dot(p - planet.GetClosestSurfacePointGlobal(p), up));
            }
            gaps.Sort();
            return gaps;
        }
    }
}
