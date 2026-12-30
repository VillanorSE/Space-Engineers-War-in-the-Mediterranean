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
    // WeaponCore cannot send a round home, so this ends the plane's flight round early, and the landing round follows as after any flight.
    // The server gives the order. WeaponCore itself sends the landing round to the players, so their PCs only end their copy of the old one.
    public class PlaneRecall
    {
        public const float WreckHealth = 10; // what a plane that was shot down has left while it falls: that one does not come home
        const ushort Channel = 47284;
        const string Name = "WitM_CarrierElevator_Recall";
        const double LandingPull = 15 / 60.0; // m/s: WeaponCore adds this to a new landing round, in the direction of the round before

        readonly Dictionary<ulong, long> _climbing = new Dictionary<ulong, long>(); // WeaponCore's number of the round: its lift
        readonly Dictionary<ulong, long> _flying = new Dictionary<ulong, long>();
        readonly HashSet<long> _called = new HashSet<long>(); // lifts whose plane was still climbing out: it goes home right after that
        readonly List<ulong> _home = new List<ulong>(); // these go home now
        readonly List<ulong> _gone = new List<ulong>();
        IMyTerminalControlButton _button;

        public PlaneRecall()
        {
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
        }

        public void Close()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage);
            if (_button != null)
                MyAPIGateway.TerminalControls.CustomControlGetter -= ShowButton;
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
                _home.Add(round);
        }

        public void Ended(ulong round)
        {
            _climbing.Remove(round);
            _flying.Remove(round);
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
                if (round.Value == lift && !_home.Contains(round.Key))
                    _home.Add(round.Key);
            }
        }

        // Every tick, on every PC.
        public void Update(Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> getState,
            Action<ulong, MyTuple<bool, Vector3D, Vector3D, float>> setState)
        {
            for (int i = 0; i < _home.Count; i++)
            {
                long lift;
                var state = getState(_home[i]);
                if (setState == null || state.Item6 == null || state.Item4 <= WreckHealth || !_flying.TryGetValue(_home[i], out lift))
                    continue;
                if (MyAPIGateway.Session.IsServer)
                {
                    var block = MyAPIGateway.Entities.GetEntityById(lift);
                    if (block == null)
                        continue;
                    // The landing round knows only the direction and speed the plane had last: toward the bow, as slow as only a plane
                    // about to land.
                    var turn = block.WorldMatrix.Forward * EnginePlane.HandOverSpeed - state.Item2 * (1 + LandingPull / state.Item2.Length());
                    setState(_home[i], new MyTuple<bool, Vector3D, Vector3D, float>(false, Vector3D.MinValue, turn, float.MinValue));
                }
                setState(_home[i], new MyTuple<bool, Vector3D, Vector3D, float>(true, Vector3D.Zero, Vector3D.Zero, 0)); // ends it
                _flying.Remove(_home[i]);
            }
            _home.Clear();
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
            foreach (var its in _flying.Values)
            {
                if (its == lift)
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

            var action = MyAPIGateway.TerminalControls.CreateAction<IMyConveyorSorter>(Name);
            action.Name = new StringBuilder(title);
            action.Icon = @"Textures\GUI\Icons\Actions\Reverse.dds";
            action.ValidForGroups = true;
            action.Enabled = IsLift;
            action.Action = Press;
            action.Writer = (block, text) => text.Append(CountUp(block.EntityId)).Append(" up");
            MyAPIGateway.TerminalControls.AddAction<IMyConveyorSorter>(action);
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
