using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.Definitions;
using VRage.Game;
using WW2WitM.Refresh;

namespace WW2WitM.Supply
{
    // One offered or accepted cargo contract. Saved in the sandbox variable CargoContracts.StateVariable and sent to clients for the
    // mission board. Defaults must be 0/empty (protobuf does not write them).
    [ProtoContract]
    public class CargoContract
    {
        [ProtoMember(1)] public int Number;               // what players type: /contracts take 12
        [ProtoMember(2)] public string Site = "";         // spawn group of the destination
        [ProtoMember(3)] public string Side = "";         // "Gray" / "Green": who may take it
        [ProtoMember(4)] public string Item = "";         // "Component/MetalGrid"
        [ProtoMember(5)] public int Amount;
        [ProtoMember(6)] public int Pay;
        [ProtoMember(7)] public double OfferedSeconds;
        [ProtoMember(8)] public long Player;              // 0 until accepted
        [ProtoMember(9)] public long GameId;              // the accepted game contract
        [ProtoMember(10)] public List<CargoCopy> Copies = new List<CargoCopy>();   // the same offer on several Contract blocks
        // Where the player was when they accepted it (mission board).
        [ProtoMember(11)] public double X;
        [ProtoMember(12)] public double Y;
        [ProtoMember(13)] public double Z;
        // Danger: where the full load was first aboard a vehicle, and whether the roll was made.
        [ProtoMember(14)] public bool Loaded;
        [ProtoMember(15)] public double LoadX;
        [ProtoMember(16)] public double LoadY;
        [ProtoMember(17)] public double LoadZ;
        [ProtoMember(18)] public bool Rolled;
    }

    [ProtoContract]
    public class CargoCopy
    {
        [ProtoMember(1)] public long Block;
        [ProtoMember(2)] public long GameId;
    }

    [ProtoContract]
    public class CargoState
    {
        [ProtoMember(1)] public List<CargoContract> Contracts = new List<CargoContract>();
        [ProtoMember(2)] public int LastNumber;
        [ProtoMember(3)] public List<CargoWait> Waits = new List<CargoWait>();
        [ProtoMember(4)] public List<BountyContract> Bounties = new List<BountyContract>();
        [ProtoMember(5)] public List<CargoWait> BountyWaits = new List<CargoWait>();       // a site's bounty slot after one is taken
        [ProtoMember(6)] public List<BountyWait> PlayerWaits = new List<BountyWait>();     // a player who abandoned a bounty
        [ProtoMember(7)] public List<ReconContract> Recons = new List<ReconContract>();
        [ProtoMember(8)] public List<CargoWait> ReconWaits = new List<CargoWait>();        // a site's recon slot after one is taken
        [ProtoMember(9)] public List<BountyWait> ReconPlayerWaits = new List<BountyWait>(); // a player who abandoned a recon contract
        [ProtoMember(10)] public List<ReconLeftover> ReconLeftovers = new List<ReconLeftover>();   // targets left after a finish
        [ProtoMember(11)] public List<CargoWait> ReconNews = new List<CargoWait>();        // "Side:site": last supply estimate in War News
        [ProtoMember(12)] public List<SpainContract> Spains = new List<SpainContract>();   // Spanish Authorities contracts (SpanishContracts.cs)
        [ProtoMember(13)] public List<CargoWait> SpainWaits = new List<CargoWait>();       // a Spanish offer slot (its kind) after one is taken
        [ProtoMember(14)] public List<BountyWait> SpainPlayerWaits = new List<BountyWait>(); // a player who abandoned a Spanish contract
        [ProtoMember(15)] public List<long> SpainMet = new List<long>();     // identities whose Spanish reputation was set to Neutral once
    }

