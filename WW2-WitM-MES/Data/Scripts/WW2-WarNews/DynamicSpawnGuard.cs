using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Dynamic encounter pacing guard (MES v2.77.02 CustomApiConditions + RegisterSuccessfulSpawnAction).
    // Applies to dynamic warships (SpawnConditions-Ships.sbc), ambient planes (SpawnConditions-AmbientPlanes.sbc) and dynamic land installations / shallow wrecks
    // (SpawnConditions-Installations.sbc, SpawnConditions-Garages.sbc). Never touches static sites, defense,
    // offense, raids, escorts, cargo ships, or cleanup rules.
    public static class DynamicSpawnGuard
    {
        public const string ShipConditionName = "WitM_DynamicShipGate";
        public const string LandConditionName = "WitM_DynamicLandGate";
        public const string PlaneConditionName = "WitM_AmbientPlaneGate";

        // Dynamic warship limits.
        public const int MaxActiveShipsNearPlayer = 2;
        public const double ShipCapRadius = 15000.0;
        public const double ShipAreaCooldownRadius = 20000.0;
        public const double ShipAreaCooldownSeconds = 1200.0; // 20 min
        public const double ShipPlayerCooldownRadius = 8000.0;
        public const double ShipPlayerCooldownSeconds = 900.0; // 15 min

        // Ambient combat plane limits (SpawnGroups-Planes-Ambient.sbc). A flight or pair is one group. Bounty, strike, retaliation,
        // airfield and recon planes neither count nor are limited here.
        public const int MaxActivePlaneGroupsNearPlayer = 1;
        public const double PlaneCapRadius = 15000.0;
        public const double PlaneAreaCooldownRadius = 20000.0;
        public const double PlaneAreaCooldownSeconds = 1200.0; // 20 min
        public const double PlanePlayerCooldownRadius = 8000.0;
        public const double PlanePlayerCooldownSeconds = 1200.0; // 20 min
        public const double PlaneMinPlayerDistance = 3000.0; // MES keeps the plane this far from the player it spawns for; this covers the others

        // Share of ambient warship and plane spawns that go to what the current War Level unlocked last. MES picks among the
        // groups a check lets through by Frequency (round(Frequency x 10) tickets each), and that cannot change with the War
        // Level, so each spawn check first rolls: this often only the newest level's groups pass, otherwise only the older ones.
        // The Frequencies then only order the older groups (weaker = more common). War Level 1 has nothing older: no roll.
        public const double NewestLevelShare = 0.20;

        // Dynamic land installation & shallow-wreck limits.
        public const int MaxActiveLandNearPlayer = 3;
        public const double LandCapRadius = 15000.0;
        public const double LandAreaCooldownRadius = 15000.0;
        public const double LandAreaCooldownSeconds = 900.0; // 15 min
        public const double LandPlayerCooldownRadius = 8000.0;
        public const double LandPlayerCooldownSeconds = 900.0; // 15 min

        private const double PlayerMatchRadius = 500.0;
        private const double DedupSpawnRadius = 500.0;
        private const double DedupSpawnSeconds = 10.0;

        private struct ShipMeta
        {
            public string Faction;
            public string ShipClass;
            public int Level;   // War Level that unlocks it

            public ShipMeta(string faction, string shipClass, int level)
            {
                Faction = faction;
                ShipClass = shipClass;
                Level = level;
            }
        }

        private struct SpawnRecord
        {
            public Vector3D Pos;
            public double Time;
            public string Faction;
            public string ShipClass;
        }

        private class ShipScanCache
        {
            public int Frame;
            public string CoordKey;
            public double Time;
            public bool AreaBlocked;
            public bool PlayerBlocked;
            public int ActiveShipCount;
        }

        // One roll per MES spawn check (same frame and place), shared by every group that check looks at.
        private class NewestRoll
        {
            public int Frame = -1;
            public string CoordKey;
            public int WarLevel;
            public bool Newest;
        }

        private class LandScanCache
        {
            public int Frame;
            public string CoordKey;
            public double Time;
            public bool Blocked;
        }

        // All 20 dynamic warship SpawnGroup SubtypeIds (SpawnGroups-Ships-{Destroyers,Cruisers,Carriers,Battleships}.sbc).
        private static readonly Dictionary<string, ShipMeta> DynamicWarships = new Dictionary<string, ShipMeta>(StringComparer.Ordinal)
        {
            // Gray
            { "NPC-WW2-Gabbiano", new ShipMeta("Gray", "Gabbiano", 1) },
            { "NPC-WW2-Spica", new ShipMeta("Gray", "Spica", 2) },
            { "NPC-WW2-Spica-Pair", new ShipMeta("Gray", "Spica", 5) },
            { "NPC-WW2-Francesco_Crispi", new ShipMeta("Gray", "Francesco_Crispi", 2) },
            { "NPC-WW2-Francesco_Crispi-Pair", new ShipMeta("Gray", "Francesco_Crispi", 5) },
            { "NPC-WW2-Comandante_Margottini", new ShipMeta("Gray", "Comandante_Margottini", 3) },
            { "NPC-WW2-Comandante_Margottini-Pair", new ShipMeta("Gray", "Comandante_Margottini", 5) },
            { "NPC-WW2-Trento", new ShipMeta("Gray", "Trento", 4) },
            { "NPC-WW2-Zara", new ShipMeta("Gray", "Zara", 4) },
            { "NPC-WW2-Aquila", new ShipMeta("Gray", "Aquila", 5) },
            { "NPC-WW2-Littorio", new ShipMeta("Gray", "Littorio", 5) },
            // Green
            { "NPC-WW2-La_Malouine", new ShipMeta("Green", "La_Malouine", 1) },
            { "NPC-WW2-Bougainville", new ShipMeta("Green", "Bougainville", 2) },
            { "NPC-WW2-Bougainville-Pair", new ShipMeta("Green", "Bougainville", 5) },
            { "NPC-WW2-Le_Triomphant", new ShipMeta("Green", "Le_Triomphant", 3) },
            { "NPC-WW2-Le_Triomphant-Pair", new ShipMeta("Green", "Le_Triomphant", 5) },
            { "NPC-WW2-Emile_Bertin", new ShipMeta("Green", "Emile_Bertin", 4) },
            { "NPC-WW2-Algerie", new ShipMeta("Green", "Algerie", 4) },
            { "NPC-WW2-Bearn", new ShipMeta("Green", "Bearn", 5) },
            { "NPC-WW2-Strasbourg", new ShipMeta("Green", "Strasbourg", 5) },
        };

        private static readonly string[] WarshipHullNames =
        {
            "Gabbiano", "Spica", "Francesco_Crispi", "Comandante_Margottini", "Trento", "Zara", "Aquila", "Littorio",
            "La_Malouine", "Bougainville", "Le_Triomphant", "Emile_Bertin", "Algerie", "Bearn", "Strasbourg"
        };

        private static readonly List<SpawnRecord> recentShipSpawns = new List<SpawnRecord>();
        private static readonly List<SpawnRecord> recentLandSpawns = new List<SpawnRecord>();
        private static readonly List<SpawnRecord> recentPlaneSpawns = new List<SpawnRecord>();
        private static readonly List<SpawnRecord> refusedPlaneSpawns = new List<SpawnRecord>();
        private static readonly Dictionary<long, double> planePlayerCooldowns = new Dictionary<long, double>();
        private static readonly Dictionary<long, double> shipPlayerCooldowns = new Dictionary<long, double>();
        private static readonly Dictionary<long, double> landPlayerCooldowns = new Dictionary<long, double>();

        private static readonly ShipScanCache shipCache = new ShipScanCache();
        private static readonly LandScanCache landCache = new LandScanCache();
        private static readonly LandScanCache planeCache = new LandScanCache();
        private static readonly NewestRoll shipRoll = new NewestRoll();
        private static readonly NewestRoll planeRoll = new NewestRoll();
        private static readonly List<IMyPlayer> playerBuf = new List<IMyPlayer>();
        private static readonly List<IMySlimBlock> blockBuf = new List<IMySlimBlock>();
        private static readonly List<IMyCubeGrid> groupBuf = new List<IMyCubeGrid>();
        private static readonly HashSet<long> seenGrids = new HashSet<long>();

        private static bool registered;
        private static bool spawnActionRegistered;
        private static Func<string, string, string, Vector3D, bool> shipCallback;
        private static Func<string, string, string, Vector3D, bool> landCallback;
        private static Func<string, string, string, Vector3D, bool> planeCallback;
        private static Action<IMyCubeGrid> spawnCallback;

        public static void Register(MesApiLite mes)
        {
            if (registered || mes == null || !mes.HasCustomSpawnConditions)
                return;
            shipCallback = CheckDynamicShip;
            landCallback = CheckDynamicLand;
            planeCallback = CheckAmbientPlane;
            mes.RegisterCustomSpawnCondition(true, ShipConditionName, shipCallback);
            mes.RegisterCustomSpawnCondition(true, LandConditionName, landCallback);
            mes.RegisterCustomSpawnCondition(true, PlaneConditionName, planeCallback);
            if (mes.HasSpawnApi)
            {
                spawnCallback = OnSpawn;
                mes.RegisterSuccessfulSpawnAction(spawnCallback, true);
                spawnActionRegistered = true;
            }
            registered = true;
            SupplySession.Log("registered dynamic spawn guards (" + ShipConditionName + ", " + LandConditionName + ", " + PlaneConditionName + ")");
        }

        public static void Unregister(MesApiLite mes)
        {
            if (!registered)
                return;
            if (mes != null)
            {
                if (mes.HasCustomSpawnConditions)
                {
                    mes.RegisterCustomSpawnCondition(false, ShipConditionName, shipCallback);
                    mes.RegisterCustomSpawnCondition(false, LandConditionName, landCallback);
                    mes.RegisterCustomSpawnCondition(false, PlaneConditionName, planeCallback);
                }
                if (spawnActionRegistered && spawnCallback != null)
                    mes.RegisterSuccessfulSpawnAction(spawnCallback, false);
            }
            registered = false;
            spawnActionRegistered = false;
            shipCallback = null;
            landCallback = null;
            planeCallback = null;
            spawnCallback = null;
            recentShipSpawns.Clear();
            recentLandSpawns.Clear();
            shipPlayerCooldowns.Clear();
            landPlayerCooldowns.Clear();
            recentPlaneSpawns.Clear();
            refusedPlaneSpawns.Clear();
            planePlayerCooldowns.Clear();
            shipCache.Frame = -1;
            shipCache.CoordKey = null;
            shipRoll.Frame = -1;
            planeRoll.Frame = -1;
            planeCache.Frame = -1;
            landCache.Frame = -1;
            landCache.CoordKey = null;
        }

        private static bool CheckDynamicShip(string spawnGroup, string conditionId, string spawnType, Vector3D coords)
        {
            try
            {
                int frame = MyAPIGateway.Session != null ? MyAPIGateway.Session.GameplayFrameCounter : -1;
                string key = QuantizeKey(coords);
                double now = WarNewsSession.Instance != null ? WarNewsSession.Now() : 0.0;

                if (shipCache.Frame != frame || shipCache.CoordKey != key || Math.Abs(shipCache.Time - now) > 0.01)
                    RefreshShipCache(frame, key, now, coords);

                if (shipCache.AreaBlocked || shipCache.PlayerBlocked || shipCache.ActiveShipCount >= MaxActiveShipsNearPlayer)
                    return false;

                ShipMeta meta;
                if (!DynamicWarships.TryGetValue(spawnGroup, out meta))
                    return true;
                if (shipRoll.Frame != frame || shipRoll.CoordKey != key)
                {
                    Roll(shipRoll, frame, key);
                    if (shipRoll.Newest && shipRoll.WarLevel > 1)
                        shipRoll.Newest = WaterCoverage(coords) >= (shipRoll.WarLevel == 4 ? CruiserWaterCoverage : DestroyerWaterCoverage);
                }
                return PassesRoll(shipRoll, meta.Level, 5);
            }
            catch (Exception e)
            {
                SupplySession.Log("DynamicSpawnGuard ship check failed: " + e.Message);
                return true;
            }
        }

        private static void Roll(NewestRoll roll, int frame, string key)
        {
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            roll.Frame = frame;
            roll.CoordKey = key;
            roll.WarLevel = level;
            roll.Newest = MyUtils.GetRandomDouble(0.0, 1.0) < NewestLevelShare;
        }

        // lastUnlock: the last War Level that unlocks anything of this kind.
        private static bool PassesRoll(NewestRoll roll, int groupLevel, int lastUnlock)
        {
            int newest = Math.Min(roll.WarLevel, lastUnlock);
            return newest <= 1 || (groupLevel >= newest) == roll.Newest;
        }

        // Where the newest ships need more open water than there is, the older ones spawn instead of nothing.
        // Keep equal to [MinWaterCoverage] in SpawnConditions-Ships.sbc (Cruisers-WL4; Destroyers-WL2, -WL3, -Pair-WL5).
        private const double CruiserWaterCoverage = 0.65;
        private const double DestroyerWaterCoverage = 0.5;

        // The same 96 points as MES World/EnvironmentEvaluation.cs WaterInSurroundingAreaRatio: 8 directions, every 1 km to 11 km.
        private static double WaterCoverage(Vector3D coords)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(coords);
            if (planet == null)
                return 0;
            Vector3D centre = planet.PositionComp.WorldAABB.Center;
            double sea = planet.MinimumRadius * NpcCleanupSession.SeaRadius;
            Vector3D up = Vector3D.Normalize(coords - centre);
            MatrixD frame = MatrixD.CreateWorld(coords, Vector3D.CalculatePerpendicularVector(up), up);
            int hits = 0;
            for (int d = 0; d < 8; d++)
            {
                double angle = d * Math.PI / 4.0;
                Vector3D dir = frame.Forward * Math.Cos(angle) + frame.Right * Math.Sin(angle);
                for (int j = 0; j < 12; j++)
                {
                    Vector3D surface = planet.GetClosestSurfacePointGlobal(coords + dir * (j * 1000.0));
                    if (Vector3D.DistanceSquared(surface, centre) < sea * sea)
                        hits++;
                }
            }
            return hits / 96.0;
        }

        private static bool CheckAmbientPlane(string spawnGroup, string conditionId, string spawnType, Vector3D coords)
        {
            try
            {
                int frame = MyAPIGateway.Session != null ? MyAPIGateway.Session.GameplayFrameCounter : -1;
                string key = QuantizeKey(coords);
                if (planeCache.Frame != frame || planeCache.CoordKey != key)
                {
                    planeCache.Frame = frame;
                    planeCache.CoordKey = key;
                    planeCache.Blocked = PlaneBlocked(coords, WarNewsSession.Instance != null ? WarNewsSession.Now() : 0.0);
                }
                if (planeCache.Blocked)
                    return false;
                if (planeRoll.Frame != frame || planeRoll.CoordKey != key)
                    Roll(planeRoll, frame, key);
                // Condition names end in the War Level that unlocks the plane: -WL1 to -WL4.
                return PassesRoll(planeRoll, conditionId[conditionId.Length - 1] - '0', 4);
            }
            catch (Exception e)
            {
                SupplySession.Log("DynamicSpawnGuard plane check failed: " + e.Message);
                return false;
            }
        }

        public static bool IsAmbientPlaneGroup(string group)
        {
            return group != null && group.StartsWith("NPC-WW2-Ambient-", StringComparison.Ordinal);
        }

        private static bool PlaneBlocked(Vector3D coords, double now)
        {
            PruneRecords(recentPlaneSpawns, now, PlaneAreaCooldownSeconds);
            for (int i = 0; i < recentPlaneSpawns.Count; i++)
                if (Vector3D.DistanceSquared(coords, recentPlaneSpawns[i].Pos) <= PlaneAreaCooldownRadius * PlaneAreaCooldownRadius)
                    return true;

            double last;
            long playerId = NearestOnlinePlayer(coords, PlayerMatchRadius);
            if (playerId != 0 && planePlayerCooldowns.TryGetValue(playerId, out last) && now >= last && now - last < PlanePlayerCooldownSeconds)
                return true;

            var sphere = new BoundingSphereD(coords, PlaneCapRadius);
            var entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
            if (entities == null)
                return false;
            // A flight is one group, so planes are counted per spawn group name (two flights of the same name count as one).
            var alive = new HashSet<string>();
            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed || grid.IsStatic || grid.GridSizeEnum != MyCubeSize.Small)
                    continue;
                string group = SupplySites.SpawnGroupOf(grid);
                if (!IsAmbientPlaneGroup(group) || alive.Contains(group) || !IsNpcMajorityOwned(grid)
                    || PlaneCrash.IsDown(grid.EntityId) || !IsNpcAlive(grid))
                    continue;
                alive.Add(group);
            }
            return alive.Count >= MaxActivePlaneGroupsNearPlayer;
        }

        private static void OnPlaneSpawn(IMyCubeGrid grid, string group, Vector3D pos, double now)
        {
            // MES reports every plane of a flight; the first one decides for all.
            if (IsDuplicateRecent(recentPlaneSpawns, pos, now, "", group))
                return;
            bool refused = IsDuplicateRecent(refusedPlaneSpawns, pos, now, "", group);
            if (!refused)
            {
                refused = NearestOnlinePlayer(pos, PlaneMinPlayerDistance) != 0;
                var record = new SpawnRecord { Pos = pos, Time = now, Faction = "", ShipClass = group };
                PruneRecords(refusedPlaneSpawns, now, DedupSpawnSeconds);
                (refused ? refusedPlaneSpawns : recentPlaneSpawns).Add(record);
                if (!refused)
                    StampNearbyPlayers(planePlayerCooldowns, pos, PlanePlayerCooldownRadius, now);
                planeCache.Frame = -1;
            }
            if (!refused)
                return;
            // Another player is too close: take it away again, before it has done anything.
            var parts = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, parts);
            MyAPIGateway.Utilities.InvokeOnGameThread(() =>
            {
                foreach (var part in parts)
                    if (part != null && !part.Closed)
                        part.Close();
            });
        }

        private static bool CheckDynamicLand(string spawnGroup, string conditionId, string spawnType, Vector3D coords)
        {
            try
            {
                int frame = MyAPIGateway.Session != null ? MyAPIGateway.Session.GameplayFrameCounter : -1;
                string key = QuantizeKey(coords);
                double now = WarNewsSession.Instance != null ? WarNewsSession.Now() : 0.0;

                if (landCache.Frame != frame || landCache.CoordKey != key || Math.Abs(landCache.Time - now) > 0.01)
                    RefreshLandCache(frame, key, now, coords);

                return !landCache.Blocked;
            }
            catch (Exception e)
            {
                SupplySession.Log("DynamicSpawnGuard land check failed: " + e.Message);
                return true;
            }
        }

        private static void RefreshShipCache(int frame, string key, double now, Vector3D coords)
        {
            shipCache.Frame = frame;
            shipCache.CoordKey = key;
            shipCache.Time = now;
            shipCache.AreaBlocked = false;
            shipCache.PlayerBlocked = false;
            shipCache.ActiveShipCount = 0;

            PruneRecords(recentShipSpawns, now, ShipAreaCooldownSeconds);

            double areaSq = ShipAreaCooldownRadius * ShipAreaCooldownRadius;

            for (int i = 0; i < recentShipSpawns.Count; i++)
            {
                var r = recentShipSpawns[i];
                double age = now - r.Time;
                if (age < 0)
                    continue;
                double dSq = Vector3D.DistanceSquared(coords, r.Pos);
                if (age < ShipAreaCooldownSeconds && dSq <= areaSq)
                    shipCache.AreaBlocked = true;
            }

            long playerId = NearestOnlinePlayer(coords, PlayerMatchRadius);
            double lastPlayerSpawn;
            if (playerId != 0 && shipPlayerCooldowns.TryGetValue(playerId, out lastPlayerSpawn))
            {
                double age = now - lastPlayerSpawn;
                if (age >= 0 && age < ShipPlayerCooldownSeconds)
                    shipCache.PlayerBlocked = true;
            }

            if (shipCache.AreaBlocked || shipCache.PlayerBlocked)
                return;

            var sphere = new BoundingSphereD(coords, ShipCapRadius);
            var entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
            if (entities == null)
                return;

            seenGrids.Clear();
            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed || grid.Physics == null)
                    continue;
                if (grid.IsStatic || grid.GridSizeEnum != MyCubeSize.Large)
                    continue;
                if (!seenGrids.Add(grid.EntityId))
                    continue;

                if (!IsNpcMajorityOwned(grid))
                    continue;

                string group = SupplySites.SpawnGroupOf(grid);
                string shipClass;
                if (!TryGetCombatShipClass(group, out shipClass))
                    continue;

                // Deduplicate multi-grid mechanical links so one ship counts once.
                groupBuf.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, groupBuf);
                for (int j = 0; j < groupBuf.Count; j++)
                    if (groupBuf[j] != null)
                        seenGrids.Add(groupBuf[j].EntityId);
                groupBuf.Clear();

                if (!IsNpcAlive(grid))
                    continue;

                shipCache.ActiveShipCount++;
            }
            seenGrids.Clear();
        }

        private static void RefreshLandCache(int frame, string key, double now, Vector3D coords)
        {
            landCache.Frame = frame;
            landCache.CoordKey = key;
            landCache.Time = now;
            landCache.Blocked = false;

            PruneRecords(recentLandSpawns, now, LandAreaCooldownSeconds);

            double areaSq = LandAreaCooldownRadius * LandAreaCooldownRadius;
            for (int i = 0; i < recentLandSpawns.Count; i++)
            {
                var r = recentLandSpawns[i];
                double age = now - r.Time;
                if (age >= 0 && age < LandAreaCooldownSeconds && Vector3D.DistanceSquared(coords, r.Pos) <= areaSq)
                {
                    landCache.Blocked = true;
                    return;
                }
            }

            long playerId = NearestOnlinePlayer(coords, PlayerMatchRadius);
            double lastPlayerSpawn;
            if (playerId != 0 && landPlayerCooldowns.TryGetValue(playerId, out lastPlayerSpawn))
            {
                double age = now - lastPlayerSpawn;
                if (age >= 0 && age < LandPlayerCooldownSeconds)
                {
                    landCache.Blocked = true;
                    return;
                }
            }

            var sphere = new BoundingSphereD(coords, LandCapRadius);
            var entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
            if (entities == null)
                return;

            int count = 0;
            seenGrids.Clear();
            for (int i = 0; i < entities.Count; i++)
            {
                var grid = entities[i] as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Closed || !grid.IsStatic)
                    continue;
                if (!seenGrids.Add(grid.EntityId))
                    continue;
                if (!IsNpcMajorityOwned(grid))
                    continue;

                string group = SupplySites.SpawnGroupOf(grid);
                if (!IsDynamicLandGroup(group))
                    continue;

                count++;
                if (count >= MaxActiveLandNearPlayer)
                {
                    landCache.Blocked = true;
                    break;
                }
            }
            seenGrids.Clear();
        }

        private static void OnSpawn(IMyCubeGrid grid)
        {
            try
            {
                if (grid == null || grid.MarkedForClose)
                    return;
                string group = SupplySites.SpawnGroupOf(grid);
                if (string.IsNullOrEmpty(group))
                    return;

                double now = WarNewsSession.Instance != null ? WarNewsSession.Now() : 0.0;
                Vector3D pos = grid.GetPosition();

                if (IsAmbientPlaneGroup(group))
                {
                    OnPlaneSpawn(grid, group, pos, now);
                    return;
                }

                ShipMeta meta;
                if (DynamicWarships.TryGetValue(group, out meta))
                {
                    PruneRecords(recentShipSpawns, now, ShipAreaCooldownSeconds);
                    if (!IsDuplicateRecent(recentShipSpawns, pos, now, meta.Faction, meta.ShipClass))
                    {
                        recentShipSpawns.Add(new SpawnRecord
                        {
                            Pos = pos,
                            Time = now,
                            Faction = meta.Faction,
                            ShipClass = meta.ShipClass
                        });
                    }
                    StampNearbyPlayers(shipPlayerCooldowns, pos, ShipPlayerCooldownRadius, now);
                    shipCache.Frame = -1;
                    return;
                }

                if (IsDynamicLandGroup(group))
                {
                    PruneRecords(recentLandSpawns, now, LandAreaCooldownSeconds);
                    if (!IsDuplicateRecent(recentLandSpawns, pos, now, "", group))
                    {
                        recentLandSpawns.Add(new SpawnRecord
                        {
                            Pos = pos,
                            Time = now,
                            Faction = "",
                            ShipClass = group
                        });
                    }
                    StampNearbyPlayers(landPlayerCooldowns, pos, LandPlayerCooldownRadius, now);
                    landCache.Frame = -1;
                }
            }
            catch (Exception e)
            {
                SupplySession.Log("DynamicSpawnGuard OnSpawn failed: " + e.Message);
            }
        }

        // Recognizes dynamic warships plus live Raid, Escort, Bounty, and Recon combat ships.
        // Excludes cargo ships and wrecks.
        public static bool TryGetCombatShipClass(string group, out string shipClass)
        {
            shipClass = null;
            if (string.IsNullOrEmpty(group))
                return false;

            ShipMeta meta;
            if (DynamicWarships.TryGetValue(group, out meta))
            {
                shipClass = meta.ShipClass;
                return true;
            }

            if (group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal)
                || group.EndsWith("-Wreck", StringComparison.Ordinal)
                || group.IndexOf("-Wreck-", StringComparison.Ordinal) >= 0)
                return false;

            for (int i = 0; i < WarshipHullNames.Length; i++)
            {
                if (group.IndexOf(WarshipHullNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    shipClass = WarshipHullNames[i];
                    return true;
                }
            }
            return false;
        }

        // Dynamic land installations and shallow-water wrecks (PlanetaryInstallation spawner).
        // Excludes static ports, airfields, depots, Spain, and recon wrecks.
        public static bool IsDynamicLandGroup(string group)
        {
            if (string.IsNullOrEmpty(group))
                return false;
            if (group.StartsWith("WW2-Port-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Airfield-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Depot-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Spain-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Recon-", StringComparison.Ordinal))
                return false;

            return group.StartsWith("WW2-Factory-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Hangar-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Garage", StringComparison.Ordinal)
                || group.StartsWith("NPC-WW2-Ammo-Depot-", StringComparison.Ordinal)
                || group.StartsWith("WW2-Manufactory-", StringComparison.Ordinal)
                || group.EndsWith("-Wreck", StringComparison.Ordinal)
                || group.IndexOf("-Wreck-", StringComparison.Ordinal) >= 0;
        }

        // A ship or plane counts as alive while it has a working Remote Control AND at least one working thruster,
        // gyro, gun, or weapon sorter. Triggers-Sinking.sbc turns all of those off when a ship sinks.
        private static bool IsNpcAlive(IMyCubeGrid grid)
        {
            bool hasRc = false;
            bool hasCombatOrMove = false;
            blockBuf.Clear();
            grid.GetBlocks(blockBuf, b => b.FatBlock != null && b.FatBlock.IsWorking);
            for (int i = 0; i < blockBuf.Count; i++)
            {
                var fb = blockBuf[i].FatBlock;
                if (!hasRc && fb is IMyRemoteControl)
                {
                    hasRc = true;
                }
                else if (!hasCombatOrMove)
                {
                    if (fb is IMyThrust || fb is IMyGyro || fb is IMyUserControllableGun)
                    {
                        hasCombatOrMove = true;
                    }
                    else if (fb is IMyConveyorSorter)
                    {
                        string sub = fb.BlockDefinition.SubtypeName;
                        if (sub != "LargeBlockConveyorSorter" && sub != "MediumBlockConveyorSorter")
                            hasCombatOrMove = true;
                    }
                }
                if (hasRc && hasCombatOrMove)
                    break;
            }
            blockBuf.Clear();
            return hasRc && hasCombatOrMove;
        }

        private static bool IsNpcMajorityOwned(IMyCubeGrid grid)
        {
            if (grid.BigOwners == null || grid.BigOwners.Count == 0)
                return false;
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
            return faction != null && !faction.AcceptHumans;
        }

        private static long NearestOnlinePlayer(Vector3D coords, double maxRadius)
        {
            playerBuf.Clear();
            MyAPIGateway.Players.GetPlayers(playerBuf, p => p != null && !p.IsBot && p.SteamUserId != 0);
            long bestId = 0;
            double bestSq = maxRadius * maxRadius;
            for (int i = 0; i < playerBuf.Count; i++)
            {
                var p = playerBuf[i];
                double dSq = Vector3D.DistanceSquared(coords, p.GetPosition());
                if (dSq <= bestSq)
                {
                    bestSq = dSq;
                    bestId = p.IdentityId;
                }
            }
            playerBuf.Clear();
            return bestId;
        }

        private static void StampNearbyPlayers(Dictionary<long, double> map, Vector3D pos, double radius, double now)
        {
            playerBuf.Clear();
            MyAPIGateway.Players.GetPlayers(playerBuf, p => p != null && !p.IsBot && p.SteamUserId != 0);
            double rSq = radius * radius;
            for (int i = 0; i < playerBuf.Count; i++)
            {
                var p = playerBuf[i];
                if (Vector3D.DistanceSquared(pos, p.GetPosition()) <= rSq)
                    map[p.IdentityId] = now;
            }
            playerBuf.Clear();
        }

        private static void PruneRecords(List<SpawnRecord> list, double now, double maxAge)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                double age = now - list[i].Time;
                if (age < 0 || age > maxAge)
                    list.RemoveAt(i);
            }
        }

        private static bool IsDuplicateRecent(List<SpawnRecord> list, Vector3D pos, double now, string faction, string shipClass)
        {
            double rSq = DedupSpawnRadius * DedupSpawnRadius;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var r = list[i];
                double age = now - r.Time;
                if (age >= 0 && age <= DedupSpawnSeconds
                    && string.Equals(r.Faction, faction, StringComparison.Ordinal)
                    && string.Equals(r.ShipClass, shipClass, StringComparison.Ordinal)
                    && Vector3D.DistanceSquared(pos, r.Pos) <= rSq)
                    return true;
            }
            return false;
        }

        private static string QuantizeKey(Vector3D coords)
        {
            return ((long)Math.Round(coords.X / 10.0)) + "," + ((long)Math.Round(coords.Y / 10.0)) + "," + ((long)Math.Round(coords.Z / 10.0));
        }
    }
}
