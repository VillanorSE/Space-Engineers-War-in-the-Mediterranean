// Lets a bomb be seen falling from its own hook in a bomb bay. Looks only: the real bomb, its aim and its damage stay WeaponCore's.
//
// WeaponCore starts a bomb at the muzzle below the bay and moves it one tick ahead before it is first drawn (2.7 m at 160 m/s).
// This moves only the drawn model: it falls out of the bay from its hook, then drifts onto the real bomb within a second.
// WeaponCore puts the model back on the real bomb every tick, so without this script a drop just looks as it did before.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRageMath;
using static Scripts.Structure.WeaponDefinition.AnimationDef.PartAnimationSetDef;

namespace WitM.BombRack
{
    // the highest priority runs after WeaponCore, which hides the hung bomb in the same step
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation, int.MaxValue)]
    public class BombBayDrop : MySessionComponentBase
    {
        public const int MostBombs = 18;
        private const double BelowBay = -1.0;    // height in the bay at which a bomb is clear of it (its bottom is at -0.75)
        private const double LeastFall = 4;      // m/s2, so that a bomb leaves the bay in any manoeuvre
        private const int MergeTicks = 60;

        private class Drop
        {
            public ulong Id;
            public MyEntity Bay, Bomb;
            public string Model;
            public int Hung;                     // bombs drawn in the bay just before the drop, one bit each
            public int Age, Clear = -1;          // ticks since the drop, and the age at which it was clear of the bay
            public Matrix Hook;
            public double Start, Fall;
            public Vector3D Off, Drift;          // drawn bomb from the real one, and its change per tick
            public Quaternion Turn;
        }

        private static BombBayDrop _me;
        private readonly List<Drop> _drops = new List<Drop>();
        private readonly HashSet<IMyEntity> _found = new HashSet<IMyEntity>();
        private Action<long, int, ulong, long, Vector3D, bool> _onBomb;
        private Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>> _watch, _unwatch;
        private Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> _state;
        private Action<MyEntity, int, Action<int, bool>> _listen, _unlisten;
        private Func<MyEntity, int, bool, bool, bool> _ready;

        public override void LoadData()
        {
            if (MyAPIGateway.Utilities.IsDedicated)
                return;
            _onBomb = OnBomb;
            _me = this;
        }

        protected override void UnloadData()
        {
            _me = null;
        }

        public static void TakeApi(IReadOnlyDictionary<string, Delegate> api)
        {
            Delegate watch, unwatch, state, listen, unlisten, ready;
            if (_me == null || !api.TryGetValue("AddMonitorProjectile", out watch) || !api.TryGetValue("RemoveMonitorProjectile", out unwatch)
                || !api.TryGetValue("GetProjectileState", out state) || !api.TryGetValue("RegisterEventMonitor", out listen)
                || !api.TryGetValue("UnRegisterEventMonitor", out unlisten) || !api.TryGetValue("IsWeaponReadyToFireBase", out ready))
                return;
            _me._watch = watch as Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>>;
            _me._unwatch = unwatch as Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>>;
            _me._state = state as Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>>;
            _me._listen = listen as Action<MyEntity, int, Action<int, bool>>;
            _me._unlisten = unlisten as Action<MyEntity, int, Action<int, bool>>;
            _me._ready = ready as Func<MyEntity, int, bool, bool, bool>;
        }

        // called again and again: WeaponCore forgets it whenever it makes the bay anew
        public static void Watch(MyEntity bay)
        {
            if (_me == null || _me._watch == null || _me._unwatch == null || _me._state == null)
                return;
            _me._unwatch(bay, 0, _me._onBomb);
            _me._watch(bay, 0, _me._onBomb);
        }

        public static bool Listen(MyEntity bay, Action<int, bool> onEvent)
        {
            if (_me == null || _me._listen == null || _me._unlisten == null || _me._ready == null)
                return false;
            _me._unlisten(bay, 0, onEvent);
            _me._listen(bay, 0, onEvent);
            return true;
        }

        public static bool Ready(MyEntity bay)
        {
            return _me._ready(bay, 0, false, true);
        }

        private void OnBomb(long bayId, int part, ulong id, long hit, Vector3D at, bool start)
        {
            if (!start)
                return;
            string round = _state(id).Item6;
            if (round == null || !round.EndsWith("_HE") && !round.EndsWith("_AP"))    // the rest are second charges and splinters
                return;
            IMyEntity bay;
            if (!MyAPIGateway.Entities.TryGetEntityById(bayId, out bay))
                return;
            _drops.Add(new Drop
            {
                Id = id,
                Bay = (MyEntity)bay,
                Model = round.Substring(0, round.Length - 3) + ".mwm",
                Hung = Hung((MyEntity)bay),
            });
        }

        public static int Hung(MyEntity bay)
        {
            int hung = 0;
            for (int i = 0; i < MostBombs; i++)
            {
                MyEntitySubpart bomb;
                if (bay.TryGetSubpart("Bomb_" + (i + 1), out bomb) && bomb.Render.GetRenderObjectID() != uint.MaxValue)
                    hung |= 1 << i;
            }
            return hung;
        }

        public override void UpdateAfterSimulation()
        {
            for (int i = _drops.Count - 1; i >= 0; i--)
                if (!Move(_drops[i]))
                    _drops.RemoveAtFast(i);
        }

        // false once the drawn bomb is on the real one, or the real one is gone
        private bool Move(Drop d)
        {
            var state = _state(d.Id);
            if (string.IsNullOrEmpty(state.Item6))
                return false;
            Vector3D real = state.Item1;
            if (d.Age == 0 && !FindHook(d, real))
                return false;

            if (d.Clear < 0 && !d.Bay.MarkedForClose)
                InBay(d, real);
            else if (d.Clear < 0)
                d.Clear = d.Age;

            Vector3D off = d.Off;
            float s = 0;
            if (d.Clear >= 0)
            {
                s = (d.Age - d.Clear) / (float)MergeTicks;
                if (s >= 1)
                    return false;
                // starts with the speed the bomb left the bay with, ends still on the real bomb
                off = d.Off * ((2 * s - 3) * s * s + 1) + d.Drift * MergeTicks * (s * (s - 1) * (s - 1));
            }
            d.Age++;

            if (!FindBomb(d, real))
                return true;    // not on screen now
            MatrixD drawn = d.Bomb.PositionComp.WorldMatrixRef;
            var turn = Quaternion.Slerp(d.Turn, Quaternion.CreateFromRotationMatrix(drawn), s * s * (3 - 2 * s));
            drawn = MatrixD.CreateFromQuaternion(turn);
            drawn.Translation = real + off;
            d.Bomb.PositionComp.SetWorldMatrix(ref drawn, null, false, false, false);
            return true;
        }

        // the hook is where WeaponCore just hid a bomb
        private static bool FindHook(Drop d, Vector3D real)
        {
            int gone = d.Hung & ~Hung(d.Bay);
            for (int i = 0; i < MostBombs; i++)
            {
                MyEntitySubpart bomb;
                if ((gone & 1 << i) == 0 || !d.Bay.TryGetSubpart("Bomb_" + (i + 1), out bomb))
                    continue;
                d.Hook = bomb.PositionComp.LocalMatrixRef;
                var doors = d.Bay.GameLogic == null ? null : d.Bay.GameLogic.GetAs<BombBayDoors>();
                if (doors != null)
                    doors.Hung.Dropped(i);
                d.Start = Vector3D.Transform(real, d.Bay.PositionComp.WorldMatrixInvScaled).Y;
                return true;
            }
            return false;
        }

        // straight down in the bay, as fast as the real bomb falls away from the plane
        private static void InBay(Drop d, Vector3D real)
        {
            double t = d.Age / 60.0;
            double fell = d.Start - Vector3D.Transform(real, d.Bay.PositionComp.WorldMatrixInvScaled).Y;
            d.Fall = Math.Max(Math.Max(d.Fall, fell), LeastFall / 2 * t * t);

            MatrixD at = d.Hook;
            at.Translation += new Vector3D(0, -d.Fall, 0);
            at *= d.Bay.PositionComp.WorldMatrixRef;
            Vector3D off = at.Translation - real;
            d.Drift = d.Age == 0 ? Vector3D.Zero : off - d.Off;
            d.Off = off;
            d.Turn = Quaternion.CreateFromRotationMatrix(at);
            if (d.Hook.Translation.Y - d.Fall < BelowBay)
                d.Clear = d.Age;
        }

        // WeaponCore's model of this bomb: it stands exactly on the real one until it is moved here
        private bool FindBomb(Drop d, Vector3D real)
        {
            if (IsBomb(d.Bomb, d, real))
                return true;
            d.Bomb = null;
            _found.Clear();
            MyAPIGateway.Entities.GetEntities(_found, e => d.Bomb == null && IsBomb(e as MyEntity, d, real) && (d.Bomb = (MyEntity)e) != null);
            _found.Clear();
            return d.Bomb != null;
        }

        private static bool IsBomb(MyEntity e, Drop d, Vector3D real)
        {
            var model = e == null ? null : ((IMyEntity)e).Model;
            return model != null && !e.MarkedForClose && e.InScene && Vector3D.DistanceSquared(e.PositionComp.WorldMatrixRef.Translation, real) < 1e-6
                && model.AssetName.EndsWith(d.Model, StringComparison.OrdinalIgnoreCase);
        }
    }

    // The bombs drawn in one bay on a player's PC on a server. There WeaponCore hides all of them as soon as the bay's cargo is
    // empty, though they are loaded, and shows an already loaded bay empty to a player who comes near.
    public class HungBombs
    {
        private readonly MyEntity _bay;
        private readonly Action<int, bool> _onEvent;
        private int _want = -1;     // one bit each, -1: leave it to WeaponCore
        private bool _wasReady;

        public HungBombs(MyEntity bay)
        {
            _bay = bay;
            _onEvent = OnEvent;
        }

        private void OnEvent(int what, bool on)
        {
            if (what == (int)EventTriggers.Reloading)
                _want = on ? -1 : int.MaxValue;
        }

        public void Dropped(int bomb)
        {
            if (_want >= 0)
                _want &= ~(1 << bomb);
        }

        // every 10 ticks, not on the server; canDrop: the doors are fully open and the bay works
        public void Update(bool canDrop)
        {
            if (!BombBayDrop.Listen(_bay, _onEvent))
                return;
            bool ready = BombBayDrop.Ready(_bay);
            if (ready && _want < 0 && BombBayDrop.Hung(_bay) == 0)
                _want = int.MaxValue;
            else if (_wasReady && !ready && canDrop && _want > 0)
                _want = 0;      // the last bomb is gone, also when this PC never saw it fall
            _wasReady = ready;
            if (_want < 0)
                return;
            int hung = BombBayDrop.Hung(_bay);
            for (int i = 0; i < BombBayDrop.MostBombs; i++)
            {
                MyEntitySubpart bomb;
                bool want = (_want & 1 << i) != 0;
                if (want == ((hung & 1 << i) != 0) || !_bay.TryGetSubpart("Bomb_" + (i + 1), out bomb))
                    continue;
                if (want)
                    bomb.Render.AddRenderObjects();
                else
                    bomb.Render.RemoveRenderObjects();
            }
        }
    }
}
