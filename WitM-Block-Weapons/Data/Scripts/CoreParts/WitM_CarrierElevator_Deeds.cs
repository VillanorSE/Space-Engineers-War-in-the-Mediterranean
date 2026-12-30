using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame;
using VRageMath;

namespace WitM_CarrierElevator
{
    // The planes one lift has out, on the server, so that no restart or crash loses one. WeaponCore saves neither a plane in the air nor the
    // deed of one that is on its way up. This list is kept on the block. The game saves that together with the block's inventory, so the two
    // always match: whatever was out in that save comes back as deeds.
    public class LiftDeeds
    {
        static readonly Guid Mark = new Guid("180f0778-be54-47c3-9315-b7e0ebb6ae7f"); // also in EntityComponents_WitM_CarrierElevator.sbc
        const int Reloading = 0; // WeaponCore's number for the time a plane is on its way up

        public readonly MyEntity Lift;
        public readonly Action<int, bool> OnEvent; // one object, or WeaponCore could not find it again to remove it
        public Func<MyEntity, int, string> GetAmmo; // WeaponCore's

        readonly Dictionary<ulong, string> _out = new Dictionary<ulong, string>(); // WeaponCore's number of the round: the plane's deed
        readonly List<string> _waiting = new List<string>(); // deeds that go back into the lift as soon as it has room
        readonly List<ulong> _gone = new List<ulong>();
        string _raising; // the deed WeaponCore has taken out of the inventory for the plane that is on its way up
        bool _changed;

        public LiftDeeds(MyEntity lift)
        {
            Lift = lift;
            OnEvent = Changed;
            Load();
        }

        // In creative mode a launch uses up nothing.
        static bool Free => MyAPIGateway.Session.CreativeMode || MyAPIGateway.Session.SessionSettings.InfiniteAmmo;

        // A flight is three rounds one after the other. Each is a new number, and the old one ends in the same tick.
        public void Started(ulong round, string deed)
        {
            if (deed == null || Free)
                return;
            _out[round] = deed;
            _changed = true;
        }

        public void Ended(ulong round)
        {
            _changed |= _out.Remove(round);
        }

        public void Return(string deed)
        {
            if (Free)
                return;
            _waiting.Add(deed);
            _changed = true;
            GiveBack();
        }

        void Changed(int trigger, bool on)
        {
            if (trigger != Reloading)
                return;
            _raising = on && !Free ? Effects.DeedOf(GetAmmo?.Invoke(Lift, 0)) : null;
            _changed = true;
        }

        // WeaponCore reports no end for a plane whose lift it rebuilds in that moment (a grid splits or merges).
        public void Check(Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> getState)
        {
            _gone.Clear();
            foreach (var round in _out.Keys)
            {
                if (getState(round).Item6 == null)
                    _gone.Add(round);
            }
            for (int i = 0; i < _gone.Count; i++)
                Ended(_gone[i]);
            GiveBack();
        }

        void GiveBack()
        {
            var inventory = _waiting.Count > 0 && Lift.HasInventory ? ((VRage.ModAPI.IMyEntity)Lift).GetInventory() : null;
            if (inventory == null)
                return;
            for (int i = _waiting.Count - 1; i >= 0; i--)
            {
                if (!inventory.CanItemsBeAdded(1, MyItemType.MakeAmmo(_waiting[i])))
                    continue;
                inventory.AddItems(1, new MyObjectBuilder_AmmoMagazine { SubtypeName = _waiting[i] });
                _waiting.RemoveAt(i);
                _changed = true;
            }
        }

        // The lift's id, then every deed that is out. The id is there because blueprints and pasted ships copy the list too: a copy's lift has
        // another one, and gets nothing.
        public void Save()
        {
            if (!_changed)
                return;
            _changed = false;
            var list = new StringBuilder().Append(Lift.EntityId);
            foreach (var deed in _out.Values)
                list.Append('|').Append(deed);
            for (int i = 0; i < _waiting.Count; i++)
                list.Append('|').Append(_waiting[i]);
            if (_raising != null)
                list.Append('|').Append(_raising);
            if (Lift.Storage == null)
                Lift.Storage = new MyModStorageComponent();
            Lift.Storage[Mark] = list.ToString();
        }

        void Load()
        {
            string saved;
            if (Lift.Storage == null || !Lift.Storage.TryGetValue(Mark, out saved))
                return;
            var list = saved.Split('|');
            if (list[0] != Lift.EntityId.ToString())
                return;
            for (int i = 1; i < list.Length; i++)
                _waiting.Add(list[i]);
        }
    }
}
