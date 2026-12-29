using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace WW2WitM.Supply
{
    // Lookout for the WW2-CargoShip-* Golos. MES steers for the next waypoint; this takes the helm only while something
    // is in the way. MES's own [UseVelocityCollisionEvasion] ignores land on planets and looks 60 m ahead of a Remote
    // Control that sits 80 m behind the bow.
    //   - Every 2 s: is the water ahead deep enough and free of ships? If not, turn to the nearest clear course,
    //     starboard first; with no clear course, stop until there is one.
    //   - Berth taken by another cargo ship: wait outside.
    //   - Remote Control or all gyros lost: stop and drift, because MES leaves the last thrust and turn running.
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class GoloHelm : MySessionComponentBase
    {
        public const double SeaRadius = 1.02862;        // times the planet's minimum radius (WW2-WitM-Planet WaterConfig.xml)
        public const double LookAhead = 700.0;          // m from the middle of the ship
        public const double MinDepth = 8.5;             // m; a Golo draws about 6.3 m
        public const double LaneHalfWidth = 25.0;       // m, for land and stations
        public const double ShipMargin = 50.0;          // m around other ships
        public const double ArrivalRange = 260.0;       // m from the last waypoint; MES docks from here (it arrives at 212 m)
        public const double BerthRange = 550.0;         // m from the last waypoint; the current carries an unloading ship up to 400 m
        public const double MinObstacleRadius = 8.0;    // m; smaller boats, planes and debris are ignored
        public const double MaxYaw = 0.04;              // rad/s, about 2.3 degrees a second
        public const double YawAccel = 0.02;            // rad/s2
        public const double BrakeDecel = 0.4;           // m/s2
        private const double Dt = 1.0 / 60.0;
        private const int CheckTicks = 120;
        private const int ScanTicks = 600;
        private const int FaultChecks = 3;              // about 6 s, so a power flicker does not stop a ship

        // Test hook: a flat sea with this depth function instead of the planet. Null in play.
        public static Func<Vector3D, double> TestDepth;

        public enum HelmMode { Mes, Steering, Holding, Disabled }

        private class Ship
        {
            public IMyCubeGrid Grid;
            public IMyRemoteControl Remote;
            public string Group;
            public Vector3D BowLocal;
            public readonly List<Vector3D> Route = new List<Vector3D>();
            public int Next = -1;           // the waypoint MES steers for
            public int Phase;
            public HelmMode Mode;
            public Vector3D Course;
            public double Yaw;
            public int LastSide;
            public int ClearChecks, Faults;
            public readonly List<IMyFunctionalBlock> SwitchedOff = new List<IMyFunctionalBlock>();
        }

        private struct Obstacle
        {
            public IMyCubeGrid Grid;
            public MyOrientedBoundingBoxD Box;
            public Vector3D Velocity;
        }

        private static readonly double[] Turns = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 85, -85 }; // past 90 MES cuts the engines

        private static GoloHelm instance;
        private readonly Dictionary<long, Ship> ships = new Dictionary<long, Ship>();
        private readonly List<Ship> work = new List<Ship>();
        private readonly HashSet<IMyEntity> entityBuf = new HashSet<IMyEntity>();
        private readonly List<IMySlimBlock> blockBuf = new List<IMySlimBlock>();
        private readonly List<Obstacle> obstacles = new List<Obstacle>();
        private readonly List<IMyCubeGrid> groupBuf = new List<IMyCubeGrid>();
        private bool isServer;
        private int tick, phase, errors;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.IsServer;
        }

        protected override void UnloadData()
        {
            ships.Clear();
            work.Clear();
            obstacles.Clear();
            TestDepth = null;
            instance = null;
        }

        // For tests: who has the helm, or null when the ship is not tracked.
        public static HelmMode? ModeOf(long gridId)
        {
            Ship ship;
            return instance != null && instance.ships.TryGetValue(gridId, out ship) ? ship.Mode : (HelmMode?)null;
        }

        // The list of switched-off propellers is not saved, so a waiting ship is saved with them on.
        public override void SaveData()
        {
            if (!isServer)
                return;
            foreach (var ship in ships.Values)
                if (ship.Mode == HelmMode.Holding && !ship.Grid.Closed)
                    Release(ship);
        }

        public override void UpdateBeforeSimulation()
        {
            if (!isServer)
                return;
            tick++;
            if (tick % ScanTicks == 60)
                Scan();
            if (ships.Count == 0)
                return;
            work.Clear();
            work.AddRange(ships.Values);
            foreach (var ship in work)
            {
                try
                {
                    var grid = ship.Grid;
                    if (grid.Closed || grid.MarkedForClose)
                    {
                        ships.Remove(grid.EntityId);
                        continue;
                    }
                    if (grid.IsStatic || grid.Physics == null)
                        continue;
                    if ((tick + ship.Phase) % CheckTicks == 0)
                        Check(ship);
                    if (ship.Mode == HelmMode.Steering)
                        Turn(ship);
                    else if (ship.Mode != HelmMode.Mes)
                        Brake(ship);
                }
                catch (Exception e)
                {
                    if (++errors <= 5)
                        SupplySession.Log("[helm] " + e);
                }
            }
        }

        private void Scan()
        {
            entityBuf.Clear();
            MyAPIGateway.Entities.GetEntities(entityBuf, e => e is IMyCubeGrid && e.Storage != null && !ships.ContainsKey(e.EntityId));
            foreach (var e in entityBuf)
            {
                var grid = (IMyCubeGrid)e;
                if (grid.Closed || grid.MarkedForClose || grid.GridSizeEnum != MyCubeSize.Large)
                    continue;
                string group = SupplySites.SpawnGroupOf(grid);
                if (group == null || !group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal) || HasHumanOwner(grid))
                    continue;
                var remote = FindRemote(grid);
                if (remote == null)
                    continue;
                var ship = new Ship { Grid = grid, Remote = remote, Group = group, Phase = 17 * phase++ % CheckTicks };
                ReadRoute(remote.CustomData, ship.Route);
                if (ship.Route.Count == 0)
                    continue; // MES has not written the behavior yet
                ship.BowLocal = (Vector3)Base6Directions.GetIntVector(remote.Orientation.Forward);
                ships[grid.EntityId] = ship;
            }
            entityBuf.Clear();
        }

        private IMyRemoteControl FindRemote(IMyCubeGrid grid)
        {
            blockBuf.Clear();
            grid.GetBlocks(blockBuf, b => b.FatBlock is IMyRemoteControl);
            IMyRemoteControl found = null;
            foreach (var b in blockBuf)
            {
                var rc = (IMyRemoteControl)b.FatBlock;
                if (found == null || (rc.CustomData != null && rc.CustomData.Contains("[CustomWaypoints:")))
                    found = rc;
            }
            blockBuf.Clear();
            return found;
        }

        // The route comes from the behavior MES keeps in the Remote Control, so it is written down only once.
        public static void ReadRoute(string behavior, List<Vector3D> route)
        {
            route.Clear();
            const string tag = "[CustomWaypoints:";
            int from = behavior != null ? behavior.IndexOf(tag, StringComparison.Ordinal) : -1;
            int to = from >= 0 ? behavior.IndexOf(']', from) : -1;
            if (to < 0)
                return;
            from += tag.Length;
            foreach (var part in behavior.Substring(from, to - from).Split(','))
            {
                var n = part.Trim().Split(' ');
                double x, y, z;
                if (n.Length == 3 && double.TryParse(n[0], out x) && double.TryParse(n[1], out y) && double.TryParse(n[2], out z))
                    route.Add(new Vector3D(x, y, z));
            }
        }

        private void Check(Ship ship)
        {
            var grid = ship.Grid;
            if (HasHumanOwner(grid))
            {
                ships.Remove(grid.EntityId); // captured
                return;
            }

            bool gyro = HasGyro(grid);
            bool fault = !gyro || !Works(ship.Remote, grid);
            ship.Faults = fault ? ship.Faults + 1 : 0;
            if (ship.Mode == HelmMode.Disabled)
            {
                if (!fault)
                    Release(ship);
                return;
            }
            if (ship.Faults >= FaultChecks)
            {
                Stop(ship, HelmMode.Disabled);
                SupplySession.Log("[helm] " + grid.DisplayName + " (" + ship.Group + ") lost its " + (gyro ? "Remote Control" : "gyros") + ": engines stopped");
                return;
            }
            if (fault)
                return;

            MyPlanet planet;
            Vector3D up;
            var center = grid.WorldAABB.Center;
            if (!Sea(center, out planet, out up))
                return;
            if (ship.Mode == HelmMode.Mes && Flat(grid.Physics.LinearVelocity, up).Length() < 2)
                return; // leaving, unloading or already stopped

            var last = ship.Route[ship.Route.Count - 1];
            double toLast = Flat(last - center, up).Length();
            if (Vector3D.Distance(last, center) < 2000 && toLast < ArrivalRange)
            {
                if (ship.Mode != HelmMode.Mes)
                    Release(ship);
                return;
            }
            toLast = Math.Max(toLast, Vector3D.Distance(last, center) - 100);
            var bow = Bow(ship, up);
            var want = Flat(ship.Route[Next(ship, bow, center, up)] - center, up);
            if (want.LengthSquared() < 1 || bow == Vector3D.Zero)
                return;
            want.Normalize();

            double halfLength = Math.Abs(Vector3D.Dot((Vector3D)grid.LocalAABB.HalfExtents, ship.BowLocal));
            double reach = Math.Min(LookAhead, Math.Max(toLast - ArrivalRange * 0.5, halfLength + 50));
            double need = Math.Min(MinDepth, Depth(center, planet) - 0.5); // already in shallower water: no worse than here
            FindObstacles(ship, center, up);

            if (toLast < LookAhead + ArrivalRange && BerthTaken(last, up))
            {
                if (ship.Mode != HelmMode.Holding)
                    Stop(ship, HelmMode.Holding);
                return;
            }

            bool ahead = Clear(ship, center, want, up, planet, halfLength, reach, need);
            if (ahead && ship.Mode == HelmMode.Mes && Vector3D.Dot(bow, want) < 0.87)
                ahead = Clear(ship, center, bow, up, planet, halfLength, Math.Min(reach, halfLength + 200), need);
            // Having turned for a ship that is still coming, keep the turn until she is past. If both turned back as soon as
            // the other gave way, they would meet after all.
            if (ahead && ship.Mode == HelmMode.Steering && ship.LastSide != 0 && ShipComing(ship, center, want, up)
                && Clear(ship, center, ship.Course, up, planet, halfLength, reach, need))
            {
                ship.ClearChecks = 0;
                return;
            }
            if (ahead)
            {
                if (ship.Mode == HelmMode.Mes)
                    return;
                if (ship.Mode == HelmMode.Holding)
                    Release(ship);
                ship.Mode = HelmMode.Steering;
                ship.Course = want;
                if (Vector3D.Dot(bow, want) < 0.94)
                    ship.ClearChecks = 0;
                else if (++ship.ClearChecks >= 2)
                    Release(ship);
                return;
            }

            ship.ClearChecks = 0;
            double best = double.MaxValue;
            Vector3D course = Vector3D.Zero;
            int side = 0;
            foreach (double turn in Turns)
            {
                // Starboard first; once a side is chosen, prefer to stay on it.
                double cost = Math.Abs(turn) + (turn < 0 ? 5 : 0) + (ship.LastSide != 0 && turn != 0 && Math.Sign(turn) != ship.LastSide ? 25 : 0);
                if (cost >= best)
                    continue;
                var c = Vector3D.TransformNormal(want, MatrixD.CreateFromAxisAngle(up, -MathHelper.ToRadians(turn)));
                if (!Clear(ship, center, c, up, planet, halfLength, reach, need))
                    continue;
                best = cost;
                course = c;
                side = Math.Sign(turn);
            }
            if (course == Vector3D.Zero)
            {
                if (ship.Mode != HelmMode.Holding)
                    Stop(ship, HelmMode.Holding);
                return;
            }
            if (ship.Mode == HelmMode.Holding)
                Release(ship);
            ship.Mode = HelmMode.Steering;
            ship.Course = course;
            if (side != 0)
                ship.LastSide = side;
        }

        // While MES steers, the waypoint dead ahead is the one it steers for. While this steers, a waypoint counts as
        // reached where MES counts it (212 m), so both move on together.
        private static int Next(Ship ship, Vector3D bow, Vector3D center, Vector3D up)
        {
            var route = ship.Route;
            if (ship.Mode == HelmMode.Mes)
            {
                double best = 0.985; // 10 degrees
                for (int i = 0; i < route.Count; i++)
                {
                    var way = Flat(route[i] - center, up);
                    double ahead = way.LengthSquared() < 1 ? 0 : Vector3D.Dot(Vector3D.Normalize(way), bow);
                    if (ahead <= best)
                        continue;
                    best = ahead;
                    ship.Next = i;
                }
            }
            if (ship.Next < 0)
                ship.Next = NearestLeg(route, ship.Remote.GetPosition());
            while (ship.Next < route.Count - 1 && Vector3D.Distance(route[ship.Next], ship.Remote.GetPosition()) < 215)
                ship.Next++;
            return ship.Next;
        }

        // First guess, for a ship met in the middle of a turn: the end of the nearest leg.
        private static int NearestLeg(List<Vector3D> route, Vector3D position)
        {
            int next = 0;
            double best = double.MaxValue;
            for (int i = 1; i < route.Count; i++)
            {
                var a = route[i - 1];
                var leg = route[i] - a;
                double t = MathHelper.Clamp(Vector3D.Dot(position - a, leg) / leg.LengthSquared(), 0, 1);
                var p = a + leg * t;
                if (TestDepth == null)
                    p = Vector3D.Normalize(p) * position.Length(); // the sea is round, the planet sits at 0,0,0
                double d = Vector3D.DistanceSquared(p, position);
                if (d < best)
                {
                    best = d;
                    next = t <= 0 && i == 1 ? 0 : i;
                }
            }
            return next;
        }

        private void FindObstacles(Ship ship, Vector3D center, Vector3D up)
        {
            obstacles.Clear();
            groupBuf.Clear();
            MyAPIGateway.GridGroups.GetGroup(ship.Grid, GridLinkTypeEnum.Physical, groupBuf);
            var sphere = new BoundingSphereD(center, LookAhead + 600);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || grid == ship.Grid || grid.Closed || grid.MarkedForClose || grid.Physics == null || groupBuf.Contains(grid))
                    continue;
                double radius = grid.WorldVolume.Radius;
                if (radius < MinObstacleRadius)
                    continue;
                // Skip what flies over or lies below the keel.
                double height = Vector3D.Dot(grid.WorldVolume.Center - ship.Remote.GetPosition(), up);
                if (height - radius > 35 || height + radius < -8)
                    continue;
                var local = grid.LocalAABB;
                var box = new MyOrientedBoundingBoxD(new BoundingBoxD(local.Min, local.Max), grid.WorldMatrix);
                box.HalfExtent += new Vector3D(ShipMargin);
                obstacles.Add(new Obstacle { Grid = grid, Box = box, Velocity = Flat(grid.Physics.LinearVelocity, up) });
            }
            groupBuf.Clear();
        }

        // Two routes end at each of La Spezia and Toulon. An unloading ship leaves after 6 minutes.
        private bool BerthTaken(Vector3D berth, Vector3D up)
        {
            foreach (var o in obstacles)
                if (ships.ContainsKey(o.Grid.EntityId) && o.Velocity.Length() < 2 && Flat(o.Grid.WorldAABB.Center - berth, up).Length() < BerthRange)
                    return true;
            return false;
        }

        private bool ShipComing(Ship ship, Vector3D center, Vector3D want, Vector3D up)
        {
            double speed = Math.Max(10, Flat(ship.Grid.Physics.LinearVelocity, up).Length());
            foreach (var o in obstacles)
            {
                if (o.Grid.IsStatic || o.Velocity.Length() < 2)
                    continue;
                var to = Vector3D.Normalize(Flat(o.Box.Center - center, up));
                if (Vector3D.Dot(to, want) > 0.5 && Vector3D.Dot(want * speed - o.Velocity, to) > 3)
                    return true;
            }
            return false;
        }

        private bool Clear(Ship ship, Vector3D center, Vector3D course, Vector3D up, MyPlanet planet, double halfLength, double reach, double need)
        {
            var side = Vector3D.Cross(course, up);
            double speed = Math.Max(10, Flat(ship.Grid.Physics.LinearVelocity, up).Length());
            double deck = Vector3D.Dot(ship.Remote.GetPosition() - center, up);
            foreach (var o in obstacles)
            {
                if (o.Grid.IsStatic)
                {
                    // A pier's box is mostly open water: look for its blocks at the waterline and at deck height.
                    for (int i = -1; i <= 1; i++)
                        for (int h = -1; h <= 1; h += 2)
                        {
                            var from = center + up * (deck + h * 3) + side * (i * LaneHalfWidth);
                            if (o.Grid.RayCastBlocks(from + course * halfLength, from + course * reach).HasValue)
                                return false;
                        }
                    continue;
                }
                // Both keep their speed: sail this course past the other ship as if it lay still.
                var relative = course * speed - o.Velocity;
                double pace = relative.Length();
                if (pace < 0.5)
                    continue;
                relative /= pace;
                var box = o.Box;
                box.Center -= up * Vector3D.Dot(box.Center - center, up);
                if (Vector3D.Dot(box.Center - center, relative) <= 0)
                    continue; // drawing apart
                var ray = new RayD(center, relative);
                double? hit = box.Intersects(ref ray);
                if (hit.HasValue && hit.Value / pace < reach / speed)
                    return false;
            }
            for (double d = halfLength + 20; d <= reach; d += 60)
                for (int i = -1; i <= 1; i++)
                    if (Depth(center + course * d + side * (i * LaneHalfWidth), planet) < need)
                        return false;
            return true;
        }

        private static bool Sea(Vector3D position, out MyPlanet planet, out Vector3D up)
        {
            planet = null;
            up = Vector3D.Up;
            if (TestDepth != null)
                return true;
            planet = MyGamePruningStructure.GetClosestPlanet(position);
            if (planet == null)
                return false;
            up = Vector3D.Normalize(position - planet.PositionComp.WorldAABB.Center);
            return true;
        }

        private static double Depth(Vector3D position, MyPlanet planet)
        {
            if (TestDepth != null)
                return TestDepth(position);
            return planet.MinimumRadius * SeaRadius - Vector3D.Distance(planet.GetClosestSurfacePointGlobal(position), planet.PositionComp.WorldAABB.Center);
        }

        private static Vector3D Flat(Vector3D v, Vector3D up)
        {
            return v - up * Vector3D.Dot(v, up);
        }

        private static Vector3D Bow(Ship ship, Vector3D up)
        {
            var bow = Flat(Vector3D.TransformNormal(ship.BowLocal, ship.Grid.WorldMatrix), up);
            return bow.LengthSquared() < 0.25 ? Vector3D.Zero : Vector3D.Normalize(bow);
        }

        // The MES gyro pulls toward its own course every tick, so the turn rate is set every tick.
        private static void Turn(Ship ship)
        {
            MyPlanet planet;
            Vector3D up;
            if (!Sea(ship.Grid.WorldAABB.Center, out planet, out up))
                return;
            var bow = Bow(ship, up);
            if (bow == Vector3D.Zero)
                return;
            var physics = ship.Grid.Physics;
            double off = Math.Atan2(Vector3D.Dot(Vector3D.Cross(bow, ship.Course), up), Vector3D.Dot(bow, ship.Course));
            double rate = MathHelper.Clamp(off * 0.4, -MaxYaw, MaxYaw);
            ship.Yaw += MathHelper.Clamp(rate - ship.Yaw, -YawAccel * Dt, YawAccel * Dt);
            Vector3D spin = physics.AngularVelocity;
            physics.AngularVelocity = (Vector3)(spin + up * (ship.Yaw - Vector3D.Dot(spin, up)));
        }

        private static void Brake(Ship ship)
        {
            MyPlanet planet;
            Vector3D up;
            if (!Sea(ship.Grid.WorldAABB.Center, out planet, out up))
                return;
            var physics = ship.Grid.Physics;
            var flat = Flat(physics.LinearVelocity, up);
            double speed = flat.Length();
            if (speed > 0.5)
                physics.LinearVelocity -= (Vector3)(flat / speed * BrakeDecel * Dt);
        }

        private void Stop(Ship ship, HelmMode mode)
        {
            blockBuf.Clear();
            ship.Grid.GetBlocks(blockBuf, b => b.FatBlock is IMyThrust || b.FatBlock is IMyGyro);
            foreach (var b in blockBuf)
            {
                var gyro = b.FatBlock as IMyGyro;
                if (gyro != null && mode == HelmMode.Disabled)
                    gyro.GyroOverride = false;
                var thrust = b.FatBlock as IMyThrust;
                if (thrust == null || !thrust.Enabled)
                    continue;
                if (mode == HelmMode.Disabled)
                    thrust.ThrustOverride = 0;
                thrust.Enabled = false;
                ship.SwitchedOff.Add(thrust);
            }
            blockBuf.Clear();
            ship.Yaw = 0;
            ship.ClearChecks = 0;
            ship.Mode = mode;
        }

        private static void Release(Ship ship)
        {
            if (!Sunk(ship))
                foreach (var block in ship.SwitchedOff)
                    if (!block.Closed && !block.MarkedForClose)
                        block.Enabled = true;
            ship.SwitchedOff.Clear();
            ship.Mode = HelmMode.Mes;
            ship.Yaw = 0;
            ship.LastSide = 0;
            ship.ClearChecks = 0;
        }

        // Same depth as Triggers-Sinking.sbc, which switches a sunk ship's propellers off for good.
        private static bool Sunk(Ship ship)
        {
            var position = ship.Remote.GetPosition();
            var planet = TestDepth == null ? MyGamePruningStructure.GetClosestPlanet(position) : null;
            return planet != null && Vector3D.Distance(position, planet.PositionComp.WorldAABB.Center) < planet.MinimumRadius * SeaRadius - 4.75;
        }

        private static bool Works(IMyRemoteControl remote, IMyCubeGrid grid)
        {
            return !remote.Closed && remote.CubeGrid == grid && remote.IsWorking && remote.OwnerId != 0;
        }

        private bool HasGyro(IMyCubeGrid grid)
        {
            blockBuf.Clear();
            grid.GetBlocks(blockBuf, b => b.FatBlock is IMyGyro && b.FatBlock.IsWorking);
            bool any = blockBuf.Count > 0;
            blockBuf.Clear();
            return any;
        }

        private static bool HasHumanOwner(IMyCubeGrid grid)
        {
            foreach (long owner in grid.BigOwners)
            {
                if (owner == 0)
                    continue;
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (faction == null || faction.AcceptHumans)
                    return true;
            }
            return false;
        }
    }
}
