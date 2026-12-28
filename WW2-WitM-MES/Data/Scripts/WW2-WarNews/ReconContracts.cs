using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Contracts;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Recon contracts (production repo design/recon-forward-installations-review.md 3.2, phase 1). One family, one path: each site a
    // side holds offers one recon contract of a type that fits it (ReconType). Taking it gives a search-area GPS. Spawned targets appear
    // when a player of the side comes near; fixed and live targets are already there. Only an accepted recon photo of a designated grid
    // (the intel desk, ReconLink.cs) by anyone on the taker's side finishes it: the taker is paid, with scoreboard recon points (never war
    // score). A target lost before the photo cancels it without penalty. Built on the bounty path (Bounties.cs).
    public partial class CargoContracts
    {
        private const string ReconContractType = "WitM_Recon";
        private const int ReconOfferMinutes = 180, ReconMinutes = 90, ReconRestMinutes = 60, ReconLivePerSide = 3;
        private const int LeftoverMinutes = 10;
        private const double ReconSpawnRange = 6000, SearchRadius = 2000, LeftoverClear = 2500;
        // Force buildup 300-800 m from the enemy site; fixed targets among the three nearest enemy ones; an installation counts as hidden
        // more than WarMap's SiteRadius from a site.
        private const double BuildupMin = 300, BuildupMax = 800, SiteRadius = 1500, EstimateNewsHours = 6;
        private const int NearestTargets = 3;
        // Downed pilot and abandoned asset: 5-25 km from the site, 5 km from sites and bases, on ground under 8 degrees.
        private const double WreckMin = 5000, WreckMax = 25000, MaxSlope = 8, ConvoyRange = 60000;
        // Own planes for a downed pilot (fighters twice, as the pick should favour them) and armoured cars; key, name.
        private static readonly string[][] GrayDowned = { new[] { "Re2000", "Re.2000" }, new[] { "Re2000", "Re.2000" }, new[] { "Re2001", "Re.2001" },
            new[] { "Re2001", "Re.2001" }, new[] { "Ba65", "Ba.65" }, new[] { "Ba88", "Ba.88" } };
        private static readonly string[][] GreenDowned = { new[] { "MS406", "MS.406" }, new[] { "MS406", "MS.406" }, new[] { "D520", "D.520" },
            new[] { "D520", "D.520" }, new[] { "Potez630", "Potez 630" }, new[] { "Breguet693", "Breguet 693" } };
        private static readonly string[][] GrayCars = { new[] { "AB41", "AB 41" }, new[] { "AB43", "AB 43" } };
        private static readonly string[][] GreenCars = { new[] { "Panhard178", "Panhard 178" } };
        private static readonly string[][] GrayWrecks = { new[] { "AB41", "armoured car" }, new[] { "AB43", "armoured car" }, new[] { "L6_40", "light tank" },
            new[] { "M13_40", "medium tank" } };
        private static readonly string[][] GreenWrecks = { new[] { "Panhard178", "armoured car" }, new[] { "R35", "light tank" },
            new[] { "Somua_S35", "medium tank" } };
        private static readonly string[] GrayShipWrecks = { "NPC-WW2-Golo-Wreck-Gray", "NPC-WW2-Gabbiano-Wreck", "NPC-WW2-Francesco_Crispi-Wreck",
            "NPC-WW2-Spica-Wreck", "NPC-WW2-Comandante_Margottini-Wreck" };
        private static readonly string[] GreenShipWrecks = { "NPC-WW2-Golo-Wreck-Green", "NPC-WW2-La_Malouine-Wreck", "NPC-WW2-Bougainville-Wreck",
            "NPC-WW2-Le_Triomphant-Wreck" };

        private static readonly HashSet<long> PaidRecons = new HashSet<long>();
        private Func<ReconPhoto, string> photoListener;
        private Func<long, string, bool> photoAllower;
        private Func<ReconPhoto, string> estimateListener;

        private void LoadRecon()
        {
            photoListener = OnPhoto;
            photoAllower = AllowTarget;
            estimateListener = Estimate;
            IntelDesk.Listeners.Add(estimateListener);
            IntelDesk.Listeners.Add(photoListener);
            IntelDesk.Allowers.Add(photoAllower);
        }

        private void UnloadRecon()
        {
            IntelDesk.Listeners.Remove(photoListener);
            IntelDesk.Listeners.Remove(estimateListener);
            IntelDesk.Allowers.Remove(photoAllower);
            PaidRecons.Clear();
        }

        // ---------------- each pass ----------------

        private void ReconPass()
        {
            double now = WarNewsSession.Now();
            for (int i = State.Recons.Count - 1; i >= 0; i--)
            {
                var r = State.Recons[i];
                bool keep;
                if (r.Player == 0)
                {
                    keep = now - r.OfferedSeconds < ReconOfferMinutes * 60 && Holder(r.Site) == r.Side;
                    if (!keep)
                        WithdrawCopies(r.Copies, 0);
                }
                else
                    keep = TrackRecon(r, now);
                if (keep)
                    continue;
                State.Recons.RemoveAt(i);
                dirty = true;
            }
            State.ReconWaits.RemoveAll(w => w.UntilSeconds < now);
            State.ReconPlayerWaits.RemoveAll(w => w.UntilSeconds < now);
            State.ReconNews.RemoveAll(w => w.UntilSeconds < now);
            ClearLeftovers(now);
            foreach (var site in RefreshSites.All)
                OfferRecon(site, now);
            SyncRecons();
        }

        private bool TrackRecon(ReconContract r, double now)
        {
            var type = ReconType.Find(r.Type);
            if (type == null)
            {
                EndRecon(r, true, false);
                return false;
            }
            if (now - r.AcceptedSeconds >= ReconMinutes * 60)
            {
                EndRecon(r, true, false);
                Tell(r.Player, TimeoutText(r) + " Recon contract " + r.Number + " has ended.");
                Log("recon " + r.Number + " ran out of time");
                return false;
            }
            if (MyAPIGateway.ContractSystem.GetContractState(r.GameId) != MyCustomContractStateEnum.Active)
            {
                EndRecon(r, false, false);
                State.ReconPlayerWaits.Add(new BountyWait { Player = r.Player, UntilSeconds = now + AbandonWaitMinutes * 60 });
                Log("recon " + r.Number + " abandoned");
                return false;
            }
            if (type.Mechanic == ReconMechanic.Fixed)
            {
                if (r.TargetSite.Length > 0 ? Holder(r.TargetSite) == Enemy(r.Side) : AnyAlive(r.Grids))
                    return true;
                CancelRecon(r, "The target is no longer the enemy's. Recon contract " + r.Number + " is cancelled; nothing is lost.");
                return false;
            }
            if (type.Mechanic == ReconMechanic.Live)
            {
                if (AnyAlive(r.Grids))
                    return true;
                CancelRecon(r, "The convoy is out of reach. Recon contract " + r.Number + " is cancelled; nothing is lost.");
                return false;
            }
            if (!r.Spawned)
            {
                if (SideNear(r.Side, ReconSpot(r), ReconSpawnRange))
                    SpawnRecon(r, now);
                return true;
            }
            if (r.Grids.Count < r.Groups.Count)
                ClaimReconNear(r);
            if (r.Grids.Count == 0)
            {
                if (now - r.SpawnedSeconds < ClaimSeconds)
                    return true;
                r.Spawned = false;
                if (r.SpawnTries < SpawnTries)
                    return true;
                CancelRecon(r, "The target could not be found. Recon contract " + r.Number + " is cancelled.");
                return false;
            }
            if (AnyAlive(r.Grids))
                return true;
            CancelRecon(r, "The target is no longer there. Recon contract " + r.Number + " is cancelled; nothing is lost.");
            return false;
        }

        private static string TimeoutText(ReconContract r)
        {
            switch (r.Type)
            {
                case "Patrol":
                    return "The " + (r.Groups.Count > 1 ? "patrol" : "ship") + " has left the area.";
                case "Buildup":
                    return "The enemy force has dispersed.";
                case "Pilot":
                    return "The pilot was taken prisoner.";
                case "Defence":
                    return "The enemy has moved the position.";
                case "Asset":
                    return "The enemy has recovered the wreck.";
                default:
                    return "The intelligence is out of date.";
            }
        }

        private static string Enemy(string side)
        {
            return side == "Gray" ? "Green" : side == "Green" ? "Gray" : "";
        }

        // Ends an accepted contract without pay. Spawned targets are removed unless they stay as leftovers (after a finish).
        private void EndRecon(ReconContract r, bool failContract, bool keepTargets)
        {
            if (r.Spawned)
            {
                if (keepTargets)
                    foreach (var id in r.Grids)
                        State.ReconLeftovers.Add(new ReconLeftover { Grid = id, AfterSeconds = WarNewsSession.Now() + LeftoverMinutes * 60 });
                else
                    CloseGrids(r.Grids);
            }
            RemoveSearchArea(r);
            if (failContract && MyAPIGateway.ContractSystem.GetContractState(r.GameId) == MyCustomContractStateEnum.Active)
                MyAPIGateway.ContractSystem.TryFailCustomContract(r.GameId);
            dirty = true;
        }

        private void CancelRecon(ReconContract r, string message)
        {
            EndRecon(r, true, false);
            Tell(r.Player, message);
            Log("recon " + r.Number + " cancelled");
        }

        private bool SideNear(string side, Vector3D spot, double range)
        {
            foreach (var p in players)
                if (Vector3D.DistanceSquared(p.GetPosition(), spot) < range * range && Scoreboard.SideOf(p.IdentityId) == side)
                    return true;
            return false;
        }

        private void ClearLeftovers(double now)
        {
            for (int i = State.ReconLeftovers.Count - 1; i >= 0; i--)
            {
                var l = State.ReconLeftovers[i];
                var e = MyAPIGateway.Entities.GetEntityById(l.Grid);
                if (e != null && !e.MarkedForClose)
                {
                    if (now < l.AfterSeconds)
                        continue;
                    bool near = false;
                    foreach (var p in players)
                        if (Vector3D.DistanceSquared(p.GetPosition(), e.GetPosition()) < LeftoverClear * LeftoverClear)
                        {
                            near = true;
                            break;
                        }
                    if (near)
                        continue;
                    CloseGrids(new List<long> { l.Grid });
                }
                State.ReconLeftovers.RemoveAt(i);
                dirty = true;
            }
        }

        // A vehicle a player took over, partially owns, docks to, or sits in is never removed (owner 2026-12-26).
        private static bool PlayerHeld(List<IMyCubeGrid> group)
        {
            var online = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(online, p => p != null && !p.IsBot);
            var blocks = new List<IMySlimBlock>();
            foreach (var g in group)
            {
                foreach (var o in g.BigOwners)
                    if (o != 0 && MyAPIGateway.Players.TryGetSteamId(o) != 0)
                        return true;
                foreach (var o in g.SmallOwners)
                    if (o != 0 && MyAPIGateway.Players.TryGetSteamId(o) != 0)
                        return true;
                var ctrl = MyAPIGateway.Players.GetPlayerControllingEntity(g);
                if (ctrl != null && !ctrl.IsBot)
                    return true;
                if (online.Count > 0)
                {
                    blocks.Clear();
                    g.GetBlocks(blocks, b => b.FatBlock is IMyCockpit);
                    foreach (var b in blocks)
                    {
                        var cockpit = (IMyCockpit)b.FatBlock;
                        if (cockpit.Pilot == null)
                            continue;
                        long pilotId = cockpit.Pilot.EntityId;
                        foreach (var p in online)
                            if (p.Character != null && p.Character.EntityId == pilotId)
                                return true;
                    }
                }
            }
            return false;
        }

        private static void CloseGrids(List<long> ids)
        {
            var group = new List<IMyCubeGrid>();
            foreach (var id in ids)
            {
                var grid = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose)
                    continue;
                group.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, group);
                if (!group.Contains(grid))
                    group.Add(grid);
                if (PlayerHeld(group))
                    continue;   // captured, docked to a player grid, or occupied: leave it alone
                foreach (var g in group)
                    if (!g.MarkedForClose)
                        g.Close();
            }
        }

        private static bool AnyAlive(List<long> ids)
        {
            foreach (var id in ids)
            {
                var e = MyAPIGateway.Entities.GetEntityById(id);
                if (e != null && !e.MarkedForClose && !e.Closed)
                    return true;
            }
            return false;
        }

        // ---------------- spawning ----------------

        private void SpawnRecon(ReconContract r, double now)
        {
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            HookSpawns();
            r.SpawnTries++;
            int asked = 0;
            foreach (var g in r.Groups)
                asked += SpawnReconGrid(r, g);
            if (asked == 0)
            {
                if (r.SpawnTries >= SpawnTries)
                    CancelRecon(r, "The target could not be found. Recon contract " + r.Number + " is cancelled.");
                return;
            }
            r.Spawned = true;
            r.SpawnedSeconds = now;
            dirty = true;
            Log("recon " + r.Number + ": " + asked + " of " + r.Groups.Count + " spawned");
        }

        // Public for tests.
        public static int SpawnReconGrid(ReconContract r, string group)
        {
            if (group.StartsWith("WW2-Recon-Patrol-", StringComparison.Ordinal))
                return Spawn(group, ReconSpot(r), 50, 600, 0, true);
            if (group.StartsWith("WW2-Recon-Anchored-", StringComparison.Ordinal))
                return Spawn(group, ReconSpot(r), 40, 300, 0, true);
            if (group.StartsWith("WW2-Recon-Downed-", StringComparison.Ordinal) || group.StartsWith("WW2-Recon-Wreck-", StringComparison.Ordinal))
                return SpawnWreck(group, ReconSpot(r)) ? 1 : 0;
            if (group.StartsWith("NPC-WW2-", StringComparison.Ordinal))
                return Spawn(group, ReconSpot(r), 0, 100, 0, true);
            if (group.StartsWith("WW2-Emplacement-", StringComparison.Ordinal))
                return Spawn(group, ReconSpot(r), 30, 200, 0, false);
            return Spawn(group, ReconSpot(r), 15, 120, 2, false);
        }

        // Called from OnSpawned for groups starting WW2-Recon-.
        private static bool ClaimRecon(IMyCubeGrid grid, string group)
        {
            foreach (var r in State.Recons)
                if (r.Player != 0 && r.Spawned && WantsGroup(r, group)
                    && Vector3D.DistanceSquared(grid.GetPosition(), ReconSpot(r)) < ClaimRange * ClaimRange)
                {
                    ClaimRecon(r, grid);
                    return true;
                }
            return false;
        }

        private static bool WantsGroup(ReconContract r, string group)
        {
            int wanted = 0, have = 0;
            foreach (var g in r.Groups)
                if (g == group)
                    wanted++;
            foreach (var id in r.Grids)
            {
                var grid = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
                if (grid != null && SupplySites.SpawnGroupOf(grid) == group)
                    have++;
            }
            return have < wanted;
        }

        private static void ClaimReconNear(ReconContract r)
        {
            var sphere = new BoundingSphereD(ReconSpot(r), ClaimRange);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || r.Grids.Contains(grid.EntityId) || ReconClaimed(grid.EntityId))
                    continue;
                var group = SupplySites.SpawnGroupOf(grid);
                if (group != null && WantsGroup(r, group))
                    ClaimRecon(r, grid);
            }
        }

        private static void ClaimRecon(ReconContract r, IMyCubeGrid grid)
        {
            var group = SupplySites.SpawnGroupOf(grid) ?? "";
            if (group.StartsWith("WW2-Recon-Downed-", StringComparison.Ordinal) || group.StartsWith("WW2-Recon-Wreck-", StringComparison.Ordinal))
            {
                Seat(grid, ReconSpot(r));
                if (r.Type == "Pilot")
                    DownedBeacon.Apply(grid, r.What.Contains("downed") ? "plane" : "car", r.Side);
            }
            r.Grids.Add(grid.EntityId);
            if (instance != null)
                instance.dirty = true;
            Log("recon " + r.Number + ": target grid " + grid.EntityId);
        }

        private static bool ReconClaimed(long id)
        {
            foreach (var r in State.Recons)
                if (r.Grids.Contains(id))
                    return true;
            return false;
        }

        // ---------------- the photo ----------------

        // The intel desk: an accepted photo. Finishes every accepted contract of the photographer's side it is a target of.
        private string OnPhoto(ReconPhoto p)
        {
            if (!isServer || p == null)
                return null;
            var text = new StringBuilder();
            foreach (var r in State.Recons.ToArray())
                if (r.Player != 0 && r.Side == p.Side && IsReconTarget(r, p.Grid))
                {
                    var t = FinishRecon(r, p);
                    if (!string.IsNullOrEmpty(t))
                        text.Append(text.Length > 0 ? "\n" : "").Append(t);
                }
            return text.ToString();
        }

        // The camera allows a contract's own-side or wrecked target (no camera pay; the contract pays).
        private bool AllowTarget(long grid, string side)
        {
            foreach (var r in State.Recons)
                if (r.Player != 0 && r.Side == side && IsReconTarget(r, grid))
                    return true;
            return false;
        }

        private static bool IsReconTarget(ReconContract r, long gridId)
        {
            if (r.Grids.Contains(gridId))
                return true;
            var grid = MyAPIGateway.Entities.GetEntityById(gridId) as IMyCubeGrid;
            if (grid == null)
                return false;
            if (r.TargetSite.Length > 0 && ReconType.Find(r.Type) != null && ReconType.Find(r.Type).Mechanic == ReconMechanic.Fixed
                && SupplySites.SpawnGroupOf(grid) == r.TargetSite)
                return true;
            if (r.Grids.Count == 0)
                return false;
            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            foreach (var g in group)
                if (r.Grids.Contains(g.EntityId))
                    return true;
            return false;
        }

        // Public for tests. Pays the taker, closes the game contract; returns the text for the photographer.
        public string FinishRecon(ReconContract r, ReconPhoto p)
        {
            State.Recons.Remove(r);
            EndRecon(r, false, true);
            int pay = r.Pay;
            MyAPIGateway.Players.RequestChangeBalance(r.Player, pay);
            int points = Math.Max(1, pay / ScorePer);
            Scoreboard.Award(r.Player, points, ScoreKind.Recon);
            var factions = MyAPIGateway.Session.Factions;
            var npc = factions.TryGetFactionByTag(r.Side == "Gray" ? "GRAY" : "GREEN");
            if (npc != null)
                factions.SetReputationBetweenPlayerAndFaction(r.Player, npc.FactionId,
                    Math.Min(1500, factions.GetReputationBetweenPlayerAndFaction(r.Player, npc.FactionId) + Reputation));
            PaidRecons.Add(r.GameId);
            var contract = MyAPIGateway.ContractSystem.GetContractById(r.GameId);
            if (contract != null && contract.ContractCondition != null && MyAPIGateway.ContractSystem.IsContractActive(r.GameId))
            {
                contract.ContractCondition.FinalizeCondition();
                if (!MyAPIGateway.ContractSystem.TryFinishCustomContract(r.GameId))
                    Log("recon " + r.Number + " was paid but the game would not finish it");
            }
            var paid = "+" + Money(pay) + ", " + points + " recon point" + (points == 1 ? "" : "s");
            Log("recon " + r.Number + ": photo by " + p.Identity + ", paid " + pay + " to " + r.Player);
            if (p.Identity == r.Player)
                return "Recon contract " + r.Number + " done: " + paid + ".";
            Tell(r.Player, "Recon contract " + r.Number + " done by " + PlayerName(p.Identity) + ": " + paid + ".");
            return "Recon contract " + r.Number + " (" + PlayerName(r.Player) + "'s) done.";
        }

        private static string PlayerName(long identity)
        {
            var list = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(list, i => i.IdentityId == identity);
            return list.Count > 0 ? list[0].DisplayName : "a player";
        }

        // ---------------- offers ----------------

        private void OfferRecon(RefreshSite site, double now)
        {
            var side = Holder(site.Group);
            if (side.Length == 0 || State.Recons.Exists(r => r.Site == site.Group && r.Player == 0)
                || State.ReconWaits.Exists(w => w.Site == site.Group))
                return;
            Vector3D origin;
            if (!SupplySites.Position(site, out origin))
                return;
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            level = MathHelper.Clamp(level, 1, 5);
            var types = new List<ReconType>();
            foreach (var t in ReconType.All)
                if (t.For(site))
                    types.Add(t);
            while (types.Count > 0)
            {
                int k = MyUtils.GetRandomInt(0, types.Count);
                var type = types[k];
                types.RemoveAt(k);
                var r = new ReconContract { Site = site.Group, Side = side, Type = type.Key, OfferedSeconds = now };
                if (!BuildRecon(r, type, site, origin, level))
                    continue;
                r.Pay = ReconPay(type, r.Groups.Count > 1, level);
                State.LastNumber = State.LastNumber % 999 + 1;
                r.Number = State.LastNumber;
                State.Recons.Add(r);
                dirty = true;
                return;
            }
        }

        // Base (group base for several grids) plus 25% per War Level above 1, rounded to 5,000.
        public static int ReconPay(ReconType type, bool group, int level)
        {
            double pay = (group ? type.GroupPay : type.Pay) * (1 + 0.25 * (MathHelper.Clamp(level, 1, 5) - 1));
            return (int)(Math.Round(pay / 5000) * 5000);
        }

        // Fills in the target of a new offer; false when this type has nothing to offer here now.
        private bool BuildRecon(ReconContract r, ReconType type, RefreshSite site, Vector3D origin, int level)
        {
            switch (type.Key)
            {
                case "Patrol":
                    return BuildPatrol(r, origin, level);
                case "Buildup":
                    return BuildBuildup(r, origin, level);
                case "Installation":
                    return BuildInstallation(r, origin);
                case "Site":
                    return BuildSite(r, origin);
                case "Pilot":
                    return BuildPilot(r, site, origin);
                case "Convoy":
                    return LiveConvoys(r.Side, origin).Count > 0 && BuildConvoy(r, origin);
                case "Defence":
                    return BuildDefence(r, origin);
                case "Asset":
                    return BuildAsset(r, site, origin);
            }
            return false;
        }

        // The enemy-held sites nearest the origin (at most NearestTargets), nearest first.
        private List<RefreshSite> EnemySites(string side, Vector3D origin)
        {
            var enemy = Enemy(side);
            var list = new List<KeyValuePair<double, RefreshSite>>();
            foreach (var s in RefreshSites.All)
            {
                Vector3D p;
                if (Holder(s.Group) == enemy && SupplySites.Position(s, out p))
                    list.Add(new KeyValuePair<double, RefreshSite>(Vector3D.DistanceSquared(p, origin), s));
            }
            list.Sort((a, b) => a.Key.CompareTo(b.Key));
            var sites = new List<RefreshSite>();
            for (int i = 0; i < list.Count && i < NearestTargets; i++)
                sites.Add(list[i].Value);
            return sites;
        }

        private static bool Busy(ReconContract r)
        {
            return State.Recons.Exists(x => x != r && x.Side == r.Side && x.Type == r.Type
                && (r.TargetSite.Length > 0 ? x.TargetSite == r.TargetSite : x.Grids.Exists(r.Grids.Contains)));
        }

        // Force buildup: 2-4 enemy vehicles (depot), parked planes (airfield) or anchored ships (port) 300-800 m from an enemy site.
        private bool BuildBuildup(ReconContract r, Vector3D origin, int level)
        {
            var sites = EnemySites(r.Side, origin);
            if (sites.Count == 0)
                return false;
            var site = sites[MyUtils.GetRandomInt(0, sites.Count)];
            var domain = site.Kind == SiteKind.Port ? BountyDomain.Sea : site.Airfield ? BountyDomain.Air : BountyDomain.Ground;
            var units = new List<BountyTarget>();
            foreach (var t in BountyTarget.All)
                if (t.Domain == domain && t.Side == Enemy(r.Side) && t.Level <= Math.Min(level, 3))
                    units.Add(t);
            Vector3D at, spot;
            if (units.Count == 0 || !SupplySites.Position(site, out at) || !NearSpot(at, BuildupMin, BuildupMax, domain == BountyDomain.Sea, out spot))
                return false;
            r.TargetSite = site.Group;
            if (Busy(r))
                return false;
            SetReconSpot(r, spot);
            int count = 2 + (level >= 3 ? 1 : 0) + (level >= 5 ? 1 : 0);
            var prefix = domain == BountyDomain.Sea ? "WW2-Recon-Anchored-" : "WW2-Recon-Parked-";
            for (int i = 0; i < count; i++)
                r.Groups.Add(prefix + units[MyUtils.GetRandomInt(0, units.Count)].Key);
            var adj = WarNewsText.Adj(Enemy(r.Side));
            r.What = domain == BountyDomain.Sea ? adj + " warships gathering off " + CargoGoods.SiteName(site.Group)
                : domain == BountyDomain.Air ? adj + " aircraft parked near " + CargoGoods.SiteName(site.Group)
                : adj + " armour gathering near " + CargoGoods.SiteName(site.Group);
            return true;
        }

        // A spot min-max metres from the centre: on water for ships, else on dry land.
        private static bool NearSpot(Vector3D centre, double min, double max, bool sea, out Vector3D spot)
        {
            spot = Vector3D.Zero;
            var planet = MyGamePruningStructure.GetClosestPlanet(centre);
            if (planet == null)
                return false;
            var core = planet.PositionComp.WorldAABB.Center;
            double level = planet.MinimumRadius * SeaRadius;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                var up = Vector3D.Normalize(centre - core);
                var side = Vector3D.CalculatePerpendicularVector(up);
                double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
                var ground = planet.GetClosestSurfacePointGlobal(centre + (side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn))
                    * MyUtils.GetRandomDouble(min, max));
                double radius = Vector3D.Distance(ground, core);
                if (sea ? radius > level - 20 : radius < level + 4)
                    continue;
                spot = sea ? core + Vector3D.Normalize(ground - core) * level : ground;
                return true;
            }
            return false;
        }

        // Installation identification: a hidden enemy installation (factory, hangar, garage, ammo depot, Manufactory) away from the sites,
        // one of the three nearest the offering site.
        private bool BuildInstallation(ReconContract r, Vector3D origin)
        {
            var enemyTag = r.Side == "Gray" ? "GREEN" : "GRAY";
            var sitePoints = new List<Vector3D>();
            foreach (var s in RefreshSites.All)
            {
                Vector3D p;
                if (SupplySites.Position(s, out p))
                    sitePoints.Add(p);
            }
            var found = new List<KeyValuePair<double, IMyCubeGrid>>();
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || !grid.IsStatic || grid.MarkedForClose || grid.BigOwners.Count == 0
                    || WarMap.InstallationName(SupplySites.PrefabOf(grid)) == null)
                    return false;
                var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
                if (owner == null || owner.Tag != enemyTag)
                    return false;
                var pos = grid.GetPosition();
                foreach (var p in sitePoints)
                    if (Vector3D.DistanceSquared(p, pos) < SiteRadius * SiteRadius)
                        return false;
                found.Add(new KeyValuePair<double, IMyCubeGrid>(Vector3D.DistanceSquared(pos, origin), grid));
                return false;
            });
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            while (found.Count > NearestTargets)
                found.RemoveAt(found.Count - 1);
            while (found.Count > 0)
            {
                int k = MyUtils.GetRandomInt(0, found.Count);
                var grid = found[k].Value;
                found.RemoveAt(k);
                r.Grids.Clear();
                r.Grids.Add(grid.EntityId);
                if (Busy(r))
                    continue;
                SetReconSpot(r, grid.GetPosition());
                r.Place = WarNewsPlaces.Nearest(grid.GetPosition());
                r.What = "a hidden " + WarNewsText.Adj(Enemy(r.Side)) + " installation";
                return true;
            }
            r.Grids.Clear();
            return false;
        }

        // Site reconnaissance: an enemy port, airfield or depot; the photo reports its supply estimate.
        private bool BuildSite(ReconContract r, Vector3D origin)
        {
            var sites = EnemySites(r.Side, origin);
            while (sites.Count > 0)
            {
                int k = MyUtils.GetRandomInt(0, sites.Count);
                var site = sites[k];
                sites.RemoveAt(k);
                Vector3D at;
                r.TargetSite = site.Group;
                if (Busy(r) || !SupplySites.Position(site, out at))
                    continue;
                SetReconSpot(r, at);
                r.What = "the " + WarNewsText.Adj(Enemy(r.Side)) + " " + SiteWord(site) + " at " + site.Name;
                return true;
            }
            r.TargetSite = "";
            return false;
        }

        private static string SiteWord(RefreshSite site)
        {
            return site.Kind == SiteKind.Port ? "port" : site.Airfield ? "airfield" : "depot";
        }

        // Downed pilot (design 3.4): the side's own plane (airfield) or armoured car (depot), wrecked, outside the side's territory.
        private static bool BuildPilot(ReconContract r, RefreshSite site, Vector3D origin)
        {
            var list = site.Airfield ? (r.Side == "Gray" ? GrayDowned : GreenDowned) : (r.Side == "Gray" ? GrayCars : GreenCars);
            var pick = list[MyUtils.GetRandomInt(0, list.Length)];
            Vector3D spot;
            if (!PickWreckSpot(origin, r.Side, out spot))
                return false;
            SetReconSpot(r, spot);
            r.Place = WarNewsPlaces.Nearest(spot);
            r.Groups.Add("WW2-Recon-Downed-" + pick[0]);
            r.What = site.Airfield ? "our downed " + pick[1] : "our disabled " + pick[1];
            return true;
        }

        // Abandoned asset: an enemy wreck, a vehicle on land (depot) or a ship aground (port).
        private static bool BuildAsset(ReconContract r, RefreshSite site, Vector3D origin)
        {
            var enemy = Enemy(r.Side);
            Vector3D spot;
            if (site.Kind == SiteKind.Port)
            {
                var ships = enemy == "Gray" ? GrayShipWrecks : GreenShipWrecks;
                var ship = BountyTarget.Find(enemy == "Gray" ? "Gabbiano" : "La_Malouine");
                if (ship == null || !PickSpot(origin, ship, out spot))
                    return false;
                r.Groups.Add(ships[MyUtils.GetRandomInt(0, ships.Length)]);
                r.What = "an abandoned " + WarNewsText.Adj(enemy) + " ship";
            }
            else
            {
                var list = enemy == "Gray" ? GrayWrecks : GreenWrecks;
                var pick = list[MyUtils.GetRandomInt(0, list.Length)];
                if (!PickWreckSpot(origin, "", out spot))
                    return false;
                r.Groups.Add("WW2-Recon-Wreck-" + pick[0]);
                r.What = "an abandoned " + WarNewsText.Adj(enemy) + " " + pick[1];
            }
            SetReconSpot(r, spot);
            r.Place = WarNewsPlaces.Nearest(spot);
            return true;
        }

        // Defensive position: 2 enemy gun emplacements (3 from War Level 4) in the field, 5-15 km out toward the enemy.
        private static bool BuildDefence(ReconContract r, Vector3D origin)
        {
            var enemy = Enemy(r.Side);
            var standIn = BountyTarget.Find(enemy == "Gray" ? "AB41" : "Panhard178");
            Vector3D spot;
            if (standIn == null || !PickSpot(origin, standIn, out spot))
                return false;
            SetReconSpot(r, spot);
            r.Place = WarNewsPlaces.Nearest(spot);
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            for (int i = 0; i < (level >= 4 ? 3 : 2); i++)
                r.Groups.Add("WW2-Emplacement-" + enemy);
            r.What = "a " + WarNewsText.Adj(enemy) + " gun position";
            return true;
        }

        // Convoy recon: the nearest live enemy convoy to the site; all its trucks are designated. Picked again at acceptance.
        private static bool BuildConvoy(ReconContract r, Vector3D origin)
        {
            r.Grids.Clear();
            var convoys = LiveConvoys(r.Side, origin);
            if (convoys.Count == 0)
                return false;
            var lead = convoys[0];
            var group = SupplySites.SpawnGroupOf(lead);
            var sphere = new BoundingSphereD(lead.GetPosition(), 2000);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var g = e as IMyCubeGrid;
                if (g != null && !g.MarkedForClose && SupplySites.SpawnGroupOf(g) == group)
                    r.Grids.Add(g.EntityId);
            }
            SetReconSpot(r, lead.GetPosition());
            r.Place = WarNewsPlaces.Nearest(lead.GetPosition());
            r.What = "a " + WarNewsText.Adj(Enemy(r.Side)) + " supply convoy";
            return r.Grids.Count > 0;
        }

        // Live enemy convoy trucks within ConvoyRange of the origin, nearest first.
        private static List<IMyCubeGrid> LiveConvoys(string side, Vector3D origin)
        {
            var enemyTag = side == "Gray" ? "GREEN" : "GRAY";
            var found = new List<KeyValuePair<double, IMyCubeGrid>>();
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.BigOwners.Count == 0)
                    return false;
                var group = SupplySites.SpawnGroupOf(grid);
                if (group == null || !group.StartsWith("WW2-Convoy-", StringComparison.Ordinal))
                    return false;
                var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
                double d = Vector3D.DistanceSquared(grid.GetPosition(), origin);
                if (owner != null && owner.Tag == enemyTag && d < ConvoyRange * ConvoyRange)
                    found.Add(new KeyValuePair<double, IMyCubeGrid>(d, grid));
                return false;
            });
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            var list = new List<IMyCubeGrid>();
            foreach (var f in found)
                list.Add(f.Value);
            return list;
        }

        // A spot 5-25 km from the origin on dry, nearly flat ground, outside the avoided side's territory (design 3.5), 5 km from ports,
        // airfields, depots and player base cores.
        private static bool PickWreckSpot(Vector3D origin, string avoidSide, out Vector3D spot)
        {
            spot = Vector3D.Zero;
            var planet = MyGamePruningStructure.GetClosestPlanet(origin);
            if (planet == null)
                return false;
            var core = planet.PositionComp.WorldAABB.Center;
            double sea = planet.MinimumRadius * SeaRadius;
            var keep = KeepAwayPoints();
            foreach (var s in RefreshSites.All)
            {
                Vector3D p;
                if (s.Kind == SiteKind.Depot && SupplySites.Position(s, out p))
                    keep.Add(p);
            }
            for (int attempt = 0; attempt < 40; attempt++)
            {
                var up = Vector3D.Normalize(origin - core);
                var side = Vector3D.CalculatePerpendicularVector(up);
                double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
                var p = planet.GetClosestSurfacePointGlobal(origin + (side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn))
                    * MyUtils.GetRandomDouble(WreckMin, WreckMax));
                if (Vector3D.Distance(p, core) < sea + 4 || (avoidSide.Length > 0 && SupplySites.InSideZone(p, avoidSide)))
                    continue;
                // Neutral Spain stays out of the war (a spot there would look like free ground now that territory stops at its border).
                if (WW2WitM.WarNewsSystem.SpainBorder.Contains(p))
                    continue;
                bool near = false;
                foreach (var k in keep)
                    if (Vector3D.DistanceSquared(p, k) < KeepAway * KeepAway)
                    {
                        near = true;
                        break;
                    }
                if (near)
                    continue;
                // 10 tries within 150 m for flat ground.
                for (int i = 0; i < 10; i++)
                {
                    var q = i == 0 ? p : planet.GetClosestSurfacePointGlobal(p + Vector3D.CalculatePerpendicularVector(Vector3D.Normalize(p - core))
                        * MyUtils.GetRandomDouble(-150, 150) + Vector3D.Cross(Vector3D.Normalize(p - core), Vector3D.CalculatePerpendicularVector(
                        Vector3D.Normalize(p - core))) * MyUtils.GetRandomDouble(-150, 150));
                    var n = GroundNormal(planet, core, q);
                    if (Vector3D.Distance(q, core) >= sea + 4 && Vector3D.Dot(n, Vector3D.Normalize(q - core)) >= Math.Cos(MathHelper.ToRadians(MaxSlope)))
                    {
                        spot = q;
                        return true;
                    }
                }
            }
            return false;
        }

        private static Vector3D GroundNormal(MyPlanet planet, Vector3D core, Vector3D at)
        {
            var up = Vector3D.Normalize(at - core);
            var s = Vector3D.CalculatePerpendicularVector(up);
            var t = Vector3D.Cross(up, s);
            var a = planet.GetClosestSurfacePointGlobal(at + s * 4);
            var b = planet.GetClosestSurfacePointGlobal(at + t * 4);
            var c = planet.GetClosestSurfacePointGlobal(at - s * 4);
            var d = planet.GetClosestSurfacePointGlobal(at - t * 4);
            var n = Vector3D.Normalize(Vector3D.Cross(a - c, b - d));
            return Vector3D.Dot(n, up) < 0 ? -n : n;
        }

        // A wreck: on the ground normal, random heading, nose 3-5 degrees down, rolled 5-10 degrees onto one wing; Seat lowers it after
        // the spawn. Static from the spawn (WW2-SpawnConditions-Recon-Wreck).
        private static bool SpawnWreck(string group, Vector3D spot)
        {
            var mes = SupplySession.Mes();
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (mes == null || planet == null)
                return false;
            var core = planet.PositionComp.WorldAABB.Center;
            var n = GroundNormal(planet, core, spot);
            var side = Vector3D.CalculatePerpendicularVector(n);
            double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
            var fwd = side * Math.Cos(turn) + Vector3D.Cross(n, side) * Math.Sin(turn);
            double pitch = MathHelper.ToRadians(MyUtils.GetRandomDouble(3, 5));
            var fwd2 = Vector3D.Normalize(fwd * Math.Cos(pitch) - n * Math.Sin(pitch));
            var up2 = Vector3D.Normalize(n * Math.Cos(pitch) + fwd * Math.Sin(pitch));
            double roll = MathHelper.ToRadians(MyUtils.GetRandomDouble(5, 10)) * (MyUtils.GetRandomInt(0, 2) == 0 ? -1 : 1);
            var right = Vector3D.Cross(fwd2, up2);
            var up3 = Vector3D.Normalize(up2 * Math.Cos(roll) + right * Math.Sin(roll));
            if (mes.Spawn(group, MatrixD.CreateWorld(spot + n * 3, fwd2, up3)))
                return true;
            Log("no room for " + group);
            return false;
        }

        // Lowers a spawned wreck so its lowest point is 0.5-1 m in the ground at the spot.
        private static void Seat(IMyCubeGrid grid, Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (planet == null)
                return;
            var up = Vector3D.Normalize(spot - planet.PositionComp.WorldAABB.Center);
            var box = grid.PositionComp.LocalAABB;
            var m = grid.WorldMatrix;
            double lowest = double.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3D((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z);
                lowest = Math.Min(lowest, Vector3D.Dot(Vector3D.Transform(c, m) - spot, up));
            }
            m.Translation += up * (-MyUtils.GetRandomDouble(0.5, 1) - lowest);
            grid.WorldMatrix = m;
        }

        // ---------------- supply estimates (design 3.7) ----------------

        // Every accepted photo of an enemy port, airfield or depot: an estimate in five steps, never the number. War News carries it at
        // most once per site per side every 6 hours.
        private string Estimate(ReconPhoto p)
        {
            if (!isServer || p == null || p.Side.Length == 0 || p.TargetSide == p.Side)
                return null;
            var grid = MyAPIGateway.Entities.GetEntityById(p.Grid) as IMyCubeGrid;
            var site = grid != null ? RefreshSites.Find(SupplySites.SpawnGroupOf(grid)) : null;
            if (site == null || !SupplySites.Tracked.Contains(site))
                return null;
            var words = SupplyWords(site.Group);
            var key = p.Side + ":" + site.Group;
            if (!State.ReconNews.Exists(w => w.Site == key))
            {
                State.ReconNews.Add(new CargoWait { Site = key, UntilSeconds = WarNewsSession.Now() + EstimateNewsHours * 3600 });
                dirty = true;
                var owner = SupplyApi.GetOwner(site.Group);
                WarNews.Post(WarNewsText.Adj(p.Side) + " reconnaissance reports the " + (owner.Length > 0 ? WarNewsText.Adj(owner) + " " : "")
                    + SiteWord(site) + " at " + site.Name + " " + words + ".", p.Side);
            }
            return "Supply estimate at " +MyAPIGateway.Session.GameDateTime.ToString("HH:mm") + ": " + words + ".";
        }

        // Public for tests. Cut on the site's own Low and Full lines: half of Low, Low, the middle of Normal, Full.
        public static string SupplyWords(string group)
        {
            if (SupplyApi.GetOwner(group).Length == 0)
                return "abandoned, no supply to speak of";
            return SupplyWords(SupplyApi.GetStock(group), SupplySites.LowBelow(group), SupplySites.FullAt(group));
        }

        public static string SupplyWords(int stock, int low, int full)
        {
            if (stock * 2 < low)
                return "critically short of supplies";
            if (stock < low)
                return "short of supplies";
            if (stock * 2 < low + full)
                return "adequately supplied";
            if (stock < full)
                return "well supplied";
            return "fully stocked";
        }

        // Naval patrol: one enemy warship, or at War Level 3 and up a group (2, 3 at War Level 5), offshore 5-15 km out toward the enemy.
        private static bool BuildPatrol(ReconContract r, Vector3D origin, int level)
        {
            var ships = new List<BountyTarget>();
            foreach (var t in BountyTarget.All)
                if (t.Domain == BountyDomain.Sea && t.Side != r.Side && t.Side.Length > 0 && t.Level <= Math.Min(level, 3))
                    ships.Add(t);
            if (ships.Count == 0)
                return false;
            int count = level >= 5 ? 3 : level >= 3 ? 2 : 1;
            var first = ships[MyUtils.GetRandomInt(0, ships.Count)];
            Vector3D spot;
            if (!PickSpot(origin, first, out spot))
                return false;
            SetReconSpot(r, spot);
            r.Place = WarNewsPlaces.Nearest(spot);
            r.Groups.Add("WW2-Recon-Patrol-" + first.Key);
            for (int i = 1; i < count; i++)
                r.Groups.Add("WW2-Recon-Patrol-" + ships[MyUtils.GetRandomInt(0, ships.Count)].Key);
            r.What = count == 1 ? "the " + WarNewsText.Adj(first.Side) + " " + first.Kind + " " + first.Name
                : "a " + WarNewsText.Adj(first.Side) + " patrol of " + count + " warships";
            return true;
        }

        private void SyncRecons()
        {
            var system = MyAPIGateway.ContractSystem;
            foreach (var r in State.Recons)
            {
                var end = Block(r.Site);
                if (r.Player != 0 || end == null)
                    continue;
                for (int i = r.Copies.Count - 1; i >= 0; i--)
                {
                    var copy = r.Copies[i];
                    if (copy.Block == end.EntityId && system.GetContractState(copy.GameId) == MyCustomContractStateEnum.Inactive)
                        continue;
                    system.RemoveContract(copy.GameId);
                    r.Copies.RemoveAt(i);
                }
                if (r.Copies.Count > 0)
                    continue;
                var result = system.AddContract(new MyContractCustom(
                    MyDefinitionId.Parse("MyObjectBuilder_ContractTypeDefinition/" + ReconContractType), end.EntityId, 0, 0, ReconMinutes + 5,
                    "Recon: " + DescribeRecon(r) + ", " + Money(r.Pay), BriefRecon(r), Reputation, 0, end.EntityId));
                if (result.Success)
                    r.Copies.Add(new CargoCopy { Block = end.EntityId, GameId = result.ContractId });
                else
                    Log("the game refused a recon contract for " + r.Site);
            }
        }

        // "Naval patrol: the French corvette La Malouine near Cap Bon"
        private static string DescribeRecon(ReconContract r)
        {
            var type = ReconType.Find(r.Type);
            return (type != null ? type.Title : "Recon") + ": " + r.What + (string.IsNullOrEmpty(r.Place) ? "" : " near " + r.Place);
        }

        private static string BriefRecon(ReconContract r)
        {
            string find;
            switch (r.Type)
            {
                case "Patrol":
                    find = "Our ships report " + r.What + " near " + r.Place + ". The patrol has moved since: find it and photograph "
                        + (r.Groups.Count > 1 ? "any one of the ships" : "it") + ".";
                    break;
                case "Buildup":
                    find = "Reports speak of " + r.What + ". Find them and photograph any one of them.";
                    break;
                case "Installation":
                    find = "Agents report " + r.What + " near " + r.Place + ". It is not on our maps: find it and photograph it. "
                        + "Once photographed, it shows on the War Map for 3 hours.";
                    break;
                case "Pilot":
                    find = "One of our crews came down near " + r.Place + ": " + r.What + ". Find it and photograph it to confirm the crew "
                        + "is alive. A recon photo of our own wreck counts for this contract.";
                    break;
                case "Convoy":
                    find = "Reports speak of " + r.What + " near " + r.Place + ". Find it on its road and photograph any one of its trucks.";
                    break;
                case "Defence":
                    find = "The enemy is digging in near " + r.Place + ": " + r.What + ". Find it and photograph it.";
                    break;
                case "Asset":
                    find = "Our patrols saw " + r.What + " near " + r.Place + ". Find it and photograph it.";
                    break;
                case "Site":
                    find = "We need a fresh look at " + r.What + ". Photograph it: the photo gives an estimate of its supplies.";
                    break;
                default:
                    find = "Find and photograph " + r.What + ".";
                    break;
            }
            return find + (r.Type == "Site" ? " When you take the contract, a GPS marks it."
                : " When you take the contract, a GPS marks the search area; the target is within " + SearchRadius / 1000 + " km of it.")
                + " Only a photo from a recon plane (Recon Core and Recon Camera, flying) counts, taken by anyone on your side. "
                + "You have " + ReconMinutes + " minutes. Pay: " + Money(r.Pay) + " and scoreboard recon points.";
        }

        // ---------------- where the target is ----------------

        private static Vector3D ReconSpot(ReconContract r)
        {
            return new Vector3D(r.X, r.Y, r.Z);
        }

        private static void SetReconSpot(ReconContract r, Vector3D spot)
        {
            r.X = spot.X;
            r.Y = spot.Y;
            r.Z = spot.Z;
        }

        // ---------------- taking ----------------

        private static ReconContract ReconByGameId(long id)
        {
            foreach (var r in State.Recons)
                if (r.GameId == id || r.Copies.Exists(x => x.GameId == id))
                    return r;
            return null;
        }

        private static string ReconRefusal(ReconContract r, long identity)
        {
            if (Scoreboard.SideOf(identity) != r.Side)
                return "Only players allied with " + WarNewsText.Nation(r.Side) + " can take that recon contract.";
            if (State.Recons.Exists(x => x.Player == identity))
                return "You already hold a recon contract. Finish or abandon it first.";
            var wait = State.ReconPlayerWaits.Find(w => w.Player == identity);
            if (wait != null)
                return "You abandoned a recon contract. You can take another in "
                    + Math.Max(1, (int)Math.Ceiling((wait.UntilSeconds - WarNewsSession.Now()) / 60)) + " minutes.";
            int live = 0;
            foreach (var x in State.Recons)
                if (x.Player != 0 && x.Side == r.Side)
                    live++;
            return live >= ReconLivePerSide ? WarNewsText.Nation(r.Side) + " already has " + live + " recon contracts under way. Try again later." : null;
        }

        private void ReconAccepted(ReconContract r, long contractId, long identity)
        {
            double now = WarNewsSession.Now();
            r.Player = identity;
            r.GameId = contractId;
            r.AcceptedSeconds = now;
            WithdrawCopies(r.Copies, contractId);
            State.ReconWaits.Add(new CargoWait { Site = r.Site, UntilSeconds = now + ReconRestMinutes * 60 });
            var type = ReconType.Find(r.Type);
            if (r.Type == "Patrol")
                RepickSpot(r);
            if (r.Type == "Convoy")
            {
                var site = RefreshSites.Find(r.Site);
                Vector3D origin;
                if (site != null && SupplySites.Position(site, out origin))
                    BuildConvoy(r, origin);
            }
            var area = r.Type == "Site" ? ReconSpot(r) : Sighting(ReconSpot(r));
            r.SightX = area.X;
            r.SightY = area.Y;
            r.SightZ = area.Z;
            dirty = true;
            var gps = MyAPIGateway.Session.GPS.Create(SearchAreaName(r), "Recon contract " + r.Number + ": " + r.What + ". Within "
                + SearchRadius / 1000 + " km of here.", area, true, false);
            gps.GPSColor = new Color(90, 170, 255);
            MyAPIGateway.Session.GPS.AddGps(identity, gps);
            Log("recon " + r.Number + " taken by " + identity + ": " + r.Type + " at " + ReconSpot(r));
        }

        // Bases may have been built since the offer: pick the spot again the same way, keep the old one if nothing fits.
        private static void RepickSpot(ReconContract r)
        {
            var site = RefreshSites.Find(r.Site);
            Vector3D origin, spot;
            if (site == null || !SupplySites.Position(site, out origin))
                return;
            const string patrol = "WW2-Recon-Patrol-";
            if (r.Type == "Patrol" && r.Groups.Count > 0 && r.Groups[0].StartsWith(patrol, StringComparison.Ordinal))
            {
                var ship = BountyTarget.Find(r.Groups[0].Substring(patrol.Length));
                if (ship != null && PickSpot(origin, ship, out spot))
                {
                    SetReconSpot(r, spot);
                    r.Place = WarNewsPlaces.Nearest(spot);
                }
            }
        }

        private static string SearchAreaName(ReconContract r)
        {
            var type = ReconType.Find(r.Type);
            return "Search area: " + (type != null ? type.Title.ToLowerInvariant() : "recon") + " (recon " + r.Number + ")";
        }

        private static void RemoveSearchArea(ReconContract r)
        {
            if (r.Player == 0)
                return;
            var list = new List<IMyGps>();
            MyAPIGateway.Session.GPS.GetGpsList(r.Player, list);
            foreach (var g in list)
                if (g.Name == SearchAreaName(r))
                    MyAPIGateway.Session.GPS.RemoveGps(r.Player, g.Hash);
        }

        private string TakeRecon(ReconContract r, long identity)
        {
            var no = ReconRefusal(r, identity);
            if (no != null)
                return no;
            var result = MyAPIGateway.ContractSystem.AcceptContract(identity, r.Copies[0].GameId);
            if (result != MyActivationResults.Success)
                return "The recon contract could not be accepted (" + result + ").";
            return "Recon contract taken: " + DescribeRecon(r) + ", " + Money(r.Pay) + ". The GPS \"" + SearchAreaName(r)
                + "\" marks the search area, within " + SearchRadius / 1000 + " km of the target. You have " + ReconMinutes + " minutes.";
        }

        // Metres from the player to the place the contract names. Site reconnaissance and force buildup name no place (their
        // text must not say "near"), so the target site's own name is used; never the hidden spot. Also for saved contracts.
        private static readonly HashSet<int> loggedNoDistance = new HashSet<int>();

        public static string DistancePlace(ReconContract r)
        {
            if (WarNewsPlaces.IsPlace(r.Place))
                return r.Place;
            var site = string.IsNullOrEmpty(r.TargetSite) ? null : RefreshSites.Find(r.TargetSite);
            return site != null ? site.Name : "";
        }

        public static double ReconDistance(ReconContract r, Vector3D from)
        {
            return WarNewsPlaces.DistanceTo(DistancePlace(r), from);
        }

        private void ListRecons(long identity, string side, Vector3D from, List<ContractRow> mine, List<ContractRow> rows)
        {
            double now = WarNewsSession.Now();
            foreach (var r in State.Recons)
            {
                if (r.Player == identity)
                    mine.Add(new ContractRow { Order = 1, Type = "Recon", Number = r.Number, Pay = r.Pay, Job = DescribeRecon(r), Full = BriefRecon(r),
                        Time = Math.Max(0, (int)((r.AcceptedSeconds + ReconMinutes * 60 - now) / 60)) + " min" });
                var block = Block(r.Site);
                if (r.Player != 0 || r.Side != side || block == null)
                    continue;
                double away = ReconDistance(r, from);
                if (away < 0 && loggedNoDistance.Add(r.Number))
                    Log("recon " + r.Number + " (" + r.Type + ") has no distance: place '" + r.Place + "', target site '" + r.TargetSite + "'");
                rows.Add(new ContractRow { Order = 1, Type = "Recon", Number = r.Number, Pay = r.Pay,
                    Distance = away,
                    Job = DescribeRecon(r) + ", issued by " + CargoGoods.SiteName(r.Site) + ", " + ReconMinutes + " min", Full = BriefRecon(r) });
            }
        }
    }
}
