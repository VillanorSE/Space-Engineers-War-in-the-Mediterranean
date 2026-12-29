using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Second line of defense behind MES [RemoteControlCode:WitM-Ship] (Problem 1).
    // MES only registers a RemoteControlCode on the first tick MainBehavior() executes, so it cannot see
    // a ship whose behavior never ran (e.g. Golo2 with NPC Owned False / Run Count 0), already-spawned ships
    // from before this update, or a player ship parked in a port's spawn slot.
    // Wired via [CustomApiConditions:WitM_SpawnClearOfShips] in SpawnConditions-CargoShips.sbc.
    //
    // Two-tier clearance check (both tiers ignore grids wholly outside [GoloMinUp, GoloMaxUp] relative to spawn):
    //   - Tier 1 (our NPC ships and floating wrecks): keep NpcClearRadius (250 m) from spawn to the grid's actual OBB surface.
    //   - Tier 2 (everything else: player ships, vehicles, planes, bases, debris, NPC ground/air): block only when the grid's
    //     actual OBB intersects the Golo III spawn box (90x17.5 m hull + 30 m fore/aft, 20 m abeam) or its first 150 m
    //     departure stretch (+30 m fore/aft = 180 m ahead along the route's first waypoint direction).
    //
    // When a player leaves a grid in the slot, nothing is destroyed: the port simply skips departures until the slot clears.
    // Block logs are rate-limited to once immediately per (slot, blocker) and at most once every LogCooldownSeconds (3 h game time).
    public static class ShipSpawnGuard
    {
        public const string ConditionName = "WitM_SpawnClearOfShips";
        public const double NpcClearRadius = 250.0;
        public const double ClearRadius = NpcClearRadius;
        public const double SearchRadius = 320.0;
        public const double MinBlockingRadius = 1.5;

        // Measured from NPC-WW2-Golo_Italian.sbc / NPC-WW2-Golo_French.sbc: 90.0 m long x 17.5 m wide x 35.0 m tall.
        public const double GoloHalfLength = 45.0;
        public const double GoloHalfWidth = 8.75;
        // 30 m fore/aft absorbs RotateFirstCockpitToForward's 12.5 m cockpit-pivot offset plus generous bow/stern clearance.
        public const double ForeAftMargin = 30.0;
        // 20 m abeam gives a 57.5 m corridor while clearing every port's pier deck (tightest is Alexandria at 24.9 m from hull).
        public const double SideMargin = 20.0;
        // First stretch the Golo sails after spawn (+ForeAftMargin = 180 m ahead); clears every port's pier deck by >= 37.6 m.
        public const double DepartureLength = 150.0;
        // Vertical envelope relative to spawn coords along local planet up: keel ~-8 m (-16 m ignores seabed hulks),
        // mast top ~+31.25 m (+42 m ignores passing planes overhead).
        public const double GoloMinUp = -16.0;
        public const double GoloMaxUp = 42.0;

        public const double LogCooldownSeconds = 10800.0; // 3 hours of game time

        // Exact first waypoints from Paths-Nautical.sbc for each cargo route.
        private static readonly Dictionary<string, Vector3D> RouteFirstWaypoints = new Dictionary<string, Vector3D>(StringComparer.Ordinal)
        {
            { "WW2-CargoShip-LaSpezia-Tripoli", new Vector3D(12915, -23289, 14025) },
            { "WW2-CargoShip-Tripoli-LaSpezia", new Vector3D(-135, 15152, 26005) },
            { "WW2-CargoShip-LaSpezia-Civitavecchia", new Vector3D(12915, -23289, 14025) },
            { "WW2-CargoShip-Civitavecchia-LaSpezia", new Vector3D(11024, -21677, 17731) },
            { "WW2-CargoShip-Oran-Toulon", new Vector3D(22118, 7537, -18976) },
            { "WW2-CargoShip-Toulon-Oran", new Vector3D(20252, -19317, 11074) },
            { "WW2-CargoShip-Toulon-Alexandria", new Vector3D(20252, -19317, 11074) },
            { "WW2-CargoShip-Alexandria-Toulon", new Vector3D(-20977, 19939, -8272) },
        };

        private static readonly string[] ShipHullNames =
        {
            "Golo", "Gabbiano", "La_Malouine", "Spica", "Francesco_Crispi", "Comandante_Margottini",
            "Bougainville", "Le_Triomphant", "Emile_Bertin", "Trento", "Zara", "Algerie",
            "Aquila", "Bearn", "Strasbourg", "Littorio"
        };

        private struct BlockLogState
        {
            public long BlockerEntityId;
            public double LastLogSeconds;
            public int Suppressed;
        }

        private struct CachedHeading
        {
            public Vector3D Forward;
            public Vector3D Up;
        }

        private static readonly Dictionary<string, BlockLogState> blockedLogStates = new Dictionary<string, BlockLogState>(StringComparer.Ordinal);
        private static readonly Dictionary<long, CachedHeading> portHeadingCache = new Dictionary<long, CachedHeading>();
        private static readonly List<IMySlimBlock> rcBuf = new List<IMySlimBlock>();

        private static bool registered;
        private static Func<string, string, string, Vector3D, bool> callback;

        public static void Register(MesApiLite mes)
        {
            DepotBayGuard.Register(mes);
            if (registered || mes == null || !mes.HasCustomSpawnConditions)
                return;
            callback = CheckSpawnClear;
            mes.RegisterCustomSpawnCondition(true, ConditionName, callback);
            registered = true;
            SupplySession.Log("registered custom spawn condition " + ConditionName + " (NPC " + (int)NpcClearRadius + " m hull, others OBB +" + (int)ForeAftMargin + " m/" + (int)SideMargin + " m, lane " + (int)(DepartureLength + ForeAftMargin) + " m)");
        }

        public static void Unregister(MesApiLite mes)
        {
            DepotBayGuard.Unregister(mes);
            if (!registered)
                return;
            if (mes != null && mes.HasCustomSpawnConditions)
                mes.RegisterCustomSpawnCondition(false, ConditionName, callback);
            registered = false;
            callback = null;
            blockedLogStates.Clear();
            portHeadingCache.Clear();
        }

        private static bool CheckSpawnClear(string spawnGroup, string conditionId, string spawnType, Vector3D coords)
        {
            string logKey = !string.IsNullOrEmpty(spawnGroup) ? spawnGroup : QuantizeKey(coords);
            long blockerId;
            string blocker;
            if (IsSpawnClear(coords, spawnGroup, null, null, null, out blockerId, out blocker))
            {
                ResetBlockLog(logKey);
                return true;
            }

            int suppressed;
            double now = WarNewsSession.Instance != null ? WarNewsSession.Now() : 0.0;
            if (ShouldLogBlock(logKey, blockerId, now, out suppressed))
            {
                string extra = suppressed > 0 ? " (" + suppressed + " earlier attempts suppressed)" : "";
                SupplySession.Log("spawn blocked at " + coords.ToString() + " (" + (spawnGroup ?? "?") + ") by " + blocker + extra);
            }
            return false;
        }

        public static bool ShouldLogBlock(string key, long blockerEntityId, double nowSeconds, out int suppressedBefore)
        {
            suppressedBefore = 0;
            if (string.IsNullOrEmpty(key))
                key = "?";

            BlockLogState state;
            if (!blockedLogStates.TryGetValue(key, out state) || state.BlockerEntityId != blockerEntityId)
            {
                blockedLogStates[key] = new BlockLogState
                {
                    BlockerEntityId = blockerEntityId,
                    LastLogSeconds = nowSeconds,
                    Suppressed = 0
                };
                return true;
            }

            if (nowSeconds < state.LastLogSeconds || nowSeconds - state.LastLogSeconds >= LogCooldownSeconds)
            {
                suppressedBefore = state.Suppressed;
                state.LastLogSeconds = nowSeconds;
                state.Suppressed = 0;
                blockedLogStates[key] = state;
                return true;
            }

            state.Suppressed++;
            blockedLogStates[key] = state;
            suppressedBefore = state.Suppressed;
            return false;
        }

        public static void ResetBlockLog(string key)
        {
            if (!string.IsNullOrEmpty(key))
                blockedLogStates.Remove(key);
        }

        public static bool IsSpawnClear(Vector3D coords, out string blockerInfo)
        {
            long unusedId;
            return IsSpawnClear(coords, null, null, null, null, out unusedId, out blockerInfo);
        }

        public static bool IsSpawnClear(Vector3D coords, string spawnGroup, out string blockerInfo)
        {
            long unusedId;
            return IsSpawnClear(coords, spawnGroup, null, null, null, out unusedId, out blockerInfo);
        }

        // Core two-tier clearance check. Static sites (ports, airfields, depots, Spain) and anything physically
        // attached to them (port rotor subgrids, ships docked to the pier) are excluded so ports never block
        // their own departures. Admin-static ships are NOT excluded.
        public static bool IsSpawnClear(
            Vector3D coords,
            string spawnGroup,
            Vector3D? forwardOverride,
            Vector3D? upOverride,
            Vector3D? departureOverride,
            out long blockerEntityId,
            out string blockerInfo)
        {
            blockerEntityId = 0;
            blockerInfo = null;

            var searchSphere = new BoundingSphereD(coords, SearchRadius);
            var entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref searchSphere);
            if (entities == null || entities.Count == 0)
                return true;

            CachedHeading portHeading;
            bool hasPortHeading = TryFindPortHeading(entities, coords, spawnGroup, out portHeading);

            Vector3D up;
            if (!TryNormalize(upOverride, out up))
            {
                up = Vector3D.Zero;
                if (MyAPIGateway.Physics != null)
                {
                    float interference;
                    Vector3 grav = MyAPIGateway.Physics.CalculateNaturalGravityAt(coords, out interference);
                    if (grav.LengthSquared() > 1e-6f)
                        up = -Vector3D.Normalize((Vector3D)grav);
                }
                if (up == Vector3D.Zero)
                {
                    if (hasPortHeading && portHeading.Up.LengthSquared() > 1e-8)
                        up = Vector3D.Normalize(portHeading.Up);
                    else
                        up = Vector3D.Up;
                }
            }

            Vector3D departureDir = Vector3D.Zero;
            Vector3D rawDep;
            if (TryNormalize(departureOverride, out rawDep))
            {
                departureDir = ProjectPerp(rawDep, up);
            }
            else if (!string.IsNullOrEmpty(spawnGroup))
            {
                Vector3D firstWp;
                if (RouteFirstWaypoints.TryGetValue(spawnGroup, out firstWp))
                    departureDir = ProjectPerp(firstWp - coords, up);
            }

            Vector3D spawnForward = Vector3D.Zero;
            Vector3D rawFwd;
            if (TryNormalize(forwardOverride, out rawFwd))
                spawnForward = ProjectPerp(rawFwd, up);
            else if (hasPortHeading && portHeading.Forward.LengthSquared() > 1e-8)
                spawnForward = ProjectPerp(portHeading.Forward, up);

            if (spawnForward == Vector3D.Zero)
                spawnForward = departureDir;
            if (spawnForward == Vector3D.Zero)
            {
                Vector3D fallback = Math.Abs(Vector3D.Dot(Vector3D.Forward, up)) < 0.99
                    ? Vector3D.Forward
                    : Vector3D.CalculatePerpendicularVector(up);
                spawnForward = ProjectPerp(fallback, up);
            }
            if (departureDir == Vector3D.Zero)
                departureDir = spawnForward;

            double centerUp = 0.5 * (GoloMinUp + GoloMaxUp);
            double halfUp = 0.5 * (GoloMaxUp - GoloMinUp);
            double halfCorridorWidth = GoloHalfWidth + SideMargin;

            var spawnHalf = new Vector3D(halfCorridorWidth, halfUp, GoloHalfLength + ForeAftMargin);
            var spawnLocalBox = new BoundingBoxD(-spawnHalf, spawnHalf);
            var spawnMatrix = MatrixD.CreateWorld(coords + up * centerUp, spawnForward, up);
            var spawnBox = MyOrientedBoundingBoxD.Create(spawnLocalBox, spawnMatrix);

            double depTotal = DepartureLength + ForeAftMargin;
            var depHalf = new Vector3D(halfCorridorWidth, halfUp, 0.5 * depTotal);
            var depLocalBox = new BoundingBoxD(-depHalf, depHalf);
            var depMatrix = MatrixD.CreateWorld(coords + departureDir * (0.5 * depTotal) + up * centerUp, departureDir, up);
            var departureBox = MyOrientedBoundingBoxD.Create(depLocalBox, depMatrix);

            var checkedGrids = new HashSet<long>();
            var physGroup = new List<IMyCubeGrid>();

            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed || grid.Physics == null)
                    continue;
                if (!checkedGrids.Add(grid.EntityId))
                    continue;
                if (grid.WorldVolume.Radius < MinBlockingRadius)
                    continue;

                physGroup.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, physGroup);
                if (physGroup.Count == 0)
                    physGroup.Add(grid);

                bool attachedToSite = false;
                for (int j = 0; j < physGroup.Count; j++)
                {
                    var member = physGroup[j];
                    if (member != null && IsStaticSite(member))
                    {
                        attachedToSite = true;
                        break;
                    }
                }

                if (attachedToSite)
                {
                    for (int j = 0; j < physGroup.Count; j++)
                    {
                        if (physGroup[j] != null)
                            checkedGrids.Add(physGroup[j].EntityId);
                    }
                    continue;
                }

                var rawLocal = grid.LocalAABB;
                if (rawLocal.Max.X <= rawLocal.Min.X || rawLocal.Max.Y <= rawLocal.Min.Y || rawLocal.Max.Z <= rawLocal.Min.Z)
                    continue;

                var localAabb = new BoundingBoxD(rawLocal.Min, rawLocal.Max);
                var gridObb = MyOrientedBoundingBoxD.Create(localAabb, grid.WorldMatrix);

                // Vertical filter for both tiers: ignore grids wholly below the keel margin or wholly above the mast margin.
                MatrixD rot = MatrixD.CreateFromQuaternion(gridObb.Orientation);
                double cUp = Vector3D.Dot(gridObb.Center - coords, up);
                double rUp = Math.Abs(Vector3D.Dot(rot.Right, up)) * gridObb.HalfExtent.X
                    + Math.Abs(Vector3D.Dot(rot.Up, up)) * gridObb.HalfExtent.Y
                    + Math.Abs(Vector3D.Dot(rot.Backward, up)) * gridObb.HalfExtent.Z;
                if (cUp + rUp < GoloMinUp || cUp - rUp > GoloMaxUp)
                    continue;

                string name = !string.IsNullOrEmpty(grid.DisplayName) ? grid.DisplayName : grid.CustomName ?? grid.EntityId.ToString();

                if (IsOurNpcShipOrWreck(grid))
                {
                    double edgeDist = DistancePointToObb(coords, gridObb);
                    if (edgeDist < NpcClearRadius)
                    {
                        blockerEntityId = grid.EntityId;
                        blockerInfo = "NPC ship/wreck '" + name + "' (hull " + (int)Math.Round(edgeDist) + " m from spawn)";
                        return false;
                    }
                    continue;
                }

                bool hitSpawn = gridObb.Intersects(ref spawnBox);
                bool hitLane = !hitSpawn && gridObb.Intersects(ref departureBox);
                if (hitSpawn || hitLane)
                {
                    double edgeDist = DistancePointToObb(coords, gridObb);
                    blockerEntityId = grid.EntityId;
                    blockerInfo = "grid '" + name + "' in " + (hitSpawn ? "spawn box" : "departure lane") + " (hull " + (int)Math.Round(edgeDist) + " m from spawn)";
                    return false;
                }
            }

            return true;
        }

        private static bool TryFindPortHeading(List<IMyEntity> entities, Vector3D coords, string spawnGroup, out CachedHeading heading)
        {
            heading = default(CachedHeading);
            string originPortGroup = null;
            if (!string.IsNullOrEmpty(spawnGroup) && spawnGroup.StartsWith("WW2-CargoShip-", StringComparison.Ordinal))
            {
                string[] parts = spawnGroup.Split('-');
                if (parts.Length >= 4)
                    originPortGroup = "WW2-Port-" + parts[2];
            }

            IMyCubeGrid bestPort = null;
            double bestDistSq = double.MaxValue;
            bool matchedOrigin = false;

            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed || !IsStaticSite(grid))
                    continue;

                string siteGroup = SupplySites.SpawnGroupOf(grid);
                bool isOrigin = originPortGroup != null && string.Equals(siteGroup, originPortGroup, StringComparison.Ordinal);
                double dSq = Vector3D.DistanceSquared(coords, grid.GetPosition());

                if (isOrigin)
                {
                    if (!matchedOrigin || dSq < bestDistSq)
                    {
                        matchedOrigin = true;
                        bestDistSq = dSq;
                        bestPort = grid;
                    }
                }
                else if (!matchedOrigin && dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPort = grid;
                }
            }

            if (bestPort == null)
                return false;

            if (portHeadingCache.TryGetValue(bestPort.EntityId, out heading))
                return true;

            rcBuf.Clear();
            bestPort.GetBlocks(rcBuf, b => b.FatBlock is IMyRemoteControl);
            IMyRemoteControl rc = rcBuf.Count > 0 ? rcBuf[0].FatBlock as IMyRemoteControl : null;
            rcBuf.Clear();

            if (rc != null)
            {
                heading = new CachedHeading
                {
                    Forward = rc.WorldMatrix.Forward,
                    Up = rc.WorldMatrix.Up
                };
                portHeadingCache[bestPort.EntityId] = heading;
                return true;
            }

            heading = new CachedHeading
            {
                Forward = bestPort.WorldMatrix.Forward,
                Up = bestPort.WorldMatrix.Up
            };
            return true;
        }

        private static bool IsOurNpcShipOrWreck(IMyCubeGrid grid)
        {
            string group = SupplySites.SpawnGroupOf(grid);
            if (!string.IsNullOrEmpty(group))
            {
                if (group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal)
                    || group.EndsWith("-Wreck", StringComparison.Ordinal)
                    || group.IndexOf("-Wreck-", StringComparison.Ordinal) >= 0)
                    return true;
                if (ContainsShipHullName(group))
                    return true;
                string prefab = SupplySites.PrefabOf(grid);
                if (!string.IsNullOrEmpty(prefab) && ContainsShipHullName(prefab))
                    return true;
                return false;
            }

            // Split-off large hull fragments owned by a closed NPC faction (GRAY/GREEN/etc.).
            if (grid.GridSizeEnum == MyCubeSize.Large && grid.BigOwners != null && grid.BigOwners.Count > 0)
            {
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
                if (faction != null && !faction.AcceptHumans)
                    return true;
            }

            return false;
        }

        private static bool ContainsShipHullName(string text)
        {
            for (int i = 0; i < ShipHullNames.Length; i++)
            {
                if (text.IndexOf(ShipHullNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static double DistancePointToObb(Vector3D point, MyOrientedBoundingBoxD obb)
        {
            Quaternion inv = Quaternion.Conjugate(obb.Orientation);
            Vector3D local = Vector3D.Transform(point - obb.Center, inv);
            double dx = Math.Max(Math.Abs(local.X) - obb.HalfExtent.X, 0.0);
            double dy = Math.Max(Math.Abs(local.Y) - obb.HalfExtent.Y, 0.0);
            double dz = Math.Max(Math.Abs(local.Z) - obb.HalfExtent.Z, 0.0);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static bool TryNormalize(Vector3D? v, out Vector3D result)
        {
            if (v.HasValue && v.Value.LengthSquared() > 1e-8)
            {
                result = Vector3D.Normalize(v.Value);
                return true;
            }
            result = Vector3D.Zero;
            return false;
        }

        private static Vector3D ProjectPerp(Vector3D v, Vector3D up)
        {
            Vector3D proj = Vector3D.Reject(v, up);
            return proj.LengthSquared() > 1e-8 ? Vector3D.Normalize(proj) : Vector3D.Zero;
        }

        private static string QuantizeKey(Vector3D coords)
        {
            return ((long)Math.Round(coords.X / 10.0)) + "," + ((long)Math.Round(coords.Y / 10.0)) + "," + ((long)Math.Round(coords.Z / 10.0));
        }

        private static bool IsStaticSite(IMyCubeGrid grid)
        {
            if (grid == null || !grid.IsStatic)
                return false;
            string group = SupplySites.SpawnGroupOf(grid);
            if (IsSiteGroup(group))
                return true;
            return IsPortGridName(grid.CustomName);
        }

        private static bool IsSiteGroup(string group)
        {
            if (string.IsNullOrEmpty(group))
                return false;
            if (SupplySites.Find(group) != null)
                return true;
            return group.StartsWith("WW2-Port-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Spain-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Airfield-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Depot-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Factory-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Hangar-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Garage-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Ammo", StringComparison.Ordinal)
                || group.StartsWith("WW2-Manufactory-", StringComparison.Ordinal);
        }

        private static bool IsPortGridName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return name.StartsWith("Port ", StringComparison.Ordinal)
                || name.StartsWith("Port of ", StringComparison.Ordinal)
                || name == "La Spezia";
        }
    }
}
