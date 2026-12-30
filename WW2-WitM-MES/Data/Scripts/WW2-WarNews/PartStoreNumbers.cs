namespace WW2WitM.Supply
{
    // ALL NUMBERS for the Industrial, Military and Advanced Military Components sold in stores (PartStores.cs does the work).
    // A change here needs a world reload, nothing else.
    public static class PartStoreNumbers
    {
        // Each store restocks on its own clock: a new random wait between these two after every restock.
        public const double RestockMinMinutes = 15;
        public const double RestockMaxMinutes = 30;

        // Price: worth of the recipe x 1.5, rounded like vehicles. Written by se-mod-production tools/grids/prices.py --apply.
        // The same at every site and supply level; only the stock follows supply.
        public static readonly Part[] Parts =
        {
            new Part("PrototechMachinery", 275000),   // Industrial Components
            new Part("PrototechFrame", 550000),       // Military Components
            new Part("PrototechCircuitry", 3175000),  // Advanced Military Components
        };

        // Stock after a restock, by the site's supply. A site without supply always uses Normal.
        //                                                         Industrial, Military, Advanced
        public static readonly Shelf HomePort = new Shelf(    // La Spezia, Toulon
            new[] { 6, 6, 2 },    // Low
            new[] { 12, 12, 4 },  // Normal
            new[] { 18, 18, 6 }); // Full
        public static readonly Shelf Port = new Shelf(        // Civitavecchia, Tripoli, Oran, Alexandria
            new[] { 6, 4, 0 },
            new[] { 12, 8, 2 },
            new[] { 18, 12, 4 });
        public static readonly Shelf Airfield = new Shelf(
            new[] { 4, 2, 0 },
            new[] { 8, 4, 0 },
            new[] { 12, 6, 0 });
        public static readonly Shelf Depot = new Shelf(
            new[] { 4, 2, 0 },
            new[] { 8, 4, 0 },
            new[] { 12, 6, 0 });
        public static readonly Shelf Manufactory = new Shelf(new[] { 16, 8, 0 });
        public static readonly Shelf Factory = new Shelf(new[] { 8, 4, 0 }); // plane and ground factories, the large hangar
        public static readonly Shelf Valencia = new Shelf(new[] { 8, 4, 0 });

        public class Part
        {
            public readonly string Subtype;
            public readonly int Price;

            public Part(string subtype, int price)
            {
                Subtype = subtype;
                Price = price;
            }
        }

        public class Shelf
        {
            private readonly int[] low, normal, full;

            public Shelf(int[] low, int[] normal, int[] full)
            {
                this.low = low;
                this.normal = normal;
                this.full = full;
            }

            public Shelf(int[] always) : this(always, always, always)
            {
            }

            public int[] Stock(int band)
            {
                return band == SupplySites.Low ? low : band == SupplySites.Full ? full : normal;
            }
        }
    }
}
