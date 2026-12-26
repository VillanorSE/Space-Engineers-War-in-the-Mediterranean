using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.Supply
{
    // The wrecks of the Spanish contracts (SpanishContracts.cs): how they lie, and the document in their cargo.
    // The planes stand upright (owner, 2026-12-23): their containers sit inside the fuselage and the player cuts a way in. A container that
    // is ground down or shot drops its contents in a cargo bag, so the document counts wherever it ends up near the wreck.
    public partial class CargoContracts
    {
        // ---------------- the document ----------------

        private const double DocumentRange = 250, LostRange = 100;
        // Contract numbers whose document was not found on the last pass: a cargo bag appears a moment after its container goes.
        private static readonly HashSet<int> missing = new HashSet<int>();

        // Each pass once the wreck stands: puts the document aboard, marks its container when the taker is near, and notices when it is out.
        // False when the contract is over.
        private bool TrackDocument(SpainContract c, IMyPlayer player)
        {
            var id = ItemId(SpainItem(c.Kind));
            if (c.Container == 0)
                return AnyAlive(c.Grids) ? StowDocument(c) : WreckGone(c);
            var box = MyAPIGateway.Entities.GetEntityById(c.Container) as IMyTerminalBlock;
            if (box == null || box.MarkedForClose || !box.HasInventory || box.GetInventory().GetItemAmount(id) <= 0)
            {
                bool gone = box == null || box.MarkedForClose;
                if (Carries(player, id) || DocumentNear(SpainSpot(c), id))
                {
                    DocumentTaken(c, player, id);
                    return true;
                }
                if (missing.Add(c.Number))
                    return true;
                missing.Remove(c.Number);
                if (!gone)
                {
                    // Taken out and already far away.
                    DocumentTaken(c, player, id);
                    return true;
                }
                return AnyAlive(c.Grids) ? StowDocument(c) : WreckGone(c);
            }
            missing.Remove(c.Number);
            if (player == null || Vector3D.DistanceSquared(player.GetPosition(), box.GetPosition()) > MarkRange * MarkRange)
                return true;
            ShareWithAll(box);
            if (c.Marked)
                return true;
            c.Marked = true;
            dirty = true;
            MarkDocument(c, box.GetPosition());
            Tell(c.Player, FoundText(c.Kind));
            return true;
        }

        private bool WreckGone(SpainContract c)
        {
            CancelSpain(c, "The wreck is gone. Spanish contract " + c.Number + " is cancelled; nothing is lost.");
            return false;
        }

        // In a container of the wreck, or on the ground beside it when none is left.
        private bool StowDocument(SpainContract c)
        {
            if (PlaceDocument(c))
                return true;
            DropDocument(c);
            c.HasDocument = true;
            dirty = true;
            MarkDocument(c, SpainSpot(c));
            Tell(c.Player, "The wreck's cargo is destroyed, but the " + ItemName(c.Kind) + " survived. Pick " + ItWord(c.Kind)
                + " up beside the wreck, at the GPS mark, and bring " + ItWord(c.Kind) + " to Cartagena.");
            return true;
        }

        // Each pass after the document came out: a taker who comes back to the wreck without it (they died, or its cargo bag vanished)
        // finds another one, so the contract can always be finished.
        private void WatchDocument(SpainContract c, IMyPlayer player)
        {
            if (player == null || player.Character == null)
                return;
            var id = ItemId(SpainItem(c.Kind));
            var spot = SpainSpot(c);
            if (Vector3D.DistanceSquared(player.GetPosition(), spot) > LostRange * LostRange || Carries(player, id) || DocumentNear(spot, id))
            {
                missing.Remove(c.Number);
                return;
            }
            if (missing.Add(c.Number))
                return;
            missing.Remove(c.Number);
            Vector3D at = spot;
            if (AnyAlive(c.Grids) && PlaceDocument(c))
                at = MyAPIGateway.Entities.GetEntityById(c.Container).GetPosition();
            else
                DropDocument(c);
            dirty = true;
            MarkDocument(c, at);
            Tell(c.Player, "You don't have the " + ItemName(c.Kind) + " with you. If you lost " + ItWord(c.Kind) + ", there is another copy at the GPS mark.");
            Log("spain " + c.Number + ": document replaced");
        }

        private static string ItWord(string kind)
        {
            return kind == "Papers" ? "them" : "it";
        }

        // Public for tests.
        public static string FoundText(string kind)
        {
            return kind == "Papers"
                ? "You found the ship. The ship's papers are in the cargo container at the GPS mark. If you can't walk to it, cut or grind your way in. "
                    + "Open the container and take the papers. If you grind the container down, they drop in a cargo bag and still count."
                : "You found the wreck. The flight log is in a cargo container inside it, at the GPS mark. Cut or grind your way in, open the container "
                    + "and take the log. If you grind the container down, the log drops in a cargo bag and still counts.";
        }

        private static void MarkDocument(SpainContract c, Vector3D at)
        {
            RemoveGpsNamed(c.Player, SpainGpsName(c));
            RemoveGpsNamed(c.Player, SpainHatchName(c));
            var gps = MyAPIGateway.Session.GPS.Create(SpainHatchName(c), "Spanish contract " + c.Number + ": cut or grind your way in and take the "
                + ItemName(c.Kind) + " from the cargo.", at, true, false);
            gps.GPSColor = new Color(214, 190, 120);
            MyAPIGateway.Session.GPS.AddGps(c.Player, gps);
        }

        private void DocumentTaken(SpainContract c, IMyPlayer player, MyDefinitionId id)
        {
            missing.Remove(c.Number);
            c.HasDocument = true;
            dirty = true;
            bool carried = Carries(player, id);
            RemoveGpsNamed(c.Player, SpainGpsName(c));
            if (carried)
                RemoveGpsNamed(c.Player, SpainHatchName(c));
            Tell(c.Player, "The " + ItemName(c.Kind) + (c.Kind == "Papers" ? " are" : " is") + " out of the wreck. "
                + (carried ? "" : "If you don't have " + ItWord(c.Kind) + " yet, look for a cargo bag at the wreck. ")
                + "Bring " + ItWord(c.Kind) + " to Cartagena and hand in at the Contract block, or type /deliver there.");
            Log("spain " + c.Number + ": document out of the wreck");
        }

        // On the ground, in a cargo bag, on a player or in any grid's cargo near the wreck. Public for tests.
        public static bool DocumentNear(Vector3D spot, MyDefinitionId id)
        {
            var sphere = new BoundingSphereD(spot, DocumentRange);
            var found = new List<IMyInventory>();
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                if (e.MarkedForClose)
                    continue;
                var loose = e as MyFloatingObject;
                if (loose != null && loose.Item.Content != null && loose.Item.Content.GetId() == id)
                    return true;
                var grid = e as IMyCubeGrid;
                if (grid != null)
                    AddInventories(grid, found);
                else
                    for (int i = 0; i < e.InventoryCount; i++)
                        found.Add((IMyInventory)e.GetInventory(i));
            }
            foreach (var inv in found)
                if (inv != null && inv.GetItemAmount(id) > 0)
                    return true;
            return false;
        }

        private static void DropDocument(SpainContract c)
        {
            var spot = SpainSpot(c);
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            var up = planet != null ? Vector3D.Normalize(spot - planet.PositionComp.WorldAABB.Center) : Vector3D.Up;
            var item = (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(ItemId(SpainItem(c.Kind)));
            MyFloatingObjects.Spawn(new MyPhysicalInventoryItem(1, item), spot + up * 1.5, Vector3D.CalculatePerpendicularVector(up), up);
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

        // Puts the document in the cargo container that is easiest to get at, and opens that container to everyone.
        private bool PlaceDocument(SpainContract c)
        {
            var id = ItemId(SpainItem(c.Kind));
            foreach (var gridId in c.Grids)
            {
                var grid = MyAPIGateway.Entities.GetEntityById(gridId) as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose)
                    continue;
                int cover;
                var box = FindCargo(grid, id, UpAt(SpainSpot(c)), out cover);
                if (box == null)
                    continue;
                box.GetInventory().AddItems(1, (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id));
                if (box.GetInventory().GetItemAmount(id) <= 0)
                    continue;
                box.CustomName = c.Kind == "Papers" ? "Cargo (ship's papers)" : "Cargo (flight log)";
                ShareWithAll(box);
                OpenDoors(grid);
                c.Container = c.Hatch = box.EntityId;
                c.Marked = false;
                dirty = true;
                Log("spain " + c.Number + ": document in " + box.BlockDefinition.SubtypeId + " under " + cover + " blocks");
                return true;
            }
            return false;
        }

        private static Vector3D UpAt(Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            return planet != null ? Vector3D.Normalize(spot - planet.PositionComp.WorldAABB.Center) : Vector3D.Up;
        }

        // The cargo container with the fewest blocks between it and the open, not counting the way down into the ground; a door or
        // passage counts as open. Null when there is none. Public for tests.
        public static IMyTerminalBlock FindCargo(IMyCubeGrid grid, MyDefinitionId item, Vector3D up, out int cover)
        {
            IMyTerminalBlock best = null;
            cover = int.MaxValue;
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyCargoContainer && s.FatBlock.HasInventory && s.FatBlock.GetInventory().CanItemsBeAdded(1, item));
            // This much free space is room for a player.
            int room = grid.GridSize > 1 ? 1 : 4;
            foreach (var s in blocks)
                foreach (var d in Base6Directions.IntDirections)
                {
                    if (Vector3D.Dot(Vector3D.TransformNormal((Vector3D)d, grid.WorldMatrix), up) < -0.5)
                        continue;
                    var cell = s.Position;
                    int count = 0, free = 0;
                    IMySlimBlock last = s;
                    while (free < room && Vector3I.Min(cell, grid.Min) == grid.Min && Vector3I.Max(cell, grid.Max) == grid.Max)
                    {
                        var b = grid.GetCubeBlock(cell);
                        cell += d;
                        if (b == null)
                        {
                            free++;
                            continue;
                        }
                        free = 0;
                        if (b == last || b == s)
                            continue;
                        if (b.FatBlock is IMyDoor || b.BlockDefinition.Id.SubtypeName.StartsWith("Corridor", StringComparison.Ordinal))
                            break;
                        last = b;
                        count++;
                    }
                    if (count >= cover)
                        continue;
                    cover = count;
                    best = (IMyTerminalBlock)s.FatBlock;
                }
            return best;
        }

        // Same owner, shared with everyone: a neutral player can open it.
        private static void ShareWithAll(IMyTerminalBlock block)
        {
            var b = block as MyCubeBlock;
            if (b != null && b.IDModule != null && b.OwnerId != 0 && b.IDModule.ShareMode != MyOwnershipShareModeEnum.All)
                b.ChangeBlockOwnerRequest(b.OwnerId, MyOwnershipShareModeEnum.All);
        }

        // The corvettes' doors are saved with 3 s in the AutoCloseDoors mod (Workshop 1843256487), which would shut them behind the player.
        // Clear it before a door opens: a door that is already counting shuts when the delay becomes 0. Through the mod's own slider, because
        // Custom Data written on the server reaches the mod there only after a reload.
        private static void StopDoorsClosing(IMyCubeGrid grid)
        {
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyDoor);
            foreach (var s in blocks)
            {
                var door = (IMyTerminalBlock)s.FatBlock;
                var delay = door.GetProperty("delay_slider");
                if (delay != null && delay.Is<float>())
                    delay.AsFloat().SetValue(door, 0);
                if (door.CustomData.Contains("AutoCloseDelay:") && door.CustomData != NoAutoClose)
                    door.CustomData = NoAutoClose;
            }
        }

        // The mod's own text for a door it leaves alone.
        private const string NoAutoClose = "dont_change_this_please  : |AutoCloseDelay:0|";

        private static void OpenDoors(IMyCubeGrid grid)
        {
            StopDoorsClosing(grid);
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyDoor);
            foreach (var s in blocks)
            {
                ShareWithAll((IMyTerminalBlock)s.FatBlock);
                ((IMyDoor)s.FatBlock).OpenDoor();
            }
        }

        // ---------------- how the wreck lies ----------------

        // Sets a crashed plane upright on the ground's slope, nose 2-4 degrees down and 3-6 degrees over on one wing, whatever way it was
        // spawned. Up is what most of its seats call up. Public for tests.
        public static void StandUpright(IMyCubeGrid grid, Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            var seat = MainSeat(grid);
            if (seat == null || planet == null)
                return;
            var n = GroundNormal(planet, planet.PositionComp.WorldAABB.Center, spot);
            var up = seat.WorldMatrix.Up;
            var nose = seat.WorldMatrix.Forward;
            var level = nose - n * Vector3D.Dot(nose, n);
            level = level.Length() < 0.1 ? Vector3D.CalculatePerpendicularVector(n) : Vector3D.Normalize(level);
            double pitch = MathHelper.ToRadians(MyUtils.GetRandomDouble(2, 4));
            double roll = MathHelper.ToRadians(MyUtils.GetRandomDouble(3, 6)) * (MyUtils.GetRandomInt(0, 2) == 0 ? -1 : 1);
            var fwd2 = Vector3D.Normalize(level * Math.Cos(pitch) - n * Math.Sin(pitch));
            var up2 = Vector3D.Normalize(n * Math.Cos(pitch) + level * Math.Sin(pitch));
            var up3 = Vector3D.Normalize(up2 * Math.Cos(roll) + Vector3D.Cross(fwd2, up2) * Math.Sin(roll));
            var m = grid.WorldMatrix;
            m.Translation = Vector3D.Zero;
            m = m * MatrixD.Transpose(MatrixD.CreateWorld(Vector3D.Zero, nose, up)) * MatrixD.CreateWorld(Vector3D.Zero, fwd2, up3);
            // The middle of the plane stays over the spot.
            m.Translation = spot + n * 3 - Vector3D.TransformNormal((Vector3D)grid.PositionComp.LocalAABB.Center, m);
            grid.WorldMatrix = m;
        }

        // A seat whose up most seats share (a gunner may face backwards; the flight seat is preferred). Public for tests.
        public static IMyShipController MainSeat(IMyCubeGrid grid)
        {
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, s => s.FatBlock is IMyCockpit);
            if (blocks.Count == 0)
                grid.GetBlocks(blocks, s => s.FatBlock is IMyShipController);
            IMyShipController best = null;
            int votes = 0;
            foreach (var a in blocks)
            {
                int same = ((IMyShipController)a.FatBlock).CanControlShip ? 1 : 0;
                foreach (var b in blocks)
                    if (b.Orientation.Up == a.Orientation.Up)
                        same += 2;
                if (same <= votes)
                    continue;
                votes = same;
                best = (IMyShipController)a.FatBlock;
            }
            return best;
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
