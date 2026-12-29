using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.Definitions;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // Sells the three special components at the stores of NPC installations (numbers: PartStoreNumbers.cs). Server only.
    // Not an MES store profile, because MES either clears a whole store or adds its new stock to what is left, and its triggers
    // are saved on each grid. Here a restock sets the stock to the shelf's number, whatever was left, and touches nothing else.
    // The goods share a block with the components, so when MES clears it (every 2-3 h) they go back with the stock they had.
    // Vehicle stores are other blocks and never looked at. Runs from SupplySession, once a second, at most one restock a time.
    public static class PartStores
    {
        public const string StateVariable = "WW2-Part-Stores";
        // A store seen for the first time waits this long, so its site has its MES label and sites don't all open at once.
        private const int FirstMinSeconds = 30, FirstMaxSeconds = 90;

        private class Store
        {
            public IMyStoreBlock Block;
            public double Next;       // game clock, seconds; 0 = not planned yet
            public bool Opened;       // stocked at least once; its site is not looked up before that
            public long Owner;
            public int[] Put;         // stock to put back after MES cleared the block, or null
        }

        private static readonly List<Store> stores = new List<Store>();
        private static readonly Dictionary<long, double> saved = new Dictionary<long, double>();
        private static readonly List<IMyStoreItem> items = new List<IMyStoreItem>();
        private static bool putPending;

        // ---------------- which blocks ----------------

        public static void Add(IMyStoreBlock block)
        {
            Remove(block);
            stores.Add(new Store { Block = block });
        }

        public static void Remove(IMyStoreBlock block)
        {
            for (int i = stores.Count - 1; i >= 0; i--)
                if (stores[i].Block == block)
                    stores.RemoveAt(i);
        }

        // By name only: SupplySites remembers a grid's site from the first look, and a site just spawned has no MES label yet.
        private static bool HasShelf(IMyStoreBlock block)
        {
            var name = block.CustomName;
            return name == "Store-Port-Goods" || name == "Store-Supply" || name == "Store-Manufactory";
        }

        // The shelf of a store and the supply level it follows, or null if it sells no components.
        private static PartStoreNumbers.Shelf ShelfOf(IMyStoreBlock block, out int band)
        {
            band = SupplySites.Normal;
            var name = block.CustomName;
            if (name == "Store-Manufactory")
                return PartStoreNumbers.Manufactory;
            bool port = name == "Store-Port-Goods";
            if (!port && name != "Store-Supply")
                return null;
            var site = SupplySites.SiteOf(block.CubeGrid);
            if (site.Length > 0)
                band = SupplyApi.GetBand(site);
            if (port)
                return site.Length == 0 ? PartStoreNumbers.Valencia : SupplySites.IsHq(site) ? PartStoreNumbers.HomePort : PartStoreNumbers.Port;
            return site.Length == 0 ? PartStoreNumbers.Factory : SupplySites.IsDepot(site) ? PartStoreNumbers.Depot : PartStoreNumbers.Airfield;
        }

        // Only the sides and the trader sell: not an unowned airfield, nor a store a player has captured or built.
        private static bool Sells(long owner)
        {
            var faction = owner != 0 ? MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner) : null;
            return faction != null && (faction.Tag == "GRAY" || faction.Tag == "GREEN" || faction.Tag == "TRADER");
        }

        private static int PartIndex(IMyStoreItem item)
        {
            if (item.StoreItemType != StoreItemTypes.Offer || !item.Item.HasValue || item.Item.Value.TypeId != typeof(MyObjectBuilder_Component))
                return -1;
            for (int i = 0; i < PartStoreNumbers.Parts.Length; i++)
                if (PartStoreNumbers.Parts[i].Subtype == item.Item.Value.SubtypeId)
                    return i;
            return -1;
        }

        public static bool IsPart(IMyStoreItem item)
        {
            return PartIndex(item) >= 0;
        }

        // ---------------- clock ----------------

        public static void Update()
        {
            var now = WarNewsSession.Now();
            Store due = null;
            foreach (var s in stores)
            {
                var block = s.Block;
                if (block.CubeGrid == null || block.CubeGrid.Physics == null)
                    continue; // projection
                if (s.Next <= 0)
                {
                    double next;
                    if (saved.TryGetValue(block.EntityId, out next))
                    {
                        saved.Remove(block.EntityId);
                        s.Opened = true;
                    }
                    else if (!HasShelf(block))
                        continue;
                    else
                        next = now + MathHelper.Lerp(FirstMinSeconds, FirstMaxSeconds, Random01());
                    s.Owner = block.OwnerId;
                    // A clock set back (an older save) must not close a store for hours.
                    s.Next = Math.Min(next, now + PartStoreNumbers.RestockMaxMinutes * 60);
                }
                if (block.OwnerId != s.Owner)
                {
                    s.Owner = block.OwnerId;
                    if (!Sells(s.Owner))
                        Set(block, null);
                }
                if (s.Next <= now && (due == null || s.Next < due.Next))
                    due = s;
            }
            if (due != null)
                Restock(due, now);
        }

        private static float Random01()
        {
            return MyUtils.GetRandomFloat(0f, 1f);
        }

        private static void Restock(Store s, double now)
        {
            s.Next = now + 60 * MathHelper.Lerp(PartStoreNumbers.RestockMinMinutes, PartStoreNumbers.RestockMaxMinutes, Random01());
            s.Opened = true;
            int band;
            var shelf = ShelfOf(s.Block, out band);
            if (shelf == null)
                return;
            Set(s.Block, Sells(s.Block.OwnerId) ? shelf.Stock(band) : null);
        }

        // ---------------- the shelf ----------------

        // Makes the block offer exactly this many of each component (null: none), at today's price. Everything else stays.
        private static void Set(IMyStoreBlock block, int[] stock)
        {
            items.Clear();
            block.GetStoreItems(items);
            for (int i = 0; i < PartStoreNumbers.Parts.Length; i++)
            {
                var part = PartStoreNumbers.Parts[i];
                int want = stock != null ? stock[i] : 0;
                IMyStoreItem have = null;
                foreach (var item in items)
                {
                    if (PartIndex(item) != i)
                        continue;
                    if (have == null && want > 0)
                        have = item;
                    else
                        block.RemoveStoreItem(item);
                }
                if (have != null)
                {
                    have.Amount = want;
                    have.PricePerUnit = part.Price;
                }
                else if (want > 0)
                {
                    var item = block.CreateStoreItem(new MyDefinitionId(typeof(MyObjectBuilder_Component), part.Subtype), want, part.Price, StoreItemTypes.Offer);
                    item.IsCustomStoreItem = true; // sold without lying in the block, as MES's own goods are
                    block.InsertStoreItem(item);
                }
            }
            items.Clear();
        }

        // Just before MES clears and refills a site's stores (SupplySession.StoreAction): remember what is on the shelf.
        public static void BeforeMesRefill(IMyCubeGrid grid)
        {
            foreach (var s in stores)
            {
                if (s.Block.CubeGrid != grid && !s.Block.CubeGrid.IsSameConstructAs(grid))
                    continue;
                items.Clear();
                s.Block.GetStoreItems(items);
                int[] left = null;
                foreach (var item in items)
                {
                    int i = PartIndex(item);
                    if (i < 0 || item.Amount <= 0)
                        continue;
                    if (left == null)
                        left = new int[PartStoreNumbers.Parts.Length];
                    left[i] += item.Amount;
                }
                items.Clear();
                if (left == null)
                    continue;
                s.Put = left;
                putPending = true;
            }
        }

        // The update after: put it back. The restock clock runs on.
        public static void AfterMesRefill()
        {
            if (!putPending)
                return;
            putPending = false;
            foreach (var s in stores)
            {
                if (s.Put == null)
                    continue;
                var left = s.Put;
                s.Put = null;
                if (Sells(s.Block.OwnerId))
                    Set(s.Block, left);
            }
        }

        // ---------------- save ----------------

        [ProtoContract]
        public class Clock
        {
            [ProtoMember(1)] public long Store;
            [ProtoMember(2)] public double Next;
        }

        // The stock itself is saved by the game in each store block; only the restock times are kept here.
        public static void Save()
        {
            var list = new List<Clock>();
            foreach (var s in stores)
                if (s.Opened)
                    list.Add(new Clock { Store = s.Block.EntityId, Next = s.Next });
            MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(MyAPIGateway.Utilities.SerializeToBinary(list)));
        }

        public static void Load()
        {
            saved.Clear();
            string text;
            if (!MyAPIGateway.Utilities.GetVariable(StateVariable, out text) || string.IsNullOrEmpty(text))
                return;
            var list = MyAPIGateway.Utilities.SerializeFromBinary<List<Clock>>(Convert.FromBase64String(text));
            if (list != null)
                foreach (var c in list)
                    saved[c.Store] = c.Next;
        }

        public static void Unload()
        {
            stores.Clear();
            saved.Clear();
            items.Clear();
            putPending = false;
        }

        // For /witm supply parts and tests: each store with components, its stock and minutes to its restock.
        public static string Describe()
        {
            var sb = new System.Text.StringBuilder();
            var now = WarNewsSession.Now();
            foreach (var s in stores)
            {
                int band;
                if (!s.Opened || ShelfOf(s.Block, out band) == null)
                    continue;
                items.Clear();
                s.Block.GetStoreItems(items);
                var stock = new int[PartStoreNumbers.Parts.Length];
                foreach (var item in items)
                {
                    int i = PartIndex(item);
                    if (i >= 0)
                        stock[i] += item.Amount;
                }
                items.Clear();
                sb.Append(s.Block.CubeGrid.CustomName).Append(" (").Append(SupplySites.BandName(band)).Append("): ")
                    .Append(stock[0]).Append(" Industrial, ").Append(stock[1]).Append(" Military, ").Append(stock[2]).Append(" Advanced, restock in ")
                    .Append(Math.Max(0, (int)Math.Ceiling((s.Next - now) / 60))).Append(" min")
                    .Append(Sells(s.Block.OwnerId) ? "" : ", closed (owner)").Append('\n');
            }
            return sb.Length > 0 ? sb.ToString() : "No store sells components yet.";
        }

        // /witm supply parts restock: every store is due now (they follow one a second).
        public static void RestockAll()
        {
            var now = WarNewsSession.Now();
            foreach (var s in stores)
                if (s.Next > now)
                    s.Next = now;
        }
    }

    // Tells PartStores about store blocks as they appear and go, so nothing has to search for them. Does no work of its own.
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_StoreBlock), false)]
    public class PartStoreBlock : MyGameLogicComponent
    {
        private IMyStoreBlock block;

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            block = Entity as IMyStoreBlock;
            if (block != null && MyAPIGateway.Multiplayer.IsServer)
                NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        // Not in Init: a loading world inits grids on several threads at once, and the list lost stores that way.
        public override void UpdateOnceBeforeFrame()
        {
            if (block != null)
                PartStores.Add(block);
        }

        public override void Close()
        {
            if (block != null)
                PartStores.Remove(block);
            block = null;
        }
    }
}