    // One offered or accepted recon contract (ReconContracts.cs; production repo design/recon-forward-installations-review.md 3.2).
    [ProtoContract]
    public class ReconContract
    {
        [ProtoMember(1)] public int Number;
        [ProtoMember(2)] public string Site = "";         // the offering site's spawn group
        [ProtoMember(3)] public string Side = "";         // who may take it
        [ProtoMember(4)] public string Type = "";         // ReconType.Key
        [ProtoMember(5)] public int Pay;
        [ProtoMember(6)] public double OfferedSeconds;
        [ProtoMember(7)] public long Player;              // 0 until accepted
        [ProtoMember(8)] public long GameId;
        [ProtoMember(9)] public List<CargoCopy> Copies = new List<CargoCopy>();
        // The target's place, and the search-area marker within its radius of it.
        [ProtoMember(10)] public double X;
        [ProtoMember(11)] public double Y;
        [ProtoMember(12)] public double Z;
        [ProtoMember(13)] public double SightX;
        [ProtoMember(14)] public double SightY;
        [ProtoMember(15)] public double SightZ;
        [ProtoMember(16)] public double AcceptedSeconds;
        [ProtoMember(17)] public bool Spawned;
        [ProtoMember(18)] public double SpawnedSeconds;
        [ProtoMember(19)] public List<long> Grids = new List<long>();     // the designated grids: a photo of any one finishes it
        [ProtoMember(20)] public int SpawnTries;
        [ProtoMember(21)] public string Place = "";
        [ProtoMember(22)] public List<string> Groups = new List<string>(); // spawn groups to spawn, one per grid
        [ProtoMember(23)] public string TargetSite = "";  // an enemy site the target is (site recon) or stands by (force buildup)
        [ProtoMember(24)] public string What = "";        // "the French corvette La Malouine", for the texts
    }

    // Grids a finished recon contract spawned: removed once no player is near, after a while.
    [ProtoContract]
    public class ReconLeftover
    {
        [ProtoMember(1)] public long Grid;
        [ProtoMember(2)] public double AfterSeconds;
    }

    // One offered or accepted Spanish Authorities contract (SpanishContracts.cs, Spain phase 2): open to everyone, no combat, pays
    // only SC and Spanish (ESP) reputation.
    [ProtoContract]
    public class SpainContract
    {
        [ProtoMember(1)] public int Number;
        [ProtoMember(2)] public string Kind = "";         // "FlightLog", "Papers", "MailOut" (Cartagena to Valencia), "MailIn"
        [ProtoMember(3)] public int BasePay;              // the comparable war contract's pay; a player gets 50-75% of it
        [ProtoMember(4)] public double OfferedSeconds;
        [ProtoMember(5)] public long Player;              // 0 until accepted
        [ProtoMember(6)] public long GameId;
        [ProtoMember(7)] public List<CargoCopy> Copies = new List<CargoCopy>();
        // The wreck (flight log, papers): where it lies.
        [ProtoMember(8)] public double X;
        [ProtoMember(9)] public double Y;
        [ProtoMember(10)] public double Z;
        [ProtoMember(11)] public double SightX;
        [ProtoMember(12)] public double SightY;
        [ProtoMember(13)] public double SightZ;
        [ProtoMember(14)] public double AcceptedSeconds;
        [ProtoMember(15)] public bool Spawned;
        [ProtoMember(16)] public double SpawnedSeconds;
        [ProtoMember(17)] public List<long> Grids = new List<long>();
        [ProtoMember(18)] public int SpawnTries;
        [ProtoMember(19)] public string Place = "";
        [ProtoMember(20)] public string Group = "";       // the wreck's spawn group
        [ProtoMember(21)] public string What = "";        // "crashed Italian Re.2000", for the texts (older saves: with an article)
        [ProtoMember(22)] public bool HasDocument;        // the pouch was handed over, or the document left the wreck's cargo
        [ProtoMember(23)] public int Pay;                 // fixed for the taker when accepted
        // The wreck's document lies in this block's inventory; HasDocument is set when it is taken out.
        [ProtoMember(24)] public long Container;
        [ProtoMember(25)] public long Hatch;              // the block the player opens (the container itself, or a belly connector)
        [ProtoMember(26)] public bool Marked;             // the taker came near and the GPS moved to the hatch
    }

    // How a recon type's target comes to be (design 3.2): spawned for the contract, a live NPC picked, or a fixed site.
    public enum ReconMechanic { Spawned, Live, Fixed }

