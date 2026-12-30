// Bomb bay doors with their own switch ("Bay doors" in the terminal, toolbar actions, property BayDoors for scripts).
// The block's On/Off switch and power never move the doors. The server decides; players get the state over the network.
//
// No bomb drops unless the doors are fully open. The lock is WeaponCore's heat check: the bays' bombs need 1 heat to fire
// (BayBomb below), and only this script gives a bay heat. WeaponCore checks it before every shot, whatever pulled the trigger,
// and it touches neither loading nor ammo. Without this script a bay never drops.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        // the racks use the same bombs without this
        private static AmmoDef BayBomb(AmmoDef bomb)
        {
            bomb.HeatNeededToFire = 1;
            return bomb;
        }
    }
}

namespace WitM.BombRack
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false,
        "WitM_BombBay_250_Small", "WitM_BombBay_250", "WitM_BombBay_500_Small",
        "WitM_BombBay_500", "WitM_BombBay_1000_Small", "WitM_BombBay_1000")]
    public class BombBayDoors : MyGameLogicComponent
    {
        private static readonly Guid SavedState = new Guid("5C0B1E5D-7A64-4E0B-9B0C-2F6E3D1A9C47");    // also in EntityComponents_WitM_Weapons.sbc
        private const float TravelTicks = 60f;
        private static readonly string[] Names = { "DoorLeft", "DoorRight" };

        private readonly MyEntitySubpart[] _doors = new MyEntitySubpart[2];
        private readonly Matrix[] _closed = new Matrix[2];
        private IMyFunctionalBlock _block;
        private float _open;            // 0 closed, 1 open
        private bool _want;             // the switch
        private bool _unlocked;         // bombs may drop: the server's word
        private bool _trigger, _cleared;

        public HungBombs Hung { get; private set; }
        public bool WantOpen { get { return _want; } }
        public bool Unlocked { get { return _unlocked; } }
        public byte Travel { get { return (byte)(_open * 255f); } }
        public string Status { get { return _want ? _open >= 1f ? "Open" : "Opening" : _open <= 0f ? "Closed" : "Closing"; } }

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            if (_block == null)
            {
                _block = (IMyFunctionalBlock)Entity;
                Hung = new HungBombs((MyEntity)Entity);
                if (_block.CubeGrid.Physics == null)    // projection or build preview
                    return;
                string saved;
                _want = Entity.Storage != null && Entity.Storage.TryGetValue(SavedState, out saved) && saved == "open";
                _open = _want ? 1f : 0f;
                _block.AppendingCustomInfo += AddInfo;
                BombBaySession.AddControls(_block);
                if (!MyAPIGateway.Session.IsServer)
                    BombBaySession.Ask(_block);
                NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME | MyEntityUpdateEnum.EACH_10TH_FRAME;
            }
            Pose();
        }

        // on the server, by anyone allowed to use the block
        public void Switch(bool open)
        {
            if (open == _want)
                return;
            Take(open, false);
            BombBaySession.Tell(_block, this);
        }

        // on a player's PC: what the server said
        public void Take(bool open, bool unlocked)
        {
            if (_block == null || _block.CubeGrid.Physics == null)
                return;
            bool turned = open != _want;
            _want = open;
            _unlocked = unlocked;
            Lock();
            if (!turned)
                return;
            if (Entity.Storage == null)
                Entity.Storage = new MyModStorageComponent();
            Entity.Storage[SavedState] = open ? "open" : "closed";
            _cleared = false;
            NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
            _block.RefreshCustomInfo();
        }

        public void SetTravel(byte travel)
        {
            _open = travel / 255f;
            NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
        }

        public override void UpdateBeforeSimulation()
        {
            float goal = _want ? 1f : 0f;
            if (_open != goal)
            {
                _open = _want ? Math.Min(1f, _open + 1f / TravelTicks) : Math.Max(0f, _open - 1f / TravelTicks);
                Pose();
                if (_open == goal)
                    _block.RefreshCustomInfo();
            }
            if (MyAPIGateway.Session.IsServer)
                Guard();
            if (_open == goal && (_unlocked || !_want || !_block.IsWorking || !MyAPIGateway.Session.IsServer))
                NeedsUpdate &= ~MyEntityUpdateEnum.EACH_FRAME;
        }

        public override void UpdateBeforeSimulation10()
        {
            BombBaySession.AddControls(_block);
            if (MyAPIGateway.Session.IsServer)
            {
                Guard();
                if (_want && !_unlocked && _block.IsWorking)
                    NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
            }
            if (NewDoors())
                Pose();
            BombBayDrop.Watch((MyEntity)_block);
            if (!MyAPIGateway.Session.IsServer)
            {
                BombBaySession.Heat(_block, 1f);    // or WeaponCore calls a loaded bay with shut doors empty
                Hung.Update(_unlocked && _block.IsWorking);
            }
            Lock();    // WeaponCore starts a bay without heat whenever it makes it anew
        }

        private void Lock()
        {
            BombBaySession.Heat(_block, _unlocked ? 1f : 0f);
        }

        // Unlocks the bay once the doors are fully open and the trigger is free, so a trigger pulled before that drops nothing.
        private void Guard()
        {
            bool ready = _want && _open >= 1f && _block.IsWorking;
            if (_unlocked)
            {
                if (ready)
                    return;
                _unlocked = _cleared = false;
                Lock();
                BombBaySession.Tell(_block, this);
            }

            bool pulled = BombBaySession.TriggerOn(_block);
            if (pulled && !_trigger && _block.IsWorking)
                BombBaySession.TellPilots(_block, _want);
            _trigger = pulled;

            // With mouse firing WeaponCore lets go by itself when the player does: wait for that. Taking the trigger away here
            // would also take the bay out of that player's hands. In every other mode it stays pulled, or a single shot stays
            // waiting unseen, so let go of it here.
            bool mouse = BombBaySession.FiresByMouse(_block);
            if (pulled)
            {
                if (!mouse)
                    BombBaySession.LetGo(_block);
                return;
            }
            if (!ready)
            {
                _cleared = false;
                return;
            }
            if (!_cleared)
            {
                _cleared = true;
                if (!mouse)
                {
                    BombBaySession.LetGo(_block);
                    return;
                }
            }
            _unlocked = true;
            Lock();
            BombBaySession.Tell(_block, this);
        }

        private void AddInfo(IMyTerminalBlock block, StringBuilder text)
        {
            text.Append("\nBay doors: ").Append(Status.ToLower()).Append(Status == "Open" ? "" : ", no bomb can drop").Append('\n');
        }

        // the game makes new, shut doors whenever the block's model changes (built, ground down, repaired)
        private bool NewDoors()
        {
            for (int i = 0; i < 2; i++)
            {
                MyEntitySubpart door;
                if (Entity.TryGetSubpart(Names[i], out door) && door != _doors[i])
                    return true;
            }
            return false;
        }

        private void Pose()
        {
            if (MyAPIGateway.Utilities.IsDedicated)
                return;
            float angle = MathHelper.SmoothStep(0f, MathHelper.PiOver2, _open);
            for (int i = 0; i < 2; i++)
            {
                MyEntitySubpart door;
                if (!Entity.TryGetSubpart(Names[i], out door))
                    continue;
                if (door != _doors[i])
                {
                    _doors[i] = door;
                    _closed[i] = door.PositionComp.LocalMatrixRef;
                }

                // each door hangs from its hinge on the bay's outer edge and swings down
                Vector3 hinge = _closed[i].Translation;
                Matrix turned = _closed[i] * Matrix.CreateRotationZ(hinge.X > 0 ? angle : -angle);
                turned.Translation = hinge;
                door.PositionComp.SetLocalMatrix(ref turned);
            }
        }

        public override void Close()
        {
            if (_block != null)
                _block.AppendingCustomInfo -= AddInfo;
            _block = null;
        }
    }

    // The switch in the terminal, the toolbar actions, the network and WeaponCore's side of the lock.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class BombBaySession : MySessionComponentBase
    {
        private const ushort Channel = 47283;
        private const long WeaponCore = 67549756549;
        private const byte AskState = 1, WishClosed = 2, WishOpen = 3, State = 4, FirstState = 5, Refused = 6;

        private static BombBaySession _me;
        private readonly List<IMyPlayer> _players = new List<IMyPlayer>();
        private Func<MyEntity, int, float, bool> _heat;
        private Action<MyEntity, bool, bool, int> _fire;
        private IMyTerminalControlOnOffSwitch _switch;
        private DateTime _lastNote;

        public override void LoadData()
        {
            _me = this;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
            MyAPIGateway.Utilities.RegisterMessageHandler(WeaponCore, OnWeaponCore);
        }

        public override void BeforeStart()
        {
            if (_heat == null)
                MyAPIGateway.Utilities.SendModMessage(WeaponCore, "ApiEndpointRequest");
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage);
            MyAPIGateway.Utilities.UnregisterMessageHandler(WeaponCore, OnWeaponCore);
            MyAPIGateway.TerminalControls.CustomControlGetter -= ShowSwitch;
            _me = null;
        }

        // ---- WeaponCore ----

        private void OnWeaponCore(object message)
        {
            var api = message as IReadOnlyDictionary<string, Delegate>;
            Delegate heat, fire;
            if (api != null)
                BombBayDrop.TakeApi(api);
            if (api == null || !api.TryGetValue("SetWeaponHeatLevel", out heat) || !api.TryGetValue("ToggleWeaponFireBase", out fire))
                return;
            _heat = heat as Func<MyEntity, int, float, bool>;
            _fire = fire as Action<MyEntity, bool, bool, int>;
        }

        public static void Heat(IMyTerminalBlock block, float heat)
        {
            if (_me != null && _me._heat != null)
                _me._heat((MyEntity)block, 0, heat);
        }

        // On, then off: off alone would arm a shot when the trigger is not on. The bay is locked meanwhile.
        public static void LetGo(IMyTerminalBlock block)
        {
            if (_me == null || _me._fire == null)
                return;
            _me._fire((MyEntity)block, true, true, 0);
            _me._fire((MyEntity)block, false, true, 0);
        }

        public static bool TriggerOn(IMyTerminalBlock block)
        {
            var on = block.GetProperty("WC_Shoot") as ITerminalProperty<bool>;
            return on != null && on.GetValue(block);
        }

        public static bool FiresByMouse(IMyTerminalBlock block)
        {
            var mode = block.GetProperty("WC_Shoot Mode") as ITerminalProperty<long>;
            var control = block.GetProperty("WC_ControlModes") as ITerminalProperty<long>;
            if ((mode == null || mode.GetValue(block) != 1) && (control == null || control.GetValue(block) != 1))
                return false;
            return _me != null && _me.Pilots(block);
        }

        // players who control something on the bay's ship, in _players
        private bool Pilots(IMyTerminalBlock block)
        {
            _players.Clear();
            MyAPIGateway.Players.GetPlayers(_players, p =>
            {
                var seat = p.Controller == null || p.Controller.ControlledEntity == null ? null : p.Controller.ControlledEntity.Entity as IMyCubeBlock;
                return seat != null && !p.IsBot && seat.CubeGrid.IsSameConstructAs(block.CubeGrid);
            });
            return _players.Count > 0;
        }

        // ---- Network ----

        private static byte[] Packet(byte kind, long id, params byte[] rest)
        {
            var data = new byte[9 + rest.Length];
            data[0] = kind;
            Array.Copy(BitConverter.GetBytes(id), 0, data, 1, 8);
            Array.Copy(rest, 0, data, 9, rest.Length);
            return data;
        }

        private static byte[] StateOf(byte kind, IMyTerminalBlock block, BombBayDoors doors)
        {
            return Packet(kind, block.EntityId, (byte)(doors.WantOpen ? 1 : 0), (byte)(doors.Unlocked ? 1 : 0), doors.Travel);
        }

        public static void Ask(IMyTerminalBlock block)
        {
            MyAPIGateway.Multiplayer.SendMessageToServer(Channel, Packet(AskState, block.EntityId), true);
        }

        public static void Tell(IMyTerminalBlock block, BombBayDoors doors)
        {
            if (MyAPIGateway.Multiplayer.MultiplayerActive)
                MyAPIGateway.Multiplayer.SendMessageToOthers(Channel, StateOf(State, block, doors), true);
        }

        public static void TellPilots(IMyTerminalBlock block, bool opening)
        {
            if (_me == null || !_me.Pilots(block))
                return;
            foreach (var pilot in _me._players)
            {
                if (!MyAPIGateway.Utilities.IsDedicated && pilot.SteamUserId == MyAPIGateway.Multiplayer.MyId)
                    _me.Note(opening);
                else
                    MyAPIGateway.Multiplayer.SendMessageTo(Channel, Packet(Refused, block.EntityId, (byte)(opening ? 1 : 0)), pilot.SteamUserId, true);
            }
        }

        // one line for all bays of a plane, at most every two seconds
        private void Note(bool opening)
        {
            if ((DateTime.UtcNow - _lastNote).TotalSeconds < 2)
                return;
            _lastNote = DateTime.UtcNow;
            MyAPIGateway.Utilities.ShowNotification(opening ? "Bay doors not fully open yet" : "Bay doors closed", 1500, "Red");
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            if (data == null || data.Length < 9)
                return;
            IMyEntity entity;
            if (!MyAPIGateway.Entities.TryGetEntityById(BitConverter.ToInt64(data, 1), out entity))
                return;
            var block = entity as IMyTerminalBlock;
            var doors = DoorsOf(block);
            if (doors == null)
                return;

            if (MyAPIGateway.Session.IsServer)
            {
                if (data[0] == WishOpen || data[0] == WishClosed)
                {
                    if (block.HasPlayerAccess(MyAPIGateway.Players.TryGetIdentityId(sender)))
                        doors.Switch(data[0] == WishOpen);
                }
                else if (data[0] == AskState)
                    MyAPIGateway.Multiplayer.SendMessageTo(Channel, StateOf(FirstState, block, doors), sender, true);
                return;
            }
            if (!fromServer)
                return;
            if (data[0] == Refused && data.Length == 10)
                Note(data[9] == 1);
            else if ((data[0] == State || data[0] == FirstState) && data.Length == 12)
            {
                doors.Take(data[9] == 1, data[10] == 1);
                if (data[0] == FirstState)
                    doors.SetTravel(data[11]);
            }
        }

        // ---- Terminal, toolbar and scripts ----

        private static BombBayDoors DoorsOf(IMyTerminalBlock block)
        {
            return block == null || block.GameLogic == null ? null : block.GameLogic.GetAs<BombBayDoors>();
        }

        private static bool IsBay(IMyTerminalBlock block)
        {
            return DoorsOf(block) != null;
        }

        private static bool IsOpen(IMyTerminalBlock block)
        {
            var doors = DoorsOf(block);
            return doors != null && doors.WantOpen;
        }

        private static void Wish(IMyTerminalBlock block, bool open)
        {
            var doors = DoorsOf(block);
            if (doors == null)
                return;
            if (MyAPIGateway.Session.IsServer)
                doors.Switch(open);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(Channel, Packet(open ? WishOpen : WishClosed, block.EntityId), true);
        }

        // Done once, by the first bay that finds WeaponCore's own controls. All its sorter weapons share one list, and whatever WeaponCore
        // finds there before it adds its own, it takes from every weapon and leaves on plain conveyor sorters.
        public static void AddControls(IMyTerminalBlock bay)
        {
            if (_me == null || _me._switch != null || bay.GetProperty("WC_Shoot") == null)
                return;
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlOnOffSwitch, IMyConveyorSorter>("BayDoors");
            c.Title = MyStringId.GetOrCompute("Bay doors");
            c.Tooltip = MyStringId.GetOrCompute("Bombs drop only while the doors are fully open. The bay loads and reloads with the doors closed too.");
            c.OnText = MyStringId.GetOrCompute("Open");
            c.OffText = MyStringId.GetOrCompute("Close");
            c.SupportsMultipleBlocks = true;
            c.Visible = IsBay;
            c.Enabled = IsBay;
            c.Getter = IsOpen;
            c.Setter = Wish;
            MyAPIGateway.TerminalControls.AddControl<IMyConveyorSorter>(c);
            _me._switch = c;
            MyAPIGateway.TerminalControls.CustomControlGetter += _me.ShowSwitch;

            AddAction("BayDoors_Toggle", "Bay doors Open/Close", "Toggle", b => Wish(b, !IsOpen(b)));
            AddAction("BayDoors_Open", "Bay doors Open", "SwitchOn", b => Wish(b, true));
            AddAction("BayDoors_Close", "Bay doors Close", "SwitchOff", b => Wish(b, false));
        }

        private static void AddAction(string id, string name, string icon, Action<IMyTerminalBlock> act)
        {
            var a = MyAPIGateway.TerminalControls.CreateAction<IMyConveyorSorter>(id);
            a.Name = new StringBuilder(name);
            a.Icon = @"Textures\GUI\Icons\Actions\" + icon + ".dds";
            a.ValidForGroups = true;
            a.Enabled = IsBay;
            a.Action = act;
            a.Writer = (b, text) =>
            {
                var doors = DoorsOf(b);
                if (doors != null)
                    text.Append(doors.Status);
            };
            MyAPIGateway.TerminalControls.AddAction<IMyConveyorSorter>(a);
        }

        // right below the block's On/Off switch
        private void ShowSwitch(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            if (!IsBay(block))
                return;
            controls.Remove(_switch);
            controls.Insert(controls.FindIndex(c => c.Id == "OnOff") + 1, _switch);
        }
    }
}
