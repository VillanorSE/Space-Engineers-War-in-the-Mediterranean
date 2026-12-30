using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Danger on cargo runs (owner 2026-12-04): one roll per contract, when the vehicle carrying the full load is halfway between where it was
    // first seen loaded and the destination. 2 in 3 for contracts paying 250,000 SC or more, else 1 in 3. The other side attacks; the
    // vehicle's ship core decides with what.
    //   Pays        Truck            Plane         Ship
    //   under 1M    armored car      1 fighter     1 torpedo bomber
    //   1M to 5M    armored car      2 fighters    2 torpedo bombers
    //   over 5M     2 armored cars   4 fighters    corvette and 2 torpedo bombers
        // Below War Level 3, fighters replace the torpedo bombers.
    public partial class CargoContracts
    {
        private const double AboardRange = 60;       // the vehicle counts while its owner is this close
        private const double MinTrip = 3000;         // shorter trips are safe
        private const double SeaRadius = 1.02862;    // times the planet's minimum radius (WW2-WitM-Planet WaterConfig.xml)

        private void CheckDanger()
        {
            foreach (var c in State.Contracts)
            {
                var player = c.Player != 0 && !c.Rolled ? PlayerOf(c.Player) : null;
                var end = player != null ? Block(c.Site) : null;
                var goods = CargoGoods.Find(c.Item);
                if (end == null || goods == null)
                    continue;
                var vehicle = Carrier(player, goods, c.Amount);
                if (vehicle == null)
                    continue;
                var position = vehicle.GetPosition();
                if (!c.Loaded)
                {
                    c.Loaded = true;
                    c.LoadX = position.X;
                    c.LoadY = position.Y;
                    c.LoadZ = position.Z;
                }
                double trip = Vector3D.Distance(new Vector3D(c.LoadX, c.LoadY, c.LoadZ), end.GetPosition());
                // Loaded next to the site: the trip starts again from where the vehicle is next seen.
                if (trip < MinTrip)
                    c.Loaded = false;
                if (trip < MinTrip || Vector3D.Distance(position, end.GetPosition()) > trip / 2)
                    continue;
                c.Rolled = true;
                int roll = MyUtils.GetRandomInt(0, 3);
                if (roll >= (c.Pay >= 250000 ? 2 : 1))
                    continue;
                var kind = CoreKind(vehicle);
                int sent = Attack(kind, c.Side == "Gray" ? "Green" : "Gray", c.Pay, position);
                Log("danger on contract " + c.Number + " (" + kind + ", " + c.Pay + "): " + sent + " attackers");
                if (sent > 0)
                    Reply(player.SteamUserId, kind == "Ground" ? "Enemy armor has been reported near your route." : "Enemy aircraft have been reported near your route.");
            }
        }

        // The vehicle with the most of the cargo, if all of it is aboard vehicles nearby that the player may deliver from (a trailer counts).
        private static IMyCubeGrid Carrier(IMyPlayer player, CargoGoods goods, int amount)
        {
            var area = BoundingBoxD.CreateFromSphere(new BoundingSphereD(player.GetPosition(), AboardRange));
            IMyCubeGrid best = null;
            MyFixedPoint total = 0, most = 0;
            var inventories = new List<IMyInventory>();
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInBox(ref area))
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || grid.IsStatic || grid.Physics == null || !MayDeliverFrom(grid, player, player.IdentityId))
                    continue;
                inventories.Clear();
                AddInventories(grid, inventories);
                MyFixedPoint here = 0;
                foreach (var inv in inventories)
                    here += inv.GetItemAmount(goods.ItemId);
                total += here;
                if (here <= most)
                    continue;
                most = here;
                best = grid;
            }
            return total >= amount ? best : null;
        }

        // "Ground", "Air" or "Naval" by ship core; a vehicle without one (or a trailer) by what it is attached to, else by size.
        private static string CoreKind(IMyCubeGrid vehicle)
        {
            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(vehicle, GridLinkTypeEnum.Logical, group);
            string kind = null;
            foreach (var grid in group)
                grid.GetBlocks(new List<IMySlimBlock>(), b =>
                {
                    var id = b.BlockDefinition.Id.SubtypeName;
                    if (id.StartsWith("WW2-Core-", StringComparison.Ordinal))
                        foreach (var k in new[] { "Ground", "Air", "Naval" })
                            if (id.StartsWith("WW2-Core-" + k + "-", StringComparison.Ordinal))
                                kind = k;
                    return false;
                });
            return kind ?? (vehicle.GridSizeEnum == VRage.Game.MyCubeSize.Large ? "Naval" : "Ground");
        }

        // Spawns the attackers around a position; returns how many MES accepted. Public for tests.
        public static int Attack(string kind, string side, int pay, Vector3D target)
        {
            int tier = pay < 1000000 ? 0 : pay <= 5000000 ? 1 : 2;
            bool gray = side == "Gray";
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            int sent = 0;
            if (kind == "Ground")
            {
                for (int i = 0; i < (tier == 2 ? 2 : 1); i++)
                    sent += Spawn("WW2-CargoRaid-Car-" + side, target, 900, 1300, 2, false);
                return sent;
            }
            var fighter = gray ? (level >= 2 ? "NPC-WW2-Re2001" : "NPC-WW2-Re2000") : (level >= 2 ? "NPC-WW2-D520" : "NPC-WW2-MS406");
            if (kind == "Air")
            {
                for (int i = 0; i < new[] { 1, 2, 4 }[tier]; i++)
                    sent += Spawn(fighter, target, 2000, 2500, 700, false);
                return sent;
            }
            // MES allows torpedo bombers from War Level 3 (WW2-SpawnConditions-Fighters-WL3); before that fighters come instead.
            var bomber = level < 3 ? fighter : gray ? "NPC-WW2-SM79Torpedo" : "NPC-WW2-V-156-F_Torpedo";
            for (int i = 0; i < (tier == 0 ? 1 : 2); i++)
                sent += Spawn(bomber, target, 2500, 3000, 500, false);
            if (tier == 2)
                sent += Spawn(gray ? "NPC-WW2-Gabbiano-Raid" : "NPC-WW2-La_Malouine-Raid", target, 2500, 3000, 0, true);
            return sent;
        }

        // Height: metres over the ground or the sea, whichever is higher. Ships need deep water, cars dry land.
        private static int Spawn(string group, Vector3D target, double near, double far, double height, bool ship)
        {
            var mes = SupplySession.Mes();
            var planet = MyGamePruningStructure.GetClosestPlanet(target);
            if (mes == null || planet == null)
                return 0;
            var centre = planet.PositionComp.WorldAABB.Center;
            double sea = planet.MinimumRadius * SeaRadius;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                var up = Vector3D.Normalize(target - centre);
                var side = Vector3D.CalculatePerpendicularVector(up);
                double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
                var away = side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn);
                var guess = target + away * MyUtils.GetRandomDouble(near, far);
                var ground = planet.GetClosestSurfacePointGlobal(guess);
                double radius = Vector3D.Distance(ground, centre);
                if (ship ? radius > sea - 20 : height < 10 && radius < sea + 4)
                    continue;
                up = Vector3D.Normalize(ground - centre);
                var position = centre + up * (Math.Max(radius, sea) + height);
                if (SpainBorder.Contains(position))   // no war spawns in neutral Spain
                    continue;
                var forward = Vector3D.Normalize(Vector3D.Reject(target - position, up));
                if (mes.Spawn(group, MatrixD.CreateWorld(position, forward, up)))
                    return 1;
            }
            Log("no room for " + group);
            return 0;
        }
    }
}