    // The recon contract types (design 3.2). Where: P ports, A airfields, D depots. Pay is the base (GroupPay for several grids) plus 25%
    // per War Level above 1. Friendly: the target is the offering side's own (downed pilot), so the camera is told to allow it.
    public class ReconType
    {
        public readonly string Key, Title;
        public readonly ReconMechanic Mechanic;
        public readonly int Pay, GroupPay;
        public readonly bool Friendly;
        private readonly string where;

        public ReconType(string key, string title, ReconMechanic mechanic, string where, int pay, int groupPay, bool friendly)
        {
            Key = key;
            Title = title;
            Mechanic = mechanic;
            this.where = where;
            Pay = pay;
            GroupPay = groupPay;
            Friendly = friendly;
        }

        public static readonly ReconType[] All =
        {
            new ReconType("Patrol", "Naval patrol", ReconMechanic.Spawned, "P", 150000, 200000, false),
            new ReconType("Buildup", "Force buildup", ReconMechanic.Spawned, "PAD", 150000, 150000, false),
            new ReconType("Installation", "Installation identification", ReconMechanic.Fixed, "AD", 100000, 100000, false),
            new ReconType("Site", "Site reconnaissance", ReconMechanic.Fixed, "PAD", 100000, 100000, false),
            new ReconType("Pilot", "Downed pilot", ReconMechanic.Spawned, "AD", 100000, 100000, true),
            new ReconType("Convoy", "Convoy recon", ReconMechanic.Live, "AD", 100000, 100000, false),
            new ReconType("Defence", "Defensive position", ReconMechanic.Spawned, "D", 100000, 100000, false),
            new ReconType("Asset", "Abandoned asset", ReconMechanic.Spawned, "PD", 75000, 75000, false),
        };

        public static ReconType Find(string key)
        {
            foreach (var t in All)
                if (t.Key == key)
                    return t;
            return null;
        }

        public bool For(RefreshSite site)
        {
            return where.Contains(site.Kind == SiteKind.Port ? "P" : site.Airfield ? "A" : "D");
        }
    }

    // One offered or accepted bounty (Bounties.cs). Numbers share CargoState.LastNumber with cargo, so /contracts take N is unique.
    [ProtoContract]
    public class BountyContract
    {
        [ProtoMember(1)] public int Number;
        [ProtoMember(2)] public string Site = "";         // spawn group of the site that offers it
        [ProtoMember(3)] public string Side = "";         // "Gray" / "Green": who may take it (the target is the other side's)
        [ProtoMember(4)] public string Target = "";       // BountyTarget.Key
        [ProtoMember(5)] public int Pay;
        [ProtoMember(6)] public double OfferedSeconds;
        [ProtoMember(7)] public long Player;              // 0 until accepted
        [ProtoMember(8)] public long GameId;
        [ProtoMember(9)] public List<CargoCopy> Copies = new List<CargoCopy>();
        // Where the target spawns, and the sighting marker within SightingRadius of it.
        [ProtoMember(10)] public double X;
        [ProtoMember(11)] public double Y;
        [ProtoMember(12)] public double Z;
        [ProtoMember(13)] public double SightX;
        [ProtoMember(14)] public double SightY;
        [ProtoMember(15)] public double SightZ;
        [ProtoMember(16)] public double AcceptedSeconds;
        [ProtoMember(17)] public bool Spawned;
        [ProtoMember(18)] public double SpawnedSeconds;
        [ProtoMember(19)] public List<long> Grids = new List<long>();   // the grids spawned for it: only these pay
        [ProtoMember(20)] public int SpawnTries;
        [ProtoMember(21)] public string Place = "";       // nearest named site, for the text
    }

    [ProtoContract]
    public class BountyWait
    {
        [ProtoMember(1)] public long Player;
        [ProtoMember(2)] public double UntilSeconds;
    }

    public enum BountyDomain { Ground, Air, Sea }

    // Bounty targets (production repo design/plan-bounty.md; phase 1: War Levels 1-3, no escorts). Group: SpawnGroups-Bounty.sbc.
    // Pay is about 20% of the hull's player price, at least 250,000 SC (owner 2026-12-09, floor lowered from 500,000 on 2026-12-10; values proposed in the plan). Medium tanks pay
    // the plan's 1.5M less its 25% escort share, as phase 1 sends no escort. Margottini, Le Triomphant and Spica are not sold; they pay
    // as destroyers. Green's WL2 attacker is the Potez 630 and its WL3 bomber the V-156-F: there is no NPC Breguet 693 or MB.210.
    public class BountyTarget
    {
        public readonly string Key, Name, Kind, Side;
        public readonly BountyDomain Domain;
        public readonly int Level, Pay;

