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
            new CargoGoods("PhysicalGunObject/BoltAction", "SMLE rifles", 100, "AD"),
            new CargoGoods("PhysicalGunObject/WitM_CarcanoM38", "Carcano rifles", 100, "AD"),
            new CargoGoods("AmmoMagazine/CAP_50CalMag", ".50 cal ammo boxes", 43, "AD"),
            new CargoGoods("AmmoMagazine/20mmHEMag", "20 mm belts", 56, "AD"),
            new CargoGoods("AmmoMagazine/CAP_Bomb250Mag", "250 lb bombs", 40, "A"),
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
