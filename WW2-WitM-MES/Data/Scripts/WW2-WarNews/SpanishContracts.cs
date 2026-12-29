using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Contracts;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Spanish Authorities contracts (Spain phase 2, owner 2026-12-19; production repo design/spain-neutral-zone-review.md 4.4-4.5).
    // Offered on the Cartagena Contract block and in /contracts to everyone, with or without a side. No combat. They pay only SC and
    // Spanish (ESP) reputation: never war score, supply, Gray/Green reputation or the intel desk. Pay is 50% of the comparable war
    // contract, rising to 75% at the highest Spanish reputation, fixed for the taker when they accept.
    //   Flight log: a crashed plane somewhere in Spain; cut a way in and take the log out of its cargo.
    //   Ship's papers: a ship aground on the Spanish coast; take the papers out of its cargo container. Both go to Cartagena.
    //   Mail run: collect the Diplomatic Pouch at Cartagena (or Valencia) and deliver it to the other.
    public partial class CargoContracts
    {
        public const string CartagenaGroup = "WW2-Spain-Cartagena";
        private const string ValenciaGroup = "WW2-Port-Valencia";
        private const string SpainContractType = "WitM_Spain";
        private const string SpainFaction = "ESP";
        private const int SpainOfferMinutes = 180, SpainRestMinutes = 30, SpainRetryMinutes = 10, SpainMaxPerPlayer = 2, SpainAbandonMinutes = 15;
        private const int LogMinutes = 90, PapersMinutes = 120, MailMinutes = 60, SpainRep = 15, MaxRep = 1500;
        private const int MailBase = 50000;     // no war contract carries mail: half the downed-pilot recon pay
        private const double SpainSpawnRange = 6000, SpainSearch = 1000, MarkRange = 250;
        private const double SpainSpotMin = 4000, SpainSpotMax = 30000, ShallowMin = 2, ShallowMax = 9;
        private static readonly string[] SpainKinds = { "FlightLog", "Papers", "MailOut", "MailIn" };
        // Key, side: the crashed planes (SpawnGroups-Spain.sbc WW2-Spain-Downed-<key>).
        private static readonly string[][] SpainPlanes = { new[] { "Re2000", "Gray", "Re.2000" }, new[] { "Re2001", "Gray", "Re.2001" },
            new[] { "Ba65", "Gray", "Ba.65" }, new[] { "Ba88", "Gray", "Ba.88" }, new[] { "MS406", "Green", "MS.406" }, new[] { "D520", "Green", "D.520" },
            new[] { "Potez630", "Green", "Potez 630" }, new[] { "Breguet693", "Green", "Breguet 693" } };
        private static readonly string[][] SpainShips = { new[] { "Gabbiano", "Italian corvette" }, new[] { "La_Malouine", "French corvette" } };

        private static readonly HashSet<long> PaidSpains = new HashSet<long>();

        // ---------------- each pass ----------------

        private void SpainPass()
        {
            double now = WarNewsSession.Now();
            for (int i = State.Spains.Count - 1; i >= 0; i--)
            {
                var c = State.Spains[i];
                bool keep;
                if (c.Player == 0)
                {
                    keep = now - c.OfferedSeconds < SpainOfferMinutes * 60;
                    if (!keep)
                        WithdrawCopies(c.Copies, 0);
                }
                else
                    keep = TrackSpain(c, now);
                if (keep)
                    continue;
                State.Spains.RemoveAt(i);
                dirty = true;
            }
            State.SpainWaits.RemoveAll(w => w.UntilSeconds < now);
            State.SpainPlayerWaits.RemoveAll(w => w.UntilSeconds < now);
            MeetSpain();
            if (Block(CartagenaGroup) == null)
                return;
            foreach (var kind in SpainKinds)
                if (!State.Spains.Exists(c => c.Kind == kind && c.Player == 0) && !State.SpainWaits.Exists(w => w.Site == kind))
                    OfferSpain(kind, now);
            SyncSpains();
        }

        // A faction without StartingReputation starts every player at -1000 (hostile: MyPerGameSettings default), which would shut them
        // out of the Cartagena Contract block. StartingReputation is no answer: SE writes it over every saved reputation at each load.
        // So each player is set to 0 (Neutral) once, the first time the script sees them; later changes are never undone. A player in a
        // faction is judged by faction-to-faction standing instead, so their faction is set to Neutral with ESP once too.
        private void MeetSpain()
        {
            var factions = MyAPIGateway.Session.Factions;
            var esp = factions.TryGetFactionByTag(SpainFaction);
            if (esp == null)
                return;
            foreach (var p in players)
            {
                var own = factions.TryGetPlayerFaction(p.IdentityId);
                if (own != null && own.FactionId != esp.FactionId && !State.SpainMet.Contains(own.FactionId))
                {
                    if (factions.GetReputationBetweenFactions(own.FactionId, esp.FactionId) < 0)
                    {
                        factions.SetReputation(own.FactionId, esp.FactionId, 0);
                        factions.SetReputation(esp.FactionId, own.FactionId, 0);
                    }
                    State.SpainMet.Add(own.FactionId);
                    dirty = true;
                }
                if (State.SpainMet.Contains(p.IdentityId))
                    continue;
                if (factions.GetReputationBetweenPlayerAndFaction(p.IdentityId, esp.FactionId) < 0)
                    factions.SetReputationBetweenPlayerAndFaction(p.IdentityId, esp.FactionId, 0);
                State.SpainMet.Add(p.IdentityId);
                dirty = true;
            }
        }

        private bool TrackSpain(SpainContract c, double now)
        {
            if (now - c.AcceptedSeconds >= SpainMinutes(c.Kind) * 60)
            {
                EndSpain(c, true);
                Tell(c.Player, "Spanish contract " + c.Number + " has run out of time.");
                Log("spain " + c.Number + " ran out of time");
                return false;
            }
            if (MyAPIGateway.ContractSystem.GetContractState(c.GameId) != MyCustomContractStateEnum.Active)
            {
                EndSpain(c, false);
                State.SpainPlayerWaits.Add(new BountyWait { Player = c.Player, UntilSeconds = now + SpainAbandonMinutes * 60 });
                Log("spain " + c.Number + " abandoned");
                return false;
            }
            var player = PlayerOf(c.Player);
            if (IsMail(c.Kind))
            {
                if (!c.HasDocument && player != null)
                {
                    var from = Block(MailFrom(c.Kind));
                    if (from != null && Area(from).Contains(player.GetPosition()) != ContainmentType.Disjoint && GiveItem(player, c.Kind))
                    {
                        c.HasDocument = true;
                        dirty = true;
                        RemoveGpsNamed(c.Player, SpainGpsName(c));
                        Tell(c.Player, "You collected the Diplomatic Pouch. Deliver it to " + CargoGoods.SiteName(MailTo(c.Kind)) + ".");
                    }
                }
                return true;
            }
            if (c.HasDocument)
            {
                WatchDocument(c, player);
                return true;
            }
            var spot = SpainSpot(c);
            if (!c.Spawned)
            {
                if (player != null && Vector3D.DistanceSquared(player.GetPosition(), spot) < SpainSpawnRange * SpainSpawnRange)
                    SpawnSpain(c, now);
                return true;
            }
            if (c.Grids.Count == 0)
            {
                ClaimSpainNear(c);
                if (c.Grids.Count > 0 || now - c.SpawnedSeconds < ClaimSeconds)
                    return true;
                c.Spawned = false;
                if (c.SpawnTries < SpawnTries)
                    return true;
                CancelSpain(c, "The wreck could not be found. Spanish contract " + c.Number + " is cancelled; nothing is lost.");
                return false;
            }
            return TrackDocument(c, player);
        }

        // Ends an accepted contract without pay: the wreck stays a while as a leftover, the marker and any document go.
        private void EndSpain(SpainContract c, bool failContract)
        {
            foreach (var id in c.Grids)
                State.ReconLeftovers.Add(new ReconLeftover { Grid = id, AfterSeconds = WarNewsSession.Now() + LeftoverMinutes * 60 });
            RemoveSpainGps(c);
            if (c.HasDocument)
                TakeItem(c.Player, SpainItem(c.Kind));
            else if (c.Container != 0)
                RemoveDocument(c);
            if (failContract && MyAPIGateway.ContractSystem.GetContractState(c.GameId) == MyCustomContractStateEnum.Active)
                MyAPIGateway.ContractSystem.TryFailCustomContract(c.GameId);
            dirty = true;
        }

        private void CancelSpain(SpainContract c, string message)
        {
            EndSpain(c, true);
            Tell(c.Player, message);
            Log("spain " + c.Number + " cancelled");
        }

        // ---------------- items ----------------

        private static string SpainItem(string kind)
        {
            return kind == "FlightLog" ? "WitM_FlightLog" : kind == "Papers" ? "WitM_ShipsPapers" : "WitM_DiplomaticPouch";
        }

        private static string ItemName(string kind)
        {
            return kind == "FlightLog" ? "flight log" : kind == "Papers" ? "ship's papers" : "Diplomatic Pouch";
        }

        private static MyDefinitionId ItemId(string subtype)
        {
            return MyDefinitionId.Parse("MyObjectBuilder_Package/" + subtype);
        }

        private static bool GiveItem(IMyPlayer player, string kind)
        {
            var inv = player.Character != null ? player.Character.GetInventory() as IMyInventory : null;
            if (inv == null)
                return false;
            var id = ItemId(SpainItem(kind));
            var item = (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializer.CreateNewObject(id);
            if (!inv.CanItemsBeAdded(1, id))
            {
                Tell(player.IdentityId, "Your inventory is full: make room to take the " + ItemName(kind) + ".");
                return false;
            }
            inv.AddItems(1, item);
            return true;
        }

        // Best effort, from the player's own inventory (a document of an ended contract is worthless).
        private static void TakeItem(long identity, string subtype)
        {
            var player = PlayerOf(identity);
            var inv = player != null && player.Character != null ? player.Character.GetInventory() as IMyInventory : null;
            if (inv != null && inv.GetItemAmount(ItemId(subtype)) > 0)
                inv.RemoveItemsOfType(1, ItemId(subtype));
        }

        // ---------------- spawning ----------------

        private void SpawnSpain(SpainContract c, double now)
        {
            var mes = SupplySession.Mes();
            if (mes == null || !mes.HasSpawnApi)
                return;
            HookSpawns();
            c.SpawnTries++;
            bool asked = c.Kind == "Papers" ? SpawnShipWreck(c.Group, SpainSpot(c)) : SpawnWreck(c.Group, SpainSpot(c));
            if (!asked)
            {
                if (c.SpawnTries >= SpawnTries)
                    CancelSpain(c, "The wreck could not be found. Spanish contract " + c.Number + " is cancelled; nothing is lost.");
                return;
            }
            c.Spawned = true;
            c.SpawnedSeconds = now;
            dirty = true;
            Log("spain " + c.Number + ": " + c.Group + " spawned");
        }

        // A ship aground: upright on the seabed, along the depth contour so it rests on its whole length; SeatOnGround lowers it after the
        // spawn (the spawn group lifts it by its own offset).
        private static bool SpawnShipWreck(string group, Vector3D seabed)
        {
            var mes = SupplySession.Mes();
            var planet = MyGamePruningStructure.GetClosestPlanet(seabed);
            if (mes == null || planet == null)
                return false;
            var core = planet.PositionComp.WorldAABB.Center;
            var up = Vector3D.Normalize(seabed - core);
            var fwd = Vector3D.Cross(up, GroundNormal(planet, core, seabed));
            fwd = fwd.Length() < 0.02 ? Vector3D.CalculatePerpendicularVector(up) : Vector3D.Normalize(fwd);
            if (MyUtils.GetRandomInt(0, 2) == 0)
                fwd = -fwd;
            if (mes.Spawn(group, MatrixD.CreateWorld(seabed, fwd, up)))
                return true;
            Log("no room for " + group);
            return false;
        }

        // Called from OnSpawned for groups starting WW2-Spain-.
        private static bool ClaimSpain(IMyCubeGrid grid, string group)
        {
            foreach (var c in State.Spains)
                if (c.Player != 0 && c.Spawned && c.Grids.Count == 0 && c.Group == group
                    && Vector3D.DistanceSquared(grid.GetPosition(), SpainSpot(c)) < ClaimRange * ClaimRange)
                {
                    ClaimSpain(c, grid);
                    return true;
                }
            return false;
        }

        private static void ClaimSpainNear(SpainContract c)
        {
            var sphere = new BoundingSphereD(SpainSpot(c), ClaimRange);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                if (grid != null && !grid.MarkedForClose && SupplySites.SpawnGroupOf(grid) == c.Group && !SpainClaimed(grid.EntityId))
                {
                    ClaimSpain(c, grid);
                    return;
                }
            }
        }

        private static void ClaimSpain(SpainContract c, IMyCubeGrid grid)
        {
            if (c.Kind == "FlightLog")
                StandUpright(grid, SpainSpot(c));
            SeatOnGround(grid, SpainSpot(c));
            StopDoorsClosing(grid);
            c.Grids.Add(grid.EntityId);
            if (instance != null)
                instance.dirty = true;
            Log("spain " + c.Number + ": wreck grid " + grid.EntityId);
        }

        private static bool SpainClaimed(long id)
        {
            foreach (var c in State.Spains)
                if (c.Grids.Contains(id))
                    return true;
            return false;
        }

        // ---------------- offers ----------------

        private void OfferSpain(string kind, double now)
        {
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            var c = new SpainContract { Kind = kind, OfferedSeconds = now };
            if (kind == "FlightLog" || kind == "Papers")
            {
                if (!BuildSpainWreck(c))
                {
                    // Nothing fits right now: try again later, not every pass.
                    State.SpainWaits.Add(new CargoWait { Site = kind, UntilSeconds = now + SpainRetryMinutes * 60 });
                    dirty = true;
                    return;
                }
                c.BasePay = ReconPay(ReconType.Find(kind == "FlightLog" ? "Pilot" : "Asset"), false, level);
            }
            else
            {
                if (Block(MailFrom(kind)) == null || Block(MailTo(kind)) == null)
                    return;
                c.BasePay = (int)(Math.Round(MailBase * (1 + 0.25 * (MathHelper.Clamp(level, 1, 5) - 1)) / 5000) * 5000);
            }
            State.LastNumber = State.LastNumber % 999 + 1;
            c.Number = State.LastNumber;
            State.Spains.Add(c);
            dirty = true;
        }

        private static bool BuildSpainWreck(SpainContract c)
        {
            Vector3D spot;
            if (!PickSpainSpot(c.Kind == "Papers", out spot))
                return false;
            SetSpainSpot(c, spot);
            c.Place = PlaceInSpain(spot);
            if (c.Kind == "Papers")
            {
                var ship = SpainShips[MyUtils.GetRandomInt(0, SpainShips.Length)];
                c.Group = "WW2-Spain-Wreck-" + ship[0];
                c.What = ship[1] + " aground";
            }
            else
            {
                var plane = SpainPlanes[MyUtils.GetRandomInt(0, SpainPlanes.Length)];
                c.Group = "WW2-Spain-Downed-" + plane[0];
                c.What = "crashed " + WarNewsText.Adj(plane[1]) + " " + plane[2];
            }
            return true;
        }

        // A spot in neutral Spain 4-30 km from Cartagena, 5 km from ports, airfields and player bases: flat dry ground for a plane,
        // or the seabed in 2-9 m of water (a ship aground on the coast). Public for tests.
        public static bool PickSpainSpot(bool sea, out Vector3D spot)
        {
            spot = Vector3D.Zero;
            var site = RefreshSites.Find(CartagenaGroup);
            Vector3D origin;
            var circles = new List<MapCircle>();
            double weight = 0;
            foreach (var m in WarMap.Spain)
                if (!m.Exclude)
                {
                    circles.Add(m);
                    weight += m.Radius * m.Radius;
                }
            if (site == null || circles.Count == 0 || !SupplySites.Position(site, out origin))
                return false;
            var planet = MyGamePruningStructure.GetClosestPlanet(origin);
            if (planet == null)
                return false;
            var core = planet.PositionComp.WorldAABB.Center;
            double level = planet.MinimumRadius * SeaRadius;
            var keep = KeepAwayPoints();
            for (int attempt = 0; attempt < (sea ? 300 : 80); attempt++)
            {
                // A circle by area, then a point in it.
                double pick = MyUtils.GetRandomDouble(0, weight);
                var m = circles[circles.Count - 1];
                foreach (var x in circles)
                {
                    pick -= x.Radius * x.Radius;
                    if (pick <= 0)
                    {
                        m = x;
                        break;
                    }
                }
                var centre = new Vector3D(m.X, m.Y, m.Z);
                var up = Vector3D.Normalize(centre - core);
                var side = Vector3D.CalculatePerpendicularVector(up);
                double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
                var p = planet.GetClosestSurfacePointGlobal(centre + (side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn))
                    * m.Radius * Math.Sqrt(MyUtils.GetRandomDouble(0, 1)));
                if (!SpainBorder.Contains(p))
                    continue;
                double d = Vector3D.Distance(p, origin);
                if (d < SpainSpotMin || d > SpainSpotMax)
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
                double radius = Vector3D.Distance(p, core);
                if (sea)
                {
                    double depth = level - radius;
                    if (depth < ShallowMin || depth > ShallowMax)
                        continue;
                    // A level seabed if there is one, so no part of the ship hangs above it.
                    if (attempt < 200 && Vector3D.Dot(GroundNormal(planet, core, p), Vector3D.Normalize(p - core)) < Math.Cos(MathHelper.ToRadians(MaxSlope)))
                        continue;
                    spot = p;
                    return true;
                }
                if (radius < level + 4)
                    continue;
                var n = GroundNormal(planet, core, p);
                if (Vector3D.Dot(n, Vector3D.Normalize(p - core)) < Math.Cos(MathHelper.ToRadians(MaxSlope)))
                    continue;
                spot = p;
                return true;
            }
            return false;
        }

        // Puts each open offer on the Cartagena Contract block.
        private void SyncSpains()
        {
            var system = MyAPIGateway.ContractSystem;
            var start = Block(CartagenaGroup);
            foreach (var c in State.Spains)
            {
                if (c.Player != 0 || start == null)
                    continue;
                var end = IsMail(c.Kind) ? Block(MailTo(c.Kind)) : start;
                for (int i = c.Copies.Count - 1; i >= 0; i--)
                {
                    var copy = c.Copies[i];
                    if (end != null && copy.Block == start.EntityId && system.GetContractState(copy.GameId) == MyCustomContractStateEnum.Inactive)
                        continue;
                    system.RemoveContract(copy.GameId);
                    c.Copies.RemoveAt(i);
                }
                if (c.Copies.Count > 0 || end == null)
                    continue;
                var result = system.AddContract(new MyContractCustom(
                    MyDefinitionId.Parse("MyObjectBuilder_ContractTypeDefinition/" + SpainContractType), start.EntityId, 0, 0, SpainMinutes(c.Kind) + 5,
                    "Spain: " + DescribeSpain(c) + ", " + PayRange(c), BriefSpain(c), SpainRep, 0, end.EntityId));
                if (result.Success)
                    c.Copies.Add(new CargoCopy { Block = start.EntityId, GameId = result.ContractId });
                else
                    Log("the game refused a Spanish contract");
            }
        }

        // ---------------- pay ----------------

        // 50% of the comparable war contract at Spanish reputation 0 or below, rising evenly to 75% at 1500; rounded to 1,000. Public for tests.
        public static int SpainPay(int basePay, int reputation)
        {
            double share = 0.5 + 0.25 * MathHelper.Clamp(reputation, 0, MaxRep) / (double)MaxRep;
            return (int)(Math.Round(basePay * share / 1000) * 1000);
        }

        private static int SpainReputation(long identity)
        {
            var factions = MyAPIGateway.Session.Factions;
            var esp = factions.TryGetFactionByTag(SpainFaction);
            return esp == null ? 0 : factions.GetReputationBetweenPlayerAndFaction(identity, esp.FactionId);
        }

        private static string PayRange(SpainContract c)
        {
            return Money(SpainPay(c.BasePay, 0)) + "-" + Money(SpainPay(c.BasePay, MaxRep));
        }

        // ---------------- texts ----------------

        private static int SpainMinutes(string kind)
        {
            return kind == "FlightLog" ? LogMinutes : kind == "Papers" ? PapersMinutes : MailMinutes;
        }

        private static bool IsMail(string kind)
        {
            return kind == "MailOut" || kind == "MailIn";
        }

        private static string MailFrom(string kind)
        {
            return kind == "MailOut" ? CartagenaGroup : ValenciaGroup;
        }

        private static string MailTo(string kind)
        {
            return kind == "MailOut" ? ValenciaGroup : CartagenaGroup;
        }

        // "Flight log, 24 km northeast of Cartagena: crashed Italian Re.2000"
        private static string DescribeSpain(SpainContract c)
        {
            if (IsMail(c.Kind))
                return "Mail run: take the Diplomatic Pouch from " + CargoGoods.SiteName(MailFrom(c.Kind)) + " to " + CargoGoods.SiteName(MailTo(c.Kind));
            var where = PlaceInSpain(SpainSpot(c));
            return (c.Kind == "FlightLog" ? "Flight log" : "Ship's papers") + (where.Length > 0 ? ", " + where : "") + ": " + BareWhat(c);
        }

        // Older saves hold "a crashed Italian Re.2000" and "a Italian corvette aground".
        private static string BareWhat(SpainContract c)
        {
            return c.What.StartsWith("an ", StringComparison.Ordinal) ? c.What.Substring(3)
                : c.What.StartsWith("a ", StringComparison.Ordinal) ? c.What.Substring(2) : c.What;
        }

        private static string WithArticle(string what)
        {
            return (what.Length > 0 && "AEIOUaeiou".IndexOf(what[0]) >= 0 ? "an " : "a ") + what;
        }

        // What to do, step by step: the contract's text in the Contract block.
        private static string BriefSpain(SpainContract c)
        {
            string job;
            var where = PlaceInSpain(SpainSpot(c));
            switch (c.Kind)
            {
                case "FlightLog":
                    job = "Bring us the flight log of " + WithArticle(BareWhat(c)) + ".\n"
                        + "1. Go to the search area, " + where + ". A GPS marks it when you accept.\n"
                        + "2. Look for the wreck on land, within " + SpainSearch / 1000 + " km of the GPS. Bring a grinder.\n"
                        + "3. When you are close, a second GPS marks its cargo container, inside the fuselage. Cut or grind your way in, open the "
                        + "container and take the Flight Log. If you grind the container down, the log drops in a cargo bag and still counts.\n"
                        + "4. Bring the Flight Log to Cartagena.";
                    break;
                case "Papers":
                    job = "Bring us the papers of " + WithArticle(BareWhat(c)) + ".\n"
                        + "1. Go to the search area, " + where + ". A GPS marks it when you accept.\n"
                        + "2. Look for the ship in shallow water off the coast, within " + SpainSearch / 1000 + " km of the GPS. Bring a grinder.\n"
                        + "3. When you are close, a second GPS marks a cargo container aboard. If you can't walk to it, cut or grind your way in. Open "
                        + "it and take the Ship's Papers. If you grind the container down, they drop in a cargo bag and still count.\n"
                        + "4. Bring the Ship's Papers to Cartagena.";
                    break;
                default:
                    job = "Carry our mail.\n"
                        + "1. Go to " + CargoGoods.SiteName(MailFrom(c.Kind)) + ". You receive the Diplomatic Pouch when you arrive.\n"
                        + "2. Bring the pouch to " + CargoGoods.SiteName(MailTo(c.Kind)) + ".";
                    break;
            }
            return job + "\nHand it in at the Contract block there, or type /deliver.\nYou have " + SpainMinutes(c.Kind) + " minutes. Pay: " + PayRange(c)
                + ", more with a better Spanish reputation, and +" + SpainRep + " Spanish reputation. Open to every side. No fighting needed.";
        }

        // ---------------- where ----------------

        // "24 km northeast of Cartagena", or "". Public for tests.
        public static string PlaceInSpain(Vector3D spot)
        {
            Vector3D home;
            var site = RefreshSites.Find(CartagenaGroup);
            if (site == null || spot == Vector3D.Zero || !SupplySites.Position(site, out home))
                return "";
            return Math.Max(1, (int)Math.Round(Vector3D.Distance(home, spot) / 1000)) + " km " + Compass(home, spot) + " of Cartagena";
        }

        private static readonly string[] CompassWords = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };

        // Direction as on the War Map: north is -Y, east is the way its longitude grows (WarMap.LatLon). Public for tests.
        public static string Compass(Vector3D from, Vector3D to)
        {
            var east = Vector3D.Normalize(new Vector3D(-from.Z, 0, from.X));
            var up = Vector3D.Normalize(from);
            var north = Vector3D.Cross(east, up);
            if (north.Y > 0)
                north = -north;
            var way = to - from;
            double turn = Math.Atan2(Vector3D.Dot(way, east), Vector3D.Dot(way, north));
            return CompassWords[((int)Math.Round(turn / (Math.PI / 4)) + 8) % 8];
        }

        private static bool SpotFree(Vector3D spot)
        {
            foreach (var k in KeepAwayPoints())
                if (Vector3D.DistanceSquared(spot, k) < KeepAway * KeepAway)
                    return false;
            return true;
        }

        private static Vector3D SpainSpot(SpainContract c)
        {
            return new Vector3D(c.X, c.Y, c.Z);
        }

        private static void SetSpainSpot(SpainContract c, Vector3D spot)
        {
            c.X = spot.X;
            c.Y = spot.Y;
            c.Z = spot.Z;
        }

        private static string SpainGpsName(SpainContract c)
        {
            return (IsMail(c.Kind) ? "Pouch pickup" : "Search area: " + ItemName(c.Kind)) + " (Spain " + c.Number + ")";
        }

        private static string SpainHatchName(SpainContract c)
        {
            return (c.Kind == "Papers" ? "Ship's papers" : "Flight log") + ": cut in here (Spain " + c.Number + ")";
        }

        private static void RemoveSpainGps(SpainContract c)
        {
            if (c.Player == 0)
                return;
            var list = new List<IMyGps>();
            MyAPIGateway.Session.GPS.GetGpsList(c.Player, list);
            foreach (var g in list)
                if (g.Name.EndsWith(" (Spain " + c.Number + ")", StringComparison.Ordinal))
                    MyAPIGateway.Session.GPS.RemoveGps(c.Player, g.Hash);
        }

        private static void RemoveGpsNamed(long identity, string name)
        {
            var list = new List<IMyGps>();
            MyAPIGateway.Session.GPS.GetGpsList(identity, list);
            foreach (var g in list)
                if (g.Name == name)
                    MyAPIGateway.Session.GPS.RemoveGps(identity, g.Hash);
        }

        private static string SpainDropName(SpainContract c)
        {
            return "Deliver to " + CargoGoods.SiteName(IsMail(c.Kind) ? MailTo(c.Kind) : CartagenaGroup) + " (Spain " + c.Number + ")";
        }

        // ---------------- taking ----------------

        private static SpainContract SpainByGameId(long id)
        {
            foreach (var c in State.Spains)
                if (c.GameId == id || c.Copies.Exists(x => x.GameId == id))
                    return c;
            return null;
        }

        private static string SpainRefusal(SpainContract c, long identity)
        {
            int held = 0;
            foreach (var x in State.Spains)
                if (x.Player == identity)
                    held++;
            if (held >= SpainMaxPerPlayer)
                return "You already have " + held + " Spanish contracts. Finish or abandon one first.";
            var wait = State.SpainPlayerWaits.Find(w => w.Player == identity);
            if (wait != null)
                return "You abandoned a Spanish contract. You can take another in "
                    + Math.Max(1, (int)Math.Ceiling((wait.UntilSeconds - WarNewsSession.Now()) / 60)) + " minutes.";
            return null;
        }

        private void SpainAccepted(SpainContract c, long contractId, long identity)
        {
            double now = WarNewsSession.Now();
            c.Player = identity;
            c.GameId = contractId;
            c.AcceptedSeconds = now;
            c.Pay = SpainPay(c.BasePay, SpainReputation(identity));
            WithdrawCopies(c.Copies, contractId);
            State.SpainWaits.Add(new CargoWait { Site = c.Kind, UntilSeconds = now + SpainRestMinutes * 60 });
            dirty = true;
            Vector3D mark;
            string note;
            if (IsMail(c.Kind))
            {
                var from = Block(MailFrom(c.Kind));
                mark = from != null ? from.GetPosition() : Vector3D.Zero;
                note = "Spanish contract " + c.Number + ": collect the Diplomatic Pouch here.";
            }
            else
            {
                // The wreck stays where the offer said, unless a base has been built there since.
                Vector3D spot;
                if (!SpotFree(SpainSpot(c)) && PickSpainSpot(c.Kind == "Papers", out spot))
                {
                    SetSpainSpot(c, spot);
                    c.Place = PlaceInSpain(spot);
                    Tell(identity, "The wreck has been sighted elsewhere: " + c.Place + ".");
                }
                mark = SpainSighting(SpainSpot(c));
                note = "Spanish contract " + c.Number + ": find the " + BareWhat(c) + " within " + SpainSearch / 1000 + " km of here, cut or grind your way in and take the "
                    + ItemName(c.Kind) + " from its cargo.";
            }
            c.SightX = mark.X;
            c.SightY = mark.Y;
            c.SightZ = mark.Z;
            if (mark != Vector3D.Zero)
            {
                var gps = MyAPIGateway.Session.GPS.Create(SpainGpsName(c), note, mark, true, false);
                gps.GPSColor = new Color(214, 190, 120);
                MyAPIGateway.Session.GPS.AddGps(identity, gps);
            }
            var to = Block(IsMail(c.Kind) ? MailTo(c.Kind) : CartagenaGroup);
            if (to != null)
            {
                var drop = MyAPIGateway.Session.GPS.Create(SpainDropName(c), "Spanish contract " + c.Number + ": hand in here.", to.GetPosition(), true, false);
                drop.GPSColor = new Color(214, 190, 120);
                MyAPIGateway.Session.GPS.AddGps(identity, drop);
            }
            // Taken at the counter: the pouch is handed over at once.
            var taker = PlayerOf(identity);
            var counter = IsMail(c.Kind) ? Block(MailFrom(c.Kind)) : null;
            if (taker != null && counter != null && Area(counter).Contains(taker.GetPosition()) != ContainmentType.Disjoint && GiveItem(taker, c.Kind))
            {
                c.HasDocument = true;
                RemoveGpsNamed(identity, SpainGpsName(c));
                Tell(identity, "You collected the Diplomatic Pouch. Deliver it to " + CargoGoods.SiteName(MailTo(c.Kind)) + ".");
            }
            Log("spain " + c.Number + " taken by " + identity + ": " + c.Kind + " for " + c.Pay);
        }

        // A random point within SpainSearch of the spot, at the same height from the planet centre.
        private static Vector3D SpainSighting(Vector3D spot)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(spot);
            if (planet == null)
                return spot;
            var centre = planet.PositionComp.WorldAABB.Center;
            var up = Vector3D.Normalize(spot - centre);
            var side = Vector3D.CalculatePerpendicularVector(up);
            double turn = MyUtils.GetRandomDouble(0, Math.PI * 2);
            var p = spot + (side * Math.Cos(turn) + Vector3D.Cross(up, side) * Math.Sin(turn)) * SpainSearch * Math.Sqrt(MyUtils.GetRandomDouble(0, 1));
            return centre + Vector3D.Normalize(p - centre) * Vector3D.Distance(spot, centre);
        }

        private string TakeSpain(SpainContract c, long identity)
        {
            var no = SpainRefusal(c, identity);
            if (no != null)
                return no;
            var result = MyAPIGateway.ContractSystem.AcceptContract(identity, c.Copies[0].GameId);
            if (result != MyActivationResults.Success)
                return "The Spanish contract could not be accepted (" + result + ").";
            return "Spanish contract taken: " + DescribeSpain(c) + ", " + Money(c.Pay) + ". "
                + (IsMail(c.Kind) ? "Collect the pouch at " + CargoGoods.SiteName(MailFrom(c.Kind)) + " (GPS \"" + SpainGpsName(c) + "\")."
                    : "The GPS \"" + SpainGpsName(c) + "\" marks the search area. Find the wreck, cut or grind your way in, take the "
                        + ItemName(c.Kind) + " from its cargo and bring " + ItWord(c.Kind) + " to Cartagena.")
                + " You have " + SpainMinutes(c.Kind) + " minutes.";
        }

        // Rows for /contracts: everyone sees the open Spanish offers, priced for them.
        private void ListSpains(long identity, Vector3D from, List<ContractRow> mine, List<ContractRow> rows)
        {
            double now = WarNewsSession.Now();
            int rep = SpainReputation(identity);
            foreach (var c in State.Spains)
            {
                if (c.Player == identity)
                    mine.Add(new ContractRow { Order = 3, Type = "Spain", Number = c.Number, Pay = c.Pay, Job = DescribeSpain(c), Full = BriefSpain(c),
                        Time = Math.Max(0, (int)((c.AcceptedSeconds + SpainMinutes(c.Kind) * 60 - now) / 60)) + " min" });
                if (c.Player != 0 || c.Copies.Count == 0)
                    continue;
                // Distance to where the job starts: the pouch, or the wreck.
                var pickup = IsMail(c.Kind) ? Block(MailFrom(c.Kind)) : null;
                rows.Add(new ContractRow { Order = 3, Type = "Spain", Number = c.Number, Pay = SpainPay(c.BasePay, rep),
                    Distance = !IsMail(c.Kind) ? Vector3D.Distance(from, SpainSpot(c)) : pickup != null ? Vector3D.Distance(from, pickup.GetPosition()) : -1,
                    Job = DescribeSpain(c) + (IsMail(c.Kind) ? "" : ". Cut your way in and take the " + ItemName(c.Kind) + " from its cargo to Cartagena")
                        + ". " + SpainMinutes(c.Kind) + " min, open to all", Full = BriefSpain(c) });
            }
        }

        // ---------------- handing in ----------------

        // Takes the document and pays. The player must be at the hand-in place with the document they were given for this contract.
        private bool HandOverSpain(SpainContract c, out string reply)
        {
            var toGroup = IsMail(c.Kind) ? MailTo(c.Kind) : CartagenaGroup;
            var where = CargoGoods.SiteName(toGroup);
            var block = Block(toGroup);
            var player = PlayerOf(c.Player);
            if (block == null)
            {
                reply = where + " is not open right now.";
                return false;
            }
            if (!c.HasDocument)
            {
                reply = IsMail(c.Kind) ? "Collect the Diplomatic Pouch at " + CargoGoods.SiteName(MailFrom(c.Kind)) + " first."
                    : "The " + ItemName(c.Kind) + (c.Kind == "Papers" ? " are" : " is") + " still in the wreck. Cut or grind your way in, take " + ItWord(c.Kind) + " from its cargo and bring " + ItWord(c.Kind) + " here.";
                return false;
            }
            if (player == null || Area(block).Contains(player.GetPosition()) == ContainmentType.Disjoint)
            {
                reply = "Bring the " + ItemName(c.Kind) + " to " + where + " first.";
                return false;
            }
            var id = ItemId(SpainItem(c.Kind));
            IMyInventory holder = null;
            foreach (var inv in Cargo(c.Player, Area(block)))
                if (inv.GetItemAmount(id) > 0)
                {
                    holder = inv;
                    break;
                }
            if (holder == null)
            {
                reply = "You don't have the " + ItemName(c.Kind) + ": it must be on you, in a vehicle you own, or in a faction vehicle you are in or beside, at " + where + ".";
                return false;
            }
            holder.RemoveItemsOfType(1, id);
            MyAPIGateway.Players.RequestChangeBalance(c.Player, c.Pay);
            var factions = MyAPIGateway.Session.Factions;
            var esp = factions.TryGetFactionByTag(SpainFaction);
            if (esp != null)
                factions.SetReputationBetweenPlayerAndFaction(c.Player, esp.FactionId,
                    Math.Min(MaxRep, factions.GetReputationBetweenPlayerAndFaction(c.Player, esp.FactionId) + SpainRep));
            foreach (var g in c.Grids)
                State.ReconLeftovers.Add(new ReconLeftover { Grid = g, AfterSeconds = WarNewsSession.Now() + LeftoverMinutes * 60 });
            RemoveSpainGps(c);
            State.Spains.Remove(c);
            PaidSpains.Add(c.GameId);
            dirty = true;
            Log(c.Player + " finished Spanish contract " + c.Number + " (" + c.Kind + ") for " + c.Pay);
            reply = "The Spanish Authorities thank you. You were paid " + Money(c.Pay) + " and your Spanish reputation rose by " + SpainRep + ".";
            return true;
        }

        // /deliver: every Spanish contract the player holds, at the place they are. Null when they hold none.
        private string DeliverSpain(long identity)
        {
            string problem = null;
            foreach (var c in State.Spains.ToArray())
            {
                if (c.Player != identity)
                    continue;
                var contract = MyAPIGateway.ContractSystem.GetContractById(c.GameId);
                if (contract == null || contract.ContractCondition == null || !MyAPIGateway.ContractSystem.IsContractActive(c.GameId))
                    continue;
                string reply;
                if (HandOverSpain(c, out reply))
                {
                    contract.ContractCondition.FinalizeCondition();
                    if (!MyAPIGateway.ContractSystem.TryFinishCustomContract(c.GameId))
                        Log("Spanish contract " + c.Number + " was paid but the game would not finish it");
                    return reply;
                }
                problem = problem ?? reply;
            }
            return problem;
        }
    }
}