        public BountyTarget(string key, string name, string kind, string side, BountyDomain domain, int level, int pay)
        {
            Key = key;
            Name = name;
            Kind = kind;
            Side = side;
            Domain = domain;
            Level = level;
            Pay = pay;
        }

        public string Group { get { return "WW2-Bounty-" + Key; } }

        public static readonly BountyTarget[] All =
        {
            new BountyTarget("AB41", "AB 41", "armored car", "Gray", BountyDomain.Ground, 1, 250000),
            new BountyTarget("Panhard178", "Panhard 178", "armored car", "Green", BountyDomain.Ground, 1, 250000),
            new BountyTarget("L6_40", "L6/40", "light tank", "Gray", BountyDomain.Ground, 2, 280000),
            new BountyTarget("R35", "R35", "light tank", "Green", BountyDomain.Ground, 2, 420000),
            new BountyTarget("M13_40", "M13/40", "medium tank", "Gray", BountyDomain.Ground, 3, 1200000),
            new BountyTarget("Somua_S35", "Somua S35", "medium tank", "Green", BountyDomain.Ground, 3, 1200000),
            new BountyTarget("Re2000", "Re.2000", "fighter", "Gray", BountyDomain.Air, 1, 250000),
            new BountyTarget("MS406", "MS.406", "fighter", "Green", BountyDomain.Air, 1, 250000),
            new BountyTarget("Ba65", "Ba.65", "attack plane", "Gray", BountyDomain.Air, 2, 280000),
            new BountyTarget("Potez630", "Potez 630", "attack plane", "Green", BountyDomain.Air, 2, 280000),
            new BountyTarget("SM79Bomber", "SM.79", "bomber", "Gray", BountyDomain.Air, 3, 1000000),
            new BountyTarget("V-156-F_Bomber", "V-156-F", "bomber", "Green", BountyDomain.Air, 3, 1000000),
            new BountyTarget("Gabbiano", "Gabbiano", "corvette", "Gray", BountyDomain.Sea, 1, 2000000),
            new BountyTarget("La_Malouine", "La Malouine", "corvette", "Green", BountyDomain.Sea, 1, 2000000),
            new BountyTarget("Francesco_Crispi", "Francesco Crispi", "destroyer", "Gray", BountyDomain.Sea, 2, 9000000),
            new BountyTarget("Spica", "Spica", "destroyer", "Gray", BountyDomain.Sea, 2, 9000000),
            new BountyTarget("Bougainville", "Bougainville", "destroyer", "Green", BountyDomain.Sea, 2, 9000000),
            new BountyTarget("Comandante_Margottini", "Comandante Margottini", "destroyer", "Gray", BountyDomain.Sea, 3, 9000000),
            new BountyTarget("Le_Triomphant", "Le Triomphant", "destroyer", "Green", BountyDomain.Sea, 3, 9000000),
        };

        public static BountyTarget Find(string key)
        {
            foreach (var t in All)
                if (t.Key == key)
                    return t;
            return null;
        }
    }

    // A site that had a contract taken waits before it offers another.
    [ProtoContract]
    public class CargoWait
    {
        [ProtoMember(1)] public string Site = "";
        [ProtoMember(2)] public double UntilSeconds;
    }

    // What contracts can ask for. Value: base price per unit (per kg for ingots), from the store price list (production repo
    // reference/WitM_Grid_Cost_Helper.md Part 1; port ingot prices). Vehicle ammo leaves out its magnesium, which has no price.
    // WitM ammo: iron 1 + nickel 23 + silicon 11 per ingot kg of its recipe (Ammo_WitM*.sbc). Loads count litres, so volume changes need no edit here.
    // Items of a mod that isn't loaded are skipped. Where: P ports, A airfields, D depots.
    // Cobalt and the precious metals are left out: a port load would pay over 100M (owner). Reactor, gravity, thruster, military, advanced
    // military and industrial components are left out (owner). Steel plates and construction components are too heavy to fly.
    public class CargoGoods
    {
        public readonly string Id, Name;
        public readonly int Value;
        private readonly string where;

