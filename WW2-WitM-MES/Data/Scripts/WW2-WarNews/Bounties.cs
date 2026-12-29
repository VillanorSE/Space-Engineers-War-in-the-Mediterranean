using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Contracts;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Bounty contracts, phase 1 (production repo design/plan-bounty.md, owner 2026-12-09). Each port, airfield and depot a side holds
    // offers one bounty on an enemy unit of its kind (ports ships, airfields planes, depots ground units), War Levels 1-3, no escorts.
    // Taking it picks a spot 5-15 km out, toward enemy territory and 5 km from bases, ports and airfields, and gives the taker a fixed
    // "last sighting" GPS within 2 km of it. The target spawns (MES, SpawnGroups-Bounty.sbc) when a player of the bounty's side comes
    // within 4 km. When it is disabled (Scoreboard.Disabled), the taker's player faction is paid by damage share if it dealt a third of
    // the damage. After 90 minutes the target despawns. A target that disappears without a kill cancels the bounty without penalty.
    public partial class CargoContracts
    {
        private const string BountyType = "WitM_Bounty";
        private const int BountyOfferMinutes = 180, BountyMinutes = 90, BountyRestMinutes = 60, AbandonWaitMinutes = 30;
        private const int LivePerSide = 2;
        private const double SpawnRange = 4000, SightingRadius = 2000, SpotMin = 5000, SpotMax = 15000, KeepAway = 5000;
        private const double ClaimRange = 5000, ClaimSeconds = 60;
        private const int SpawnTries = 3;

        private static CargoContracts instance;
        // Game contracts of paid bounties: FinishAtBlock lets them finish (not saved; they finish in the same tick).
        private static readonly HashSet<long> PaidBounties = new HashSet<long>();
        private bool spawnHooked;
        private Action<IMyCubeGrid> spawnAction;
        private readonly List<IMyPlayer> players = new List<IMyPlayer>();

        private void LoadBounties()
        {
            instance = this;
            Scoreboard.Disabled = OnTargetDisabled;
        }

        private void UnloadBounties()
        {
            Scoreboard.Disabled = null;
            if (spawnHooked)
            {
                var mes = SupplySession.Mes();
                if (mes != null)
                    mes.RegisterSuccessfulSpawnAction(spawnAction, false);
            }
            spawnHooked = false;
            PaidBounties.Clear();
            instance = null;
        }

        // ---------------- each pass ----------------

        private void BountyPass()
        {
            HookSpawns();
            double now = WarNewsSession.Now();
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => !p.IsBot);
            for (int i = State.Bounties.Count - 1; i >= 0; i--)
            {
                var b = State.Bounties[i];
                bool keep;
                if (b.Player == 0)
                {
                    keep = now - b.OfferedSeconds < BountyOfferMinutes * 60 && Holder(b.Site) == b.Side;
                    if (!keep)
                        WithdrawCopies(b.Copies, 0);
                }
                else
                    keep = Track(b, now);
                if (keep)
                    continue;
                State.Bounties.RemoveAt(i);
                dirty = true;
            }
            State.BountyWaits.RemoveAll(w => w.UntilSeconds < now);
            State.PlayerWaits.RemoveAll(w => w.UntilSeconds < now);
            foreach (var site in RefreshSites.All)
                OfferBounty(site, now);
            SyncBounties();
        }

        // An accepted bounty; false when it has ended.
        private bool Track(BountyContract b, double now)
        {
            var target = BountyTarget.Find(b.Target);
            if (target == null)
            {
                End(b, true);
                return false;
            }
            if (now - b.AcceptedSeconds >= BountyMinutes * 60)
            {
                End(b, true);
                Tell(b.Player, "The " + target.Name + " has slipped away. Bounty " + b.Number + " has ended.");
                Log("bounty " + b.Number + " ran out of time");
                return false;
            }
            if (MyAPIGateway.ContractSystem.GetContractState(b.GameId) != MyCustomContractStateEnum.Active)
            {
                // Abandoned (or ended by the game): the player waits before taking another.
                End(b, false);
                State.PlayerWaits.Add(new BountyWait { Player = b.Player, UntilSeconds = now + AbandonWaitMinutes * 60 });
                Log("bounty " + b.Number + " abandoned");
                return false;
            }
            if (!b.Spawned)
            {
                if (SideNear(b))
                    SpawnTarget(b, target, now);
                return true;
            }
            if (b.Grids.Count == 0)
            {
                ClaimNear(b, target);
                if (b.Grids.Count > 0 || now - b.SpawnedSeconds < ClaimSeconds)
                    return true;
                b.Spawned = false;
                if (b.SpawnTries < SpawnTries)
                    return true;
                Cancel(b, "The " + target.Name + " could not be found. Bounty " + b.Number + " is cancelled.");
                return false;
            }
            if (Alive(b))
                return true;
            Cancel(b, "The " + target.Name + " is no longer in the area. Bounty " + b.Number + " is cancelled; nothing is lost.");
            return false;
        }

        // Ends an accepted bounty without pay: the target goes, the marker goes, and the game contract fails if still running
        // (no collateral, no reputation price: no penalty).
        private void End(BountyContract b, bool failContract)
        {
            Despawn(b);
            RemoveSighting(b);
            if (failContract && MyAPIGateway.ContractSystem.GetContractState(b.GameId) == MyCustomContractStateEnum.Active)
                MyAPIGateway.ContractSystem.TryFailCustomContract(b.GameId);
            dirty = true;
        }

        private void Cancel(BountyContract b, string message)
        {
            End(b, true);
            Tell(b.Player, message);
            Log("bounty " + b.Number + " cancelled");
        }

        private bool SideNear(BountyContract b)
        {
            var spot = Spot(b);
            foreach (var p in players)
                if (Vector3D.DistanceSquared(p.GetPosition(), spot) < SpawnRange * SpawnRange && Scoreboard.SideOf(p.IdentityId) == b.Side)
                    return true;
            return false;
        }

        private void SpawnTarget(BountyContract b, BountyTarget target, double now)
        {
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            b.SpawnTries++;
            if (!SpawnAt(target, Spot(b)))
            {
                if (b.SpawnTries >= SpawnTries)
                    Cancel(b, "The " + target.Name + " could not be found. Bounty " + b.Number + " is cancelled.");
                return;
            }
            b.Spawned = true;
            b.SpawnedSeconds = now;
            dirty = true;
            Log("bounty " + b.Number + ": " + target.Group + " spawned");
        }

        // Asks MES for the target 100-400 m from its spot (planes 700 m up). Public for tests.
        public static bool SpawnAt(BountyTarget target, Vector3D spot)
        {
            double height = target.Domain == BountyDomain.Air ? 700 : target.Domain == BountyDomain.Ground ? 2 : 0;
            return Spawn(target.Group, spot, 100, 400, height, target.Domain == BountyDomain.Sea) > 0;
        }

        // MES reports each grid it spawns; a bounty group near a bounty waiting for its target is that target.
        private void HookSpawns()
        {
            if (spawnHooked)
                return;
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            spawnAction = OnSpawned;
            mes.RegisterSuccessfulSpawnAction(spawnAction, true);
            spawnHooked = true;
        }

        private void OnSpawned(IMyCubeGrid grid)
        {
            try
            {
                var group = SupplySites.SpawnGroupOf(grid);
                if (group != null && ClaimRecon(grid, group))
                    return;
                if (group != null && group.StartsWith("WW2-Spain-", StringComparison.Ordinal) && ClaimSpain(grid, group))
                    return;
                if (group == null || !group.StartsWith("WW2-Bounty-", StringComparison.Ordinal))
                    return;
                foreach (var b in State.Bounties)
                {
                    var target = BountyTarget.Find(b.Target);
                    if (b.Player != 0 && b.Spawned && b.Grids.Count == 0 && target != null && target.Group == group
                        && Vector3D.DistanceSquared(grid.GetPosition(), Spot(b)) < ClaimRange * ClaimRange)
                    {
                        Claim(b, grid);
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                Log("bounty spawn: " + e);
            }
        }

        private void ClaimNear(BountyContract b, BountyTarget target)
        {
            var sphere = new BoundingSphereD(Spot(b), ClaimRange);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                if (grid != null && !grid.MarkedForClose && SupplySites.SpawnGroupOf(grid) == target.Group && !Claimed(grid.EntityId))
                {
                    Claim(b, grid);
                    return;
                }
            }
        }

        private void Claim(BountyContract b, IMyCubeGrid grid)
        {
            b.Grids.Add(grid.EntityId);
            dirty = true;
            Log("bounty " + b.Number + ": target is grid " + grid.EntityId);
        }

        private static bool Claimed(long entityId)
        {
            foreach (var b in State.Bounties)
                if (b.Grids.Contains(entityId))
                    return true;
            return false;
        }

        private static bool Alive(BountyContract b)
        {
            foreach (var id in b.Grids)
            {
                var e = MyAPIGateway.Entities.GetEntityById(id);
                if (e != null && !e.MarkedForClose && !e.Closed)
                    return true;
            }
            return false;
        }

        private static void Despawn(BountyContract b)
        {
            var group = new List<IMyCubeGrid>();
            foreach (var id in b.Grids)
            {
                var grid = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose)
                    continue;
                group.Clear();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
                if (!group.Contains(grid))
                    group.Add(grid);
                if (PlayerHeld(group))
                    continue;   // captured: it is the player's now
                foreach (var g in group)
                    if (!g.MarkedForClose)
                        g.Close();
            }
        }

        // ---------------- the kill ----------------

        // Scoreboard.Disabled: a grid was disabled. Pays the bounty it is the target of.
        private static void OnTargetDisabled(IMyCubeGrid grid, Dictionary<long, float> byPlayer, float total)
        {
            if (instance == null || grid == null)
                return;
            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            group.Add(grid);
            foreach (var b in State.Bounties.ToArray())
            {
                if (b.Player == 0)
                    continue;
                foreach (var g in group)
                    if (b.Grids.Contains(g.EntityId))
                    {
                        instance.PayBounty(b, byPlayer, total);
                        return;
                    }
            }
        }

        // Public for tests. The holder's player faction (the holder alone without one) shares the pay by damage; it needs a third of
        // all damage, NPC damage included and the target's own side's left out.
        public void PayBounty(BountyContract b, Dictionary<long, float> byPlayer, float total)
        {
            var target = BountyTarget.Find(b.Target);
            var name = target != null ? target.Name : "target";
            var factions = MyAPIGateway.Session.Factions;
            var faction = factions.TryGetPlayerFaction(b.Player);
            if (faction != null && (faction.Tag == "GRAY" || faction.Tag == "GREEN"))
                faction = null;
            var shares = new Dictionary<long, float>();
            float ours = 0;
            foreach (var kv in byPlayer)
            {
                var side = Scoreboard.SideOf(kv.Key);
                if (target != null && side == target.Side)
                {
                    total -= kv.Value;
                    continue;
                }
                if (side != b.Side || (faction == null ? kv.Key != b.Player : !faction.IsMember(kv.Key)))
                    continue;
                shares[kv.Key] = kv.Value;
                ours += kv.Value;
            }
            State.Bounties.Remove(b);
            RemoveSighting(b);
            dirty = true;
            if (ours <= 0 || ours * 3 < total)
            {
                if (MyAPIGateway.ContractSystem.GetContractState(b.GameId) == MyCustomContractStateEnum.Active)
                    MyAPIGateway.ContractSystem.TryFailCustomContract(b.GameId);
                Tell(b.Player, "The " + name + " was disabled, but " + (faction == null ? "you" : "your faction") + " did less than a third of"
                    + " the damage: someone else got there first. Bounty " + b.Number + " pays nothing.");
                Log("bounty " + b.Number + ": not enough damage (" + ours + " of " + total + ")");
                return;
            }
            var npc = factions.TryGetFactionByTag(b.Side == "Gray" ? "GRAY" : "GREEN");
            foreach (var kv in shares)
            {
                int pay = (int)(b.Pay * (double)kv.Value / ours);
                if (pay <= 0)
                    continue;
                MyAPIGateway.Players.RequestChangeBalance(kv.Key, pay);
                if (npc != null)
                    factions.SetReputationBetweenPlayerAndFaction(kv.Key, npc.FactionId,
                        Math.Min(1500, factions.GetReputationBetweenPlayerAndFaction(kv.Key, npc.FactionId) + Reputation));
                Tell(kv.Key, "Bounty " + b.Number + ": the " + name + " is disabled. Your share for "
                    + (int)Math.Round(100 * kv.Value / ours) + "% of the damage: " + Money(pay) + ".");
                Log("bounty " + b.Number + ": paid " + pay + " to " + kv.Key);
            }
            // The script paid; close the game's contract as finished.
            PaidBounties.Add(b.GameId);
            var contract = MyAPIGateway.ContractSystem.GetContractById(b.GameId);
            if (contract != null && contract.ContractCondition != null && MyAPIGateway.ContractSystem.IsContractActive(b.GameId))
            {
                contract.ContractCondition.FinalizeCondition();
                if (!MyAPIGateway.ContractSystem.TryFinishCustomContract(b.GameId))
                    Log("bounty " + b.Number + " was paid but the game would not finish it");
            }
        }

        // ---------------- offers ----------------

        private void OfferBounty(RefreshSite site, double now)
        {
            var side = Holder(site.Group);
            if (side.Length == 0 || State.Bounties.Exists(b => b.Site == site.Group && b.Player == 0)
                || State.BountyWaits.Exists(w => w.Site == site.Group))
                return;
            Vector3D origin;
            if (!SupplySites.Position(site, out origin))
                return;
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            level = MathHelper.Clamp(level, 1, 3);     // phase 1
            var domain = site.Kind == SiteKind.Port ? BountyDomain.Sea : site.Airfield ? BountyDomain.Air : BountyDomain.Ground;
            var choices = new List<BountyTarget>();
            foreach (var t in BountyTarget.All)
                if (t.Domain == domain && t.Side != side && t.Level <= level)
                    choices.Add(t);
            if (choices.Count == 0)
                return;
            var target = choices[MyUtils.GetRandomInt(0, choices.Count)];
            Vector3D spot;
            if (!PickSpot(origin, target, out spot))
                return;
            State.LastNumber = State.LastNumber % 999 + 1;
            var offer = new BountyContract
            {
                Number = State.LastNumber, Site = site.Group, Side = side, Target = target.Key, Pay = target.Pay, OfferedSeconds = now,
                Place = WarNewsPlaces.Nearest(spot)
            };
            SetSpot(offer, spot);
            State.Bounties.Add(offer);
            dirty = true;
        }

        // Puts each open bounty on its site's Contract block (phase 1: not on players' blocks).
        private void SyncBounties()
        {
            var system = MyAPIGateway.ContractSystem;
            foreach (var b in State.Bounties)
            {
                var end = Block(b.Site);
                if (b.Player != 0 || end == null)
                    continue;
                for (int i = b.Copies.Count - 1; i >= 0; i--)
                {
                    var copy = b.Copies[i];
                    if (copy.Block == end.EntityId && system.GetContractState(copy.GameId) == MyCustomContractStateEnum.Inactive)
                        continue;
                    system.RemoveContract(copy.GameId);
                    b.Copies.RemoveAt(i);
                }
                if (b.Copies.Count > 0)
                    continue;
                var result = system.AddContract(new MyContractCustom(
                    MyDefinitionId.Parse("MyObjectBuilder_ContractTypeDefinition/" + BountyType), end.EntityId, 0, 0, BountyMinutes + 5,
                    "Bounty: " + Order(b) + ", " + Money(b.Pay), Brief(b), Reputation, 0, end.EntityId));
                if (result.Success)
                    b.Copies.Add(new CargoCopy { Block = end.EntityId, GameId = result.ContractId });
                else
                    Log("the game refused a bounty for " + b.Site);
            }
        }

        private static void WithdrawCopies(List<CargoCopy> copies, long except)
        {
            foreach (var copy in copies)
                if (copy.GameId != except)
                    MyAPIGateway.ContractSystem.RemoveContract(copy.GameId);
            copies.Clear();
        }

        // "the Italian corvette Gabbiano near Cap Bon"
        private static string Describe(BountyContract b)
        {
            var t = BountyTarget.Find(b.Target);
            if (t == null)
                return "an enemy unit";
            return "the " + WarNewsText.Adj(t.Side) + " " + t.Kind + " " + t.Name + (string.IsNullOrEmpty(b.Place) ? "" : " near " + b.Place);
        }

        // The job as the contract lists show it: "Destroy the Italian corvette Gabbiano near Cap Bon"
        private static string Order(BountyContract b)
        {
            return "Destroy " + Describe(b);
        }

        private static string Brief(BountyContract b)
        {
            return "Find and disable " + Describe(b) + ". When you take the bounty, a GPS marks where it was last seen; it is within "
                + SightingRadius / 1000 + " km of that point and appears when you come close. You have " + BountyMinutes + " minutes. "
                + Money(b.Pay) + " goes to your player faction, split by the damage each member dealt; your faction must deal at least a "
                + "third of all the damage. Disabling it pays by itself: there is nothing to hand in.";
        }

        // ---------------- where the target is ----------------

        private static Vector3D Spot(BountyContract b)
        {
            return new Vector3D(b.X, b.Y, b.Z);
        }

        private static void SetSpot(BountyContract b, Vector3D spot)
        {
            b.X = spot.X;
            b.Y = spot.Y;
            b.Z = spot.Z;
        }

        // A spot 5-15 km from the site that the target can stand in (deep water for ships, dry land for ground units), at least 5 km
        // from every port, airfield and player base core, as deep in (or as close to) the target side's territory as the tries find.
        // Public for tests.
        public static bool PickSpot(Vector3D origin, BountyTarget target, out Vector3D spot)
        {
            spot = Vector3D.Zero;
            var planet = MyGamePruningStructure.GetClosestPlanet(origin);
            if (planet == null)
                return false;
            var centre = planet.PositionComp.WorldAABB.Center;
            double sea = planet.MinimumRadius * SeaRadius;
            var keep = KeepAwayPoints();
            double best = double.MaxValue;
            for (int attempt = 0; attempt < 40 && best > 0; attempt++)
            {
                var up = Vector3D.Normalize(origin - centre);
                var side = Vector3D.CalculatePerpendicularVector(up);
                double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
                var away = side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn);
                var ground = planet.GetClosestSurfacePointGlobal(origin + away * MyUtils.GetRandomDouble(SpotMin, SpotMax));
                double radius = Vector3D.Distance(ground, centre);
                var dir = Vector3D.Normalize(ground - centre);
                Vector3D p;
                if (target.Domain == BountyDomain.Sea)
                {
                    if (radius > sea - 20)
                        continue;
                    p = centre + dir * sea;
                }
                else if (target.Domain == BountyDomain.Ground)
                {
                    if (radius < sea + 4)
                        continue;
                    p = ground;
                }
                else
                    p = centre + dir * Math.Max(radius, sea);
                if (Vector3D.DistanceSquared(p, origin) < SpotMin * SpotMin * 0.81)
                    continue;
                // Neutral Spain stays out of the war: territory no longer reaches it, so a spot there would look free.
                if (SpainBorder.Contains(p))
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
                double score = EnemyEdge(p, target.Side);
                if (score < best)
                {
                    best = score;
                    spot = p;
                }
            }
            return best < double.MaxValue;
        }

        // Metres from the position to the nearest territory zone of that side; 0 inside one.
        private static double EnemyEdge(Vector3D position, string side)
        {
            double best = double.MaxValue;
            foreach (var anchor in SupplySites.AnchorNames)
            {
                bool green;
                Vector3D centre;
                double radius;
                SupplySites.AnchorInfo(anchor, out green, out centre, out radius);
                if (green != (side == "Green"))
                    continue;
                best = Math.Min(best, Math.Max(0, Vector3D.Distance(position, centre) - radius));
            }
            return best;
        }

        // Ports, airfields and player base cores (D-051 keeps bases 5 km from ports and airfields; bounty spots keep the same distance).
        private static List<Vector3D> KeepAwayPoints()
        {
            var list = new List<Vector3D>();
            foreach (var site in RefreshSites.All)
            {
                Vector3D p;
                if (site.Kind != SiteKind.Depot && SupplySites.Position(site, out p))
                    list.Add(p);
            }
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var grid = e as MyCubeGrid;
                if (grid == null || grid.Physics == null || grid.MarkedForClose)
                    return false;
                foreach (var b in grid.GetFatBlocks())
                {
                    var block = (IMyCubeBlock)b;
                    var id = block.BlockDefinition.SubtypeId;
                    if ((id == "WW2-Core-Base" || id == "WW2-Core-Outpost" || id == "WW2-Core-Miner")
                        && MyAPIGateway.Players.TryGetSteamId(block.OwnerId) != 0)
                    {
                        list.Add(block.GetPosition());
                        break;
                    }
                }
                return false;
            });
            return list;
        }

        // ---------------- taking ----------------

        private static BountyContract BountyByGameId(long id)
        {
            foreach (var b in State.Bounties)
                if (b.GameId == id || b.Copies.Exists(x => x.GameId == id))
                    return b;
            return null;
        }

        // Why this player can't take the bounty, or null.
        private static string BountyRefusal(BountyContract b, long identity)
        {
            if (Scoreboard.SideOf(identity) != b.Side)
                return "Only players allied with " + WarNewsText.Nation(b.Side) + " can take that bounty.";
            if (State.Bounties.Exists(x => x.Player == identity))
                return "You already hold a bounty. Finish or abandon it first.";
            var wait = State.PlayerWaits.Find(w => w.Player == identity);
            if (wait != null)
                return "You abandoned a bounty. You can take another in "
                    + Math.Max(1, (int)Math.Ceiling((wait.UntilSeconds - WarNewsSession.Now()) / 60)) + " minutes.";
            int live = 0;
            foreach (var x in State.Bounties)
                if (x.Player != 0 && x.Side == b.Side)
                    live++;
            return live >= LivePerSide ? WarNewsText.Nation(b.Side) + " already has " + live + " bounties under way. Try again later." : null;
        }

        private void BountyAccepted(BountyContract b, long contractId, long identity)
        {
            double now = WarNewsSession.Now();
            b.Player = identity;
            b.GameId = contractId;
            b.AcceptedSeconds = now;
            WithdrawCopies(b.Copies, contractId);
            State.BountyWaits.Add(new CargoWait { Site = b.Site, UntilSeconds = now + BountyRestMinutes * 60 });
            // Bases may have been built since the offer: pick the spot again, keep the old one if nothing fits.
            var site = RefreshSites.Find(b.Site);
            var target = BountyTarget.Find(b.Target);
            Vector3D origin, spot;
            if (site != null && target != null && SupplySites.Position(site, out origin) && PickSpot(origin, target, out spot))
            {
                SetSpot(b, spot);
                b.Place = WarNewsPlaces.Nearest(spot);
            }
            var sighting = Sighting(Spot(b));
            b.SightX = sighting.X;
            b.SightY = sighting.Y;
            b.SightZ = sighting.Z;
            dirty = true;
            var gps = MyAPIGateway.Session.GPS.Create(SightingName(b), "Bounty " + b.Number + ": " + Describe(b)
                + ". It was seen within " + SightingRadius / 1000 + " km of here.", sighting, true, false);
            gps.GPSColor = new Color(255, 90, 60);
            MyAPIGateway.Session.GPS.AddGps(identity, gps);
            Log("bounty " + b.Number + " taken by " + identity + ": " + b.Target + " at " + Spot(b));
        }

        // A random point within SightingRadius of the spot, at the same height from the planet centre.
        private static Vector3D Sighting(Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (planet == null)
                return spot;
            var centre = planet.PositionComp.WorldAABB.Center;
            var up = Vector3D.Normalize(spot - centre);
            var side = Vector3D.CalculatePerpendicularVector(up);
            double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
            double r = SightingRadius * Math.Sqrt(MyUtils.GetRandomDouble(0, 1));
            var p = spot + (side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn)) * r;
            return centre + Vector3D.Normalize(p - centre) * Vector3D.Distance(spot, centre);
        }

        private static string SightingName(BountyContract b)
        {
            var t = BountyTarget.Find(b.Target);
            return "Last sighting: " + (t != null ? t.Name : "target") + " (bounty " + b.Number + ")";
        }

        private static void RemoveSighting(BountyContract b)
        {
            if (b.Player == 0)
                return;
            var list = new List<IMyGps>();
            MyAPIGateway.Session.GPS.GetGpsList(b.Player, list);
            foreach (var g in list)
                if (g.Name == SightingName(b))
                    MyAPIGateway.Session.GPS.RemoveGps(b.Player, g.Hash);
        }

        private string TakeBounty(BountyContract b, long identity)
        {
            var no = BountyRefusal(b, identity);
            if (no != null)
                return no;
            var result = MyAPIGateway.ContractSystem.AcceptContract(identity, b.Copies[0].GameId);
            if (result != MyActivationResults.Success)
                return "The bounty could not be accepted (" + result + ").";
            return "Bounty taken: " + Describe(b) + ", " + Money(b.Pay) + ". The GPS \"" + SightingName(b) + "\" marks where it was last seen,"
                + " within " + SightingRadius / 1000 + " km of it. You have " + BountyMinutes + " minutes.";
        }

        // Lines for /contracts.
        private void ListBounties(long identity, string side, Vector3D from, List<ContractRow> mine, List<ContractRow> rows)
        {
            double now = WarNewsSession.Now();
            foreach (var b in State.Bounties)
            {
                if (b.Player == identity)
                    mine.Add(new ContractRow { Order = 2, Type = "Bounty", Number = b.Number, Pay = b.Pay, Job = Order(b), Full = Brief(b),
                        Time = Math.Max(0, (int)((b.AcceptedSeconds + BountyMinutes * 60 - now) / 60)) + " min" });
                var block = Block(b.Site);
                if (b.Player != 0 || b.Side != side || block == null)
                    continue;
                rows.Add(new ContractRow { Order = 2, Type = "Bounty", Number = b.Number, Pay = b.Pay,
                    Distance = WarNewsPlaces.DistanceTo(b.Place, from),
                    Job = Order(b) + ", issued by " + CargoGoods.SiteName(b.Site) + ", " + BountyMinutes + " min", Full = Brief(b) });
            }
        }

        private static void Tell(long identity, string text)
        {
            Reply(MyAPIGateway.Players.TryGetSteamId(identity), text);
        }
    }
}
