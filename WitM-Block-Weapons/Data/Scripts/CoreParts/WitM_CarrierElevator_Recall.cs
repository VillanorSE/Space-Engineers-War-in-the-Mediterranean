using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WitM_CarrierElevator
{
    // The lift's "Recall planes" button, in the terminal and for toolbars, timers and groups: every plane this lift has up goes home to land.
    // One press is one order. Planes launched later fly as usual, and nothing else recalls a plane, no damage and no loss of power.
    // WeaponCore cannot send a round home, so this ends the plane's flight round early, and the landing round follows as after any flight. That one
    // takes the direction the plane flies in for the direction of the deck, so the plane first turns that way: about 3 seconds, the same for all.
    // The server gives the order, and every PC turns its own copy. WeaponCore itself sends the landing round to the players.
    public class PlaneRecall
    {
        public const float WreckHealth = 10; // what a plane that was shot down has left while it falls: that one does not come home
        const ushort Channel = 47284;
        const string Name = "WitM_CarrierElevator_Recall";
        const double TurnStep = 1.2 * Math.PI / 180; // radians a tick, sideways as well as up and down
        const double SlowStep = 0.3; // m/s a tick
        const double TurnClimb = 0.15; // radians: climbs a little as it comes round. Far from the ship, level with its deck is down toward the sea
        const double Ease = 0.1; // of what is left, a tick: the turn dies away
        const int Steady = 40; // ticks straight on after it, until the wings are level: the landing round starts with level wings
        const double LandingPull = 15 / 60.0; // m/s: WeaponCore adds this to a new landing round, in the direction of the round before

        readonly Dictionary<ulong, long> _climbing = new Dictionary<ulong, long>(); // WeaponCore's number of the round: its lift
        readonly Dictionary<ulong, long> _flying = new Dictionary<ulong, long>();
        readonly HashSet<long> _called = new HashSet<long>(); // lifts whose plane was still climbing out: it goes home right after that
        readonly Dictionary<ulong, Vector3D> _home = new Dictionary<ulong, Vector3D>(); // these go home now, turning: their speed and direction, zero at first
        readonly Dictionary<ulong, int> _steady = new Dictionary<ulong, int>(); // ticks they have flown straight
        readonly List<ulong> _turning = new List<ulong>();
        readonly List<ulong> _gone = new List<ulong>();
        IMyTerminalControlButton _button;
        IMyTerminalAction _oneLift; // for a toolbar slot that holds one lift, not a group
        readonly List<IMyBlockGroup> _groups = new List<IMyBlockGroup>();
        readonly List<IMyTerminalBlock> _members = new List<IMyTerminalBlock>();
        readonly Func<IMyTerminalBlock, bool> _isMember;
        IMyTerminalBlock _asked; // the block the game gives for a group's slot
        readonly Dictionary<long, MyTuple<int, int>> _groupUp = new Dictionary<long, MyTuple<int, int>>(); // by that block's id: the count and until when it holds

        public PlaneRecall()
        {
            _isMember = block => block == _asked || IsLift(block);
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
        }

        public void Close()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage);
            if (_button == null)
                return;
            MyAPIGateway.TerminalControls.CustomControlGetter -= ShowButton;
            MyAPIGateway.TerminalControls.CustomActionGetter -= ForOneLift;
        }

        public void TookOff(long lift, ulong round)
        {
            _climbing[round] = lift;
            _called.Remove(lift); // meant for the plane before, which never got this far
        }

        public void ClimbedOut(long lift, ulong round)
        {
            _flying[round] = lift;
            if (_called.Remove(lift))
                _home[round] = Vector3D.Zero;
        }

        public void Ended(ulong round)
        {
            _climbing.Remove(round);
            _flying.Remove(round);
            _home.Remove(round);
            _steady.Remove(round);
        }

        // WeaponCore reports no end for a plane whose lift it rebuilds in that moment (a grid splits or merges).
        public void Check(Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> getState)
        {
            _gone.Clear();
            foreach (var round in _climbing.Keys)
            {
                if (getState(round).Item6 == null)
                    _gone.Add(round);
            }
            foreach (var round in _flying.Keys)
            {
                if (getState(round).Item6 == null)
                    _gone.Add(round);
            }
            for (int i = 0; i < _gone.Count; i++)
                Ended(_gone[i]);
        }

        void SendHome(long lift)
        {
            foreach (var round in _climbing)
            {
                if (round.Value == lift)
                    _called.Add(lift);
            }
            foreach (var round in _flying)
            {
                if (round.Value == lift && !_home.ContainsKey(round.Key))
                    _home[round.Key] = Vector3D.Zero;
            }
        }

        // Every tick, on every PC.
        public void Update(Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> getState,
            Action<ulong, MyTuple<bool, Vector3D, Vector3D, float>> setState)
        {
            if (_home.Count == 0 || setState == null)
                return;
            _turning.Clear();
            _turning.AddRange(_home.Keys);
            for (int i = 0; i < _turning.Count; i++)
            {
                var round = _turning[i];
                long lift;
                var state = getState(round);
                var block = _flying.TryGetValue(round, out lift) ? MyAPIGateway.Entities.GetEntityById(lift) : null;
                if (block == null || state.Item6 == null || state.Item4 <= WreckHealth)
                {   // no lift to land on, or shot down: it flies or falls on by itself
                    _home.Remove(round);
                    _steady.Remove(round);
                    continue;
                }
                // The landing round starts toward the bow, as slow as only a plane about to land.
                var bow = block.WorldMatrix.Forward;
                float pull;
                var up = -(Vector3D)MyAPIGateway.Physics.CalculateNaturalGravityAt(state.Item1, out pull);
                up = Vector3D.IsZero(up) ? block.WorldMatrix.Up : Vector3D.Normalize(up);
                var next = TurnTo(_home[round].IsZero() ? state.Item2 : _home[round], bow, up);
                int steady;
                _steady.TryGetValue(round, out steady);
                var straight = next.LengthSquared() < EnginePlane.HandOverSpeed * EnginePlane.HandOverSpeed * 1.0001 && next.Dot(bow) > next.Length() * 0.999999;
                steady = straight ? steady + 1 : 0;
                _steady[round] = steady;
                var there = steady > Steady;
                var change = there ? bow * EnginePlane.HandOverSpeed - state.Item2 * (1 + LandingPull / state.Item2.Length()) : next - state.Item2;
                setState(round, new MyTuple<bool, Vector3D, Vector3D, float>(false, Vector3D.MinValue, change, float.MinValue));
                _home[round] = next;
                if (!there)
                    continue;
                setState(round, new MyTuple<bool, Vector3D, Vector3D, float>(true, Vector3D.Zero, Vector3D.Zero, 0)); // ends it
                Ended(round);
            }
        }

        // One tick of the turn: level round to the bow's heading, slowing down. A diving plane pulls up as it turns. WeaponCore banks a plane by its
        // pull, so one that pushed its nose down hard rolled onto its back.
        public static Vector3D TurnTo(Vector3D velocity, Vector3D bow, Vector3D up)
        {
            var speed = velocity.Length();
            var climb = Math.Asin(MathHelperD.Clamp(velocity.Dot(up) / speed, -1, 1));
            var climbOfBow = Math.Asin(MathHelperD.Clamp(bow.Dot(up), -1, 1));
            var to = Vector3D.Normalize(Vector3D.Reject(bow, up));
            var side = up.Cross(to);
            var heading = Math.Atan2(velocity.Dot(side), velocity.Dot(to)); // off the bow's
            var turn = Step(heading);
            heading -= turn;
            var pushOver = 0.15 / speed + Math.Abs(turn) / 2; // 9 m/s2, and more in a hard turn
            var turning = Math.Abs(heading) > 0.3 || speed > EnginePlane.HandOverSpeed + 2;
            climb += Math.Max(Step((turning ? TurnClimb : climbOfBow) - climb), -pushOver);
            speed += MathHelperD.Clamp(EnginePlane.HandOverSpeed - speed, -SlowStep, SlowStep);
            return ((to * Math.Cos(heading) + side * Math.Sin(heading)) * Math.Cos(climb) + up * Math.Sin(climb)) * speed;
        }

        static double Step(double left)
        {
            return Math.Abs(left) < 0.002 ? left : MathHelperD.Clamp(left * Ease, -TurnStep, TurnStep);
        }

        // ---- The order, from the player's PC to the server and from there to everyone ----

        void Press(IMyTerminalBlock block)
        {
            if (!IsLift(block))
                return;
            if (MyAPIGateway.Session.IsServer)
                Order(block.EntityId);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(Channel, BitConverter.GetBytes(block.EntityId));
        }

        void Order(long lift)
        {
            SendHome(lift);
            if (MyAPIGateway.Multiplayer.MultiplayerActive)
                MyAPIGateway.Multiplayer.SendMessageToOthers(Channel, BitConverter.GetBytes(lift));
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            if (data == null || data.Length != 8)
                return;
            var lift = BitConverter.ToInt64(data, 0);
            if (!MyAPIGateway.Session.IsServer)
            {
                if (fromServer)
                    SendHome(lift);
                return;
            }
            var block = MyAPIGateway.Entities.GetEntityById(lift) as IMyTerminalBlock;
            if (IsLift(block) && block.HasPlayerAccess(MyAPIGateway.Players.TryGetIdentityId(sender)))
                Order(lift);
        }

        // ---- Terminal and toolbar ----

        static bool IsLift(IMyTerminalBlock block)
        {
            return block?.GameLogic?.GetAs<EffectsLift>() != null;
        }

        // The planes that would come home now.
        int CountUp(long lift)
        {
            var up = 0;
            foreach (var its in _flying)
            {
                if (its.Value == lift && !_home.ContainsKey(its.Key))
                    up++;
            }
            foreach (var its in _climbing.Values)
            {
                if (its == lift && !_called.Contains(lift))
                    up++;
            }
            return up;
        }

        // Done once, and only after WeaponCore has made its own controls for this block type, which all its weapons share: whatever it finds
        // there before, it hides on every weapon and shows on plain conveyor sorters.
        public void AddControls(IMyEntity lift)
        {
            if (_button != null || ((IMyTerminalBlock)lift).GetProperty("WC_Projectiles") == null)
                return;
            var title = "Recall planes";
            var button = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlButton, IMyConveyorSorter>(Name);
            button.Title = MyStringId.GetOrCompute(title);
            button.Tooltip = MyStringId.GetOrCompute("Sends the planes this lift has in the air home to land. Planes launched later fly as usual.");
            button.SupportsMultipleBlocks = true;
            button.Visible = IsLift;
            button.Enabled = IsLift;
            button.Action = Press;
            MyAPIGateway.TerminalControls.AddControl<IMyConveyorSorter>(button);
            _button = button;
            MyAPIGateway.TerminalControls.CustomControlGetter += ShowButton;

            // Two of the same name, for the number on the slot: the game asks CustomActionGetter for the actions of a block, not for a group's.
            MyAPIGateway.TerminalControls.AddAction<IMyConveyorSorter>(CreateAction(title, (block, text) => text.Append(CountGroupUp(block)).Append(" up")));
            _oneLift = CreateAction(title, (block, text) => text.Append(CountUp(block.EntityId)).Append(" up"));
            MyAPIGateway.TerminalControls.CustomActionGetter += ForOneLift;
        }

        IMyTerminalAction CreateAction(string title, Action<IMyTerminalBlock, StringBuilder> writer)
        {
            var action = MyAPIGateway.TerminalControls.CreateAction<IMyConveyorSorter>(Name);
            action.Name = new StringBuilder(title);
            action.Icon = @"Textures\GUI\Icons\Actions\Reverse.dds";
            action.ValidForGroups = true;
            action.Enabled = IsLift;
            action.Action = Press;
            action.Writer = writer;
            return action;
        }

        void ForOneLift(IMyTerminalBlock block, List<IMyTerminalAction> actions)
        {
            if (!IsLift(block))
                return;
            var i = actions.FindIndex(a => a.Id == Name);
            if (i >= 0)
                actions[i] = _oneLift;
        }

        // The planes of all lifts in a group. The game gives only one block of it and not its name: of that block's groups, the one with the
        // most lifts counts. Slots ask every tick, so a count holds for half a second.
        int CountGroupUp(IMyTerminalBlock block)
        {
            MyTuple<int, int> known;
            var now = MyAPIGateway.Session.GameplayFrameCounter;
            if (!_groupUp.TryGetValue(block.EntityId, out known) || now >= known.Item2)
                _groupUp[block.EntityId] = known = new MyTuple<int, int>(FindGroupUp(block), now + 30);
            return known.Item1;
        }

        int FindGroupUp(IMyTerminalBlock block)
        {
            var up = CountUp(block.EntityId);
            var most = 0;
            var system = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(block.CubeGrid);
            if (system == null)
                return up;
            _asked = block;
            system.GetBlockGroups(_groups);
            for (int i = 0; i < _groups.Count; i++)
            {
                _groups[i].GetBlocks(_members, _isMember);
                if (_members.Count <= most || !_members.Contains(block))
                    continue;
                most = _members.Count;
                up = 0;
                for (int j = 0; j < most; j++)
                    up += CountUp(_members[j].EntityId);
            }
            _asked = null;
            _groups.Clear();
            _members.Clear();
            return up;
        }

        // Right below the lift's On/Off switch.
        void ShowButton(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            if (!IsLift(block))
                return;
            controls.Remove(_button);
            controls.Insert(controls.FindIndex(c => c.Id == "OnOff") + 1, _button);
        }
    }
}
