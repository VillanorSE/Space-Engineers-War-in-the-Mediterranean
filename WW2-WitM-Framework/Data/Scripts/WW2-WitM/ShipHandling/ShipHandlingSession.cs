using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Jakaria.API;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.ShipHandling
{
    // Ships go where the bow points (D-108): large grids floating with water propellers or a naval core get
    // 1. a keel: extra water drag against sideways speed only, from the hull's underwater side area and the mass;
    // 2. a slip limit: when the bow is near SlipDeg off the travel path, further turning away from it is held back.
    // Turn rates below that stay the ship's own (gyros, rudders, mass, length). Small grids are never touched.
    // The server simulates; the pilot's client applies the same to the ship it controls (prediction).
    // Only an admin can turn it off or tune it (/keel).
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class ShipHandlingSession : MySessionComponentBase
    {
        const ushort NetChannel = 47266;
        const byte PacketHello = 1, PacketCommand = 2, PacketReply = 3, PacketConfig = 4;
        const string ConfigVariable = "WitM-ShipHandling";
        const string NavalCorePrefix = "WW2-Core-Naval-";

        const double Dt = 1.0 / 60.0;
        const int CheckTicks = 30;
        const double KeelCoefficient = 1400;   // N per (m/s sideways) per m2 of underwater side area, at grip 1
        const double MinTau = 0.2, MaxTau = 6; // seconds for the keel to take out about 63 % of the sideways speed
        const double FadeLow = 2, FadeHigh = 5; // m/s: nothing below (docking with side propellers), full above
        const double SlipGain = 2;             // how firmly the slip limit holds, 1/s

        double grip = 1, slipDeg = 15, maxAccel = 10;
        bool off;

        class Ship
        {
            public IMyCubeGrid Grid;
            public bool Dirty = true;
            public bool HasProps, HasCore;
            public Vector3D Forward;            // grid-local unit axis towards the bow
            public bool Active;                 // floating, main grid of its group, not tied to a static grid
            public Vector3D Up;
            public double Length, Draught, Tau;
            public double Slip;                 // degrees, last tick
            public readonly List<IMyCubeGrid> Group = new List<IMyCubeGrid>();
            public int Phase;
        }

        readonly Dictionary<long, Ship> ships = new Dictionary<long, Ship>();
        readonly List<Ship> work = new List<Ship>();
        readonly List<IMySlimBlock> slims = new List<IMySlimBlock>();
        readonly List<IMyCubeGrid> linked = new List<IMyCubeGrid>();
        readonly List<IMyPlayer> players = new List<IMyPlayer>();
        bool isServer, chatHooked, loaded;
        int tick, phase, errors;

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
        }

        public override void BeforeStart()
        {
            MyAPIGateway.Entities.GetEntities(null, e => { Track(e); return false; });
            MyAPIGateway.Entities.OnEntityAdd += Track;
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked) MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            MyAPIGateway.Entities.OnEntityAdd -= Track;
            ships.Clear();
        }

        void Track(IMyEntity e)
        {
            var grid = e as IMyCubeGrid;
            if (grid == null || grid.GridSizeEnum != MyCubeSize.Large || ships.ContainsKey(grid.EntityId)) return;
            var ship = new Ship { Grid = grid, Phase = phase++ % CheckTicks };
            ships[grid.EntityId] = ship;
            grid.OnBlockAdded += b => { if (b.FatBlock != null) ship.Dirty = true; };
            grid.OnBlockRemoved += b => { if (b.FatBlock != null) ship.Dirty = true; };
            grid.OnClose += g => ships.Remove(g.EntityId);
        }

        public override void UpdateBeforeSimulation()
        {
            tick++;
            if (!loaded)
            {
                loaded = true;
                if (isServer) LoadConfig();
                else MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { PacketHello });
            }
            if (off) return;

            if (isServer)
            {
                work.Clear();
                work.AddRange(ships.Values);
                foreach (var ship in work) Run(ship);
            }
            else
            {
                var ship = ControlledBy(MyAPIGateway.Session.Player);
                if (ship != null) Run(ship);
            }
        }

        Ship ControlledBy(IMyPlayer player)
        {
            if (player == null || player.Controller == null) return null;
            var controller = player.Controller.ControlledEntity as IMyShipController;
            if (controller == null || controller.CubeGrid == null) return null;
            Ship ship;
            return ships.TryGetValue(controller.CubeGrid.EntityId, out ship) ? ship : null;
        }

        void Run(Ship ship)
        {
            try
            {
                var grid = ship.Grid;
                if (grid.Closed || grid.MarkedForClose || grid.Physics == null || grid.IsStatic) { ship.Active = false; return; }
                bool due = (tick + ship.Phase) % CheckTicks == 0;
                if (due && ship.Dirty) Rebuild(ship);
                if (!ship.HasProps && !ship.HasCore) return;
                // At rest nothing needs checking or pushing.
                if (grid.Physics.LinearVelocity.LengthSquared() < FadeLow * FadeLow) { ship.Slip = 0; return; }
                if (due || (!isServer && !ship.Active && tick % CheckTicks == 0))
                {
                    if (ship.Dirty) Rebuild(ship);
                    Check(ship);
                }
                if (ship.Active) Steer(ship);
            }
            catch (Exception e)
            {
                ship.Active = false;
                if (++errors <= 5) Log("update: " + e);
            }
        }

        static bool IsWaterPropeller(string subtype)
        {
            return subtype.StartsWith("BoatProp", StringComparison.Ordinal)
                || (subtype.StartsWith("TT", StringComparison.Ordinal) && subtype.IndexOf("prop", StringComparison.Ordinal) >= 0);
        }

        // Which way is the bow: against the wash of the water propellers (side and reverse props are outweighed),
        // else the helm's forward.
        void Rebuild(Ship ship)
        {
            ship.Dirty = false;
            ship.HasProps = ship.HasCore = false;
            var sum = Vector3D.Zero;
            IMyShipController helm = null;
            slims.Clear();
            ship.Grid.GetBlocks(slims, s => s.FatBlock != null);
            foreach (var s in slims)
            {
                var fb = s.FatBlock;
                string subtype = fb.BlockDefinition.SubtypeId;
                var thrust = fb as IMyThrust;
                if (thrust != null && IsWaterPropeller(subtype))
                {
                    ship.HasProps = true;
                    // A thruster's forward is its wash.
                    sum -= (Vector3D)(Vector3)Base6Directions.GetIntVector(thrust.Orientation.Forward) * thrust.MaxThrust;
                    continue;
                }
                if (subtype.StartsWith(NavalCorePrefix, StringComparison.Ordinal)) ship.HasCore = true;
                var c = fb as IMyShipController;
                if (c != null && c.CanControlShip && (helm == null || c.IsMainCockpit)) helm = c;
            }
            slims.Clear();

            var a = new Vector3D(Math.Abs(sum.X), Math.Abs(sum.Y), Math.Abs(sum.Z));
            if (a.X + a.Y + a.Z > 1)
                ship.Forward = a.X >= a.Y && a.X >= a.Z ? new Vector3D(Math.Sign(sum.X), 0, 0)
                    : a.Y >= a.Z ? new Vector3D(0, Math.Sign(sum.Y), 0) : new Vector3D(0, 0, Math.Sign(sum.Z));
            else if (helm != null)
                ship.Forward = (Vector3D)(Vector3)Base6Directions.GetIntVector(helm.Orientation.Forward);
            else
                ship.HasProps = ship.HasCore = false;
        }

        // Twice a second: is it a floating ship, how deep does it sit, and how quickly can its keel grip.
        void Check(Ship ship)
        {
            ship.Active = false;
            var grid = ship.Grid;
            if (!WaterModAPI.Registered || (!ship.HasProps && !ship.HasCore)) return;

            // Pistons and rotors move with the hull: only the biggest grid of such a group is handled, for all of it.
            linked.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, linked);
            foreach (var g in linked)
                if (g.IsStatic) return; // docked to a station or pier
            linked.Clear();
            ship.Group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, ship.Group);
            if (ship.Group.Count == 0) ship.Group.Add(grid);
            double mass = 0;
            var size = grid.Max - grid.Min;
            long volume = (size.X + 1L) * (size.Y + 1L) * (size.Z + 1L);
            foreach (var g in ship.Group)
            {
                if (g.Physics != null) mass += g.Physics.Mass;
                if (g == grid || g.GridSizeEnum != MyCubeSize.Large) continue;
                var other = g.Max - g.Min;
                long v = (other.X + 1L) * (other.Y + 1L) * (other.Z + 1L);
                if (v > volume || (v == volume && g.EntityId < grid.EntityId)) return;
            }
            if (mass <= 0) return;

            var com = grid.Physics.CenterOfMassWorld;
            float interference;
            Vector3D gravity = MyAPIGateway.Physics.CalculateNaturalGravityAt(com, out interference);
            if (gravity.LengthSquared() < 0.1) return;
            var up = -Vector3D.Normalize(gravity);

            // The lowest point of the hull under the centre of mass, and the water above it.
            var box = grid.LocalAABB;
            MatrixD m = grid.WorldMatrix;
            var center = Vector3D.Transform((Vector3D)box.Center, m);
            var half = (Vector3D)box.HalfExtents;
            double reach = Math.Abs(Vector3D.Dot(m.Right, up)) * half.X + Math.Abs(Vector3D.Dot(m.Up, up)) * half.Y
                + Math.Abs(Vector3D.Dot(m.Backward, up)) * half.Z;
            var bottom = com - up * (Vector3D.Dot(com - center, up) + reach);
            if (!WaterModAPI.IsUnderwater(bottom)) return;
            double draught = Vector3D.Dot(WaterModAPI.GetClosestSurfacePoint(bottom) - bottom, up);
            draught = MathHelper.Clamp(draught, 0.5, 2 * reach);

            var f = ship.Forward;
            ship.Length = (Math.Abs(f.X) * (size.X + 1) + Math.Abs(f.Y) * (size.Y + 1) + Math.Abs(f.Z) * (size.Z + 1)) * grid.GridSize;
            // Waves move the surface by about a metre: follow it gently.
            ship.Draught = ship.Draught > 0 ? ship.Draught + (draught - ship.Draught) * 0.3 : draught;
            ship.Tau = MathHelper.Clamp(mass / (KeelCoefficient * grip * ship.Length * ship.Draught), MinTau, MaxTau);
            ship.Up = up;
            ship.Active = true;
        }

        void Steer(Ship ship)
        {
            var grid = ship.Grid;
            var up = ship.Up;
            Vector3D velocity = grid.Physics.LinearVelocity;
            var flat = velocity - up * Vector3D.Dot(velocity, up);
            double speed = flat.Length();
            ship.Slip = 0;
            if (speed <= FadeLow) return;
            var forward = Vector3D.TransformNormal(ship.Forward, grid.WorldMatrix);
            forward -= up * Vector3D.Dot(forward, up);
            if (forward.LengthSquared() < 0.25) return; // standing on end
            forward.Normalize();
            var right = Vector3D.Cross(forward, up);

            // Keel.
            double side = Vector3D.Dot(flat, right);
            double fade = MathHelper.Clamp((speed - FadeLow) / (FadeHigh - FadeLow), 0.0, 1.0);
            double accel = Math.Min(Math.Min(Math.Abs(side) / ship.Tau * fade, maxAccel), Math.Abs(side) / Dt);
            if (accel > 0.01)
            {
                var push = right * (-Math.Sign(side) * accel);
                foreach (var g in ship.Group)
                {
                    if (g.Closed || g.Physics == null) continue;
                    g.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, (Vector3)(push * g.Physics.Mass), g.Physics.CenterOfMassWorld, null);
                }
            }

            // Slip limit. Going astern the stern is the leading end.
            var lead = Vector3D.Dot(flat, forward) >= 0 ? forward : -forward;
            double slip = Math.Acos(MathHelper.Clamp(Vector3D.Dot(lead, flat) / speed, -1.0, 1.0));
            ship.Slip = MathHelper.ToDegrees(slip);
            if (speed < FadeHigh) return;
            Vector3D spin = grid.Physics.AngularVelocity;
            double yaw = Vector3D.Dot(spin, up);
            if (Math.Abs(yaw) < 0.005 || Vector3D.Dot(Vector3D.Cross(up * yaw, lead), flat) >= 0) return; // turning back is free
            // The path itself turns at accel / speed; the bow may turn that fast plus the room left under the limit.
            double allowed = Math.Max(0, accel / speed + (MathHelper.ToRadians(slipDeg) - slip) * SlipGain);
            if (Math.Abs(yaw) > allowed)
                grid.Physics.AngularVelocity = (Vector3)(spin - up * (yaw - Math.Sign(yaw) * allowed));
        }

        // ---- /keel: anyone can look; only an admin can turn it off or tune it. ----

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            try
            {
                if (text == null) return;
                text = text.Trim();
                if (!text.Equals("/keel", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("/keel ", StringComparison.OrdinalIgnoreCase)) return;
                sendToOthers = false;
                string args = text.Substring(5).Trim().ToLowerInvariant();
                if (isServer)
                {
                    var local = MyAPIGateway.Session.Player;
                    Show(Command(local != null ? local.SteamUserId : sender, args));
                }
                else MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Packet(PacketCommand, args));
            }
            catch (Exception e)
            {
                Log("chat: " + e);
            }
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length < 1 || data.Length > 1000) return;
                string body = Encoding.UTF8.GetString(data, 1, data.Length - 1);
                if (isServer)
                {
                    if (fromServer) return;
                    if (data[0] == PacketHello) MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet(PacketConfig, ConfigText()), sender);
                    else if (data[0] == PacketCommand) MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet(PacketReply, Command(sender, body)), sender);
                }
                else if (fromServer)
                {
                    if (data[0] == PacketReply) Show(body);
                    else if (data[0] == PacketConfig) ReadConfig(body);
                }
            }
            catch (Exception e)
            {
                Log("message: " + e);
            }
        }

        string Command(ulong steamId, string args)
        {
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] == "status") return Status(steamId);
            if (MyAPIGateway.Session.GetUserPromoteLevel(steamId) < MyPromoteLevel.Admin)
                return "Only an admin can turn ship handling off or change it.";
            double value = 0;
            bool number = words.Length == 2 && double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            if (words[0] == "on") off = false;
            else if (words[0] == "off") off = true;
            else if (words[0] == "reset") { grip = 1; slipDeg = 15; maxAccel = 10; }
            else if (words[0] == "grip" && number) grip = MathHelper.Clamp(value, 0.1, 10);
            else if (words[0] == "slip" && number) slipDeg = MathHelper.Clamp(value, 3, 180);
            else if (words[0] == "force" && number) maxAccel = MathHelper.Clamp(value, 1, 30);
            else return "/keel status. Admins: /keel on, off, reset, grip <0.1-10>, slip <3-180 degrees>, force <1-30 m/s2>.";
            string config = ConfigText();
            MyAPIGateway.Utilities.SetVariable(ConfigVariable, config);
            MyAPIGateway.Multiplayer.SendMessageToOthers(NetChannel, Packet(PacketConfig, config));
            Log("admin " + steamId + " set " + config);
            return Status(steamId);
        }

        string Status(ulong steamId)
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Ship handling is {0} (grip {1:0.##}, slip limit {2:0.#} deg, force {3:0.#} m/s2).",
                off ? "OFF" : "ON", grip, slipDeg, maxAccel);
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId);
            var ship = players.Count > 0 ? ControlledBy(players[0]) : null;
            players.Clear();
            if (off || ship == null) return sb.ToString();
            if (!ship.Active) sb.Append(" This ship: not under way in water.");
            else sb.AppendFormat(CultureInfo.InvariantCulture, " This ship: {0:0} m long, {1:0.0} m deep, keel grip time {2:0.0} s, slip {3:0} deg.",
                ship.Length, ship.Draught, ship.Tau, ship.Slip);
            return sb.ToString();
        }

        // Saved with the world as "off;grip;slip;force".
        string ConfigText()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0};{1};{2};{3}", off ? 1 : 0, grip, slipDeg, maxAccel);
        }

        void ReadConfig(string text)
        {
            var p = (text ?? "").Split(';');
            double g, s, a;
            if (p.Length != 4 || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out g)
                || !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s)
                || !double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return;
            off = p[0] == "1";
            grip = g; slipDeg = s; maxAccel = a;
        }

        void LoadConfig()
        {
            string text;
            if (MyAPIGateway.Utilities.GetVariable(ConfigVariable, out text)) ReadConfig(text);
            Log("settings (off;grip;slip;force) " + ConfigText());
        }

        static byte[] Packet(byte kind, string body)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            var packet = new byte[bytes.Length + 1];
            packet[0] = kind;
            Array.Copy(bytes, 0, packet, 1, bytes.Length);
            return packet;
        }

        static void Show(string text)
        {
            MyAPIGateway.Utilities.ShowMessage("Ship Handling", text);
        }

        static void Log(string msg)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Ship Handling: " + msg);
        }
    }
}
