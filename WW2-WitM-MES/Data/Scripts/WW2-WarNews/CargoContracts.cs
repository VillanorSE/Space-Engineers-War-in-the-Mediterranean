using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Contracts;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Refresh;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Cargo delivery contracts (#93, GAMEPLAY_DECISION, owner 2026-12-04; production repo design/cargo-contracts-plan.md).
    // Every port, airfield and depot a side holds asks for cargo. Offers sit on the site's Contract block and, as copies, on the Contract
    // blocks that side's players built; /contracts lists and takes them from anywhere. Handed in at the site's Contract block or with
    // /deliver, from the player's inventory and their vehicles parked at the site.
    // The game's own acquisition contract needs a trade-mode connector, which most sites don't have, so these are custom contracts. The game
    // takes a contract's reward from the owner of the block it is offered on (a player, for a copy) and refunds it if they delete it, so the
    // game reward is 0, this script pays, and the amount is in the contract's name.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public partial class CargoContracts : MySessionComponentBase
    {
        public const string StateVariable = "WW2-Cargo-State";
        public const ushort NetChannel = 47265;      // 47263 Flight Assist, 47264 vehicle deeds
        private const string ContractType = "WitM_CargoDelivery";
        private const string ContractBlockType = "MyObjectBuilder_ContractBlock";
        private const int OffersPerSite = 2;
        private const int MaxPerPlayer = 2;
        private const int OfferMinutes = 180, DeliverMinutes = 180, RestMinutes = 60;
        private const double SiteMargin = 50;        // a site without an entry in Areas: this far past its grid's bounding sphere
        private const double BesideRange = 15;      // m around a faction member's vehicle; reaches a trailer too
        private const double MaxSpeed = 8;           // m/s; a vehicle moving faster doesn't count (owner)
        private const int Reputation = 15;
        private const int ScorePer = 50000;          // SC of pay per scoreboard point
        public const int BigPay = 5000000;           // announced on both sides' mission boards (owner)
        private const int AirfieldSupply = 10, PortSupply = 20;
        private const int TickInterval = 600;

        // Cargo in litres at War Level 1 and 5, and SC per 1,000 L per km (owner). Airfields: the largest load fits a Ju 52 and an F.222, the
        // smallest is over one medium small-grid container. Depots: starts just under a truck's modular container.
        private static void Size(RefreshSite site, out double small, out double large, out double rate)
        {
            if (site.Kind == SiteKind.Port) { small = 50000; large = 75000; rate = 5000; }
            else if (site.Airfield) { small = 5000; large = 13500; rate = 10000; }
            else { small = 9500; large = 20000; rate = 10000; }
        }

        // Every contract, on the server and clients (the mission board draws from it).
        public static CargoState State = new CargoState();

        private bool isServer, chatHooked, ready, dirty, requested;
        private int tick;
        private Func<long, long, bool> otherFinish;
        private Func<long, long, MyActivationCustomResults> otherCanActivate;
        private readonly Dictionary<string, IMyTerminalBlock> siteBlocks = new Dictionary<string, IMyTerminalBlock>();
        private readonly List<IMyTerminalBlock> playerBlocks = new List<IMyTerminalBlock>();

        public override void LoadData()
        {
            State = new CargoState();
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
            if (isServer)
            {
                LoadBounties();
                LoadRecon();
            }
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            try
            {
                string text;
                if (MyAPIGateway.Utilities.GetVariable(StateVariable, out text) && !string.IsNullOrEmpty(text))
                    State = MyAPIGateway.Utilities.SerializeFromBinary<CargoState>(Convert.FromBase64String(text)) ?? new CargoState();
            }
            catch (Exception e)
            {
                Log("state: " + e);
            }
            var system = MyAPIGateway.ContractSystem;
            // Single delegates, not events: keep another mod's.
            otherFinish = system.CustomFinishCondition;
            otherCanActivate = system.CustomCanActivateContract;
            system.CustomFinishCondition = FinishAtBlock;
            system.CustomCanActivateContract = CanActivate;
            system.CustomActivateContract += OnAccepted;
            ready = true;
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked)
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            if (ready && MyAPIGateway.ContractSystem != null)
            {
                MyAPIGateway.ContractSystem.CustomFinishCondition = otherFinish;
                MyAPIGateway.ContractSystem.CustomCanActivateContract = otherCanActivate;
                MyAPIGateway.ContractSystem.CustomActivateContract -= OnAccepted;
            }
            if (isServer)
            {
                UnloadBounties();
                UnloadRecon();
                PaidSpains.Clear();
            }
            UnloadRaid();
            State = new CargoState();
        }

        public override void SaveData()
        {
            if (ready)
                MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(MyAPIGateway.Utilities.SerializeToBinary(State)));
        }

        public override void UpdateAfterSimulation()
        {
            tick++;
            if (!isServer)
            {
                if (!requested && tick > 120 && MyAPIGateway.Session.Player != null)
                {
                    requested = true;
                    MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes("board"));
                }
                return;
            }
            if (ready && tick % TickInterval == 0)
                Pass();
            if (ready)
                RaidTick();
        }

        private void Pass()
        {
            try
            {
                FindBlocks();
                Tidy();
                foreach (var site in RefreshSites.All)
                    Offer(site);
                SyncCopies();
                CheckDanger();
                BountyPass();
                ReconPass();
                SpainPass();
                if (!dirty)
                    return;
                dirty = false;
                if (MyAPIGateway.Multiplayer.MultiplayerActive)
                    MyAPIGateway.Multiplayer.SendMessageToOthers(NetChannel, BoardPacket());
            }
            catch (Exception e)
            {
                Log("update: " + e);
            }
        }

        // ---------------- offers ----------------

        // Site grids carry their MES spawn group; a refreshed site gets a new block, so this is read each pass.
        private void FindBlocks()
        {
            siteBlocks.Clear();
            playerBlocks.Clear();
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var grid = e as MyCubeGrid;
                if (grid == null || grid.MarkedForClose || grid.Physics == null)
                    return false;
                string group = null;
                foreach (var b in grid.GetFatBlocks())
                {
                    if (b.MarkedForClose || b.BlockDefinition.Id.TypeId.ToString() != ContractBlockType)
                        continue;
                    if (group == null)
                        group = SupplySites.SpawnGroupOf(grid) ?? "";
                    var block = (IMyTerminalBlock)b;
                    if (RefreshSites.Find(group) != null)
                        siteBlocks[group] = block;
                    else if (block.OwnerId != 0 && MyAPIGateway.Players.TryGetSteamId(block.OwnerId) != 0)
                        playerBlocks.Add(block);
                }
                return false;
            });
        }

        private IMyTerminalBlock Block(string site)
        {
            IMyTerminalBlock b;
            return siteBlocks.TryGetValue(site, out b) && !b.MarkedForClose ? b : null;
        }

        // "Gray" / "Green", or "" for a neutral or unowned site.
        private string Holder(string site)
        {
            var block = Block(site);
            var faction = block != null && block.OwnerId != 0 ? MyAPIGateway.Session.Factions.TryGetPlayerFaction(block.OwnerId) : null;
            return faction == null ? "" : faction.Tag == "GRAY" ? "Gray" : faction.Tag == "GREEN" ? "Green" : "";
        }

        // Drops accepted contracts the game no longer has (failed, abandoned, out of time) and offers that are old or whose site changed hands.
        private void Tidy()
        {
            double now = WarNewsSession.Now();
            for (int i = State.Contracts.Count - 1; i >= 0; i--)
            {
                var c = State.Contracts[i];
                if (c.Player != 0)
                {
                    if (MyAPIGateway.ContractSystem.GetContractState(c.GameId) == MyCustomContractStateEnum.Active)
                        continue;
                    RemoveMarker(c);
                }
                else
                {
                    if (now - c.OfferedSeconds < OfferMinutes * 60 && Holder(c.Site) == c.Side)
                        continue;
                    Withdraw(c, 0);
                }
                State.Contracts.RemoveAt(i);
                dirty = true;
            }
            State.Waits.RemoveAll(w => w.UntilSeconds < now);
        }

        // Removes an offer from every Contract block except the copy a player just took.
        private static void Withdraw(CargoContract c, long except)
        {
            foreach (var copy in c.Copies)
                if (copy.GameId != except)
                    MyAPIGateway.ContractSystem.RemoveContract(copy.GameId);
            c.Copies.Clear();
        }

        private void Offer(RefreshSite site)
        {
            var side = Holder(site.Group);
            if (side.Length == 0)
                return;
            int open = 0;
            foreach (var c in State.Contracts)
                if (c.Site == site.Group && c.Player == 0)
                    open++;
            foreach (var w in State.Waits)
                if (w.Site == site.Group)
                    open++;
            for (; open < OffersPerSite; open++)
                Add(site, side);
        }

        private void Add(RefreshSite site, string side)
        {
            var choices = new List<CargoGoods>();
            foreach (var g in CargoGoods.All)
                if (g.For(site) && g.Litres > 0 && !State.Contracts.Exists(c => c.Site == site.Group && c.Item == g.Id))
                    choices.Add(g);
            Vector3D position;
            if (choices.Count == 0 || !SupplySites.Position(site, out position))
                return;
            var goods = choices[MyUtils.GetRandomInt(0, choices.Count)];
            double small, large, rate;
            Size(site, out small, out large, out rate);
            int level;
            if (!MyAPIGateway.Utilities.GetVariable("WarLevel", out level))
                level = 1;
            double litres = small + (large - small) * (MathHelper.Clamp(level, 1, 5) - 1) / 4.0;
            int amount = (int)Math.Floor(litres / goods.Litres + 0.001);
            int round = amount >= 10000 ? 1000 : amount >= 1000 ? 100 : amount >= 200 ? 10 : 1;
            amount = amount / round * round;
            double pay = 2.0 * amount * goods.Value + rate * amount * goods.Litres / 1000 * Distance(site, position);
            State.LastNumber = State.LastNumber % 999 + 1;
            State.Contracts.Add(new CargoContract
            {
                Number = State.LastNumber, Site = site.Group, Side = side, Item = goods.Id, Amount = amount,
                Pay = (int)(Math.Round(pay / 10000) * 10000), OfferedSeconds = WarNewsSession.Now()
            });
            dirty = true;
        }

        // Kilometres the pay counts: for a port the nearest other port, else the average to the two nearest ports (owner), which measures how
        // far the site is from where its supplies land. Not where the player is.
        private static double Distance(RefreshSite site, Vector3D position)
        {
            double first = double.MaxValue, second = double.MaxValue;
            foreach (var s in RefreshSites.All)
            {
                Vector3D p;
                if (s.Kind != SiteKind.Port || s.Group == site.Group || s.Group == CartagenaGroup || !SupplySites.Position(s, out p))
                    continue;
                double d = Vector3D.Distance(p, position) / 1000;
                if (d < first) { second = first; first = d; }
                else if (d < second) second = d;
            }
            if (first == double.MaxValue)
                return 0;
            return site.Kind == SiteKind.Port || second == double.MaxValue ? first : (first + second) / 2;
        }

        // Puts each open offer on its site's Contract block and on those of the side's players.
        private void SyncCopies()
        {
            var system = MyAPIGateway.ContractSystem;
            var sides = new Dictionary<long, string>();
            foreach (var b in playerBlocks)
                sides[b.EntityId] = Scoreboard.SideOf(b.OwnerId);
            foreach (var c in State.Contracts)
            {
                var end = Block(c.Site);
                if (c.Player != 0 || end == null)
                    continue;
                for (int i = c.Copies.Count - 1; i >= 0; i--)
                {
                    var copy = c.Copies[i];
                    string side;
                    bool wanted = copy.Block == end.EntityId || (sides.TryGetValue(copy.Block, out side) && side == c.Side);
                    if (wanted && system.GetContractState(copy.GameId) == MyCustomContractStateEnum.Inactive)
                        continue;
                    system.RemoveContract(copy.GameId);
                    c.Copies.RemoveAt(i);
                }
                Copy(c, end, end);
                foreach (var b in playerBlocks)
                    if (sides[b.EntityId] == c.Side)
                        Copy(c, b, end);
            }
        }

        private static void Copy(CargoContract c, IMyTerminalBlock start, IMyTerminalBlock end)
        {
            if (c.Copies.Exists(x => x.Block == start.EntityId))
                return;
            var where = CargoGoods.SiteName(c.Site);
            // Money reward stays 0: the game would take it from the block owner and pay it again on finish. Reputation is shown only
            // (the game pays none for block contracts); the script pays both.
            var result = MyAPIGateway.ContractSystem.AddContract(new MyContractCustom(
                MyDefinitionId.Parse("MyObjectBuilder_ContractTypeDefinition/" + ContractType), start.EntityId, 0, 0, DeliverMinutes,
                Money(c.Pay) + ": " + CargoGoods.Describe(c) + " to " + where,
                BriefCargo(c),
                Reputation, 0, end.EntityId));
            if (result.Success)
                c.Copies.Add(new CargoCopy { Block = start.EntityId, GameId = result.ContractId });
            else
                Log("the game refused a contract for " + c.Site);
        }

        // The contract's text in the Contract block; the /contracts window shows the same.
        private static string BriefCargo(CargoContract c)
        {
            return "Bring " + CargoGoods.Describe(c) + " to " + CargoGoods.SiteName(c.Site) + ". Pay on delivery: " + Money(c.Pay)
                + ". Park at the site, then finish the contract at its Contract block or type /deliver in chat.";
        }

        // ---------------- accepting ----------------

        private static CargoContract ByGameId(long id)
        {
            foreach (var c in State.Contracts)
                if (c.GameId == id || c.Copies.Exists(x => x.GameId == id))
                    return c;
            return null;
        }

        private MyActivationCustomResults CanActivate(long contractId, long identity)
        {
            var c = ByGameId(contractId);
            if (c == null)
            {
                var b = BountyByGameId(contractId);
                if (b != null)
                    return b.Player == 0 && BountyRefusal(b, identity) == null ? MyActivationCustomResults.Success : MyActivationCustomResults.Fail_General;
                var r = ReconByGameId(contractId);
                if (r != null)
                    return r.Player == 0 && ReconRefusal(r, identity) == null ? MyActivationCustomResults.Success : MyActivationCustomResults.Fail_General;
                var sp = SpainByGameId(contractId);
                if (sp != null)
                    return sp.Player == 0 && SpainRefusal(sp, identity) == null ? MyActivationCustomResults.Success : MyActivationCustomResults.Fail_General;
                return otherCanActivate != null ? otherCanActivate(contractId, identity) : MyActivationCustomResults.Success;
            }
            return c.Player == 0 && Refusal(c, identity) == null ? MyActivationCustomResults.Success : MyActivationCustomResults.Fail_General;
        }

        // Why this player can't take the contract, or null.
        private static string Refusal(CargoContract c, long identity)
        {
            if (Scoreboard.SideOf(identity) != c.Side)
                return "Only players allied with " + WarNewsText.Nation(c.Side) + " can take that contract.";
            int held = 0;
            foreach (var x in State.Contracts)
                if (x.Player == identity)
                    held++;
            return held >= MaxPerPlayer ? "You already have " + held + " cargo contracts. Deliver or abandon one first." : null;
        }

        // The Contract block's own screen and /contracts take both end up here.
        private void OnAccepted(long contractId, long identity)
        {
            var c = ByGameId(contractId);
            if (c == null)
            {
                var b = BountyByGameId(contractId);
                if (b != null && b.Player == 0)
                    BountyAccepted(b, contractId, identity);
                var r = ReconByGameId(contractId);
                if (r != null && r.Player == 0)
                    ReconAccepted(r, contractId, identity);
                var sp = SpainByGameId(contractId);
                if (sp != null && sp.Player == 0)
                    SpainAccepted(sp, contractId, identity);
                return;
            }
            c.Player = identity;
            c.GameId = contractId;
            Withdraw(c, contractId);
            State.Waits.Add(new CargoWait { Site = c.Site, UntilSeconds = WarNewsSession.Now() + RestMinutes * 60 });
            var player = PlayerOf(identity);
            if (player != null)
            {
                var p = player.GetPosition();
                c.X = p.X;
                c.Y = p.Y;
                c.Z = p.Z;
            }
            dirty = true;
            var block = Block(c.Site);
            if (block == null)
                return;
            var gps = MyAPIGateway.Session.GPS.Create(Marker(c), CargoGoods.Describe(c), block.GetPosition(), true, false);
            gps.GPSColor = new Color(255, 200, 80);
            MyAPIGateway.Session.GPS.AddGps(identity, gps);
        }

        private static string Marker(CargoContract c)
        {
            return "Cargo " + c.Number + ": " + CargoGoods.SiteName(c.Site);
        }

        private static void RemoveMarker(CargoContract c)
        {
            var list = new List<IMyGps>();
            MyAPIGateway.Session.GPS.GetGpsList(c.Player, list);
            foreach (var g in list)
                if (g.Name == Marker(c))
                    MyAPIGateway.Session.GPS.RemoveGps(c.Player, g.Hash);
        }

        private string Take(long identity, string number)
        {
            int n;
            CargoContract c = null;
            if (int.TryParse(number, out n))
                c = State.Contracts.Find(x => x.Number == n && x.Player == 0 && x.Copies.Count > 0);
            var bounty = c == null ? State.Bounties.Find(x => x.Number == n && x.Player == 0 && x.Copies.Count > 0) : null;
            if (bounty != null)
                return TakeBounty(bounty, identity);
            var recon = c == null ? State.Recons.Find(x => x.Number == n && x.Player == 0 && x.Copies.Count > 0) : null;
            if (recon != null)
                return TakeRecon(recon, identity);
            var spain = c == null ? State.Spains.Find(x => x.Number == n && x.Player == 0 && x.Copies.Count > 0) : null;
            if (spain != null)
                return TakeSpain(spain, identity);
            if (c == null)
                return "There is no open contract with that number. Type /contracts for the list.";
            var no = Refusal(c, identity);
            if (no != null)
                return no;
            var result = MyAPIGateway.ContractSystem.AcceptContract(identity, c.Copies[0].GameId);
            if (result != MyActivationResults.Success)
                return "The contract could not be accepted (" + result + ").";
            return "Accepted: " + Line(c) + ". It is marked on your GPS. You have " + DeliverMinutes / 60 + " hours.";
        }

        private static string Line(CargoContract c)
        {
            return CargoGoods.Describe(c) + " to " + CargoGoods.SiteName(c.Site) + ", " + Money(c.Pay);
        }

        // One row of the /contracts table (owner 2026-12-19: type first, grouped by type, in columns).
        private class ContractRow
        {
            public int Order;      // 0 cargo, 1 recon, 2 bounty
            public string Type;
            public int Number;
            public int Pay;
            public double Distance;
            public string Time = "";
            public string Job;
            public string Full = "";   // the Contract block's text
        }

        // Distance: metres from the player to the drop-off; -1 when the place is not known before the contract is taken.
        private static string Goods(CargoContract c)
        {
            return CargoGoods.Describe(c) + " to " + CargoGoods.SiteName(c.Site);
        }

        private const string NoSide = "War contracts need a side. Make or join a faction (press K, Factions tab). "
            + "Its founder or leader then types /alliance GRAY for Italy or /alliance GREEN for France. Spanish contracts are open to everyone.";

        // The player's own and the open contracts of their side, sorted: type, then nearest first.
        private void Collect(long identity, string side, Vector3D from, List<ContractRow> mine, List<ContractRow> rows)
        {
            foreach (var c in State.Contracts)
            {
                if (c.Player == identity)
                    mine.Add(new ContractRow { Order = 0, Type = "Cargo", Number = c.Number, Pay = c.Pay, Job = Goods(c), Full = BriefCargo(c) });
                var block = Block(c.Site);
                if (c.Player != 0 || c.Side != side || block == null)
                    continue;
                rows.Add(new ContractRow { Order = 0, Type = "Cargo", Number = c.Number, Pay = c.Pay,
                    Distance = Vector3D.Distance(from, block.GetPosition()), Job = Goods(c), Full = BriefCargo(c) });
            }
            ListBounties(identity, side, from, mine, rows);
            ListRecons(identity, side, from, mine, rows);
            ListSpains(identity, from, mine, rows);
            rows.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Distance.CompareTo(b.Distance));
            mine.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Number.CompareTo(b.Number));
        }

        private string List(long identity, Vector3D from)
        {
            // Spanish contracts are open to everyone; without a side the war contracts are simply left out.
            var side = Scoreboard.SideOf(identity);
            var mine = new List<ContractRow>();
            var rows = new List<ContractRow>();
            Collect(identity, side, from, mine, rows);
            var sb = new StringBuilder();
            if (mine.Count > 0)
            {
                sb.Append("YOUR CONTRACTS\n");
                Table(sb, mine, false);
                sb.Append("Cargo: park at the site and type /deliver. Bounty: disable the target. Recon: photograph the target. "
                    + "Spain: bring the document to the Contract block or type /deliver there.\n\n");
            }
            sb.Append("OPEN CONTRACTS\n");
            if (rows.Count == 0)
                sb.Append("None right now.\n");
            else
                Table(sb, rows, true);
            if (side.Length == 0)
                sb.Append("\n").Append(NoSide);
            return sb.Append("\nTo accept one, type /contracts take and its number.").ToString();
        }

        // The mission screen has no tabs or fixed-width font, so columns are padded with spaces to the game font's
        // letter widths (Content/Fonts/white/FontDataPA.xml, characters 32-126). A blank line separates the types.
        private static readonly byte[] Widths = { 8, 8, 10, 19, 20, 24, 20, 6, 9, 9, 11, 18, 9, 10, 9, 14, 19, 9, 19, 17, 19, 19, 19, 16, 19, 19,
            9, 9, 18, 18, 18, 16, 25, 21, 21, 19, 21, 18, 17, 20, 20, 8, 16, 17, 15, 26, 21, 21, 20, 21, 21, 21, 17, 20, 20, 31, 19, 20, 19, 9, 12,
            9, 18, 15, 8, 17, 17, 16, 17, 17, 9, 17, 17, 8, 8, 17, 8, 27, 17, 17, 17, 17, 10, 17, 9, 17, 15, 27, 15, 17, 16, 9, 6, 9, 18 };

        private static int TextWidth(string s)
        {
            int w = 0;
            foreach (var ch in s)
                w += ch >= 32 && ch <= 126 ? Widths[ch - 32] : 19;
            return w;
        }

        private static void Table(StringBuilder sb, List<ContractRow> rows, bool open)
        {
            var cells = new List<string[]>();
            cells.Add(new[] { "Type", "No.", "Pay", open ? "Dist." : "Left", "Job" });
            foreach (var r in rows)
                cells.Add(new[] { r.Type, r.Number.ToString(), Money(r.Pay), open ? (r.Distance < 0 ? "-" : (r.Distance / 1000).ToString("0") + " km") : r.Time, r.Job });
            var stops = new int[4];
            for (int col = 0, at = 0; col < 4; col++)
            {
                int widest = 0;
                foreach (var c in cells)
                    widest = Math.Max(widest, TextWidth(c[col]));
                at += widest + 32;
                stops[col] = at;
            }
            for (int i = 0; i < cells.Count; i++)
            {
                if (i > 1 && rows[i - 1].Order != rows[i - 2].Order)
                    sb.Append('\n');
                var line = new StringBuilder();
                for (int col = 0; col < 5; col++)
                {
                    line.Append(cells[i][col]);
                    if (col < 4)
                        do line.Append(' '); while (TextWidth(line.ToString()) < stops[col]);
                }
                sb.Append(line.ToString().TrimEnd()).Append('\n');
            }
        }

        // ---------------- delivering ----------------

        // The game asks this when a player finishes a custom contract at its end block.
        private bool FinishAtBlock(long conditionId, long contractId)
        {
            var c = ByGameId(contractId);
            if (c == null || c.Player == 0)
            {
                if (PaidBounties.Contains(contractId) || PaidRecons.Contains(contractId) || PaidSpains.Contains(contractId))
                    return true;
                var sp = SpainByGameId(contractId);
                if (sp != null && sp.Player != 0)
                {
                    string spainReply;
                    bool paid = HandOverSpain(sp, out spainReply);
                    Reply(MyAPIGateway.Players.TryGetSteamId(sp.Player), spainReply);
                    return paid;
                }
                var r = ReconByGameId(contractId);
                if (r != null)
                {
                    Tell(r.Player, "Recon contract " + r.Number + " finishes with a recon photo of the target; there is nothing to hand in.");
                    return false;
                }
                var b = BountyByGameId(contractId);
                if (b != null)
                {
                    Tell(b.Player, "Bounty " + b.Number + " pays when the target is disabled; there is nothing to hand in.");
                    return false;
                }
                return otherFinish != null && otherFinish(conditionId, contractId);
            }
            string reply;
            bool done = HandOver(c, out reply);
            Reply(MyAPIGateway.Players.TryGetSteamId(c.Player), reply);
            return done;
        }

        private string Deliver(long identity)
        {
            string problem = null;
            bool any = false;
            if (State.Spains.Exists(x => x.Player == identity))
            {
                var spain = DeliverSpain(identity);
                if (spain != null && (spain.StartsWith("The Spanish Authorities thank you", StringComparison.Ordinal)
                    || !State.Contracts.Exists(x => x.Player == identity)))
                    return spain;
                problem = spain;
                any = true;
            }
            foreach (var c in State.Contracts.ToArray())
            {
                if (c.Player != identity)
                    continue;
                any = true;
                var contract = MyAPIGateway.ContractSystem.GetContractById(c.GameId);
                if (contract == null || contract.ContractCondition == null || !MyAPIGateway.ContractSystem.IsContractActive(c.GameId))
                    continue;
                string reply;
                if (HandOver(c, out reply))
                {
                    // TryFinishCustomContract refuses while the end block's condition is open.
                    contract.ContractCondition.FinalizeCondition();
                    if (!MyAPIGateway.ContractSystem.TryFinishCustomContract(c.GameId))
                        Log("contract " + c.Number + " was paid but the game would not finish it");
                    return reply;
                }
                // With several contracts, the problem at the site the player is at says the most.
                if (problem == null || AtSite(c))
                    problem = reply;
            }
            return any ? problem ?? "That contract is no longer active." : "You have no cargo or Spanish contract. Type /contracts for the list.";
        }

        private bool AtSite(CargoContract c)
        {
            var block = Block(c.Site);
            var player = PlayerOf(c.Player);
            return block != null && player != null && Area(block).Contains(player.GetPosition()) != ContainmentType.Disjoint;
        }

        // Where cargo counts, per site prefab (owner 2026-12-04): depots 25 m past the walls; airfields from the control tower to 25 m past the
        // back of the hangars; ports 25 m past the farthest pier, so a ship by the breakwaters can hand in (owner: 50 m was too big). Centre in the prefab's block coordinates,
        // radius in metres; measured from the prefabs (production repo, top-down drawings of 2026-12-04).
        private struct SiteArea
        {
            public readonly Vector3D Centre;
            public readonly double Radius;
            public SiteArea(double x, double y, double z, double radius)
            {
                Centre = new Vector3D(x, y, z);
                Radius = radius;
            }
        }

        private static readonly Dictionary<string, SiteArea> Areas = new Dictionary<string, SiteArea>
        {
            { "NPC-WW2-Airport-Generic", new SiteArea(-33, 1, -2, 113) },
            { "NPC-WW2-Airport-Gibraltar", new SiteArea(9, -1, -16, 84) },
            { "NPC-WW2-Airport-Casablanca", new SiteArea(-33, 1, -2, 113) },
            { "NPC-WW2-Airport-Benghazi", new SiteArea(-17, 1, 19, 117) },
            { "NPC-WW2-Port_LaSpezia", new SiteArea(7, -70, -29, 266) },
            { "NPC-WW2-Port_Toulon", new SiteArea(61.5, 2, 43, 351) },
            { "NPC-WW2-Port_Oran", new SiteArea(103, -1, -244, 316) },
            { "NPC-WW2-Port_Alexandria", new SiteArea(-25.5, 2, 61.5, 223) },
            { "NPC-WW2-Port_Tripoli", new SiteArea(-56, 2, -9, 287) },
            { "NPC-WW2-Port_Valencia", new SiteArea(-43, 4, -18, 221) },
            { "NPC-WW2-Port_Civitavecchia", new SiteArea(15, 2, -6.5, 152) },
            // Spanish HQ: 200 m from the office reaches the inlet and the water south of it, so a boat can hand in.
            { "NPC-WW2-Spain-Cartagena", new SiteArea(0, 0, 0, 200) },
            { "NPC-WW2-Depot", new SiteArea(10, 1, 12.5, 69) },
        };

        // The delivery area of the site a Contract block belongs to. Public for tests.
        public static BoundingSphereD Area(IMyTerminalBlock block)
        {
            var grid = block.CubeGrid;
            SiteArea a;
            var prefab = SupplySites.PrefabOf(grid);
            if (prefab != null && Areas.TryGetValue(prefab, out a))
                return new BoundingSphereD(Vector3D.Transform(a.Centre * grid.GridSize, grid.WorldMatrix), a.Radius);
            return new BoundingSphereD(grid.WorldVolume.Center, grid.WorldVolume.Radius + SiteMargin);
        }

        // Takes the cargo and pays. Nothing is taken unless all of it is there.
        private bool HandOver(CargoContract c, out string reply)
        {
            var where = CargoGoods.SiteName(c.Site);
            var block = Block(c.Site);
            var goods = CargoGoods.Find(c.Item);
            if (block == null || goods == null || Holder(c.Site) != c.Side)
            {
                reply = WarNewsText.Nation(c.Side) + " does not hold " + where + " right now.";
                return false;
            }
            if (!AtSite(c))
            {
                reply = "Bring the cargo to " + where + " first.";
                return false;
            }
            var id = goods.ItemId;
            var inventories = Cargo(c.Player, Area(block));
            MyFixedPoint total = 0;
            foreach (var inv in inventories)
                total += inv.GetItemAmount(id);
            if (total < c.Amount)
            {
                reply = "Not enough cargo: you have " + ((int)total).ToString("N0") + " of " + CargoGoods.Describe(c)
                    + ". It must be on you, in a vehicle you own, or in a faction vehicle you are in or beside, at " + where + ", moving slower than " + MaxSpeed + " m/s.";
                return false;
            }
            MyFixedPoint left = c.Amount;
            foreach (var inv in inventories)
            {
                var take = MyFixedPoint.Min(left, inv.GetItemAmount(id));
                if (take <= 0)
                    continue;
                inv.RemoveItemsOfType(take, id);
                left -= take;
                if (left <= 0)
                    break;
            }
            MyAPIGateway.Players.RequestChangeBalance(c.Player, c.Pay);
            RemoveMarker(c);
            State.Contracts.Remove(c);
            dirty = true;
            var factions = MyAPIGateway.Session.Factions;
            var faction = factions.TryGetPlayerFaction(block.OwnerId);
            if (faction != null)
                factions.SetReputationBetweenPlayerAndFaction(c.Player, faction.FactionId,
                    Math.Min(1500, factions.GetReputationBetweenPlayerAndFaction(c.Player, faction.FactionId) + Reputation));
            if (SupplySession.Instance != null)
                SupplySession.Instance.Receive(c.Site, SupplySites.IsPort(c.Site) ? PortSupply : AirfieldSupply, "player cargo contract");
            Scoreboard.Award(c.Player, Math.Max(1, c.Pay / ScorePer), ScoreKind.Cargo);
            Log(c.Player + " delivered " + CargoGoods.Describe(c) + " to " + c.Site + " for " + c.Pay);
            reply = "Delivered " + CargoGoods.Describe(c) + " to " + where + ". You were paid " + Money(c.Pay) + ".";
            return true;
        }

        // A vehicle the player owns, or a faction member's that they are in or right beside (owner 2026-12-26: a friend drives your truck).
        // Not any faction vehicle in the area: a delivery must not empty a member's truck parked across the port.
        private static bool MayDeliverFrom(IMyCubeGrid grid, IMyPlayer player, long identity)
        {
            if (grid.BigOwners.Contains(identity))
                return true;
            if (player == null || grid.BigOwners.Count == 0)
                return false;
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            if (faction == null || !faction.IsMember(grid.BigOwners[0]))
                return false;
            var box = grid.WorldAABB;
            box.Inflate(BesideRange);
            return box.Contains(player.GetPosition()) != ContainmentType.Disjoint;
        }

        // The player's own inventory, then their parked vehicles in the area, then a faction vehicle they are in or beside. Bases don't count,
        // or a warehouse next door would do the trip.
        private static List<IMyInventory> Cargo(long identity, BoundingSphereD area)
        {
            var result = new List<IMyInventory>();
            var player = PlayerOf(identity);
            if (player != null && player.Character != null && player.Character.GetInventory() != null)
                result.Add(player.Character.GetInventory());
            var shared = new List<IMyInventory>();
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref area))
            {
                var grid = e as IMyCubeGrid;
                if (grid != null && !grid.IsStatic && grid.Physics != null && grid.Physics.LinearVelocity.Length() < MaxSpeed && MayDeliverFrom(grid, player, identity))
                    AddInventories(grid, grid.BigOwners.Contains(identity) ? result : shared);
            }
            result.AddRange(shared);
            return result;
        }

        private static void AddInventories(IMyCubeGrid grid, List<IMyInventory> result)
        {
            var found = new List<IMySlimBlock>();
            grid.GetBlocks(found, s => s.FatBlock != null && s.FatBlock.HasInventory);
            foreach (var s in found)
                for (int i = 0; i < s.FatBlock.InventoryCount; i++)
                    result.Add(s.FatBlock.GetInventory(i));
        }

        // ---------------- chat and network ----------------

        private void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            var t = (text ?? "").Trim().ToLowerInvariant();
            if (t != "/deliver" && t != "/contracts" && !t.StartsWith("/contracts ", StringComparison.Ordinal))
                return;
            sendToOthers = false;
            if (isServer)
                Run(sender, t);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes(t));
        }

        // Client to server: a command, or "board". Server to client: 'B' + the state, or 'T' + a reply.
        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length == 0)
                    return;
                if (isServer)
                {
                    if (fromServer || data.Length > 100)
                        return;
                    var text = Encoding.UTF8.GetString(data);
                    if (text == "board")
                        MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, BoardPacket(), sender);
                    else
                        Run(sender, text);
                    return;
                }
                if (!fromServer)
                    return;
                var body = new byte[data.Length - 1];
                Array.Copy(data, 1, body, 0, body.Length);
                if (data[0] == 'T')
                    Show(Encoding.UTF8.GetString(body));
                else if (data[0] == 'W')
                    ShowWindow(MyAPIGateway.Utilities.SerializeFromBinary<ContractWindowData>(body));
                else
                    State = MyAPIGateway.Utilities.SerializeFromBinary<CargoState>(body) ?? new CargoState();
            }
            catch (Exception e)
            {
                Log("message: " + e);
            }
        }

        private static byte[] Packet(char kind, byte[] body)
        {
            var data = new byte[body.Length + 1];
            data[0] = (byte)kind;
            Array.Copy(body, 0, data, 1, body.Length);
            return data;
        }

        private static byte[] BoardPacket()
        {
            return Packet('B', MyAPIGateway.Utilities.SerializeToBinary(State));
        }

        private void Run(ulong steamId, string text)
        {
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId && !p.IsBot);
                if (players.Count == 0 || !ready)
                    return;
                var player = players[0];
                if (text == "/deliver")
                    Reply(steamId, Deliver(player.IdentityId));
                else if (text.StartsWith("/contracts take", StringComparison.Ordinal))
                    Reply(steamId, Take(player.IdentityId, text.Substring(15).Trim()));
                else if (text.StartsWith("/contracts accept", StringComparison.Ordinal))
                {
                    // The window's Accept button: the same checks as /contracts take, then a fresh window.
                    Reply(steamId, Take(player.IdentityId, text.Substring(17).Trim()));
                    SendWindow(steamId, player);
                }
                else if (text == "/contracts text")
                    Reply(steamId, List(player.IdentityId, player.GetPosition()));
                else
                    SendWindow(steamId, player);
            }
            catch (Exception e)
            {
                Log("command: " + e);
            }
        }

        private static void Reply(ulong steamId, string text)
        {
            if (steamId == 0)
                return;
            if (!MyAPIGateway.Utilities.IsDedicated && steamId == MyAPIGateway.Multiplayer.MyId)
                Show(text);
            else
                MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet('T', Encoding.UTF8.GetBytes(text)), steamId);
        }

        private static void Show(string text)
        {
            MenuLink.Send("notice", text);
            if (text.Contains("\n"))
                MyAPIGateway.Utilities.ShowMissionScreen("Contracts", "", "", text, null, "Close");
            else
                MyAPIGateway.Utilities.ShowMessage("Contracts", text);
        }

        private static IMyPlayer PlayerOf(long identity)
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.IdentityId == identity && !p.IsBot);
            return players.Count > 0 ? players[0] : null;
        }

        public static string Money(int amount)
        {
            return amount.ToString("N0") + " SC";
        }

        private static void Log(string msg)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Cargo: " + msg);
        }
    }
}
