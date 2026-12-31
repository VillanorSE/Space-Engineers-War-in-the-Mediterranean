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
    // One grid that is, or was, part of an NPC. Kept in the world save.
    [ProtoContract]
    public class NpcCleanupEntry
    {
        [ProtoMember(1)] public long EntityId;
        [ProtoMember(2)] public double FirstSeen;
        [ProtoMember(3)] public double DeadSince = -1;
        [ProtoMember(4)] public double LastNear;          // a player was last in range, docked or parked on it
        [ProtoMember(5)] public double MoveTime;
        [ProtoMember(6)] public double MoveX;
        [ProtoMember(7)] public double MoveY;
        [ProtoMember(8)] public double MoveZ;
        [ProtoMember(9)] public bool HadThrusters;
        [ProtoMember(10)] public bool HadHangarPlane;
        [ProtoMember(11)] public bool NpcSeen;            // an NPC faction owned it, or the NPC it was part of
        [ProtoMember(12)] public bool PlayerTouched;      // old saves only (any player block, ever): counts just for a Player-WW2-* vehicle
        [ProtoMember(13)] public bool Disabled;           // PlaneCrash or GroundDisable said so (GroundDisable forgets at a restart)
        [ProtoMember(14)] public long Parent;             // the grid it broke off
        [ProtoMember(15)] public double HelmGoneSince = -1;   // a Golo without Remote Control or gyros
        [ProtoMember(16)] public double LastPlayerHit;    // a player last damaged it
        [ProtoMember(17)] public bool Taken;              // a parked vehicle a player took: theirs for good

        public string Group, Prefab;                      // not saved
        public double LastPass, LeaveSent;                // not saved
        public bool GoingHome;                            // not saved
    }

    [ProtoContract]
    public class NpcCleanupState
    {
        [ProtoMember(1)] public List<NpcCleanupEntry> Entries = new List<NpcCleanupEntry>();
    }

    // Removes dead, unowned, broken-off and outstayed NPC grids that MES 2.77.02 leaves behind, and sends warships and combat planes
    // home once no player has damaged them for a while. Server only.
    // The unit judged and removed is a whole vehicle: every grid joined by rotors, hinges, pistons or wheels. MES can write its
    // spawn data to each of them (a Golo and a truck are 5 grids), so one wheel must never be judged by itself.
    // A unit is only ever removed when an NPC faction was seen owning it. It is a player's, and left alone, while
    //   - players are its big owner: they own at least as many of its blocks as NPCs do, counted over the whole unit;
    //   - it carries a beacon, working or broken, that a player owns or built (our WitM_NpcBeacon* don't count);
    //   - it is a parked vehicle (Player-WW2-*) that a player drove or flew away, or sat in (for good).
    // One block of a player's, or repairs, save nothing. It is also left alone when
    //   - it is joined to a player's grid (connector, landing gear), or a player's grid stands in or on it;
    //   - a player sits in it, or was in range within the last QuietSeconds;
    //   - it is a permanent site, an active contract target, or named [NPC-IGNORE];
    //   - the world loaded less than StartGraceSeconds ago (landing gear and power settle, players log back in).
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class NpcCleanupSession : MySessionComponentBase
    {
        public const string StateVariable = "WW2-NpcCleanup-State";
        public const int ScanIntervalTicks = 600;                 // 10 s
        public const int MaxRemovalsPerPass = 3;
        public const double StartGraceSeconds = 600;
        public const double QuietSeconds = 300;
        public const double TouchMargin = 5;                      // m around the unit's box
        public const double TakenDistance = 50;                   // a parked vehicle this far from its place was taken

        public const double FragmentDelaySeconds = 180, FragmentClearRange = 1000;
        public const double PlaneDeadDelaySeconds = 300, PlaneClearRange = 2000;
        public const double PlaneStillSeconds = 60, PlaneStillMove = 15;
        public const double GroundDeadDelaySeconds = 300, GroundClearRange = 1500;
        public const double DepotGarageDeadDelaySeconds = 600;
        public const double ShipDeadDelaySeconds = 600, ShipClearRange = 4000;   // naval guns aim to 4 km
        public const double SeaRadius = 1.02862;                  // WW2-WitM-Planet WaterConfig.xml
        public const double SunkDepth = 4.75;                     // Triggers-Sinking.sbc
        public const double GoloStuckSeconds = 900, GoloStuckMove = 15;          // unloading takes 6 min
        public const double GoloMaxVoyageSeconds = 14400;         // 4 h; she keeps her route and goes once nobody is near
        public const double GoloHelmGoneSeconds = 60;             // then her beacon goes, so the server's own cleanup can take her too
        public const double PlaneUndamagedSeconds = 900;          // 15 min without damage by a player: goes home (owner 2026-12-29)
        public const double WarshipUndamagedSeconds = 1800;       // 30 min
        public const double InstallationCrippledDelaySeconds = 900, InstallationClearRange = 2500;
        public const double HangarMaxAgeSeconds = 10800;          // 3 h
        public const double FactoryMaxAgeSeconds = 14400;         // 4 h
        public const double WreckMaxAgeSeconds = 7200;            // 2 h
        public const double OrphanContractDelaySeconds = 1800;
        public const double HangarPlaneRadius = 150;

        private const int ConcealedFlag = 4;                      // set on hidden grids by the Concealment plugin (ConcealGroup.cs)
        private const string IgnoreTag = "[NPC-IGNORE]";          // as in MES
        private const string LeaveTag = "[Triggers:WW2-Trigger-LeaveUndamaged";  // Triggers-LeaveUndamaged.sbc, all three
        private const double LeaveRepeatSeconds = 60;
        private static readonly List<string> LeaveCommand = new List<string> { "WW2-Command-LeaveUndamaged" };

        // Tests move the clock with this instead of waiting.
        public static double TestTimeOffsetSeconds;

        private static readonly string[] WarshipTokens =
        {
            "Gabbiano", "La_Malouine", "Spica", "Francesco_Crispi", "Comandante_Margottini",
            "Bougainville", "Le_Triomphant", "Emile_Bertin", "Algerie", "Trento",
            "Zara", "Aquila", "Bearn", "Littorio", "Strasbourg",
        };

        private enum NpcKind
        {
            None, Fragment, HangarGarageAmmo, FactoryManufactory, AmbientWreck, DepotGarageBay, OrphanContract, Golo, Warship,
            GroundVehicle, Plane,
        }

        [Flags]
        private enum Owner { Nobody = 0, Npc = 1, Player = 2 }

        private static NpcCleanupSession instance;
        private readonly Dictionary<long, NpcCleanupEntry> entries = new Dictionary<long, NpcCleanupEntry>();
        private readonly Dictionary<long, IMyCubeGrid> splitHooked = new Dictionary<long, IMyCubeGrid>();
        private readonly Dictionary<long, Owner> owners = new Dictionary<long, Owner>();   // one pass
        private readonly Dictionary<long, bool> held = new Dictionary<long, bool>();       // HeldByPlayer, one pass
        private readonly List<IMyCubeGrid> heldUnit = new List<IMyCubeGrid>();
        private readonly HashSet<long> contractIds = new HashSet<long>();
        private readonly HashSet<long> leftoverIds = new HashSet<long>();
        private readonly HashSet<string> siteNames = new HashSet<string>();
        private readonly HashSet<long> visited = new HashSet<long>();
        private readonly HashSet<IMyEntity> entityBuf = new HashSet<IMyEntity>();
        private readonly List<IMyCubeGrid> grids = new List<IMyCubeGrid>();
        private readonly List<IMyCubeGrid> unit = new List<IMyCubeGrid>();
        private readonly List<IMyCubeGrid> joined = new List<IMyCubeGrid>();
        private readonly List<IMySlimBlock> blockBuf = new List<IMySlimBlock>();
        private readonly List<IMyPlayer> playerBuf = new List<IMyPlayer>();
        private readonly List<Vector3D> playerSpots = new List<Vector3D>();
        private readonly List<long> dropBuf = new List<long>();
        private bool isServer;
        private int tick;
        private double startedAt;

        private static double Now()
        {
            return WarNewsSession.Now() + TestTimeOffsetSeconds;
        }

        // One full pass now, for tests. Returns the number of grids closed.
        public static int RunPassNow()
        {
            return instance != null && instance.isServer ? instance.RunPass(int.MaxValue) : 0;
        }

        // Tests: as if the world had loaded just now.
        public static void TestRestart()
        {
            if (instance != null)
                instance.startedAt = Now();
        }

        // Tests: the record of one grid, times relative to now.
        public static string TestDescribe(long id)
        {
            NpcCleanupEntry e;
            if (instance == null || !instance.entries.TryGetValue(id, out e))
                return "no record";
            double now = Now();
            return "seen " + (now - e.FirstSeen).ToString("0") + " s ago, dead for " + (e.DeadSince < 0 ? "-" : (now - e.DeadSince).ToString("0"))
                + ", quiet for " + (now - e.LastNear).ToString("0") + ", still for " + (now - e.MoveTime).ToString("0") + ", npc=" + e.NpcSeen
                + " taken=" + e.Taken + " oldflag=" + e.PlayerTouched + " home=" + e.GoingHome + " disabled=" + e.Disabled + " parent=" + e.Parent + " group=" + e.Group + " prefab=" + e.Prefab;
        }

        // Tests: the flag an old save carries.
        public static void TestOldFlag(long id)
        {
            NpcCleanupEntry e;
            if (instance != null && instance.entries.TryGetValue(id, out e))
                e.PlayerTouched = true;
        }

        // Server: a player's weapon hit this grid (Scoreboard).
        public static void PlayerHit(long gridId)
        {
            NpcCleanupEntry e;
            if (instance != null && instance.entries.TryGetValue(gridId, out e))
                e.LastPlayerHit = Now();
        }

        public override void LoadData()
        {
            instance = this;
            TestTimeOffsetSeconds = 0;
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
            startedAt = Now();
            LoadState();
        }

        public override void SaveData()
        {
            if (isServer)
                SaveState();
        }

        protected override void UnloadData()
        {
            foreach (var kv in splitHooked)
                kv.Value.OnGridSplit -= OnGridSplit;
            splitHooked.Clear();
            entries.Clear();
            instance = null;
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer || ++tick % ScanIntervalTicks != 0)
                return;
            try
            {
                RunPass(MaxRemovalsPerPass);
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] pass error: " + e);
            }
        }

        // ---------------- one pass ----------------

        private int RunPass(int maxRemovals)
        {
            double now = Now();
            int removedGrids = 0, removedUnits = 0;
            owners.Clear();
            held.Clear();
            visited.Clear();
            RefreshContractIds();
            RefreshPlayers();

            grids.Clear();
            entityBuf.Clear();
            MyAPIGateway.Entities.GetEntities(entityBuf, e => e is IMyCubeGrid);
            foreach (var e in entityBuf)
                if (Alive((IMyCubeGrid)e))
                    grids.Add((IMyCubeGrid)e);
            entityBuf.Clear();

            for (int i = 0; i < grids.Count && removedUnits < maxRemovals; i++)
            {
                if (!Alive(grids[i]) || visited.Contains(grids[i].EntityId))
                    continue;
                FillGroup(grids[i], GridLinkTypeEnum.Mechanical, unit);
                foreach (var g in unit)
                    visited.Add(g.EntityId);
                string reason;
                NpcKind kind;
                var main = Judge(now, out kind, out reason);
                if (main == null || reason == null)
                    continue;

                SupplySession.Log("[cleanup] removing " + kind + " " + Label(main) + " (" + reason + "), " + unit.Count + " grids");
                foreach (var g in unit)
                    if (Alive(g))
                    {
                        g.Close();
                        removedGrids++;
                    }
                removedUnits++;
            }

            dropBuf.Clear();
            foreach (var kv in entries)
                if (!Exists(kv.Key))
                    dropBuf.Add(kv.Key);
            foreach (var id in dropBuf)
            {
                entries.Remove(id);
                splitHooked.Remove(id);
            }
            grids.Clear();
            unit.Clear();
            joined.Clear();
            playerBuf.Clear();
            return removedGrids;
        }

        // Updates the records of the unit and returns its main grid, with a reason once it may be removed now; null if it is not ours.
        private IMyCubeGrid Judge(double now, out NpcKind kind, out string reason)
        {
            kind = NpcKind.None;
            reason = null;

            // The main grid: the biggest with MES spawn data, else the biggest known piece.
            IMyCubeGrid main = null;
            bool mainHasData = false;
            foreach (var g in unit)
            {
                if (g.Physics == null)
                    return null;   // still loading, or a projection
                string group, prefab;
                Identify(g, out group, out prefab);
                bool data = !string.IsNullOrEmpty(group) || !string.IsNullOrEmpty(prefab);
                NpcCleanupEntry known;
                if (!data && !(entries.TryGetValue(g.EntityId, out known) && known.NpcSeen))
                    continue;
                if (main == null || data && !mainHasData || data == mainHasData && Size(g) > Size(main))
                {
                    main = g;
                    mainHasData = data;
                }
            }
            if (main == null)
                return null;
            foreach (var g in unit)
            {
                string group, prefab;
                Identify(g, out group, out prefab);
                if (IsPermanentSite(g, group) || g.CustomName != null && g.CustomName.Contains(IgnoreTag))
                    return null;
            }

            var owned = Owner.Nobody;
            foreach (var g in unit)
                owned |= OwnerOf(g);
            bool players = (owned & Owner.Player) != 0 && PlayerMajority(unit);
            bool taken = false;
            foreach (var g in unit)
            {
                var e = EntryFor(g, now);
                e.NpcSeen |= (owned & Owner.Npc) != 0 && !players;   // a player's grid with a salvaged NPC block is not ours
                string group, prefab;
                Identify(g, out group, out prefab);   // a new record has no names yet
                taken |= Taken(g);
            }
            var entry = entries[main.EntityId];
            if (!entry.NpcSeen)
                return main;

            kind = Classify(main, entry);
            if (kind == NpcKind.None)
                return main;

            if (!taken && StartsWith(entry.Prefab, "Player-WW2-") && TakenByPlayer(main, entry))
            {
                foreach (var g in unit)
                    entries[g.EntityId].Taken = true;
                taken = true;
            }
            if (taken || players)
            {
                // If they lose it again, its timers start afresh.
                foreach (var g in unit)
                {
                    entries[g.EntityId].DeadSince = -1;
                    entries[g.EntityId].LastNear = now;
                }
                return main;
            }

            FillGroup(main, GridLinkTypeEnum.Physical, joined);
            foreach (var g in joined)
            {
                if (contractIds.Contains(g.EntityId))
                {
                    entry.DeadSince = -1;
                    return main;
                }
                if (Taken(g) || (OwnerOf(g) & Owner.Player) != 0 && HeldByPlayer(g))
                {
                    entry.LastNear = now;
                    return main;
                }
            }
            if (entry.Parent != 0 && contractIds.Contains(entry.Parent))
                return main;

            bool concealed = ((int)main.Flags & ConcealedFlag) != 0;
            double range;
            var why = Evaluate(main, entry, kind, now, concealed, out range);
            entry.LastPass = now;
            if (kind == NpcKind.Golo)
                DropGoloBeacon(entry, why, now);
            else if (why == null && entry.DeadSince < 0 && !concealed && (kind == NpcKind.Plane || kind == NpcKind.Warship))
                SendHome(main, entry, kind == NpcKind.Plane ? PlaneUndamagedSeconds : WarshipUndamagedSeconds, now);
            if (PlayerNear(Box(unit), range))
                entry.LastNear = now;
            if (why == null || now - entry.LastNear < QuietSeconds || now - startedAt < StartGraceSeconds)
                return main;

            // The slow checks, only for a unit about to go.
            if (AnyHeldByPlayer(joined) || PlayerSeated(joined) || PlayerGridTouches(unit))
            {
                entry.LastNear = now;
                return main;
            }
            reason = why;
            return main;
        }

        // MES's own beacon triggers stop with the Remote Control, so the beacon of a Golo that can't steer goes here: soon when the Remote
        // Control or every gyro is destroyed, only with the "dead" timer when they merely have no power.
        private void DropGoloBeacon(NpcCleanupEntry entry, string why, double now)
        {
            bool remote = false, gyro = false;
            var beacons = new List<IMySlimBlock>();
            foreach (var g in unit)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    remote |= b is IMyRemoteControl && b.IsFunctional;
                    gyro |= b is IMyGyro && b.IsFunctional;
                    if (b is IMyBeacon && b.BlockDefinition.Id.SubtypeName.StartsWith("WitM_NpcBeacon", StringComparison.Ordinal))
                        beacons.Add(((IMyCubeBlock)b).SlimBlock);
                }
            if (remote && gyro)
                entry.HelmGoneSince = -1;
            else if (entry.HelmGoneSince < 0)
                entry.HelmGoneSince = now;
            bool gone = entry.HelmGoneSince >= 0 && now - entry.HelmGoneSince >= GoloHelmGoneSeconds
                || why != null && entry.DeadSince >= 0 && now - startedAt >= StartGraceSeconds;
            if (!gone || beacons.Count == 0 || AnyHeldByPlayer(unit) || PlayerSeated(joined))
                return;
            foreach (var b in beacons)
                b.CubeGrid.RazeBlock(b.Position);
            SupplySession.Log("[cleanup] " + entry.Group + " can't steer any more: beacon removed");
        }

        // From spawn, and again from every hit by a player (guns or grinder; not ramming, not other NPCs).
        private void SendHome(IMyCubeGrid main, NpcCleanupEntry entry, double period, double now)
        {
            if (Scoreboard.IsGround(main))
                entry.LastPlayerHit = now;
            double since = entry.FirstSeen;
            foreach (var g in unit)
                since = Math.Max(since, entries[g.EntityId].LastPlayerHit);
            if (now - since < period || entry.LeaveSent > 0 && now - entry.LeaveSent < LeaveRepeatSeconds)
                return;
            foreach (var g in unit)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    var remote = b as IMyRemoteControl;
                    if (remote == null || remote.CustomData == null || !remote.CustomData.Contains(LeaveTag))
                        continue;
                    if (!entry.GoingHome)
                        SupplySession.Log("[cleanup] " + Label(main) + " goes home: no damage by a player for " + (int)(period / 60) + " min");
                    entry.GoingHome = true;
                    entry.LeaveSent = now;   // repeated: a hidden or busy NPC can miss it, and it acts on it only once
                    var news = WarNewsSession.Instance;
                    if (news != null && news.Mes != null && news.Mes.Ready)
                        news.Mes.SendBehaviorCommand(LeaveCommand, remote.GetPosition(), "", -1, remote.OwnerId);
                    return;
                }
        }

        private NpcCleanupEntry EntryFor(IMyCubeGrid grid, double now)
        {
            NpcCleanupEntry e;
            if (!entries.TryGetValue(grid.EntityId, out e))
            {
                e = new NpcCleanupEntry { EntityId = grid.EntityId, FirstSeen = now, LastNear = now };
                SetSpot(e, grid, now);
                entries[grid.EntityId] = e;
            }
            if (!splitHooked.ContainsKey(grid.EntityId))
            {
                grid.OnGridSplit += OnGridSplit;
                splitHooked[grid.EntityId] = grid;
            }
            return e;
        }

        private void OnGridSplit(IMyCubeGrid original, IMyCubeGrid split)
        {
            try
            {
                NpcCleanupEntry from;
                if (!isServer || original == null || split == null || !Alive(split) || entries.ContainsKey(split.EntityId)
                    || !entries.TryGetValue(original.EntityId, out from) || !from.NpcSeen)
                    return;
                held.Clear();
                if (HeldByPlayer(original) || HeldByPlayer(split))
                    return;   // what breaks off a player's grid is theirs
                var e = EntryFor(split, Now());
                e.NpcSeen = true;
                e.DeadSince = e.FirstSeen;
                e.Parent = from.Parent != 0 ? from.Parent : original.EntityId;
            }
            catch (Exception e)
            {
                SupplySession.Log("[cleanup] split error: " + e);
            }
        }

        // ---------------- what is it, and is it finished ----------------

        private NpcKind Classify(IMyCubeGrid grid, NpcCleanupEntry entry)
        {
            string group = entry.Group, prefab = entry.Prefab;
            if (PlaneCrash.IsDown(grid.EntityId) || GroundDisable.IsDisabled(grid.EntityId))
                entry.Disabled = true;
            if (string.IsNullOrEmpty(group) && string.IsNullOrEmpty(prefab))
                return NpcKind.Fragment;

            if (StartsWith(group, "WW2-Port-") || StartsWith(group, "WW2-Airfield-") || StartsWith(group, "WW2-Depot-")
                || group == CargoContracts.CartagenaGroup)
                return NpcKind.None;
            if (StartsWith(group, "WW2-Bounty-") || StartsWith(group, "WW2-Recon-") || StartsWith(group, "WW2-Spain-")
                || StartsWith(group, "WW2-Emplacement-"))
                return NpcKind.OrphanContract;
            if (Contains(group, "-Wreck") || Contains(prefab, "-Wreck"))
                return NpcKind.AmbientWreck;
            if (StartsWith(group, "WW2-Hangar-") || StartsWith(group, "WW2-Garage") || StartsWith(group, "NPC-WW2-Ammo-Depot"))
                return NpcKind.HangarGarageAmmo;
            if (StartsWith(group, "WW2-Factory") || StartsWith(group, "WW2-Manufactory-"))
                return NpcKind.FactoryManufactory;
            if (StartsWith(group, "WW2-DepotGarageBay-"))
                return NpcKind.DepotGarageBay;
            if (StartsWith(group, "WW2-CargoShip-"))
                return NpcKind.Golo;
            foreach (var t in WarshipTokens)
                if (Contains(group, t) || Contains(prefab, t))
                    return NpcKind.Warship;
            if (StartsWith(group, "WW2-Convoy-") || StartsWith(group, "WW2-DepotUnit-") || StartsWith(group, "WW2-CargoRaid-"))
                return NpcKind.GroundVehicle;
            // Everything else MES spawns from an NPC prefab flies (SpawnGroups-Planes-*, strikes, air cargo).
            return StartsWith(prefab, "NPC-WW2-") ? NpcKind.Plane : NpcKind.None;
        }

        // Why the unit is finished, or null. Keeps the timers of its entry.
        private string Evaluate(IMyCubeGrid main, NpcCleanupEntry entry, NpcKind kind, double now, bool concealed, out double range)
        {
            range = InstallationClearRange;
            string prefab = entry.Prefab;
            double delay = InstallationCrippledDelaySeconds, maxAge = 0;
            string fault = null;
            bool owned = false;
            foreach (var g in unit)
                owned |= OwnerOf(g) != Owner.Nobody;

            switch (kind)
            {
                case NpcKind.Fragment:
                    range = FragmentClearRange;
                    delay = FragmentDelaySeconds;
                    fault = "broken off";
                    break;

                case NpcKind.HangarGarageAmmo:
                case NpcKind.FactoryManufactory:
                    maxAge = kind == NpcKind.FactoryManufactory ? FactoryMaxAgeSeconds : HangarMaxAgeSeconds;
                    if (!owned)
                        fault = "unowned";
                    else if (StartsWith(prefab, "NPC-WW2-"))   // the building; the vehicles in it are Player-WW2-*
                        fault = BlockFault(concealed, true, false, entry);
                    if (fault == null && StartsWith(prefab, "NPC-WW2-Hangar"))
                    {
                        if (HangarPlaneNear(main, entry.Group))
                            entry.HadHangarPlane = true;
                        else if (entry.HadHangarPlane)
                            fault = "hangar emptied";
                    }
                    break;

                case NpcKind.AmbientWreck:
                    maxAge = WreckMaxAgeSeconds;
                    break;

                case NpcKind.OrphanContract:
                    delay = OrphanContractDelaySeconds;
                    foreach (var g in unit)
                        if (leftoverIds.Contains(g.EntityId))
                        {
                            entry.DeadSince = -1;   // ReconContracts.ClearLeftovers removes it
                            return null;
                        }
                    fault = "contract over";
                    break;

                case NpcKind.DepotGarageBay:
                    range = GroundClearRange;
                    delay = DepotGarageDeadDelaySeconds;
                    fault = entry.Disabled ? "disabled" : !owned ? "unowned" : BlockFault(concealed, false, false, entry);
                    break;

                case NpcKind.Golo:
                case NpcKind.Warship:
                    range = ShipClearRange;
                    delay = ShipDeadDelaySeconds;
                    fault = Sunk(unit) ? "sunk" : !owned ? "unowned" : BlockFault(concealed, true, true, entry, kind == NpcKind.Golo);
                    if (kind == NpcKind.Golo)
                        maxAge = GoloMaxVoyageSeconds;
                    if (fault == null && kind == NpcKind.Golo && StoodStill(main, entry, now, concealed, GoloStuckMove, GoloStuckSeconds))
                        return "cargo ship stuck";
                    break;

                case NpcKind.GroundVehicle:
                    range = GroundClearRange;
                    delay = GroundDeadDelaySeconds;
                    fault = entry.Disabled ? "disabled" : !owned ? "unowned" : BlockFault(concealed, true, false, entry);
                    break;

                case NpcKind.Plane:
                    range = PlaneClearRange;
                    delay = PlaneDeadDelaySeconds;
                    bool still = StoodStill(main, entry, now, concealed, PlaneStillMove, PlaneStillSeconds);
                    fault = entry.Disabled ? "downed" : !owned ? "unowned" : BlockFault(concealed, false, false, entry);
                    if (fault == null && still)
                        fault = "crashed, lying still";
                    break;
            }

            if (fault != null)
            {
                if (entry.DeadSince < 0)
                    entry.DeadSince = now;
                if (now - entry.DeadSince >= delay)
                    return fault;
            }
            else if (!concealed)
                entry.DeadSince = -1;
            else if (entry.DeadSince >= 0 && entry.LastPass > 0)
            {
                // Hidden: its blocks do not run, so the timer waits. One that had run out before stays run out.
                if (entry.LastPass - entry.DeadSince >= delay)
                    return "dead before it was hidden";
                entry.DeadSince += now - entry.LastPass;
            }
            return maxAge > 0 && now - entry.FirstSeen >= maxAge ? "outstayed" : null;
        }

        // A lost Remote Control, no power or no propellers anywhere in the unit. A hidden grid is judged by damage only: its blocks
        // do not run, so "not working" says nothing.
        private string BlockFault(bool concealed, bool needPower, bool needThrust, NpcCleanupEntry entry, bool needGyro = false)
        {
            bool rc = false, power = false, anyThrust = false, thrust = false, gyro = false;
            foreach (var g in unit)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    bool ok = b.IsFunctional && (concealed || b.IsWorking);
                    if (b is IMyRemoteControl)
                        rc |= ok;
                    else if (b is IMyGyro)
                        gyro |= ok;
                    else if (b is IMyThrust)
                    {
                        anyThrust = true;
                        thrust |= ok;
                    }
                    else if (b is IMyPowerProducer)
                    {
                        var battery = b as IMyBatteryBlock;
                        power |= ok && (battery == null || concealed || battery.CurrentStoredPower > 0f);
                    }
                }
            entry.HadThrusters |= anyThrust;
            if (!rc)
                return "no remote control";
            if (needPower && !power)
                return "no power";
            if (needGyro && !gyro)
                return "no gyros";
            return needThrust && entry.HadThrusters && !thrust ? "no propulsion" : null;
        }

        // Not more than move metres from one spot for that long. Distance, not speed: a wreck rocking in the waves or hit by a
        // shell has speed, and a single reading must not restart the clock.
        private static bool StoodStill(IMyCubeGrid grid, NpcCleanupEntry entry, double now, bool concealed, double move, double seconds)
        {
            if (concealed || Vector3D.DistanceSquared(grid.GetPosition(), new Vector3D(entry.MoveX, entry.MoveY, entry.MoveZ)) > move * move)
                SetSpot(entry, grid, now);
            return now - entry.MoveTime >= seconds;
        }

        private static void SetSpot(NpcCleanupEntry entry, IMyCubeGrid grid, double now)
        {
            var p = grid.GetPosition();
            entry.MoveTime = now;
            entry.MoveX = p.X;
            entry.MoveY = p.Y;
            entry.MoveZ = p.Z;
        }

        // By the middle of the unit: a big ship's grid origin can be her keel, metres below the sea while she floats.
        private static bool Sunk(List<IMyCubeGrid> list)
        {
            var centre = Box(list).Center;
            var planet = MyGamePruningStructure.GetClosestPlanet(centre);
            return planet != null
                && Vector3D.Distance(centre, planet.PositionComp.WorldAABB.Center) <= planet.MinimumRadius * SeaRadius - SunkDepth;
        }

        private bool HangarPlaneNear(IMyCubeGrid hangar, string group)
        {
            foreach (var g in grids)
            {
                if (!Alive(g) || Vector3D.DistanceSquared(g.GetPosition(), hangar.GetPosition()) > HangarPlaneRadius * HangarPlaneRadius)
                    continue;
                string otherGroup, prefab;
                Identify(g, out otherGroup, out prefab);
                if (otherGroup == group && StartsWith(prefab, "Player-WW2-") && !HeldByPlayer(g))
                    return true;
            }
            return false;
        }

        // ---------------- players ----------------

        // For the contract scripts too: a player's grid (see the class comment) is part of it or joined to it, a player sits in it,
        // or a player's grid stands in or on it.
        public static bool PlayerHolds(IMyCubeGrid grid)
        {
            if (instance == null || grid == null)
                return true;
            var s = instance;
            var list = new List<IMyCubeGrid>();
            s.owners.Clear();
            s.held.Clear();
            FillGroup(grid, GridLinkTypeEnum.Physical, list);
            if (s.AnyHeldByPlayer(list) || s.PlayerSeated(list))
                return true;
            FillGroup(grid, GridLinkTypeEnum.Mechanical, list);
            return s.PlayerGridTouches(list);
        }

        // A parked vehicle a player took. Old saves flagged any player block: that stays good for Player-WW2-* only, because the
        // save can't tell a vehicle somebody sat in or moved a little from one somebody only welded on.
        private bool Taken(IMyCubeGrid grid)
        {
            NpcCleanupEntry e;
            if (!entries.TryGetValue(grid.EntityId, out e))
                return false;
            if (!e.Taken && e.PlayerTouched)
            {
                string group, prefab;
                Identify(grid, out group, out prefab);
                e.Taken = StartsWith(prefab, "Player-WW2-");
            }
            return e.Taken;
        }

        // The whole vehicle this grid is part of is a player's: taken, majority owned, or with a player's beacon.
        private bool HeldByPlayer(IMyCubeGrid grid)
        {
            bool result;
            if (held.TryGetValue(grid.EntityId, out result))
                return result;
            FillGroup(grid, GridLinkTypeEnum.Mechanical, heldUnit);
            result = false;
            foreach (var g in heldUnit)
                result |= Taken(g);
            result = result || PlayerMajority(heldUnit) || PlayerBeacon(heldUnit);
            foreach (var g in heldUnit)
                held[g.EntityId] = result;
            return result;
        }

        private bool AnyHeldByPlayer(List<IMyCubeGrid> list)
        {
            foreach (var g in list)
                if (HeldByPlayer(g))
                    return true;
            return false;
        }

        // Players own at least as many of its blocks as NPCs do (ties are the players').
        private static bool PlayerMajority(List<IMyCubeGrid> list)
        {
            int player = 0, npc = 0;
            foreach (var g in list)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    var kind = KindOf(b.OwnerId);
                    if (kind == Owner.Player)
                        player++;
                    else if (kind == Owner.Npc)
                        npc++;
                }
            return player > 0 && player >= npc;
        }

        private static bool PlayerBeacon(List<IMyCubeGrid> list)
        {
            foreach (var g in list)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    if (!(b is IMyBeacon) || b.BlockDefinition.Id.SubtypeName.StartsWith("WitM_NpcBeacon", StringComparison.Ordinal))
                        continue;
                    long builder = ((IMyCubeBlock)b).SlimBlock.BuiltBy;
                    if (KindOf(b.OwnerId) == Owner.Player || builder != 0 && MyAPIGateway.Players.TryGetSteamId(builder) != 0)
                        return true;
                }
            return false;
        }

        // Which sides own blocks of the grid (a deleted player's blocks count as a player's).
        private Owner OwnerOf(IMyCubeGrid grid)
        {
            Owner result;
            if (owners.TryGetValue(grid.EntityId, out result))
                return result;
            result = Owner.Nobody;
            foreach (var id in grid.BigOwners)
                result |= KindOf(id);
            foreach (var id in grid.SmallOwners)
                result |= KindOf(id);
            owners[grid.EntityId] = result;
            return result;
        }

        private static Owner KindOf(long identity)
        {
            if (identity == 0)
                return Owner.Nobody;
            if (MyAPIGateway.Players.TryGetSteamId(identity) != 0)
                return Owner.Player;
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            return faction != null && !faction.AcceptHumans ? Owner.Npc : Owner.Player;
        }

        // The vehicles standing in hangars, garages, factories and depot bays are there to be taken: one a player sits in, or that is
        // no longer where it was put, is the player's, whoever owns its blocks.
        private bool TakenByPlayer(IMyCubeGrid grid, NpcCleanupEntry entry)
        {
            var spot = new Vector3D(entry.MoveX, entry.MoveY, entry.MoveZ);
            return Vector3D.DistanceSquared(grid.GetPosition(), spot) > TakenDistance * TakenDistance
                || PlayerNear(Box(unit), TakenDistance) && PlayerSeated(unit);
        }

        // Also a player who logged off in the seat.
        private bool PlayerSeated(List<IMyCubeGrid> list)
        {
            foreach (var g in list)
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                {
                    var seat = b as IMyCockpit;
                    if (seat != null && seat.Pilot != null && seat.Pilot.IsPlayer)
                        return true;
                }
            return false;
        }

        private bool PlayerGridTouches(List<IMyCubeGrid> list)
        {
            var box = Box(list).Inflate(TouchMargin);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInBox(ref box))
            {
                var g = e as IMyCubeGrid;
                if (g != null && Alive(g) && !list.Contains(g) && HeldByPlayer(g))
                    return true;
            }
            return false;
        }

        // Where players are: what they control (a drone, a seat) and their body. A dead player has no place: QuietSeconds covers that.
        private void RefreshPlayers()
        {
            playerSpots.Clear();
            playerBuf.Clear();
            MyAPIGateway.Players.GetPlayers(playerBuf, p => p != null && !p.IsBot);
            foreach (var p in playerBuf)
            {
                playerSpots.Add(p.GetPosition());
                if (p.Character != null)
                    playerSpots.Add(p.Character.GetPosition());
            }
        }

        private bool PlayerNear(BoundingBoxD box, double range)
        {
            foreach (var p in playerSpots)
                if (box.DistanceSquared(p) < range * range)
                    return true;
            return false;
        }

        // ---------------- helpers ----------------

        private void RefreshContractIds()
        {
            contractIds.Clear();
            leftoverIds.Clear();
            var state = CargoContracts.State;
            if (state == null)
                return;
            foreach (var b in state.Bounties)
                if (b.Player != 0)
                    foreach (var id in b.Grids)
                        contractIds.Add(id);
            foreach (var r in state.Recons)
                if (r.Player != 0)
                    foreach (var id in r.Grids)
                        contractIds.Add(id);
            foreach (var c in state.Spains)
                if (c.Player != 0)
                    foreach (var id in c.Grids)
                        contractIds.Add(id);
            foreach (var l in state.ReconLeftovers)
                leftoverIds.Add(l.Grid);
        }

        // Spawn group and prefab of a grid; remembered, because MES can blank its record (SupplySites.SpawnGroupOf).
        private void Identify(IMyCubeGrid grid, out string group, out string prefab)
        {
            NpcCleanupEntry e;
            if (entries.TryGetValue(grid.EntityId, out e) && !string.IsNullOrEmpty(e.Group) && !string.IsNullOrEmpty(e.Prefab))
            {
                group = e.Group;
                prefab = e.Prefab;
                return;
            }
            group = SupplySites.SpawnGroupOf(grid);
            prefab = SupplySites.PrefabOf(grid);
            if (e != null)
            {
                e.Group = group;
                e.Prefab = prefab;
            }
        }

        private bool IsPermanentSite(IMyCubeGrid grid, string group)
        {
            return !string.IsNullOrEmpty(group) && (RefreshSites.Find(group) != null || group == CargoContracts.CartagenaGroup)
                || SupplySites.SiteOf(grid).Length > 0
                || grid.IsStatic && !string.IsNullOrEmpty(grid.CustomName) && siteNames.Contains(grid.CustomName);
        }

        private static void FillGroup(IMyCubeGrid grid, GridLinkTypeEnum link, List<IMyCubeGrid> into)
        {
            into.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, link, into);
            if (!into.Contains(grid))
                into.Add(grid);
        }

        private static BoundingBoxD Box(List<IMyCubeGrid> list)
        {
            var box = list[0].WorldAABB;
            foreach (var g in list)
                box.Include(g.WorldAABB);
            return box;
        }

        private static int Size(IMyCubeGrid grid)
        {
            return ((MyCubeGrid)grid).BlocksCount;
        }

        private static string Label(IMyCubeGrid grid)
        {
            return SupplySites.SpawnGroupOf(grid) ?? SupplySites.PrefabOf(grid) ?? grid.CustomName ?? grid.EntityId.ToString();
        }

        private static bool Alive(IMyCubeGrid grid)
        {
            return grid != null && !grid.MarkedForClose && !grid.Closed;
        }

        private static bool Exists(long id)
        {
            return Alive(MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid);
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
                    if (Exists(kv.Key))
                        state.Entries.Add(kv.Value);
                MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(MyAPIGateway.Utilities.SerializeToBinary(state)));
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

        private static bool Contains(string s, string token)
        {
            return s != null && s.IndexOf(token, StringComparison.Ordinal) >= 0;
        }
    }
}
