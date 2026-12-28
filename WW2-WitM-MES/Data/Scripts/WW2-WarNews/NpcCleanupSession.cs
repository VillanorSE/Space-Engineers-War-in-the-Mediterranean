using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    [ProtoContract]
    public class NpcCleanupEntry
    {
        [ProtoMember(1)] public long EntityId;
        [ProtoMember(2)] public double FirstSeen;
        [ProtoMember(3)] public double DeadSince = -1;
        [ProtoMember(4)] public double StillSince = -1;
        [ProtoMember(5)] public double MoveTime;
        [ProtoMember(6)] public double MoveX;
        [ProtoMember(7)] public double MoveY;
        [ProtoMember(8)] public double MoveZ;
        [ProtoMember(9)] public bool HadThrusters;
        [ProtoMember(10)] public bool HadHangarPlane;
        [ProtoMember(11)] public bool IsFragment;
    }

    [ProtoContract]
    public class NpcCleanupState
    {
        [ProtoMember(1)] public List<NpcCleanupEntry> Entries = new List<NpcCleanupEntry>();
    }

    // Server-side safety sweeper for NPC grids that MES v2.77.02 cannot clean reliably:
    // - downed/terminated planes and disabled/dead-RC ground vehicles (including on an empty server);
    // - dead-in-the-water, sunk, unowned, or no-RC warships and stuck Golos;
    // - broken-off NPC hull pieces (CreateGridForSplit drops ModStorageComponent, so MES OnlyCleanNpcsFromMes skips them);
    // - crippled, emptied, or aged dynamic installations (avoids MES's inverted CleanupUnpoweredOverride bug,
    //   empty-server timer reset bug, and DespawnGrid ForceRemove bypassing ownership on docked player grids).
    // Never removes any grid (or physically linked group) with a human owner, partial owner, seated human player,
    // permanent static site, or active Bounty / Recon / Spain contract target.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class NpcCleanupSession : MySessionComponentBase
    {
        public const string StateVariable = "WW2-NpcCleanup-State";
        public const int ScanIntervalTicks = 600;                 // 10 s

        public const double FragmentDelaySeconds = 180;           // 3 min
        public const double FragmentClearRange = 1000;            // 1 km

        public const double PlaneDeadDelaySeconds = 300;          // 5 min
        public const double PlaneClearRange = 2000;               // 2 km
        public const double PlaneStillSeconds = 60;               // 1 min lying still -> dead
        public const double PlaneStillSpeed = 3.0;                // m/s

        public const double GroundDeadDelaySeconds = 300;         // 5 min
        public const double GroundClearRange = 1500;              // 1.5 km
        public const double DepotGarageDeadDelaySeconds = 600;    // 10 min

        public const double ShipDeadDelaySeconds = 600;           // 10 min
        public const double ShipClearRange = 2500;                // 2.5 km
        public const double SeaRadius = 1.02862;                  // WW2-WitM-Planet WaterConfig.xml
        public const double SunkDepth = 4.75;                     // matches Triggers-Sinking.sbc
        public const double GoloStuckSeconds = 900;               // 15 min (> 6 min port unload)
        public const double GoloStuckMove = 15.0;                 // m

        public const double InstallationCrippledDelaySeconds = 900;   // 15 min
        public const double InstallationClearRange = 2500;            // 2.5 km
        public const double HangarMaxAgeSeconds = 10800;              // 3 h
        public const double FactoryMaxAgeSeconds = 14400;             // 4 h
        public const double WreckMaxAgeSeconds = 7200;                // 2 h
        public const double OrphanContractDelaySeconds = 1800;        // 30 min
        public const double HangarPlaneRadius = 150.0;                // m

        // Test hook: 0 during normal play. Tests advance this instead of waiting real minutes.
        public static double TestTimeOffsetSeconds;

        private static readonly string[] WarshipTokens =
        {
            "Gabbiano", "La_Malouine", "Spica", "Francesco_Crispi", "Comandante_Margottini",
            "Bougainville", "Le_Triomphant", "Emile_Bertin", "Algerie", "Trento",
            "Zara", "Aquila", "Bearn", "Littorio", "Strasbourg",
        };

        private enum NpcKind
        {
            None,
            Fragment,
            HangarGarageAmmo,
            FactoryManufactory,
            AmbientWreck,
            DepotGarageBay,
            OrphanContract,
            Golo,
            Warship,
            GroundVehicle,
            Plane,
        }

        private static NpcCleanupSession instance;
        private readonly Dictionary<long, NpcCleanupEntry> entries = new Dictionary<long, NpcCleanupEntry>();
        private readonly HashSet<long> splitHooked = new HashSet<long>();
        private readonly HashSet<long> activeContractIds = new HashSet<long>();
        private readonly HashSet<long> leftoverIds = new HashSet<long>();
        private readonly HashSet<string> siteNames = new HashSet<string>();
        private readonly HashSet<IMyEntity> entityBuf = new HashSet<IMyEntity>();
        private readonly List<IMyCubeGrid> gridBuf = new List<IMyCubeGrid>();
        private readonly List<IMyCubeGrid> physBuf = new List<IMyCubeGrid>();
        private readonly List<IMySlimBlock> blockBuf = new List<IMySlimBlock>();
        private readonly List<IMyPlayer> playerBuf = new List<IMyPlayer>();
        private readonly List<long> dropBuf = new List<long>();
        private bool isServer;
        private bool addHooked;
        private int tick;

        private static double Now()
        {
            return WarNewsSession.Now() + TestTimeOffsetSeconds;
        }

        // Runs one full scan and cleanup pass immediately (for automated tests). Returns grids closed.
        public static int RunPassNow()
        {
            if (instance == null || !instance.isServer)
                return 0;
            return instance.RunPass();
        }

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.IsServer;
            siteNames.Clear();
            foreach (var s in RefreshSites.All)
            {
                string n = SupplySites.GridNameOf(s);
                siteNames.Add(n);
                siteNames.Add(n + " - Rotor");
            }
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            LoadState();
            MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            addHooked = true;
        }

        public override void SaveData()
        {
            if (!isServer)
                return;
            SaveState();
        }

        protected override void UnloadData()
        {
            if (addHooked && MyAPIGateway.Entities != null)
                MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
            addHooked = false;
            foreach (var id in splitHooked)
            {
                var g = MyAPIGateway.Entities != null ? MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid : null;
                if (g != null)
                    g.OnGridSplit -= OnGridSplit;
            }
            splitHooked.Clear();
            entries.Clear();
            activeContractIds.Clear();
            leftoverIds.Clear();
            entityBuf.Clear();
            gridBuf.Clear();
            physBuf.Clear();
            blockBuf.Clear();
            playerBuf.Clear();
            dropBuf.Clear();
            instance = null;
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer)
                return;
            tick++;
            if (tick % ScanIntervalTicks != 0)
                return;
            try
            {
                RunPass();
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] pass error: " + e);
            }
        }

        private void OnEntityAdd(IMyEntity entity)
        {
            var grid = entity as IMyCubeGrid;
            if (grid == null || grid.MarkedForClose || grid.Closed)
                return;
            TryHookSplit(grid);
        }

        private void TryHookSplit(IMyCubeGrid grid)
        {
            if (grid == null || splitHooked.Contains(grid.EntityId) || grid.MarkedForClose || grid.Closed)
                return;
            string group = SupplySites.SpawnGroupOf(grid);
            string prefab = SupplySites.PrefabOf(grid);
            if (!IsTrackedNpcCandidate(grid, group, prefab))
                return;
            if (IsPermanentSite(grid, group))
                return;
            if (HasAnyHumanOwner(grid))
                return;
            grid.OnGridSplit += OnGridSplit;
            splitHooked.Add(grid.EntityId);
        }

        private void OnGridSplit(IMyCubeGrid original, IMyCubeGrid split)
        {
            try
            {
                if (!isServer || original == null || split == null || split.MarkedForClose || split.Closed)
                    return;
                string origGroup = SupplySites.SpawnGroupOf(original);
                string origPrefab = SupplySites.PrefabOf(original);
                if (!IsTrackedNpcCandidate(original, origGroup, origPrefab))
                    return;
                if (IsPermanentSite(original, origGroup) || HasAnyHumanOwner(original))
                    return;
                if (HasAnyHumanOwner(split) || IsPermanentSite(split, SupplySites.SpawnGroupOf(split)))
                    return;
                if (entries.ContainsKey(split.EntityId))
                    return;
                double now = Now();
                var pos = split.GetPosition();
                entries[split.EntityId] = new NpcCleanupEntry
                {
                    EntityId = split.EntityId,
                    FirstSeen = now,
                    DeadSince = now,
                    MoveTime = now,
                    MoveX = pos.X,
                    MoveY = pos.Y,
                    MoveZ = pos.Z,
                    IsFragment = true,
                };
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] split error: " + e);
            }
        }

        private int RunPass()
        {
            double now = Now();
            int removed = 0;
            RefreshContractIds();
            playerBuf.Clear();
            MyAPIGateway.Players.GetPlayers(playerBuf, p => p != null && !p.IsBot);

            gridBuf.Clear();
            entityBuf.Clear();
            MyAPIGateway.Entities.GetEntities(entityBuf, e => e is IMyCubeGrid);
            foreach (var e in entityBuf)
            {
                var g = e as IMyCubeGrid;
                if (g != null && !g.MarkedForClose && !g.Closed)
                    gridBuf.Add(g);
            }
            entityBuf.Clear();

            for (int i = 0; i < gridBuf.Count; i++)
            {
                var grid = gridBuf[i];
                if (grid == null || grid.MarkedForClose || grid.Closed)
                    continue;
                TryHookSplit(grid);

                NpcCleanupEntry existing;
                entries.TryGetValue(grid.EntityId, out existing);
                string group = SupplySites.SpawnGroupOf(grid);
                string prefab = SupplySites.PrefabOf(grid);
                bool isFragment = existing != null && existing.IsFragment && string.IsNullOrEmpty(group);

                NpcKind kind = isFragment ? NpcKind.Fragment : Classify(grid, group, prefab);
                if (kind == NpcKind.None)
                    continue;

                if (existing == null)
                {
                    var pos = grid.GetPosition();
                    existing = new NpcCleanupEntry
                    {
                        EntityId = grid.EntityId,
                        FirstSeen = now,
                        MoveTime = now,
                        MoveX = pos.X,
                        MoveY = pos.Y,
                        MoveZ = pos.Z,
                    };
                    entries[grid.EntityId] = existing;
                }

                physBuf.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, physBuf);
                if (!physBuf.Contains(grid))
                    physBuf.Add(grid);

                if (IsProtected(physBuf, group))
                {
                    existing.DeadSince = -1;
                    continue;
                }

                double clearRange;
                string reason = Evaluate(grid, physBuf, existing, kind, group, prefab, now, out clearRange);
                if (reason == null)
                    continue;
                if (HasHumanPlayerNear(grid.GetPosition(), clearRange))
                    continue;

                SupplySession.Log("[cleanup] removing " + kind + " " + (group ?? prefab ?? grid.CustomName ?? grid.EntityId.ToString()) + " (" + reason + ")");
                for (int j = 0; j < physBuf.Count; j++)
                {
                    var part = physBuf[j];
                    if (part != null && !part.MarkedForClose && !part.Closed)
                    {
                        part.Close();
                        removed++;
                    }
                }
                entries.Remove(grid.EntityId);
            }

            // Prune entries and split hooks for grids that no longer exist.
            dropBuf.Clear();
            foreach (var kv in entries)
            {
                var e = MyAPIGateway.Entities.GetEntityById(kv.Key);
                if (e == null || e.MarkedForClose || e.Closed)
                    dropBuf.Add(kv.Key);
            }
            for (int i = 0; i < dropBuf.Count; i++)
                entries.Remove(dropBuf[i]);

            dropBuf.Clear();
            foreach (var id in splitHooked)
            {
                var e = MyAPIGateway.Entities.GetEntityById(id);
                if (e == null || e.MarkedForClose || e.Closed)
                    dropBuf.Add(id);
            }
            for (int i = 0; i < dropBuf.Count; i++)
                splitHooked.Remove(dropBuf[i]);

            gridBuf.Clear();
            physBuf.Clear();
            blockBuf.Clear();
            playerBuf.Clear();
            dropBuf.Clear();
            return removed;
        }

        private string Evaluate(IMyCubeGrid grid, List<IMyCubeGrid> physGroup, NpcCleanupEntry entry, NpcKind kind, string group, string prefab, double now, out double clearRange)
        {
            clearRange = InstallationClearRange;

            if (kind == NpcKind.Fragment)
            {
                clearRange = FragmentClearRange;
                if (entry.DeadSince < 0)
                    entry.DeadSince = now;
                return now - entry.DeadSince >= FragmentDelaySeconds ? "split fragment" : null;
            }

            if (kind == NpcKind.HangarGarageAmmo)
            {
                clearRange = InstallationClearRange;
                bool isMainBuilding = StartsWith(prefab, "NPC-WW2-Hangar")
                    || StartsWith(prefab, "NPC-WW2-Garage")
                    || StartsWith(prefab, "NPC-WW2-Ammo");
                bool isHangarBuilding = StartsWith(prefab, "NPC-WW2-Hangar");
                if (isHangarBuilding && !string.IsNullOrEmpty(group))
                {
                    bool hasPlane = HasUncapturedHangarPlaneNear(grid.GetPosition(), group);
                    if (hasPlane)
                        entry.HadHangarPlane = true;
                    else if (entry.HadHangarPlane)
                        return MarkAndCheckDead(entry, now, InstallationCrippledDelaySeconds, "hangar emptied");
                }
                if (isMainBuilding)
                {
                    string fault = null;
                    if (!HasWorkingPower(physGroup))
                        fault = "no power";
                    else if (!HasWorkingRc(grid))
                        fault = "no remote control";
                    else if (grid.BigOwners.Count == 0)
                        fault = "unowned";
                    if (fault != null)
                        return MarkAndCheckDead(entry, now, InstallationCrippledDelaySeconds, fault);
                    entry.DeadSince = -1;
                }
                else
                {
                    if (grid.BigOwners.Count == 0)
                        return MarkAndCheckDead(entry, now, InstallationCrippledDelaySeconds, "unowned");
                    entry.DeadSince = -1;
                }
                return now - entry.FirstSeen >= HangarMaxAgeSeconds ? "max age" : null;
            }

            if (kind == NpcKind.FactoryManufactory)
            {
                clearRange = InstallationClearRange;
                bool isMainBuilding = StartsWith(prefab, "NPC-WW2-Factory") || StartsWith(prefab, "NPC-WW2-Manufactory");
                if (isMainBuilding)
                {
                    string fault = null;
                    if (!HasWorkingPower(physGroup))
                        fault = "no power";
                    else if (!HasWorkingRc(grid))
                        fault = "no remote control";
                    else if (grid.BigOwners.Count == 0)
                        fault = "unowned";
                    if (fault != null)
                        return MarkAndCheckDead(entry, now, InstallationCrippledDelaySeconds, fault);
                    entry.DeadSince = -1;
                }
                else
                {
                    if (grid.BigOwners.Count == 0)
                        return MarkAndCheckDead(entry, now, InstallationCrippledDelaySeconds, "unowned");
                    entry.DeadSince = -1;
                }
                return now - entry.FirstSeen >= FactoryMaxAgeSeconds ? "max age" : null;
            }

            if (kind == NpcKind.AmbientWreck)
            {
                clearRange = InstallationClearRange;
                return now - entry.FirstSeen >= WreckMaxAgeSeconds ? "wreck max age" : null;
            }

            if (kind == NpcKind.DepotGarageBay)
            {
                clearRange = GroundClearRange;
                string fault = null;
                if (GroundDisable.IsDisabled(grid.EntityId))
                    fault = "disabled";
                else if (!HasWorkingRc(grid))
                    fault = "no remote control";
                else if (grid.BigOwners.Count == 0)
                    fault = "unowned";
                if (fault != null)
                    return MarkAndCheckDead(entry, now, DepotGarageDeadDelaySeconds, fault);
                entry.DeadSince = -1;
                return null;
            }

            if (kind == NpcKind.OrphanContract)
            {
                clearRange = InstallationClearRange;
                if (activeContractIds.Contains(grid.EntityId) || leftoverIds.Contains(grid.EntityId))
                {
                    entry.DeadSince = -1;
                    return null;
                }
                return MarkAndCheckDead(entry, now, OrphanContractDelaySeconds, "orphan contract grid");
            }

            if (kind == NpcKind.Golo || kind == NpcKind.Warship)
            {
                clearRange = ShipClearRange;
                int totalThrusters, workingThrusters;
                CountThrusters(physGroup, out totalThrusters, out workingThrusters);
                if (totalThrusters > 0)
                    entry.HadThrusters = true;

                string fault = null;
                if (IsUnderwater(grid, SunkDepth))
                    fault = "sunk";
                else if (!HasWorkingRc(grid))
                    fault = "no remote control";
                else if (grid.BigOwners.Count == 0)
                    fault = "unowned";
                else if (!HasWorkingPower(physGroup))
                    fault = "no power";
                else if (entry.HadThrusters && workingThrusters == 0)
                    fault = "no propulsion";
                if (fault != null)
                    return MarkAndCheckDead(entry, now, ShipDeadDelaySeconds, fault);
                entry.DeadSince = -1;

                if (kind == NpcKind.Golo)
                {
                    var pos = grid.GetPosition();
                    var prev = new Vector3D(entry.MoveX, entry.MoveY, entry.MoveZ);
                    if (Vector3D.DistanceSquared(pos, prev) >= GoloStuckMove * GoloStuckMove)
                    {
                        entry.MoveTime = now;
                        entry.MoveX = pos.X;
                        entry.MoveY = pos.Y;
                        entry.MoveZ = pos.Z;
                    }
                    else if (now - entry.MoveTime >= GoloStuckSeconds)
                    {
                        return "cargo ship stuck";
                    }
                }
                return null;
            }

            if (kind == NpcKind.GroundVehicle)
            {
                clearRange = GroundClearRange;
                string fault = null;
                if (GroundDisable.IsDisabled(grid.EntityId))
                    fault = "disabled";
                else if (!HasWorkingRc(grid))
                    fault = "no remote control";
                else if (grid.BigOwners.Count == 0)
                    fault = "unowned";
                else if (!HasWorkingPower(physGroup))
                    fault = "no power";
                if (fault != null)
                    return MarkAndCheckDead(entry, now, GroundDeadDelaySeconds, fault);
                entry.DeadSince = -1;
                return null;
            }

            if (kind == NpcKind.Plane)
            {
                clearRange = PlaneClearRange;
                bool still = false;
                if (!grid.IsStatic && grid.Physics != null)
                {
                    double speed = grid.Physics.LinearVelocity.Length();
                    if (speed < PlaneStillSpeed)
                    {
                        if (entry.StillSince < 0)
                            entry.StillSince = now;
                        if (now - entry.StillSince >= PlaneStillSeconds)
                            still = true;
                    }
                    else
                    {
                        entry.StillSince = -1;
                    }
                }

                string fault = null;
                if (PlaneCrash.IsDown(grid.EntityId))
                    fault = "downed plane";
                else if (!HasWorkingRc(grid))
                    fault = "no remote control";
                else if (grid.BigOwners.Count == 0)
                    fault = "unowned";
                else if (still)
                    fault = "crashed/stationary";
                if (fault != null)
                    return MarkAndCheckDead(entry, now, PlaneDeadDelaySeconds, fault);
                entry.DeadSince = -1;
                return null;
            }

            return null;
        }

        private static string MarkAndCheckDead(NpcCleanupEntry entry, double now, double delay, string reason)
        {
            if (entry.DeadSince < 0)
                entry.DeadSince = now;
            return now - entry.DeadSince >= delay ? reason : null;
        }

        private static bool IsTrackedNpcCandidate(IMyCubeGrid grid, string group, string prefab)
        {
            if (PlaneCrash.IsDown(grid.EntityId) || GroundDisable.IsDisabled(grid.EntityId))
                return true;
            return !string.IsNullOrEmpty(group) || !string.IsNullOrEmpty(prefab);
        }

        private static NpcKind Classify(IMyCubeGrid grid, string group, string prefab)
        {
            if (!IsTrackedNpcCandidate(grid, group, prefab))
                return NpcKind.None;

            if (StartsWith(group, "WW2-Port-") || StartsWith(group, "WW2-Airfield-") || StartsWith(group, "WW2-Depot-")
                || group == CargoContracts.CartagenaGroup)
                return NpcKind.None;

            if (StartsWith(group, "WW2-Bounty-") || StartsWith(group, "WW2-Recon-") || StartsWith(group, "WW2-Spain-")
                || StartsWith(group, "WW2-Emplacement-"))
                return NpcKind.OrphanContract;

            if (EndsWith(group, "-Wreck") || EndsWith(group, "-Wreck-Gray") || EndsWith(group, "-Wreck-Green")
                || Contains(prefab, "-Wreck"))
                return NpcKind.AmbientWreck;

            if (StartsWith(group, "WW2-Hangar-") || StartsWith(group, "WW2-Garage")
                || StartsWith(group, "NPC-WW2-Ammo-Depot")
                || StartsWith(prefab, "NPC-WW2-Hangar") || StartsWith(prefab, "NPC-WW2-Garage") || StartsWith(prefab, "NPC-WW2-Ammo"))
                return NpcKind.HangarGarageAmmo;

            if (StartsWith(group, "WW2-Factory") || StartsWith(group, "WW2-Manufactory-")
                || StartsWith(group, "NPC-WW2-Factory") || StartsWith(group, "NPC-WW2-Manufactory")
                || StartsWith(prefab, "NPC-WW2-Factory") || StartsWith(prefab, "NPC-WW2-Manufactory"))
                return NpcKind.FactoryManufactory;

            if (StartsWith(group, "WW2-DepotGarageBay-"))
                return NpcKind.DepotGarageBay;

            if (StartsWith(group, "WW2-CargoShip-") || StartsWith(prefab, "NPC-WW2-Golo"))
                return NpcKind.Golo;

            if (IsWarship(group, prefab))
                return NpcKind.Warship;

            if (GroundDisable.IsDisabled(grid.EntityId)
                || StartsWith(group, "WW2-Convoy-") || StartsWith(group, "WW2-DepotUnit-") || StartsWith(group, "WW2-CargoRaid-"))
                return NpcKind.GroundVehicle;

            if (PlaneCrash.IsDown(grid.EntityId))
                return NpcKind.Plane;

            if (StartsWith(prefab, "NPC-WW2-"))
                return NpcKind.Plane;

            return NpcKind.None;
        }

        private static bool IsWarship(string group, string prefab)
        {
            for (int i = 0; i < WarshipTokens.Length; i++)
            {
                string t = WarshipTokens[i];
                if (Contains(group, t) || Contains(prefab, t))
                    return true;
            }
            return false;
        }

        private void RefreshContractIds()
        {
            activeContractIds.Clear();
            leftoverIds.Clear();
            var state = CargoContracts.State;
            if (state == null)
                return;
            foreach (var b in state.Bounties)
                if (b.Player != 0)
                    foreach (var id in b.Grids)
                        activeContractIds.Add(id);
            foreach (var r in state.Recons)
                if (r.Player != 0)
                    foreach (var id in r.Grids)
                        activeContractIds.Add(id);
            foreach (var c in state.Spains)
                if (c.Player != 0)
                    foreach (var id in c.Grids)
                        activeContractIds.Add(id);
            foreach (var l in state.ReconLeftovers)
                leftoverIds.Add(l.Grid);
        }

        private bool IsProtected(List<IMyCubeGrid> physGroup, string mainGroup)
        {
            for (int i = 0; i < physGroup.Count; i++)
            {
                var g = physGroup[i];
                if (g == null)
                    continue;
                if (HasAnyHumanOwner(g))
                    return true;
                if (activeContractIds.Contains(g.EntityId))
                    return true;
                string grp = i == 0 ? mainGroup : SupplySites.SpawnGroupOf(g);
                if (IsPermanentSite(g, grp))
                    return true;
                var ctrl = MyAPIGateway.Players.GetPlayerControllingEntity(g);
                if (ctrl != null && !ctrl.IsBot)
                    return true;
                if (playerBuf.Count > 0)
                {
                    blockBuf.Clear();
                    g.GetBlocks(blockBuf, b => b.FatBlock is IMyCockpit);
                    for (int k = 0; k < blockBuf.Count; k++)
                    {
                        var cockpit = (IMyCockpit)blockBuf[k].FatBlock;
                        if (cockpit.Pilot == null)
                            continue;
                        long pilotId = cockpit.Pilot.EntityId;
                        for (int p = 0; p < playerBuf.Count; p++)
                        {
                            var pl = playerBuf[p];
                            if (pl.Character != null && pl.Character.EntityId == pilotId)
                            {
                                blockBuf.Clear();
                                return true;
                            }
                        }
                    }
                    blockBuf.Clear();
                }
            }
            return false;
        }

        private bool IsPermanentSite(IMyCubeGrid grid, string group)
        {
            if (!string.IsNullOrEmpty(group))
            {
                if (RefreshSites.Find(group) != null || group == CargoContracts.CartagenaGroup)
                    return true;
            }
            if (SupplySites.SiteOf(grid).Length > 0)
                return true;
            if (grid.IsStatic && !string.IsNullOrEmpty(grid.CustomName) && siteNames.Contains(grid.CustomName))
                return true;
            return false;
        }

        private static bool HasAnyHumanOwner(IMyCubeGrid g)
        {
            foreach (var o in g.BigOwners)
                if (o != 0 && MyAPIGateway.Players.TryGetSteamId(o) != 0)
                    return true;
            foreach (var o in g.SmallOwners)
                if (o != 0 && MyAPIGateway.Players.TryGetSteamId(o) != 0)
                    return true;
            return false;
        }

        private bool HasHumanPlayerNear(Vector3D pos, double range)
        {
            double rangeSq = range * range;
            for (int i = 0; i < playerBuf.Count; i++)
                if (Vector3D.DistanceSquared(playerBuf[i].GetPosition(), pos) < rangeSq)
                    return true;
            return false;
        }

        private bool HasUncapturedHangarPlaneNear(Vector3D pos, string hangarGroup)
        {
            double rangeSq = HangarPlaneRadius * HangarPlaneRadius;
            for (int i = 0; i < gridBuf.Count; i++)
            {
                var other = gridBuf[i];
                if (other == null || other.MarkedForClose || other.Closed)
                    continue;
                if (Vector3D.DistanceSquared(other.GetPosition(), pos) > rangeSq)
                    continue;
                if (SupplySites.SpawnGroupOf(other) != hangarGroup)
                    continue;
                if (!StartsWith(SupplySites.PrefabOf(other), "Player-WW2-"))
                    continue;
                if (!HasAnyHumanOwner(other))
                    return true;
            }
            return false;
        }

        private bool HasWorkingRc(IMyCubeGrid grid)
        {
            blockBuf.Clear();
            grid.GetBlocks(blockBuf, b => b.FatBlock is IMyRemoteControl);
            bool working = false;
            for (int i = 0; i < blockBuf.Count; i++)
            {
                var rc = blockBuf[i].FatBlock as IMyRemoteControl;
                if (rc != null && rc.IsWorking && rc.IsFunctional)
                {
                    working = true;
                    break;
                }
            }
            blockBuf.Clear();
            return working;
        }

        private bool HasWorkingPower(List<IMyCubeGrid> physGroup)
        {
            for (int g = 0; g < physGroup.Count; g++)
            {
                blockBuf.Clear();
                physGroup[g].GetBlocks(blockBuf, b => b.FatBlock is IMyPowerProducer);
                for (int i = 0; i < blockBuf.Count; i++)
                {
                    var fat = blockBuf[i].FatBlock;
                    var bat = fat as IMyBatteryBlock;
                    if (bat != null)
                    {
                        if (bat.IsWorking && bat.CurrentStoredPower > 0f)
                        {
                            blockBuf.Clear();
                            return true;
                        }
                        continue;
                    }
                    var p = fat as IMyPowerProducer;
                    if (p != null && p.IsWorking)
                    {
                        blockBuf.Clear();
                        return true;
                    }
                }
            }
            blockBuf.Clear();
            return false;
        }

        private void CountThrusters(List<IMyCubeGrid> physGroup, out int total, out int working)
        {
            total = 0;
            working = 0;
            for (int g = 0; g < physGroup.Count; g++)
            {
                blockBuf.Clear();
                physGroup[g].GetBlocks(blockBuf, b => b.FatBlock is IMyThrust);
                for (int i = 0; i < blockBuf.Count; i++)
                {
                    var t = blockBuf[i].FatBlock as IMyThrust;
                    if (t == null)
                        continue;
                    total++;
                    if (t.IsWorking && t.IsFunctional)
                        working++;
                }
            }
            blockBuf.Clear();
        }

        private static bool IsUnderwater(IMyCubeGrid grid, double depth)
        {
            var pos = grid.GetPosition();
            var planet = MyGamePruningStructure.GetClosestPlanet(pos);
            if (planet == null)
                return false;
            double seaLevel = planet.MinimumRadius * SeaRadius;
            double dist = Vector3D.Distance(pos, planet.PositionComp.WorldAABB.Center);
            return dist <= seaLevel - depth;
        }

        private void LoadState()
        {
            entries.Clear();
            try
            {
                string text;
                if (!MyAPIGateway.Utilities.GetVariable(StateVariable, out text) || string.IsNullOrEmpty(text))
                    return;
                var state = MyAPIGateway.Utilities.SerializeFromBinary<NpcCleanupState>(Convert.FromBase64String(text));
                if (state == null || state.Entries == null)
                    return;
                foreach (var e in state.Entries)
                    if (e != null && e.EntityId != 0)
                        entries[e.EntityId] = e;
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] load state: " + e);
            }
        }

        private void SaveState()
        {
            try
            {
                var state = new NpcCleanupState();
                foreach (var kv in entries)
                {
                    var ent = MyAPIGateway.Entities.GetEntityById(kv.Key);
                    if (ent != null && !ent.MarkedForClose && !ent.Closed)
                        state.Entries.Add(kv.Value);
                }
                var bytes = MyAPIGateway.Utilities.SerializeToBinary(state);
                MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(bytes));
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] save state: " + e);
            }
        }

        private static bool StartsWith(string s, string prefix)
        {
            return s != null && s.StartsWith(prefix, StringComparison.Ordinal);
        }

        private static bool EndsWith(string s, string suffix)
        {
            return s != null && s.EndsWith(suffix, StringComparison.Ordinal);
        }

        private static bool Contains(string s, string token)
        {
            return s != null && s.IndexOf(token, StringComparison.Ordinal) >= 0;
        }
    }
}
