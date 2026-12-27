using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using MyObjectBuilder_ConveyorSorter = Sandbox.Common.ObjectBuilders.MyObjectBuilder_ConveyorSorter;

namespace WitM_CarrierElevator
{
    // Sound only, on each player's own PC: nothing here moves a plane or goes over the network.
    // WeaponCore reports where each plane is and how fast it flies; EnginePlane.cs turns that into pitch and loudness.
    // It also reports every shot of their guns: see GunSounds.cs.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class EngineSound : MySessionComponentBase
    {
        // false = back to the plain sounds WeaponCore plays by itself (constant pitch), without this script.
        public const bool Scripted = true;

        const long WeaponCoreChannel = 67549756549;
        const int AttachTicks = 60;
        const double AdoptDistance = 150;

        // The planes among everything a lift fires, and the part of the flight each round is. Add new aircraft here.
        const int TakeOff = 0, Fight = 1, Landing = EnginePlane.Landing;
        static readonly Dictionary<string, int> PlaneRounds = new Dictionary<string, int>
        {
            { "Re.2001 Fighter", TakeOff },
            { "Re.2001 Landing Test", TakeOff },
            { "Re.2001 Fighter Airborne", Fight },
            { "Re.2001 Landing Test Airborne", Fight },
            { "Re.2001 Landing", Landing },
        };

        static readonly List<MyEntity> Lifts = new List<MyEntity>();

        readonly List<EnginePlane> _planes = new List<EnginePlane>();
        readonly Stack<EnginePlane> _spare = new Stack<EnginePlane>();
        GunSounds _guns;
        Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>> _addMonitor, _removeMonitor;
        Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> _getState;
        Action<long, int, ulong, long, Vector3D, bool> _onRound;
        bool _listening;
        int _tick;
        Vector3D _listenerVelocity;

        internal static void AddLift(MyEntity lift)
        {
            if (!Lifts.Contains(lift))
                Lifts.Add(lift);
        }

        internal static void RemoveLift(MyEntity lift)
        {
            Lifts.Remove(lift);
        }

        public override void LoadData()
        {
            if (!Scripted || MyAPIGateway.Utilities.IsDedicated)
                return;
            _onRound = OnRound;
            _guns = new GunSounds();
            _listening = true;
            MyAPIGateway.Utilities.RegisterMessageHandler(WeaponCoreChannel, OnWeaponCore);
            MyAPIGateway.Utilities.SendModMessage(WeaponCoreChannel, "ApiEndpointRequest");
        }

        protected override void UnloadData()
        {
            if (_listening)
                MyAPIGateway.Utilities.UnregisterMessageHandler(WeaponCoreChannel, OnWeaponCore);
            _listening = false;
            SilenceAll();
            _spare.Clear();
            _addMonitor = _removeMonitor = null;
            _getState = null;
            Lifts.Clear();
        }

        void OnWeaponCore(object message)
        {
            var api = message as IReadOnlyDictionary<string, Delegate>;
            if (api == null)
                return;
            Delegate add, remove, state;
            if (!api.TryGetValue("AddMonitorProjectile", out add) || !api.TryGetValue("RemoveMonitorProjectile", out remove)
                || !api.TryGetValue("GetProjectileState", out state))
                return;
            _addMonitor = add as Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>>;
            _removeMonitor = remove as Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>>;
            _getState = state as Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>>;
        }

        // Called for every round a lift fires, bullets included. WeaponCore does not catch errors here when a round ends.
        void OnRound(long lift, int part, ulong id, long target, Vector3D position, bool started)
        {
            try
            {
                if (!started)
                {
                    for (int i = 0; i < _planes.Count; i++)
                    {
                        if (_planes[i].Id == id)
                            _planes[i].End();
                    }
                    return;
                }
                var state = _getState(id);
                int leg;
                if (state.Item6 == null)
                    return;
                if (!PlaneRounds.TryGetValue(state.Item6, out leg))
                {
                    _guns.Fired(state.Item6, ref position);
                    return;
                }
                if (leg > TakeOff && Adopt(lift, id, position, leg))
                    return;
                var plane = _spare.Count > 0 ? _spare.Pop() : new EnginePlane();
                plane.Start(lift, id, leg, position);
                _planes.Add(plane);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // The climbing plane hands over to the fighter as a new round, and that one to the landing. The engine sound carries on
        // through that.
        bool Adopt(long lift, ulong id, Vector3D position, int leg)
        {
            EnginePlane best = null;
            var bestDistance = AdoptDistance * AdoptDistance;
            for (int i = 0; i < _planes.Count; i++)
            {
                var plane = _planes[i];
                if (plane.Leg != leg - 1 || plane.Lift != lift)
                    continue;
                var distance = Vector3D.DistanceSquared(plane.Position, position);
                if (distance < bestDistance)
                {
                    best = plane;
                    bestDistance = distance;
                }
            }
            if (best == null)
                return false;
            best.HandOver(id, leg);
            return true;
        }

        public override void UpdateAfterSimulation()
        {
            if (_getState == null || _addMonitor == null || _removeMonitor == null)
                return;
            try
            {
                // WeaponCore forgets who listens when it rebuilds a lift (a grid splits or merges), so sign up again.
                if (_tick++ % AttachTicks == 0)
                {
                    for (int i = 0; i < Lifts.Count; i++)
                    {
                        _removeMonitor(Lifts[i], 0, _onRound);
                        _addMonitor(Lifts[i], 0, _onRound);
                    }
                }
                var camera = MyAPIGateway.Session.Camera;
                if (camera == null)
                    return;
                var ear = camera.WorldMatrix.Translation;
                _guns.Update(ref ear); // a plane's last shots are still on their way when it is gone
                if (_planes.Count == 0)
                    return;

                // The player's own speed, not the camera's: turning the outside view must not bend the pitch.
                var rider = MyAPIGateway.Session.ControlledObject?.Entity?.GetTopMostParent()?.Physics;
                var velocity = rider == null ? Vector3D.Zero : (Vector3D)rider.LinearVelocity;
                _listenerVelocity += (velocity - _listenerVelocity) * 0.15;

                for (int i = _planes.Count - 1; i >= 0; i--)
                {
                    var plane = _planes[i];
                    if (!plane.Ended)
                    {
                        var state = _getState(plane.Id);
                        if (state.Item6 == null)
                            plane.End();
                        else
                            plane.Fly(ref state.Item1, ref state.Item2);
                    }
                    if (plane.Update(ref ear, ref _listenerVelocity))
                        continue;
                    plane.Silence();
                    _planes.RemoveAtFast(i);
                    _spare.Push(plane);
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // An error ends the plane sounds, not the game. The log says why.
        void Fail(Exception e)
        {
            _getState = null;
            MyLog.Default.WriteLineAndConsole("Carrier Elevator: plane sounds switched off: " + e);
            SilenceAll();
        }

        void SilenceAll()
        {
            for (int i = 0; i < _planes.Count; i++)
                _planes[i].Silence();
            _planes.Clear();
            _guns?.Silence();
        }
    }

    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false, "WitM_CarrierElevator")]
    public class EngineSoundLift : MyGameLogicComponent
    {
        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            EngineSound.AddLift((MyEntity)Entity);
        }

        public override void Close()
        {
            EngineSound.RemoveLift((MyEntity)Entity);
        }
    }
}
