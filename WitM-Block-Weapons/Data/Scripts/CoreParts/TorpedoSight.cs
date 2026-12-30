// Torpedo sight: a grey lane on the water from each launcher, where its torpedoes will run (TorpedoPath.cs).
// "Torpedo sight" in the terminal and on the toolbar, off by default. The switch is saved with the launcher and shared by
// the server; the lane is worked out and drawn only on the PC of a player who sits at a control of that ship.
// For the ship selected on the HUD a marker shows where it will be when a torpedo fired now gets there: turn the lane onto it.
// Needs the Water mod and Terran Titans' launchers; without them nothing is drawn.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace WitM.ShipTorpedo
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false,
        "TTMK15", "TTMK15Triple", "TTMK15Square", "TTMK15Sloped", "TTMK15Sloped1x2")]
    public class TorpedoSight : MyGameLogicComponent
    {
        private static readonly Guid SavedState = new Guid("8E4C7B0A-31D9-4B57-A2F6-90C5D8E1B763");    // also in EntityComponents_WitM_ShipTorpedo.sbc
        internal static readonly List<TorpedoSight> Lit = new List<TorpedoSight>();                      // every launcher with its sight on

        internal readonly TorpedoPath Path = new TorpedoPath();
        internal bool Mine;                 // on the ship this player controls
        internal bool Shown;                // Path is good this frame
        private readonly Dictionary<string, IMyModelDummy> _dummies = new Dictionary<string, IMyModelDummy>();
        private int _model = -1;
        private Vector3D _tubes, _forward;  // middle of the muzzles and where they point, in the model that carries them

        internal IMyFunctionalBlock Block { get; private set; }
        internal double HalfWidth { get; private set; }     // from the middle to the outer tubes
        internal bool On { get; private set; }

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            var block = (IMyFunctionalBlock)Entity;
            if (Block != null || block.CubeGrid.Physics == null)    // projection or build preview
                return;
            Block = block;
            string saved;
            Take(Entity.Storage != null && Entity.Storage.TryGetValue(SavedState, out saved) && saved == "on");
            TorpedoSightSession.AddControls();
            if (!MyAPIGateway.Session.IsServer)
                TorpedoSightSession.Ask(Block);
        }

        internal void Take(bool on)
        {
            if (Block == null)
                return;
            On = on;
            if (on && !Lit.Contains(this))
                Lit.Add(this);
            else if (!on)
                Lit.Remove(this);
            Mine = false;
            TorpedoSightSession.LookAgain();
        }

        // on the server, by anyone allowed to use the block
        internal void Switch(bool on)
        {
            if (on == On || Block == null)
                return;
            Take(on);
            if (Entity.Storage == null)
                Entity.Storage = new MyModStorageComponent();
            Entity.Storage[SavedState] = on ? "on" : "off";
            TorpedoSightSession.Tell(Block, on);
        }

        // Middle of the tubes and where they point now.
        internal bool Tubes(out Vector3D from, out Vector3D dir)
        {
            MyEntitySubpart turning;
            IMyEntity part = Entity.TryGetSubpart("azimuth", out turning) ? turning : Entity;
            var model = part.Model;
            from = dir = Vector3D.Zero;
            if (model == null)
                return false;
            if (model.UniqueId != _model)
            {
                _model = model.UniqueId;
                _dummies.Clear();
                model.GetDummies(_dummies);
                Vector3D low = Vector3D.MaxValue, high = Vector3D.MinValue;
                _tubes = _forward = Vector3D.Zero;
                var count = 0;
                foreach (var d in _dummies)
                {
                    if (!d.Key.StartsWith("muzzle_missile", StringComparison.OrdinalIgnoreCase))
                        continue;
                    count++;
                    Vector3D at = d.Value.Matrix.Translation;
                    _tubes += at;
                    _forward += Vector3D.Normalize(d.Value.Matrix.Forward);
                    low = Vector3D.Min(low, at);
                    high = Vector3D.Max(high, at);
                }
                if (count == 0)
                    _forward = Vector3D.Forward;
                else
                {
                    _tubes /= count;
                    HalfWidth = (high.X - low.X) / 2;
                }
            }
            var world = part.WorldMatrix;
            from = Vector3D.Transform(_tubes, ref world);
            dir = Vector3D.Normalize(Vector3D.TransformNormal(_forward, ref world));
            return dir.IsValid();
        }

        public override void Close()
        {
            Lit.Remove(this);
            Block = null;
        }
    }

    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class TorpedoSightSession : MySessionComponentBase
    {
        private const ushort Channel = 47284;
        private const ushort WaterMod = 50271;
        private const long WeaponCore = 67549756549;
        private const byte AskState = 1, WishOff = 2, WishOn = 3, IsOff = 4, IsOn = 5;

        private const BlendTypeEnum Over = BlendTypeEnum.PostPP;    // over the water at any wave, behind ships and land
        private static readonly MyStringId Plain = MyStringId.GetOrCompute("Square");
        private static readonly Vector4 Fill = Grey(0.75f, 0.10f), Edge = Grey(0.80f, 0.32f), Mark = Grey(0.85f, 0.5f),
            Miss = Grey(0.85f, 0.6f), Hit = Grey(1f, 0.95f), Outline = Grey(0.08f, 0.6f);
        private const double LaneAngle = 0.004, LineAngle = 0.0013; // least half width of the lane and of its lines, per metre from the eye
        private const double MarkEvery = 500;

        private static TorpedoSightSession _me;
        private IMyTerminalControlOnOffSwitch _switch;
        private Func<MyEntity, int, MyEntity> _focus;
        private Func<Vector3D, MyPlanet> _closestWater;
        private Func<MyPlanet, MyTuple<Vector3D, float, float, float>> _sea;
        private Func<MyPlanet, MyTuple<float, float>> _tide;
        private Func<MyPlanet, Vector3D> _tideTowards;

        private int _tick;
        private bool _lookAgain;
        private VRage.Game.ModAPI.Interfaces.IMyControllableEntity _seat;
        private MyPlanet _planet;
        private Vector3D _centre;
        private double _radius;             // the sea without waves, tide included, at the player's ship

        private MyEntity _target;
        private bool _afloat;               // not an aircraft
        private Vector3D _targetSpeed;      // smoothed: the lane must not shake with the ship's rocking

        private bool _lead, _leadHits;      // the marker is shown; a launcher's present path hits the ship
        private Vector3D _leadUp;           // its place, as a direction from the planet's centre
        private bool _outOfReach;
        private IMyHudNotification _note;

        private Vector3D _eye, _eyeUp;
        private double _horizon;            // radians round the planet to where the sea drops out of sight

        public override void LoadData()
        {
            _me = this;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
            if (MyAPIGateway.Utilities.IsDedicated)
                return;
            MyAPIGateway.Utilities.RegisterMessageHandler(WeaponCore, OnWeaponCore);
            MyAPIGateway.Utilities.RegisterMessageHandler(WaterMod, OnWaterMod);
        }

        public override void BeforeStart()
        {
            if (!MyAPIGateway.Utilities.IsDedicated && _focus == null)
                MyAPIGateway.Utilities.SendModMessage(WeaponCore, "ApiEndpointRequest");
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage);
            MyAPIGateway.Utilities.UnregisterMessageHandler(WeaponCore, OnWeaponCore);
            MyAPIGateway.Utilities.UnregisterMessageHandler(WaterMod, OnWaterMod);
            MyAPIGateway.TerminalControls.CustomControlGetter -= ShowSwitch;
            TorpedoSight.Lit.Clear();
            _me = null;
        }

        private static T Get<T>(IReadOnlyDictionary<string, Delegate> api, string name) where T : class
        {
            Delegate d;
            return api.TryGetValue(name, out d) ? d as T : null;
        }

        private void OnWeaponCore(object message)
        {
            var api = message as IReadOnlyDictionary<string, Delegate>;
            if (api != null)
                _focus = Get<Func<MyEntity, int, MyEntity>>(api, "GetAiFocusBase");
        }

        private void OnWaterMod(object message)
        {
            var api = message as IReadOnlyDictionary<string, Delegate>;
            if (api == null)
                return;
            _closestWater = Get<Func<Vector3D, MyPlanet>>(api, "GetClosestWater");
            _sea = Get<Func<MyPlanet, MyTuple<Vector3D, float, float, float>>>(api, "GetPhysicalData");
            _tide = Get<Func<MyPlanet, MyTuple<float, float>>>(api, "GetTideData");
            _tideTowards = Get<Func<MyPlanet, Vector3D>>(api, "GetTideDirection");
        }

        // ---- What to show ----

        internal static void LookAgain()
        {
            if (_me != null)
                _me._lookAgain = true;
        }

        public override void Draw()
        {
            var lit = TorpedoSight.Lit;
            if (lit.Count == 0 || _closestWater == null || _sea == null || MyAPIGateway.Session == null || MyAPIGateway.Session.Camera == null)
                return;

            var player = MyAPIGateway.Session.Player;
            var seat = player == null || player.Controller == null ? null : player.Controller.ControlledEntity;
            if (seat != _seat || _lookAgain || ++_tick >= 30)
                Look(player, seat);
            var any = false;
            foreach (var sight in lit)
                any |= sight.Mine;
            if (!any || _planet == null || _planet.Closed)
                return;

            var target = Target();
            var nearest = double.MaxValue;
            var solved = false;
            var numbered = false;       // side by side, two lanes with a 1 would read 11
            _lead = _leadHits = false;
            Eye();
            foreach (var sight in lit)
            {
                Vector3D from, dir;
                sight.Shown = false;
                if (!sight.Mine || !sight.Block.IsFunctional || !sight.Tubes(out from, out dir))
                    continue;
                TorpedoNumbers numbers;
                if (!Scripts.Parts.ShipRuns.TryGetValue(sight.Block.BlockDefinition.SubtypeId, out numbers))
                    continue;
                var grid = sight.Block.CubeGrid;
                Vector3D ship = grid.Physics == null ? Vector3.Zero : grid.Physics.GetVelocityAtPoint(from);
                float artificial;
                double gravity = MyAPIGateway.Physics.CalculateNaturalGravityAt(from, out artificial).Length();
                var steers = target.HasValue && SteersAt(sight.Block, from);
                sight.Shown = sight.Path.Set(numbers, from - _centre, dir, ship, gravity, _radius, steers ? target : null);
                if (!sight.Shown)
                    continue;
                Lane(sight, !numbered);
                numbered = true;
                if (target.HasValue && _afloat)
                {
                    solved = true;
                    Lead(sight, target.Value, ref nearest);
                }
            }
            _outOfReach = solved && !_lead;
            if (_lead)
                Marker();
        }

        // The marker belongs to the launcher whose path passes nearest to it.
        private void Lead(TorpedoSight sight, Course target, ref double nearest)
        {
            double seconds;
            var path = sight.Path;
            if (!path.Meets(target, out seconds))
                return;
            _lead = true;
            var there = target.At(seconds);
            var leg = 0;
            Vector3D ahead;
            var miss = Vector3D.Distance(path.At(path.Travelled(seconds), ref leg, out ahead), there) * _radius;
            if (miss < nearest)
            {
                nearest = miss;
                _leadUp = there;
            }

            // Does it run through the hull, a little before or after that moment?
            var hull = _target.PositionComp.LocalAABB.HalfExtents;
            if (_leadHits || miss > hull.Length() + sight.HalfWidth + 60)
                return;
            var turned = MatrixD.Transpose(_target.WorldMatrix.GetOrientation());
            leg = 0;
            for (var t = Math.Max(0, seconds - 2); t <= seconds + 2; t += 0.25)
            {
                var up = target.At(t);
                var off = Vector3D.Reject(path.At(path.Travelled(t), ref leg, out ahead) - up, up) * _radius;
                off = Vector3D.TransformNormal(off, turned);
                _leadHits |= Math.Abs(off.X) < hull.X + 2 && Math.Abs(off.Z) < hull.Z + 2 && Math.Abs(off.Y) < hull.Y + 2;
            }
        }

        // Every half second, and at once when the player changes seats or a switch turns: which launchers are on this player's ship.
        private void Look(IMyPlayer player, VRage.Game.ModAPI.Interfaces.IMyControllableEntity seat)
        {
            _tick = 0;
            _lookAgain = false;
            _seat = seat;
            var at = seat == null ? null : seat.Entity as IMyCubeBlock;
            IMyCubeBlock first = null;
            foreach (var sight in TorpedoSight.Lit)
            {
                sight.Shown = false;
                sight.Mine = at != null && !at.Closed && sight.Block.CubeGrid.IsSameConstructAs(at.CubeGrid) && sight.Block.HasPlayerAccess(player.IdentityId);
                if (sight.Mine)
                    first = sight.Block;
            }
            if (first == null)
            {
                _target = null;
                _outOfReach = false;
                return;
            }
            if (_outOfReach)
            {
                if (_note == null)
                    _note = MyAPIGateway.Utilities.CreateNotification("Torpedo sight: the selected ship is out of reach", 700, "White");
                _note.Show();
            }

            var place = first.GetPosition();
            _planet = _closestWater(place);
            if (_planet == null)
                return;
            var sea = _sea(_planet);
            _centre = sea.Item1;
            _radius = sea.Item2;
            if (_tide != null && _tideTowards != null)
                _radius += Vector3D.Dot(Vector3D.Normalize(place - _centre), _tideTowards(_planet)) * _tide(_planet).Item1;
        }

        // The ship selected on the HUD.
        private Course? Target()
        {
            MyEntity target = null;
            foreach (var sight in TorpedoSight.Lit)
                if (sight.Mine && _focus != null)
                {
                    target = _focus((MyEntity)sight.Block, 0);
                    break;
                }
            if (target != null)
                target = target.GetTopMostParent();
            var grid = target as IMyCubeGrid;
            if (grid == null || target.Closed || target.MarkedForClose || grid.Physics == null)
            {
                _target = null;
                return null;
            }
            Vector3D speed = grid.Physics.LinearVelocity;
            _targetSpeed = target == _target ? Vector3D.Lerp(_targetSpeed, speed, 0.05) : speed;
            _target = target;
            _afloat = Vector3D.Distance(target.PositionComp.WorldAABB.Center, _centre) - _radius < target.PositionComp.LocalVolume.Radius;
            return new Course(target.PositionComp.WorldAABB.Center - _centre, _targetSpeed, _radius);
        }

        // A torpedo turns only towards an enemy in range; for any other ship it runs straight.
        private bool SteersAt(IMyCubeBlock launcher, Vector3D from)
        {
            var owners = ((IMyCubeGrid)_target).BigOwners;
            return owners.Count > 0 && launcher.GetUserRelationToOwner(owners[0]) == MyRelationsBetweenPlayerAndBlock.Enemies
                && Vector3D.DistanceSquared(from, _target.PositionComp.WorldAABB.Center) < Scripts.Parts.ShipRange * Scripts.Parts.ShipRange;
        }

        // ---- Drawing ----

        private static Vector4 Grey(float shade, float alpha)
        {
            return new Vector4(shade * alpha, shade * alpha, shade * alpha, alpha);
        }

        private void Eye()
        {
            _eye = MyAPIGateway.Session.Camera.WorldMatrix.Translation;
            var up = _eye - _centre;
            var high = up.Normalize();
            _eyeUp = up;
            _horizon = Math.Acos(_radius / Math.Max(high, _radius + 2));
        }

        // A place on the sea in the world. The sea is round: past the horizon (1 km from a small ship's bridge) a place would show
        // through the near water, so there it is lifted onto the horizon line.
        private Vector3D OnSea(Vector3D up)
        {
            var past = Math.Acos(MathHelperD.Clamp(Vector3D.Dot(up, _eyeUp), -1, 1)) - _horizon;
            return _centre + up * (past > 0 ? _radius / Math.Cos(Math.Min(past, 1)) : _radius);
        }

        private bool PastHorizon(Vector3D up)
        {
            return Vector3D.Dot(up, _eyeUp) < Math.Cos(_horizon);
        }

        private static void Line(Vector3D a, Vector3D b, double thick, Vector4 colour)
        {
            Vector3 along = b - a;
            var length = along.Normalize();
            if (length > 0.0001f)
                MyTransparentGeometry.AddLineBillboard(Plain, colour, a, along, length, (float)thick, Over);
        }

        private void Lane(TorpedoSight sight, bool numbered)
        {
            var path = sight.Path;
            var leg = 0;
            var mark = MarkEvery;
            Vector3D lastLeft = Vector3D.Zero, lastRight = Vector3D.Zero;
            for (double at = 0, next; ; at = next)
            {
                Vector3D ahead;
                var up = path.At(at, ref leg, out ahead);
                var place = OnSea(up);
                var far = Vector3D.Distance(place, _eye);
                var side = Vector3D.Cross(ahead, up);
                var half = side * Math.Max(sight.HalfWidth + 0.5, far * LaneAngle);
                Vector3D left = place - half, right = place + half;
                if (at > 0)
                {
                    var quad = new MyQuadD { Point0 = lastLeft, Point1 = lastRight, Point2 = right, Point3 = left };
                    MyTransparentGeometry.AddQuad(Plain, ref quad, Fill, ref place, -1, Over);
                    Line(lastLeft, left, far * LineAngle, Edge);
                    Line(lastRight, right, far * LineAngle, Edge);
                }
                if (at >= mark || at >= path.Length)
                {
                    if (!PastHorizon(up))
                        DistanceMark(place, side, half.Length(), far, at >= path.Length ? 0 : (int)Math.Round(at), numbered);
                    while (mark <= at)
                        mark += MarkEvery;
                }
                if (at >= path.Length)
                    return;
                lastLeft = left;
                lastRight = right;
                // past the horizon the lane is hardly more than a point, so a few long steps do
                next = Math.Min(PastHorizon(up) ? at + 1000 : Math.Min(at + Math.Max(50, at * 0.35), mark), path.Length);
            }
        }

        // An upright diamond standing on the water where the lane should cross; white and with a dot once a torpedo fired now would hit.
        // Drawn just in front of the eye, so the ship it stands on does not hide it.
        private void Marker()
        {
            const double near = 0.5, tall = near * 0.013, wide = near * 0.008, thick = near * LineAngle * 1.2;
            var view = MyAPIGateway.Session.Camera.WorldMatrix;
            var sight = OnSea(_leadUp) - _eye;
            if (Vector3D.Dot(sight, view.Forward) <= 0)
                return;
            sight.Normalize();
            // a dark outline first, a hair farther away: the diamond often stands against a pale sky
            Diamond(_eye + sight * (near * 1.01), view.Up * tall, view.Right * wide, thick * 2.6, Outline);
            Diamond(_eye + sight * near, view.Up * tall, view.Right * wide, thick, _leadHits ? Hit : Miss);
        }

        private void Diamond(Vector3D foot, Vector3D up, Vector3D right, double thick, Vector4 colour)
        {
            var middle = foot + up;
            Line(foot, middle + right, thick, colour);
            Line(middle + right, middle + up, thick, colour);
            Line(middle + up, middle - right, thick, colour);
            Line(middle - right, foot, thick, colour);
            if (_leadHits)
                Line(middle - right * 0.3, middle + right * 0.3, thick * 2.5, colour);
        }

        // A bar across the lane every 500 m; full kilometres are wider and carry their number.
        private void DistanceMark(Vector3D place, Vector3D side, double half, double far, int metres, bool numbered)
        {
            var number = metres % 1000 == 0 ? metres / 1000 : 0;
            var reach = side * half * (number > 0 || metres == 0 ? 2.2 : 1.5);
            Line(place - reach, place + reach, far * LineAngle * 1.3, Mark);
            if (!numbered || number <= 0 || number > 9)
                return;
            var view = MyAPIGateway.Session.Camera.WorldMatrix;
            var tall = far * 0.009;     // half a digit's height
            var right = view.Right * (tall * 0.55);
            var up = view.Up * tall;
            var middle = place + reach * (Vector3D.Dot(side, view.Right) < 0 ? -1 : 1) + right * 3 - up;     // below the bar, so it stands on the water and not on the sky
            var strokes = Digits[number];
            for (var i = 0; i < 7; i++)
            {
                if ((strokes & (1 << i)) == 0)
                    continue;
                var s = Strokes[i];
                Line(middle + right * s.X + up * s.Y, middle + right * s.Z + up * s.W, far * LineAngle, Mark);
            }
        }

        // top, upper right, lower right, bottom, lower left, upper left, middle
        private static readonly Vector4D[] Strokes =
        {
            new Vector4D(-1, 1, 1, 1), new Vector4D(1, 1, 1, 0), new Vector4D(1, 0, 1, -1), new Vector4D(-1, -1, 1, -1),
            new Vector4D(-1, 0, -1, -1), new Vector4D(-1, 1, -1, 0), new Vector4D(-1, 0, 1, 0),
        };
        private static readonly int[] Digits = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };

        // ---- Network ----

        private static byte[] Packet(byte kind, IMyTerminalBlock block)
        {
            var data = new byte[9];
            data[0] = kind;
            Array.Copy(BitConverter.GetBytes(block.EntityId), 0, data, 1, 8);
            return data;
        }

        internal static void Ask(IMyTerminalBlock block)
        {
            MyAPIGateway.Multiplayer.SendMessageToServer(Channel, Packet(AskState, block), true);
        }

        internal static void Tell(IMyTerminalBlock block, bool on)
        {
            if (MyAPIGateway.Multiplayer.MultiplayerActive)
                MyAPIGateway.Multiplayer.SendMessageToOthers(Channel, Packet(on ? IsOn : IsOff, block), true);
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            if (data == null || data.Length != 9)
                return;
            IMyEntity entity;
            if (!MyAPIGateway.Entities.TryGetEntityById(BitConverter.ToInt64(data, 1), out entity))
                return;
            var block = entity as IMyTerminalBlock;
            var sight = SightOf(block);
            if (sight == null)
                return;

            if (!MyAPIGateway.Session.IsServer)
            {
                if (fromServer && (data[0] == IsOn || data[0] == IsOff))
                    sight.Take(data[0] == IsOn);
            }
            else if (data[0] == AskState)
                MyAPIGateway.Multiplayer.SendMessageTo(Channel, Packet(sight.On ? IsOn : IsOff, block), sender, true);
            else if ((data[0] == WishOn || data[0] == WishOff) && block.HasPlayerAccess(MyAPIGateway.Players.TryGetIdentityId(sender)))
                sight.Switch(data[0] == WishOn);
        }

        // ---- Terminal and toolbar ----

        private static TorpedoSight SightOf(IMyTerminalBlock block)
        {
            return block == null || block.GameLogic == null ? null : block.GameLogic.GetAs<TorpedoSight>();
        }

        private static bool HasSight(IMyTerminalBlock block)
        {
            return SightOf(block) != null;
        }

        private static bool IsLit(IMyTerminalBlock block)
        {
            var sight = SightOf(block);
            return sight != null && sight.On;
        }

        private static void Wish(IMyTerminalBlock block, bool on)
        {
            var sight = SightOf(block);
            if (sight == null)
                return;
            if (MyAPIGateway.Session.IsServer)
                sight.Switch(on);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(Channel, Packet(on ? WishOn : WishOff, block), true);
        }

        // called by the first launcher, like the bomb bays' switch
        internal static void AddControls()
        {
            if (_me == null || _me._switch != null)
                return;
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlOnOffSwitch, IMyConveyorSorter>("TorpedoSight");
            c.Title = MyStringId.GetOrCompute("Torpedo sight");
            c.Tooltip = MyStringId.GetOrCompute("Shows the torpedo's path on the water while you sit at the ship's controls. Turn the tubes until the path crosses the marker, which shows where the selected ship will be when the torpedo arrives.");
            c.OnText = MyStringId.GetOrCompute("On");
            c.OffText = MyStringId.GetOrCompute("Off");
            c.SupportsMultipleBlocks = true;
            c.Visible = HasSight;
            c.Enabled = HasSight;
            c.Getter = IsLit;
            c.Setter = Wish;
            MyAPIGateway.TerminalControls.AddControl<IMyConveyorSorter>(c);
            _me._switch = c;
            MyAPIGateway.TerminalControls.CustomControlGetter += _me.ShowSwitch;

            var a = MyAPIGateway.TerminalControls.CreateAction<IMyConveyorSorter>("TorpedoSight_Toggle");
            a.Name = new StringBuilder("Torpedo sight On/Off");
            a.Icon = @"Textures\GUI\Icons\Actions\Toggle.dds";
            a.ValidForGroups = true;
            a.Enabled = HasSight;
            a.Action = b => Wish(b, !IsLit(b));
            a.Writer = (b, text) => text.Append(IsLit(b) ? "On" : "Off");
            MyAPIGateway.TerminalControls.AddAction<IMyConveyorSorter>(a);
        }

        // WeaponCore hides every control it does not know on its blocks; ours goes right below the block's On/Off switch
        private void ShowSwitch(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            if (!HasSight(block))
                return;
            controls.Remove(_switch);
            controls.Insert(controls.FindIndex(c => c.Id == "OnOff") + 1, _switch);
        }
    }
}
