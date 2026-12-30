using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Jakaria.API;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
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
    // 2. a slip limit: when the bow is near SlipDeg off the travel path, further turning away from it is held back;
    // 3. a turn limit that needs speed (owner 2026-12-29, all numbers in ShipTurning.cs): almost nothing at a standstill, full from
    //    about a third of top speed, by ship core. It holds back whatever turns her, script, mouse or gyro overrides, but only
    //    while someone steers: a drifting or anchored ship is still turned by a collision, and MES steers NPC ships as before.
    // A ship aground is free of 3: her rudders and gyros are what gets her off a beach (owner 2026-12-30).
    // Docking mode lifts 3 below 4 m/s to a slow turn on the spot, and takes the keel off (side propellers).
    // Small grids are never touched.
    // The server simulates; the pilot's client applies the same to the ship it controls (prediction).
    // Only an admin can turn it off or tune it (/keel).
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class ShipHandlingSession : MySessionComponentBase
    {
        const ushort NetChannel = 47266;
        const byte PacketHello = 1, PacketCommand = 2, PacketReply = 3, PacketConfig = 4, PacketAskDock = 5, PacketDock = 6;
        const string ConfigVariable = "WitM-ShipHandling";
        const string NavalCorePrefix = "WW2-Core-Naval-";

        const double Dt = 1.0 / 60.0;
        const int CheckTicks = 30;
        const double KeelCoefficient = 1400;   // N per (m/s sideways) per m2 of underwater side area, at grip 1
        const double MinTau = 0.2, MaxTau = 6; // seconds for the keel to take out about 63 % of the sideways speed
        const double FadeLow = 2, FadeHigh = 5; // m/s: nothing below (docking with side propellers), full above
        const double SlipGain = 2;             // how firmly the slip limit holds, 1/s
        const double LevelGain = 12, LevelPart = 0.8; // how firmly a held-back turn is leveled, 1/s; share of the gyros' strength

        double grip = 1, slipDeg = 15, maxAccel = 10, turnFactor = 1;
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

            public ShipTurning Class;           // null = no turn limit (another kind of core, or no ship)
            public bool Submerged, Aground;
            public bool Piloted, Steered;       // a player at a helm; or gyros set to turn her
            public int Turning;                 // ticks the limit still holds after the last turn order
            public double Limit, LastYaw;       // rad/s; the limit follows speed and docking mode without a jump
            public readonly List<IMyShipController> Helms = new List<IMyShipController>();
            public readonly List<IMyGyro> Gyros = new List<IMyGyro>();
        }

        readonly Dictionary<long, Ship> ships = new Dictionary<long, Ship>();
        readonly List<Ship> work = new List<Ship>();
        readonly List<IMySlimBlock> slims = new List<IMySlimBlock>();
        readonly List<IMyCubeGrid> linked = new List<IMyCubeGrid>();
        readonly List<IMyPlayer> players = new List<IMyPlayer>();
        bool isServer, chatHooked, loaded;
        int tick, phase, errors;

        static ShipHandlingSession instance;
        readonly Dictionary<long, int> docking = new Dictionary<long, int>(); // ships in docking mode; checks spent too fast
        readonly List<long> docked = new List<long>();
        int hintHeld, hintAfter;

        public override void LoadData()
        {
            instance = this;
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
            docking.Clear();
            instance = null;
        }

        void Track(IMyEntity e)
        {
            var grid = e as IMyCubeGrid;
            if (grid == null || grid.GridSizeEnum != MyCubeSize.Large || ships.ContainsKey(grid.EntityId)) return;
            var ship = new Ship { Grid = grid, Phase = phase++ % CheckTicks };
            ships[grid.EntityId] = ship;
            grid.OnBlockAdded += b => { if (b.FatBlock != null) ship.Dirty = true; };
            grid.OnBlockRemoved += b => { if (b.FatBlock != null) ship.Dirty = true; };
            grid.OnClose += g => { ships.Remove(g.EntityId); docking.Remove(g.EntityId); };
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
            if (isServer && docking.Count > 0 && tick % CheckTicks == 0) EndDocking();
            if (off) return;
            if (!MyAPIGateway.Utilities.IsDedicated && tick % 10 == 0) Hint();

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
                if (due) FindHands(ship);
                // At rest nothing needs checking or pushing, unless someone may turn her.
                bool moving = grid.Physics.LinearVelocity.LengthSquared() >= FadeLow * FadeLow;
                if (!moving) ship.Slip = 0;
                if (!moving && !ship.Steered) { ship.LastYaw = 0; return; }
                if (due || (!isServer && !ship.Active && tick % CheckTicks == 0))
                {
                    if (ship.Dirty) Rebuild(ship);
                    Check(ship);
                }
                if (!ship.Active) return;
                if (ship.Steered) Turn(ship);
                if (moving) Steer(ship);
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
            string core = null;
            bool otherCore = false;
            ship.Helms.Clear();
            ship.Gyros.Clear();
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
                if (subtype.StartsWith(NavalCorePrefix, StringComparison.Ordinal)) { ship.HasCore = true; core = subtype.Substring(NavalCorePrefix.Length); }
                else if (subtype.StartsWith("WW2-Core-", StringComparison.Ordinal)) otherCore = true;
                var gyro = fb as IMyGyro;
                if (gyro != null) { ship.Gyros.Add(gyro); continue; }
                var c = fb as IMyShipController;
                if (c == null || !c.CanControlShip) continue;
                ship.Helms.Add(c);
                if (helm == null || c.IsMainCockpit) helm = c;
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

            var size = (Vector3D)(Vector3)(ship.Grid.Max - ship.Grid.Min + Vector3I.One) * ship.Grid.GridSize;
            ship.Class = core == null && otherCore ? null : ShipTurning.For(core, Math.Abs(Vector3D.Dot(size, ship.Forward)));
        }

        // Twice a second: does anyone steer her? NPC ships without a player at the helm are left to MES.
        void FindHands(Ship ship)
        {
            ship.Piloted = ship.Steered = false;
            if (ship.Class == null) return;
            foreach (var c in ship.Helms)
                if (!c.Closed && c.IsUnderControl) { ship.Piloted = ship.Steered = true; return; }
            if (!GyrosTurn(ship)) return;
            foreach (var owner in ship.Grid.BigOwners)
                if (owner != 0 && MyAPIGateway.Players.TryGetSteamId(owner) == 0) return;
            ship.Steered = true;
        }

        // Is any gyro set to turn the ship about her upright axis?
        static bool GyrosTurn(Ship ship)
        {
            Vector3D up = ship.Up.LengthSquared() > 0.5 ? ship.Up : ship.Grid.WorldMatrix.Up;
            foreach (var g in ship.Gyros)
                if (!g.Closed && g.GyroOverride && g.IsWorking
                    && Math.Abs(Vector3D.Dot(Vector3D.TransformNormal(new Vector3D(g.Pitch, g.Yaw, g.Roll), g.WorldMatrix), up)) > 0.005) return true;
            return false;
        }

        // The player at a helm holds a key or moves the mouse in a way that can turn her.
        static bool Ordered(Ship ship)
        {
            foreach (var c in ship.Helms)
                if (!c.Closed && c.IsUnderControl
                    && (c.MoveIndicator.X != 0 || c.RotationIndicator.LengthSquared() > 0 || c.RollIndicator != 0)) return true;
            return false;
        }

        void Turn(Ship ship)
        {
            var grid = ship.Grid;
            if (ship.Class == null || ship.Submerged || ship.Aground) return;
            Vector3D spin = grid.Physics.AngularVelocity;
            double yaw = Vector3D.Dot(spin, ship.Up);
            double limit = LimitNow(ship);
            ship.Limit = ship.Limit <= 0 ? limit
                : ship.Limit < limit ? Math.Min(ship.Limit + ship.Class.Gain * turnFactor * Dt, limit)
                : Math.Max(ship.Limit - ship.Class.Gain * turnFactor * Dt, limit);

            if (ship.Piloted ? Ordered(ship) || (tick + ship.Phase) % 10 == 0 && GyrosTurn(ship) : true) ship.Turning = 60;
            else if (ship.Turning > 0) ship.Turning--;
            if (ship.Turning > 0)
            {
                // No faster than the limit, and no quicker into the turn than her size allows.
                double last = Math.Sign(ship.LastYaw) == Math.Sign(yaw) ? Math.Abs(ship.LastYaw) : 0;
                double allowed = Math.Min(ship.Limit, last + ship.Class.Gain * turnFactor * Dt);
                if (Math.Abs(yaw) > allowed)
                {
                    double held = Math.Sign(yaw) * allowed;
                    grid.Physics.AngularVelocity = (Vector3)(spin - ship.Up * (yaw - held));
                    yaw = held;
                    KeepLevel(ship, spin);
                }
            }
            ship.LastYaw = yaw;
        }

        // The game gives gyro overrides one strength for turning and leveling together. An order far over the limit (the small
        // ships' script passes the mouse on as it is) would spend it all against the limit, and she would roll over. So while the
        // limit holds her, leveling gets what the gyros could give it if the turn asked for no more than the limit.
        static void KeepLevel(Ship ship, Vector3D spin)
        {
            Vector3D ask = Vector3D.Zero;
            double force = 0;
            foreach (var g in ship.Gyros)
            {
                if (g.Closed || !g.GyroOverride || !g.IsWorking) continue;
                var definition = ((MyCubeBlock)g).BlockDefinition as MyGyroDefinition;
                if (definition == null) continue;
                double f = definition.ForceMagnitude * g.GyroPower * g.GyroStrengthMultiplier;
                ask -= Vector3D.TransformNormal(new Vector3D(g.Pitch, g.Yaw, g.Roll), g.WorldMatrix) * f;
                force += f;
            }
            var grid = ship.Grid as MyCubeGrid;
            if (force <= 0 || grid == null) return;
            Vector3D missing = ask / force - spin;
            // The turn is about her own upright axis: in a list, a big turn order seen from the horizon would look like a pitch order.
            MatrixD m = grid.WorldMatrix;
            Vector3D mast = Math.Abs(Vector3D.Dot(m.Up, ship.Up)) > 0.7 ? m.Up : Math.Abs(Vector3D.Dot(m.Right, ship.Up)) > 0.7 ? m.Right
                : Math.Abs(Vector3D.Dot(m.Backward, ship.Up)) > 0.7 ? m.Backward : ship.Up;
            Vector3D tilt = missing - mast * Vector3D.Dot(missing, mast);
            var tensor = MyGridPhysicalGroupData.GetGroupSharedProperties(grid).InertiaTensor;
            var inertia = new Vector3D(tensor.M11, tensor.M22, tensor.M33);
            MatrixD toGrid = MatrixD.Transpose(grid.WorldMatrix.GetOrientation());
            Vector3D whole = Vector3D.TransformNormal(missing, toGrid) * inertia, level = Vector3D.TransformNormal(tilt, toGrid) * inertia;
            if (level.LengthSquared() < 1 || whole.LengthSquared() < 1) return;
            double got = force / whole.Length();                              // the leveling's part of the shared strength, 1/s
            double due = Math.Min(LevelGain, LevelPart * force / level.Length()); // its part without the wasted turn
            if (due > got) ship.Grid.Physics.AddForce(MyPhysicsForceType.ADD_BODY_FORCE_AND_BODY_TORQUE, null, null, (Vector3)(level * (due - got)));
        }

        double LimitNow(Ship ship)
        {
            Vector3D forward = Vector3D.TransformNormal(ship.Forward, ship.Grid.WorldMatrix);
            double ahead = Vector3D.Dot((Vector3D)ship.Grid.Physics.LinearVelocity, forward);
            return ship.Class.Limit(ahead, docking.ContainsKey(ship.Grid.EntityId)) * turnFactor;
        }

        // For ShipHelm, on the server: the most it may ask of the gyros (rad/s) and how quickly (rad/s2), so they need not fight
        // the limit and keep their strength for leveling. false = no limit on this ship now.
        public static bool TurnLimit(IMyCubeGrid grid, out double rate, out double gain)
        {
            rate = gain = 0;
            var s = instance;
            Ship ship;
            if (s == null || s.off || grid.Physics == null || !s.ships.TryGetValue(grid.EntityId, out ship)) return false;
            if (!ship.Steered) // someone sat down just now
            {
                if (ship.Dirty) s.Rebuild(ship);
                s.FindHands(ship);
                if (!ship.Steered) return false;
                s.Check(ship);
            }
            if (!ship.Active || ship.Class == null || ship.Submerged || ship.Aground) return false;
            rate = s.LimitNow(ship);
            gain = ship.Class.Gain * s.turnFactor;
            return true;
        }

        // ---- Docking mode. The server keeps it and tells every player's PC, which predicts the ship its player steers. ----

        public static bool Docking(long gridId)
        {
            return instance != null && instance.docking.ContainsKey(gridId);
        }

        // On the server. way: 1 on, 0 off, -1 the other one. The answer is for the player, empty = nothing changed.
        public static string SetDocking(IMyCubeGrid grid, int way)
        {
            var s = instance;
            if (s == null) return "";
            bool now = s.docking.ContainsKey(grid.EntityId), on = way < 0 ? !now : way == 1;
            if (on == now) return "";
            if (on && grid.Physics != null && grid.Physics.LinearVelocity.Length() > ShipTurning.DockSpeed) return TooFast;
            if (on) s.docking[grid.EntityId] = 0; else s.docking.Remove(grid.EntityId);
            s.TellDocking(grid.EntityId, on, 0);
            return on ? "Docking mode on: A/D slide sideways, Q/E turn on the spot." : "Docking mode off.";
        }

        static readonly string TooFast = "Too fast for docking mode. Slow down below " + ShipTurning.DockSpeed + " m/s.";

        // Ends by itself after a second above the limit; a wave does not end it.
        void EndDocking()
        {
            docked.Clear();
            docked.AddRange(docking.Keys);
            foreach (var id in docked)
            {
                Ship ship;
                var grid = ships.TryGetValue(id, out ship) ? ship.Grid : MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
                if (grid == null || grid.Closed) { docking.Remove(id); continue; }
                if (grid.Physics == null || grid.Physics.LinearVelocity.Length() <= ShipTurning.DockSpeed) { docking[id] = 0; continue; }
                if (++docking[id] < 2) continue;
                docking.Remove(id);
                TellDocking(id, false, 0);
                if (ship == null) continue;
                foreach (var c in ship.Helms)
                {
                    var player = c.Closed || !c.IsUnderControl ? null : MyAPIGateway.Players.GetPlayerControllingEntity(c);
                    if (player != null) Say(player.SteamUserId, "Docking mode ended: faster than " + ShipTurning.DockSpeed + " m/s.");
                }
            }
        }

        void TellDocking(long gridId, bool on, ulong to)
        {
            var packet = Packet(PacketDock, (on ? "1" : "0") + gridId);
            if (to != 0) MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, packet, to);
            else MyAPIGateway.Multiplayer.SendMessageToOthers(NetChannel, packet);
        }

        void Say(ulong steamId, string text)
        {
            if (text.Length == 0) return;
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == steamId) Notify(text);
            else MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet(PacketReply, "!" + text), steamId);
        }

        public static void Tell(ulong steamId, string text)
        {
            if (instance != null) instance.Say(steamId, text);
        }

        // A player asks for docking mode, from the Settings tab or /dock.
        string AskFrom(ulong steamId, int way)
        {
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId);
            var ship = players.Count > 0 ? ControlledBy(players[0]) : null;
            players.Clear();
            if (ship != null && ship.Dirty) Rebuild(ship);
            if (ship == null || ship.Class == null || (!ship.HasProps && !ship.HasCore)) return "Docking mode: take the helm of a ship first.";
            return SetDocking(ship.Grid, way);
        }

        // This player's ship: 1 in docking mode, 0 not, -1 no ship at hand.
        public static int MyDocking()
        {
            var s = instance;
            var ship = s != null ? s.ControlledBy(MyAPIGateway.Session.Player) : null;
            if (ship == null || (!ship.HasProps && !ship.HasCore)) return -1;
            return s.docking.ContainsKey(ship.Grid.EntityId) ? 1 : 0;
        }

        public static void AskDocking(int way)
        {
            var s = instance;
            if (s == null) return;
            var local = MyAPIGateway.Session.Player;
            if (!s.isServer) MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Packet(PacketAskDock, way.ToString(CultureInfo.InvariantCulture)));
            else if (local != null) Notify(s.AskFrom(local.SteamUserId, way));
        }

        // On the player's PC: a turn key held with too little speed for the rudder.
        void Hint()
        {
            var ship = ControlledBy(MyAPIGateway.Session.Player);
            if (ship == null || !ship.Active || ship.Class == null || ship.Submerged || ship.Aground || docking.ContainsKey(ship.Grid.EntityId)
                || LimitNow(ship) > MathHelper.ToRadians(ship.Class.Rate) * turnFactor * ShipTurning.HintShare) { hintHeld = 0; return; }
            var helm = (IMyShipController)MyAPIGateway.Session.Player.Controller.ControlledEntity;
            bool keys = ShipControl.ShipControlSession.HudFor(ship.Grid) != null && FlightAssist.PilotPrefsClient.Current.ShipAd;
            bool turning = keys ? helm.MoveIndicator.X != 0 : Math.Abs(helm.RotationIndicator.Y) > 2;
            hintHeld = turning ? hintHeld + 10 : 0;
            if (hintHeld < ShipTurning.HintHold * 60 || tick < hintAfter) return;
            hintAfter = tick + (int)(ShipTurning.HintPause * 60);
            Notify("Too slow to steer. Get under way or use docking mode.");
        }

        static void Notify(string text)
        {
            if (text.Length > 0) MyAPIGateway.Utilities.ShowNotification(text, 4000);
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
            ship.Submerged = draught > 2 * reach;
            ship.Aground = ship.Steered && grid.Physics.LinearVelocity.Length() < ShipTurning.DockSpeed && OnGround(ship, center, half, up);
            draught = MathHelper.Clamp(draught, 0.5, 2 * reach);

            var f = ship.Forward;
            ship.Length = (Math.Abs(f.X) * (size.X + 1) + Math.Abs(f.Y) * (size.Y + 1) + Math.Abs(f.Z) * (size.Z + 1)) * grid.GridSize;
            // Waves move the surface by about a metre: follow it gently.
            ship.Draught = ship.Draught > 0 ? ship.Draught + (draught - ship.Draught) * 0.3 : draught;
            ship.Tau = MathHelper.Clamp(mass / (KeelCoefficient * grip * ship.Length * ship.Draught), MinTau, MaxTau);
            ship.Up = up;
            ship.Active = true;
        }

        // Is there ground right under the hull: at nine places along her, on the middle line or at either side?
        static bool OnGround(Ship ship, Vector3D center, Vector3D half, Vector3D up)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(center);
            if (planet == null) return false;
            MatrixD m = ship.Grid.WorldMatrix;
            var f = ship.Forward;
            var along = Vector3D.TransformNormal(f, m) * Math.Abs(Vector3D.Dot(f, half));
            var side = Vector3D.Cross(f, Vector3D.TransformNormal(up, MatrixD.Transpose(m)));
            side = Math.Abs(side.X) >= Math.Abs(side.Y) && Math.Abs(side.X) >= Math.Abs(side.Z) ? Vector3D.Right
                : Math.Abs(side.Y) >= Math.Abs(side.Z) ? Vector3D.Up : Vector3D.Backward;
            var across = Vector3D.TransformNormal(side, m) * Math.Abs(Vector3D.Dot(side, half));
            var keel = Vector3D.TransformNormal(Vector3D.Cross(f, side), m) * Math.Abs(Vector3D.Dot(Vector3D.Cross(f, side), half));
            if (Vector3D.Dot(keel, up) > 0) keel = -keel;
            var middle = center + keel;
            if (Vector3D.Dot(middle - planet.GetClosestSurfacePointGlobal(middle), up) > along.Length()) return false; // deep water
            for (int i = -4; i <= 4; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var p = middle + along * (i * 0.24) + across * (j * 0.5);
                    if (Vector3D.Dot(p - planet.GetClosestSurfacePointGlobal(p), up) < ShipTurning.AgroundGap) return true;
                }
            return false;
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
            bool dock = docking.ContainsKey(grid.EntityId);
            double fade = dock ? 0 : MathHelper.Clamp((speed - FadeLow) / (FadeHigh - FadeLow), 0.0, 1.0);
            double accel = Math.Min(Math.Min(Math.Abs(side) / ship.Tau * fade, maxAccel), Math.Abs(side) / Dt);
            // A turn costs speed.
            double drag = ship.Steered && ship.Class != null && !ship.Submerged
                ? ShipTurning.TurnDrag * Math.Min(1, Math.Abs(ship.LastYaw) / MathHelper.ToRadians(ship.Class.Rate)) : 0;
            if (accel > 0.01 || drag * speed > 0.01)
            {
                var push = right * (-Math.Sign(side) * accel) - flat * drag;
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
                if (text.Equals("/dock", StringComparison.OrdinalIgnoreCase) || text.StartsWith("/dock ", StringComparison.OrdinalIgnoreCase))
                {
                    sendToOthers = false;
                    string word = text.Substring(5).Trim().ToLowerInvariant();
                    AskDocking(word == "on" ? 1 : word == "off" ? 0 : -1);
                    return;
                }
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
                    if (data[0] == PacketHello)
                    {
                        MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet(PacketConfig, ConfigText()), sender);
                        foreach (var id in docking.Keys) TellDocking(id, true, sender);
                    }
                    else if (data[0] == PacketAskDock) Say(sender, AskFrom(sender, body == "1" ? 1 : body == "0" ? 0 : -1));
                    else if (data[0] == PacketCommand) MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet(PacketReply, Command(sender, body)), sender);
                }
                else if (fromServer)
                {
                    long id;
                    if (data[0] == PacketReply) { if (body.StartsWith("!", StringComparison.Ordinal)) Notify(body.Substring(1)); else Show(body); }
                    else if (data[0] == PacketDock && body.Length > 1 && long.TryParse(body.Substring(1), out id))
                    {
                        if (body[0] == '1') docking[id] = 0; else docking.Remove(id);
                    }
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
            else if (words[0] == "reset") { grip = 1; slipDeg = 15; maxAccel = 10; turnFactor = 1; }
            else if (words[0] == "grip" && number) grip = MathHelper.Clamp(value, 0.1, 10);
            else if (words[0] == "slip" && number) slipDeg = MathHelper.Clamp(value, 3, 180);
            else if (words[0] == "force" && number) maxAccel = MathHelper.Clamp(value, 1, 30);
            else if (words[0] == "turn" && number) turnFactor = MathHelper.Clamp(value, 0.2, 5);
            else return "/keel status. Admins: /keel on, off, reset, grip <0.1-10>, slip <3-180 degrees>, force <1-30 m/s2>, turn <0.2-5 times the turn rates>.";
            string config = ConfigText();
            MyAPIGateway.Utilities.SetVariable(ConfigVariable, config);
            MyAPIGateway.Multiplayer.SendMessageToOthers(NetChannel, Packet(PacketConfig, config));
            Log("admin " + steamId + " set " + config);
            return Status(steamId);
        }

        string Status(ulong steamId)
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Ship handling is {0} (grip {1:0.##}, slip limit {2:0.#} deg, force {3:0.#} m/s2, turn rates x{4:0.##}).",
                off ? "OFF" : "ON", grip, slipDeg, maxAccel, turnFactor);
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId);
            var ship = players.Count > 0 ? ControlledBy(players[0]) : null;
            players.Clear();
            if (off || ship == null) return sb.ToString();
            if (!ship.Active) sb.Append(" This ship: not under way in water.");
            else sb.AppendFormat(CultureInfo.InvariantCulture, " This ship: {0:0} m long, {1:0.0} m deep, keel grip time {2:0.0} s, slip {3:0} deg.",
                ship.Length, ship.Draught, ship.Tau, ship.Slip);
            if (ship.Active && ship.Class != null) sb.AppendFormat(CultureInfo.InvariantCulture, " Turns like a {0}: {1:0.0} of {2:0.0} deg/s at this speed.",
                ship.Class.Core, MathHelper.ToDegrees(LimitNow(ship)), ship.Class.Rate * turnFactor);
            return sb.ToString();
        }

        // Saved with the world as "off;grip;slip;force;turn".
        string ConfigText()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0};{1};{2};{3};{4}", off ? 1 : 0, grip, slipDeg, maxAccel, turnFactor);
        }

        void ReadConfig(string text)
        {
            var p = (text ?? "").Split(';');
            double g, s, a, t;
            if (p.Length < 4 || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out g)
                || !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s)
                || !double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return;
            off = p[0] == "1";
            grip = g; slipDeg = s; maxAccel = a;
            turnFactor = p.Length > 4 && double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out t) ? t : 1; // worlds from before have four
        }

        void LoadConfig()
        {
            string text;
            if (MyAPIGateway.Utilities.GetVariable(ConfigVariable, out text)) ReadConfig(text);
            Log("settings (off;grip;slip;force;turn) " + ConfigText());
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
