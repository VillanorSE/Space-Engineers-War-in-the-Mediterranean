using System;
using System.Collections.Generic;
using System.Text;
using Jakaria.API;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.VehicleDeeds
{
    enum LaunchKind { Ground, Plane, SmallShip, BigShip }

    class Vehicle
    {
        public readonly string Item, Name, Prefab;
        public readonly LaunchKind Kind;
        public readonly Vector3D Forward, Up, Min, Max;   // in the biggest grid's own frame, metres
        public readonly double Waterline;                 // NaN = not a hull (floats and wheels sit on the surface)

        public Vehicle(string item, string name, string prefab, LaunchKind kind, Vector3D forward, Vector3D up, Vector3D min, Vector3D max, double waterline)
        {
            Item = item; Name = name; Prefab = prefab; Kind = kind;
            Forward = forward; Up = up; Min = min; Max = max; Waterline = waterline;
        }
    }

    class Spot
    {
        public readonly LaunchKind Kind;
        public readonly string Place;
        public readonly Vector3D Position, Heading;

        public Spot(LaunchKind kind, string place, Vector3D position, Vector3D heading)
        {
            Kind = kind; Place = place; Position = position; Heading = heading;
        }
    }

    // Vehicle deeds (GAMEPLAY_DECISION, owner 2026-12-02): an item exchanged with the chat command /launch for a vehicle
    // at one of the holder's own side's installations. Ships appear afloat at fixed points off the port, planes at the
    // start of the airfield's runway, ground vehicles on flat ground near the player. The server does all of it; the deed
    // is taken only once the vehicle exists, so a refused or failed launch costs nothing.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class VehicleDeedSession : MySessionComponentBase
    {
        const ushort NetChannel = 47264;             // 47263 is Flight Assist
        const string Command = "/launch";
        const double StoreRange = 150;               // the player must stand this close to the installation's vehicle store
        const double SpotRange = 3000;               // a launch point belongs to an installation this close
        const double Lift = 0.4;                     // wheels start this far above the ground
        const int SpawnTimeoutFrames = 3600;
        static readonly HashSet<string> SideTags = new HashSet<string> { "GRAY", "GREEN", "TRADER" };   // not UNOWNED

        bool isServer, chatHooked, netHooked;
        bool spawning;
        int spawnFrame;

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer.IsServer;
            if (isServer)
            {
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
                netHooked = true;
            }
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
        }

        protected override void UnloadData()
        {
            if (netHooked) MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked) MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
        }

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            if (text == null) return;
            text = text.Trim();
            if (!text.Equals(Command, StringComparison.OrdinalIgnoreCase) && !text.StartsWith(Command + " ", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            string wanted = text.Substring(Command.Length).Trim();
            if (isServer) Run(sender, wanted);
            else MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes(wanted));
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            if (fromServer || data == null || data.Length > 200) return;
            Run(sender, Encoding.UTF8.GetString(data));
        }

        void Run(ulong steamId, string wanted)
        {
            IMyPlayer player = null;
            try
            {
                player = FindPlayer(steamId);
                if (player == null) return;
                string reply = Launch(player, wanted);
                if (reply != null) Say(player.IdentityId, reply);
            }
            catch (Exception e)
            {
                Log("launch: " + e);
                if (player != null) Say(player.IdentityId, "Something went wrong. Your deed is kept.");
            }
        }

        static IMyPlayer FindPlayer(ulong steamId)
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId && !p.IsBot);
            return players.Count > 0 ? players[0] : null;
        }

        // Returns the line to show the player, or null when the launch is under way.
        string Launch(IMyPlayer player, string wanted)
        {
            var character = player.Character;
            if (character == null || character.IsDead) return "You need to be alive to launch a vehicle.";

            string problem;
            var vehicle = PickDeed(character, wanted, out problem);
            if (vehicle == null) return problem;

            if (spawning && MyAPIGateway.Session.GameplayFrameCounter - spawnFrame < SpawnTimeoutFrames)
                return "Another vehicle is being launched. Try again in a moment.";
            if (MyDefinitionManager.Static.GetPrefabDefinition(vehicle.Prefab) == null)
            {
                Log("prefab missing: " + vehicle.Prefab);
                return "The " + vehicle.Name + " isn't available on this server. Your deed is kept.";
            }

            var position = character.GetPosition();
            var store = FindStore(player.IdentityId, position, vehicle.Kind, out problem);
            if (store == null) return problem;

            var planet = MyGamePruningStructure.GetClosestPlanet(position);
            if (planet == null) return "You need to be on the planet.";
            MatrixD matrix;
            problem = vehicle.Kind == LaunchKind.Ground
                ? FindGround(vehicle, position, planet, out matrix)
                : FindSpot(vehicle, store, planet, out matrix);
            if (problem != null) return problem;

            Spawn(player, vehicle, matrix);
            return null;
        }

        // ---- The deed ----

        static Vehicle PickDeed(IMyCharacter character, string wanted, out string problem)
        {
            problem = null;
            var held = new List<Vehicle>();
            foreach (var v in DeedTables.Vehicles)
                if (HeldDeed(character, v) != null) held.Add(v);
            if (held.Count == 0)
            {
                problem = "You aren't carrying a deed. Ports sell ship deeds, and plane factories sell some plane deeds.";
                return null;
            }
            if (wanted.Length == 0)
            {
                if (held.Count == 1) return held[0];
                problem = "You carry several deeds: " + Names(held) + ". Type /launch and the name.";
                return null;
            }
            string key = Key(wanted);
            var matches = new List<Vehicle>();
            foreach (var v in held)
            {
                if (Key(v.Name) == key) return v;
                if (key.Length > 0 && Key(v.Name).Contains(key)) matches.Add(v);
            }
            if (matches.Count == 1) return matches[0];
            problem = matches.Count == 0
                ? "You aren't carrying a deed for \"" + wanted + "\". You have: " + Names(held) + "."
                : "Which one: " + Names(matches) + "?";
            return null;
        }

        static string Key(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        static string Names(List<Vehicle> list)
        {
            var sb = new StringBuilder();
            foreach (var v in list)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(v.Name);
            }
            return sb.ToString();
        }

        // The deed the player carries for this vehicle, or null. Aircraft deeds are ammo, for the carrier elevator (WitM-Block-Weapons);
        // the others are components, and so are aircraft deeds bought before that change. An old one is used up first: the elevator can't take it.
        static MyDefinitionId? HeldDeed(IMyCharacter character, Vehicle v)
        {
            var inventory = character.GetInventory();
            if (inventory == null) return null;
            var component = new MyDefinitionId(typeof(MyObjectBuilder_Component), v.Item.Replace("WitM_Ammo_", "WitM_Deed_"));
            if (inventory.GetItemAmount(component) >= 1) return component;
            var ammo = new MyDefinitionId(typeof(MyObjectBuilder_AmmoMagazine), v.Item);
            if (inventory.GetItemAmount(ammo) >= 1) return ammo;
            return null;
        }

        // ---- The installation ----

        static bool SellsKind(string storeName, LaunchKind kind)
        {
            bool port = storeName.StartsWith("Store-Port-Vehicles");
            if (kind == LaunchKind.Plane) return storeName.StartsWith("Store-Airport-Vehicles");
            if (kind == LaunchKind.Ground) return port || storeName.StartsWith("Store-Depot-Vehicles") || storeName.StartsWith("Store-FactoryVehicle");
            return port;
        }

        static string Places(LaunchKind kind)
        {
            if (kind == LaunchKind.Plane) return "airfields";
            return kind == LaunchKind.Ground ? "ports, depots, or vehicle factories" : "ports";
        }

        static IMyStoreBlock FindStore(long identity, Vector3D position, LaunchKind kind, out string problem)
        {
            problem = null;
            bool otherSide = false;
            var sphere = new BoundingSphereD(position, StoreRange);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || grid.Physics == null) continue;
                var slims = new List<IMySlimBlock>();
                grid.GetBlocks(slims, s => s.FatBlock is IMyStoreBlock);
                foreach (var s in slims)
                {
                    var store = (IMyStoreBlock)s.FatBlock;
                    if (store.CustomName == null || !SellsKind(store.CustomName, kind)) continue;
                    if (Vector3D.Distance(store.GetPosition(), position) > StoreRange) continue;
                    // NPC-owned only: a player can't make an installation by naming a store block
                    var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(store.OwnerId);
                    if (faction == null || !SideTags.Contains(faction.Tag) || MyAPIGateway.Players.TryGetSteamId(store.OwnerId) != 0) { otherSide = true; continue; }
                    var relation = store.GetUserRelationToOwner(identity);
                    if (relation == MyRelationsBetweenPlayerAndBlock.Friends || relation == MyRelationsBetweenPlayerAndBlock.FactionShare) return store;
                    if (faction.Tag == "TRADER" && relation != MyRelationsBetweenPlayerAndBlock.Enemies) return store;   // Valencia is open to all
                    otherSide = true;
                }
            }
            problem = otherSide
                ? "This installation isn't held by your side. Your deed is kept."
                : "Stand near the vehicle store at one of your side's " + Places(kind) + " to launch this. Your deed is kept.";
            return null;
        }

        // ---- Where it appears ----

        // The biggest grid's world matrix that turns the vehicle to face `heading` and puts its point `local` at `world`.
        static MatrixD Place(Vehicle v, Vector3D heading, Vector3D up, Vector3D local, Vector3D world)
        {
            heading = Vector3D.Normalize(Vector3D.Reject(heading, up));
            var own = MatrixD.CreateWorld(Vector3D.Zero, v.Forward, v.Up);
            var m = MatrixD.Transpose(own) * MatrixD.CreateWorld(Vector3D.Zero, heading, up);
            m.Translation = world - Vector3D.TransformNormal(local, m);
            return m;
        }

        // Middle of the vehicle seen from above, at height `h` along its own up.
        static Vector3D Middle(Vehicle v, double h)
        {
            var c = (v.Min + v.Max) * 0.5;
            return c + v.Up * (h - c.Dot(v.Up));
        }

        static double Bottom(Vehicle v)
        {
            return Math.Min(v.Min.Dot(v.Up), v.Max.Dot(v.Up));
        }

        static double Size(Vehicle v, Vector3D axis)
        {
            return Math.Abs((v.Max - v.Min).Dot(axis));
        }

        static string FindSpot(Vehicle v, IMyStoreBlock store, MyPlanet planet, out MatrixD matrix)
        {
            matrix = MatrixD.Identity;
            bool any = false;
            foreach (var spot in DeedTables.Spots)
            {
                if (spot.Kind != v.Kind || Vector3D.Distance(spot.Position, store.GetPosition()) > SpotRange) continue;
                any = true;
                var up = Vector3D.Normalize(spot.Position - planet.PositionComp.GetPosition());
                var surface = spot.Position;
                if (v.Kind == LaunchKind.Plane)
                {
                    matrix = Place(v, spot.Heading, up, Middle(v, Bottom(v)), surface + up * Lift);
                    if (Clear(v, matrix, store.CubeGrid, 0)) return null;
                    continue;
                }
                if (WaterModAPI.Registered) surface = WaterModAPI.GetClosestSurfacePoint(surface, planet);
                double keel = Bottom(v);
                double level = double.IsNaN(v.Waterline) ? keel : v.Waterline;
                matrix = Place(v, spot.Heading, up, Middle(v, level), surface);
                if (DeepEnough(v, matrix, planet, up, keel) && Clear(v, matrix, null, 3)) return null;
            }
            if (!any) return "The " + v.Name + " can't be launched here: the water is too shallow. Your deed is kept.";
            return v.Kind == LaunchKind.Plane
                ? "The start of the runway is blocked. Clear it and try again. Your deed is kept."
                : "The launch points off this port are blocked. Move the ships there and try again. Your deed is kept.";
        }

        static bool DeepEnough(Vehicle v, MatrixD matrix, MyPlanet planet, Vector3D up, double keel)
        {
            double half = Size(v, v.Forward) * 0.5;
            for (int i = -2; i <= 2; i++)
            {
                var p = Vector3D.Transform(Middle(v, keel) + v.Forward * (half * i * 0.5), matrix);
                var bed = planet.GetClosestSurfacePointGlobal(ref p);
                if ((p - bed).Dot(up) < 0.5) return false;
            }
            return true;
        }

        static string FindGround(Vehicle v, Vector3D from, MyPlanet planet, out MatrixD matrix)
        {
            matrix = MatrixD.Identity;
            var centre = planet.PositionComp.GetPosition();
            var up = Vector3D.Normalize(from - centre);
            var east = Vector3D.CalculatePerpendicularVector(up);
            var north = Vector3D.Cross(up, east);
            double length = Size(v, v.Forward) * 0.5 + 1, width = Size(v, Vector3D.Cross(v.Forward, v.Up)) * 0.5 + 1;
            for (double r = length + 6; r <= 200; r += 8)
            {
                int steps = Math.Max(8, (int)(r / 3));
                for (int i = 0; i < steps; i++)
                {
                    double a = MathHelper.TwoPi * i / steps;
                    var heading = east * Math.Cos(a) + north * Math.Sin(a);      // faces away from the player
                    var q = from + heading * r;
                    var ground = planet.GetClosestSurfacePointGlobal(ref q);
                    if (Math.Abs((ground - from).Dot(up)) > 12) continue;
                    if (WaterModAPI.Registered && WaterModAPI.IsUnderwater(ground + up * 0.5, planet)) continue;
                    var side = Vector3D.Cross(heading, up);
                    double high = 0, low = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        var corner = ground + heading * (k < 2 ? length : -length) + side * (k % 2 == 0 ? width : -width);
                        double h = (planet.GetClosestSurfacePointGlobal(ref corner) - ground).Dot(up);
                        high = Math.Max(high, h);
                        low = Math.Min(low, h);
                    }
                    if (high - low > length * 0.2) continue;                     // about 6 degrees
                    matrix = Place(v, heading, up, Middle(v, Bottom(v)), ground + up * (high + Lift));
                    if (Clear(v, matrix, null, 1) && !Trees(ground + up * (high + 1.5), heading * length, side * width)) return null;
                }
            }
            return "No flat, free ground nearby. Move a little and try again. Your deed is kept.";
        }

        static bool Trees(Vector3D middle, Vector3D along, Vector3D across)
        {
            IHitInfo hit;
            for (int i = -1; i <= 1; i++)
                if (MyAPIGateway.Physics.CastRay(middle + across * i - along, middle + across * i + along, out hit)
                    || MyAPIGateway.Physics.CastRay(middle + along * i - across, middle + along * i + across, out hit)) return true;
            return false;
        }

        // No character and no block of any other grid inside the vehicle's box (grown by `margin`).
        static bool Clear(Vehicle v, MatrixD matrix, IMyCubeGrid ignore, double margin)
        {
            var half = (v.Max - v.Min) * 0.5 + margin;
            var middle = (v.Max + v.Min) * 0.5;
            var sphere = new BoundingSphereD(Vector3D.Transform(middle, matrix), half.Length());
            var inverse = MatrixD.Invert(matrix);
            foreach (var e in MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere))
            {
                if (e is IMyCharacter && Inside(Vector3D.Transform(e.GetPosition(), inverse) - middle, half + 1)) return false;
                var grid = e as IMyCubeGrid;
                if (grid == null || grid == ignore || grid.Physics == null) continue;
                bool hit = false;
                grid.GetBlocks(null, s =>
                {
                    if (hit) return false;
                    var centre = Vector3D.Transform((Vector3D)(s.Min + s.Max) * 0.5 * grid.GridSize, grid.WorldMatrix);
                    double radius = (s.Max - s.Min + Vector3I.One).AbsMax() * grid.GridSize * 0.5;
                    hit = Inside(Vector3D.Transform(centre, inverse) - middle, half + radius);
                    return false;
                });
                if (hit) return false;
            }
            return true;
        }

        static bool Inside(Vector3D p, Vector3D half)
        {
            return Math.Abs(p.X) < half.X && Math.Abs(p.Y) < half.Y && Math.Abs(p.Z) < half.Z;
        }

        // ---- The vehicle ----

        void Spawn(IMyPlayer player, Vehicle v, MatrixD matrix)
        {
            spawning = true;
            spawnFrame = MyAPIGateway.Session.GameplayFrameCounter;
            long owner = player.IdentityId;
            ulong steamId = player.SteamUserId;
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.PrefabManager.SpawnPrefab(grids, v.Prefab, matrix.Translation, matrix.Forward, matrix.Up, Vector3.Zero, Vector3.Zero, null,
                SpawningOptions.UseOnlyWorldMatrix | SpawningOptions.SetAuthorship, owner, true, () =>
                {
                    spawning = false;
                    try
                    {
                        Finish(owner, steamId, v, matrix, grids);
                    }
                    catch (Exception e)
                    {
                        Log("finish: " + e);
                    }
                });
        }

        static void Finish(long owner, ulong steamId, Vehicle v, MatrixD matrix, List<IMyCubeGrid> grids)
        {
            if (grids.Count == 0)
            {
                Log(v.Prefab + " did not spawn for " + owner);
                Say(owner, "The " + v.Name + " could not be launched. Your deed is kept.");
                return;
            }
            // Take the deed now; if it was dropped or handed over in the meantime, the vehicle goes instead.
            var player = FindPlayer(steamId);
            var character = player != null ? player.Character : null;
            var deed = character != null ? HeldDeed(character, v) : null;
            if (deed == null)
            {
                foreach (var g in grids) g.Close();
                Log(v.Prefab + " removed again: " + owner + " no longer holds the deed");
                Say(owner, "You no longer have the deed, so the " + v.Name + " was not launched.");
                return;
            }
            character.GetInventory().RemoveItemsOfType(1, deed.Value);
            var at = Vector3D.Transform((v.Min + v.Max) * 0.5, matrix);
            MyAPIGateway.Session.GPS.AddGps(owner, MyAPIGateway.Session.GPS.Create(v.Name, "Launched from a deed", at, true));
            Say(owner, "The " + v.Name + " is ready. It is marked on your GPS.");
            Log(v.Prefab + " launched for " + owner + " at " + at);
        }

        static void Say(long identity, string text)
        {
            MyVisualScriptLogicProvider.SendChatMessage(text, "Deeds", identity, "White");
        }

        static void Log(string text)
        {
            MyLog.Default.WriteLine("[WitM Deeds] " + text);
        }
    }
}