        public CargoGoods(string id, string name, int value, string where)
        {
            Id = id;
            Name = name;
            Value = value;
            this.where = where;
        }

        public static readonly CargoGoods[] All =
        {
            new CargoGoods("Ingot/Iron", "iron ingots", 1, "P"),
            new CargoGoods("Ingot/Silicon", "silicon wafers", 11, "P"),
            new CargoGoods("Ingot/Nickel", "nickel ingots", 23, "P"),
            new CargoGoods("Component/SteelPlate", "steel plates", 21, "PD"),
            new CargoGoods("Component/Construction", "construction components", 8, "D"),
            new CargoGoods("Component/MetalGrid", "metal grids", 496, "AD"),
            new CargoGoods("Component/InteriorPlate", "interior plates", 3, "AD"),
            new CargoGoods("Component/Girder", "girders", 6, "AD"),
            new CargoGoods("Component/SmallTube", "small steel tubes", 5, "AD"),
            new CargoGoods("Component/LargeTube", "large steel tubes", 30, "AD"),
            new CargoGoods("Component/Motor", "motors", 135, "AD"),
            new CargoGoods("Component/Display", "displays", 56, "AD"),
            new CargoGoods("Component/BulletproofGlass", "bulletproof glass", 165, "AD"),
            new CargoGoods("Component/Computer", "computers", 3, "AD"),
            new CargoGoods("Component/PowerCell", "power cells", 67, "AD"),
            new CargoGoods("Component/RadioCommunication", "radio components", 19, "AD"),
            new CargoGoods("Component/Detector", "detector components", 350, "AD"),
            new CargoGoods("Component/Medical", "medical components", 8170, "AD"),
            new CargoGoods("Component/Superconductor", "superconductors", 3340, "AD"),
            new CargoGoods("PhysicalGunObject/WitM_LeeEnfieldSMLE", "Lee-Enfield rifles", 100, "AD"),
            new CargoGoods("PhysicalGunObject/WitM_CarcanoM38", "Carcano rifles", 100, "AD"),
            new CargoGoods("PhysicalGunObject/WitM_BoysAT", "Boys AT rifles", 400, "AD"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_HMG", "heavy MG belts", 27, "AD"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_20mm", "20 mm belts", 42, "AD"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_Bomb", "250 lb bombs", 40, "A"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_Rocket", "127 mm rockets", 27, "A"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_Bomb500", "500 lb bombs", 80, "A"),
            new CargoGoods("AmmoMagazine/WitM_Ammo_Bomb1000", "1,000 lb bombs", 160, "A"),
        };

        public static CargoGoods Find(string id)
        {
            foreach (var g in All)
                if (g.Id == id)
                    return g;
            return null;
        }

        public bool For(RefreshSite site)
        {
            return where.Contains(site.Kind == SiteKind.Port ? "P" : site.Airfield ? "A" : "D");
        }

        public MyDefinitionId ItemId
        {
            get
            {
                MyDefinitionId id;
                MyDefinitionId.TryParse("MyObjectBuilder_" + Id, out id);
                return id;
            }
        }

        // Litres per unit; 0 when the item doesn't exist in this world.
        public double Litres
        {
            get
            {
                MyPhysicalItemDefinition def;
                return MyDefinitionManager.Static.TryGetPhysicalItemDefinition(ItemId, out def) ? def.Volume * 1000.0 : 0;
            }
        }

        // "12,000 kg of iron ingots" / "333 metal grids"
        public static string Describe(CargoContract c)
        {
            var g = Find(c.Item);
            return c.Amount.ToString("N0") + (c.Item.StartsWith("Ingot/", StringComparison.Ordinal) ? " kg of " : " ") + (g != null ? g.Name : c.Item);
        }

        public static string SiteName(string group)
        {
            var site = RefreshSites.Find(group);
            if (site == null)
                return "a closed site";
            return site.Kind == SiteKind.Port ? "the Port of " + site.Name : site.Name + (site.Airfield ? " Airfield" : " Depot");
        }
    }
}
