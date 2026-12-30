using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using MyObjectBuilder_ConveyorSorter = Sandbox.Common.ObjectBuilders.MyObjectBuilder_ConveyorSorter;

namespace WitM_CarrierElevator
{
    // An aircraft the lifts can carry. To add one: its ammo in Weapon.cs, its parked parts in Animations.cs, and an entry in Effects.Hangar.
    public class Aircraft
    {
        public string TakeOff, Fight, Landing; // the rounds of its flight, one after the other
        public string Deed; // the ammo item it is loaded as
        public string Parked, Propeller; // its parts in the lift's model
        public string Models; // what the file names of its models start with
        public EngineSounds Engine;
        public bool Bomber; // attacks ships and bases only
        public Vector3? Paint; // for models of the game's paintable metal. As the game stores it: hue, saturation - 0.8, value - 0.45
    }

    // The elevators' one script: what WeaponCore cannot do. It moves no parts. On the server:
    // - Deeds: a plane that has landed goes back into its lift. One that was shot down is lost. A plane that was out when the world was last
    //   saved is back in its lift when the world loads again, see Deeds.cs.
    // - Targets: a lift with a bomber on it aims at ships and bases, not at planes.
    // On the server and each player's PC:
    // - No landing follows a plane that was shot down.
    // - Recall: the button that sends a lift's planes home, see Recall.cs.
    // On each player's own PC:
    // - Lift: only the aircraft that is loaded stands on it. WeaponCore moves, shows and hides all of them alike.
    // - Planes: their paint, and the fade-out of a landed one.
    // - Engine start: WeaponCore has one start sound for all aircraft, so it only reports when a start begins and ends.
    // - Sound: WeaponCore reports where each plane is and how fast it flies, and every shot of its guns. EnginePlane.cs and
    //   GunSounds.cs play them.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class Effects : MySessionComponentBase
    {
        // false = back to the plain sounds WeaponCore plays by itself (constant pitch).
        public const bool ScriptedSound = true;

        const long WeaponCoreChannel = 67549756549;
        const int LiftTicks = 60; // how often the lifts are looked at
        public const int FadeTicks = 30; // how long the last landing stage takes
        const string LandedModel = "_Landed.mwm"; // only that stage may use the file

        static readonly Aircraft[] Hangar =
        {
            new Aircraft
            {
                TakeOff = "Re.2001 Fighter", Fight = "Re.2001 Fighter Airborne", Landing = "Re.2001 Landing", Deed = "WitM_Ammo_Re2001",
                Parked = "Plane", Propeller = "PlaneProp", Models = "WitM_CarrierElevator_Plane", Engine = EngineSounds.Griffon,
            },
            new Aircraft
            {
                TakeOff = "V-156 Dive Bomber", Fight = "V-156 Dive Bomber Airborne", Landing = "V-156 Landing", Deed = "WitM_Ammo_V156FBomber",
                Parked = "V156", Propeller = "V156Prop", Models = "WitM_CarrierElevator_V156", Engine = EngineSounds.Wildcat, Bomber = true, Paint = new Vector3(0.57f, -0.52f, -0.03f),
            },
        };

        const double AdoptDistance = 150;
        const double LandedSpeed = EnginePlane.RollSpeed + 1; // m/s: only the arrestor wire makes a plane this slow
        const double HandOverSpeed = EnginePlane.HandOverSpeed + 3; // m/s: a landing that starts faster follows a plane that was shot down

        // The planes among everything a lift fires, and the part of the flight each round is.
        const int TakeOff = 0, Fight = 1, Landing = EnginePlane.Landing;
        static readonly Dictionary<string, int> PlaneRounds = new Dictionary<string, int>();
        static readonly Dictionary<string, EngineSounds> Engines = new Dictionary<string, EngineSounds>(); // of each of those rounds
        static readonly List<MyEntity> Lifts = new List<MyEntity>();
        static readonly Dictionary<MyEntity, EngineStart> Starts = new Dictionary<MyEntity, EngineStart>();
        static readonly Dictionary<long, LiftDeeds> Deeds = new Dictionary<long, LiftDeeds>(); // on the server, by the lift's id
        static readonly Dictionary<MyEntity, Aircraft> AimsFor = new Dictionary<MyEntity, Aircraft>(); // what was loaded when its targets were last set

        static PlaneRecall Recall;

        readonly List<EnginePlane> _planes = new List<EnginePlane>();
        readonly Stack<EnginePlane> _spare = new Stack<EnginePlane>();
        GunSounds _guns;
        Action<MyEntity, int, Action<long, int, ulong, long, Vector3D, bool>> _addMonitor, _removeMonitor;
        Func<ulong, MyTuple<Vector3D, Vector3D, float, float, long, string>> _getState;
        Action<ulong, MyTuple<bool, Vector3D, Vector3D, float>> _setState;
        Action<MyEntity, int, Action<int, bool>> _addEvents, _removeEvents;
        Func<MyEntity, int, string> _getAmmo;
        Action<long, int, ulong, long, Vector3D, bool> _onRound;
        bool _server, _player, _sound; // whose work this PC does; an error ends the sounds
        int _tick;
        Vector3D _listenerVelocity;

        internal static void AddLift(MyEntity lift)
        {
            if (Lifts.Contains(lift))
                return;
            Lifts.Add(lift);
            if (MyAPIGateway.Session.IsServer)
                Deeds[lift.EntityId] = new LiftDeeds(lift);
        }

        internal static void RemoveLift(MyEntity lift)
        {
            Lifts.Remove(lift);
            AimsFor.Remove(lift);
            Deeds.Remove(lift.EntityId);
            EngineStart start;
            if (Starts.TryGetValue(lift, out start))
                start.Silence();
            Starts.Remove(lift);
        }

        public override void LoadData()
        {
            _server = MyAPIGateway.Session.IsServer;
            _player = !MyAPIGateway.Utilities.IsDedicated;
            _sound = _player && ScriptedSound;
            PlaneRounds.Clear();
            Engines.Clear();
            for (int i = 0; i < Hangar.Length; i++)
            {
                PlaneRounds[Hangar[i].TakeOff] = TakeOff;
                PlaneRounds[Hangar[i].Fight] = Fight;
                PlaneRounds[Hangar[i].Landing] = Landing;
                Engines[Hangar[i].TakeOff] = Engines[Hangar[i].Fight] = Engines[Hangar[i].Landing] = Hangar[i].Engine;
            }
            _onRound = OnRound;
            Recall = new PlaneRecall();
            if (_player)
            {
                _guns = new GunSounds();
                MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            }
            MyAPIGateway.Utilities.RegisterMessageHandler(WeaponCoreChannel, OnWeaponCore);
            MyAPIGateway.Utilities.SendModMessage(WeaponCoreChannel, "ApiEndpointRequest");
        }

        protected override void UnloadData()
        {
            if (_player)
                MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
            MyAPIGateway.Utilities.UnregisterMessageHandler(WeaponCoreChannel, OnWeaponCore);
            Recall?.Close();
            Recall = null;
            _server = _player = _sound = false;
            SilenceAll();
            _spare.Clear();
            _addMonitor = _removeMonitor = null;
            _addEvents = _removeEvents = null;
            _getState = null;
            _setState = null;
            _getAmmo = null;
            Lifts.Clear();
            Starts.Clear();
            AimsFor.Clear();
            Deeds.Clear();
        }

        void OnWeaponCore(object message)
        {
            var api = message as IReadOnlyDictionary<string, Delegate>;
            if (api == null)
                return;
            Delegate add, remove, state, end, ammo, listen, unlisten;
            if (api.TryGetValue("GetActiveAmmoBase", out ammo))
                _getAmmo = ammo as Func<MyEntity, int, string>;
            if (api.TryGetValue("SetProjectileState", out end))
                _setState = end as Action<ulong, MyTuple<bool, Vector3D, Vector3D, float>>;
            if (api.TryGetValue("RegisterEventMonitor", out listen) && api.TryGetValue("UnRegisterEventMonitor", out unlisten))
            {
                _addEvents = listen as Action<MyEntity, int, Action<int, bool>>;
                _removeEvents = unlisten as Action<MyEntity, int, Action<int, bool>>;
            }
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
                    Recall.Ended(id);
                    if (_server)
                    {
                        TakeBack(lift, id);
                        DeedsOf(lift)?.Ended(id);
                    }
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
                var plane = PlaneRounds.TryGetValue(state.Item6, out leg);
                if (plane && leg == Landing && state.Item2.LengthSquared() > HandOverSpeed * HandOverSpeed)
                {
                    _setState?.Invoke(id, new MyTuple<bool, Vector3D, Vector3D, float>(true, Vector3D.Zero, Vector3D.Zero, 0)); // ends it
                    return;
                }
                if (_server && plane)
                    DeedsOf(lift)?.Started(id, DeedOf(state.Item6));
                if (plane && leg == TakeOff)
                    Recall.TookOff(lift, id);
                else if (plane && leg == Fight)
                    Recall.ClimbedOut(lift, id);
                if (!_sound)
                    return;
                if (!plane)
                {
                    _guns.Fired(state.Item6, ref position);
                    return;
                }
                if (leg > TakeOff && Adopt(lift, id, position, leg))
                    return;
                var engine = _spare.Count > 0 ? _spare.Pop() : new EnginePlane();
                engine.Start(Engines[state.Item6], leg == TakeOff ? TuneOf(lift) : EngineSounds.NextTune(), lift, id, leg, position);
                _planes.Add(engine);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // A plane goes on at the pitch its engine started with.
        static int TuneOf(long lift)
        {
            EngineStart start;
            var block = MyAPIGateway.Entities.GetEntityById(lift) as MyEntity;
            return block != null && Starts.TryGetValue(block, out start) ? start.Tune : EngineSounds.NextTune();
        }

        static LiftDeeds DeedsOf(long lift)
        {
            LiftDeeds deeds;
            return Deeds.TryGetValue(lift, out deeds) ? deeds : null;
        }

        // The deed of the plane that flies this round.
        internal static string DeedOf(string round)
        {
            for (int i = 0; i < Hangar.Length; i++)
            {
                if (Hangar[i].TakeOff == round || Hangar[i].Fight == round || Hangar[i].Landing == round)
                    return Hangar[i].Deed;
            }
            return null;
        }

        // A round has ended. If it was a plane that rolled out on the deck, its deed goes back into the lift that launched it.
        void TakeBack(long lift, ulong id)
        {
            var state = _getState(id);
            if (state.Item6 == null || state.Item4 <= 0 || state.Item2.LengthSquared() > LandedSpeed * LandedSpeed)
                return; // Item4: what is left of its health
            for (int i = 0; i < Hangar.Length; i++)
            {
                if (Hangar[i].Landing != state.Item6)
                    continue;
                var block = MyAPIGateway.Entities.GetEntityById(lift);
                if (block != null)
                    DeedsOf(lift)?.Return(Hangar[i].Deed);
                return;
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
            _tick++;
            if (_getAmmo != null && _tick % LiftTicks == 0)
            {
                for (int i = 0; i < Lifts.Count; i++)
                {
                    Recall.AddControls(Lifts[i]);
                    if (_server)
                        PickTargets(Lifts[i]);
                    if (_player)
                        ShowLoaded(Lifts[i]);
                }
            }
            if (_getState == null || _addMonitor == null || _removeMonitor == null)
                return;
            if (_server)
                KeepDeeds();
            if (_tick % LiftTicks == 0)
                Recall.Check(_getState);
            Recall.Update(_getState, _setState);
            try
            {
                // WeaponCore forgets who listens when it rebuilds a lift (a grid splits or merges), so sign up again.
                if (_tick % LiftTicks == 0)
                {
                    for (int i = 0; i < Lifts.Count; i++)
                    {
                        _removeMonitor(Lifts[i], 0, _onRound);
                        _addMonitor(Lifts[i], 0, _onRound);
                        if (_sound)
                            ListenForStart(Lifts[i]);
                    }
                }
                if (!_sound)
                    return;
                foreach (var start in Starts.Values)
                    start.Update();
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

                EnginePlane.CountCrowd();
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

        void KeepDeeds()
        {
            foreach (var deeds in Deeds.Values)
            {
                if (_tick % LiftTicks == 0 && _addEvents != null && _removeEvents != null)
                {
                    deeds.GetAmmo = _getAmmo;
                    _removeEvents(deeds.Lift, 0, deeds.OnEvent);
                    _addEvents(deeds.Lift, 0, deeds.OnEvent);
                    deeds.Check(_getState);
                }
                deeds.Save();
            }
        }

        void ListenForStart(MyEntity lift)
        {
            if (_addEvents == null || _removeEvents == null)
                return;
            EngineStart start;
            if (!Starts.TryGetValue(lift, out start))
                Starts[lift] = start = new EngineStart(this, lift);
            _removeEvents(lift, 0, start.OnEvent);
            _addEvents(lift, 0, start.OnEvent);
        }

        // The engine start on one lift, played as WeaponCore would play it.
        class EngineStart
        {
            const int PreFire = 8; // WeaponCore's number for the time between the click and the launch
            const int LaunchTicks = 300; // EngineStartTicks in Weapon.cs
            const int LongestTicks = 330;

            public readonly Action<int, bool> OnEvent; // one object, or WeaponCore could not find it again to remove it
            readonly Effects _effects;
            readonly MyEntity _lift;
            readonly MyEntity3DSoundEmitter _emitter;
            MySoundPair _playing;
            int _reported, _begins;
            bool _begun;

            public int Tune { get; private set; }

            public EngineStart(Effects effects, MyEntity lift)
            {
                _effects = effects;
                _lift = lift;
                _emitter = new MyEntity3DSoundEmitter(lift);
                OnEvent = Changed;
            }

            void Changed(int trigger, bool on)
            {
                if (trigger != PreFire)
                    return;
                if (!on)
                {
                    Stop();
                    return;
                }
                EngineSounds engine;
                if (!_effects._sound || _effects._getAmmo == null || !Engines.TryGetValue(_effects._getAmmo(_lift, 0) ?? "", out engine))
                    return;
                engine.Load();
                Tune = EngineSounds.NextTune();
                _playing = engine.Start[Tune];
                _begun = false;
                _reported = _effects._tick;
                // At a higher pitch the recording is over sooner. It begins that much later, up to 0.2 s, so its last rev still meets the launch.
                _begins = _reported + (int)Math.Max(0, LaunchTicks * (1 - 1 / EngineSounds.Tunes[Tune]));
            }

            public void Update()
            {
                if (_playing == null)
                    return;
                if (!_begun && _effects._tick >= _begins) // the report may come after this tick's update
                {
                    _begun = true;
                    _emitter.PlaySound(_playing, true);
                }
                else if (_effects._tick - _reported > LongestTicks)
                    Stop(); // a lift that WeaponCore rebuilds during a start (its grid splits or merges) never reports the end
            }

            // Fades out at once: the run-up of the plane takes over in this moment.
            void Stop()
            {
                if (_playing == null)
                    return;
                if (_emitter.IsPlaying)
                {
                    _emitter.StopSound(true);
                    _emitter.PlaySound(_playing, false, true, false, false, true);
                }
                _playing = null;
            }

            public void Silence()
            {
                _emitter.StopSound(true);
                _playing = null;
            }
        }

        // A plane starts with the target its lift aims at, and a bomber that starts with a plane for a target never bombs. So when a bomber is
        // loaded, this turns the lift's "Projectiles" switch off, and on again for the next fighter. In between it is the player's.
        void PickTargets(MyEntity lift)
        {
            var ammo = _getAmmo(lift, 0);
            Aircraft before;
            AimsFor.TryGetValue(lift, out before);
            for (int i = 0; i < Hangar.Length; i++)
            {
                if (Hangar[i].TakeOff != ammo || Hangar[i] == before)
                    continue;
                var block = lift as IMyTerminalBlock;
                var planes = block?.GetProperty("WC_Projectiles")?.AsBool();
                if (planes == null)
                    return; // WeaponCore has not made its switches yet
                AimsFor[lift] = Hangar[i];
                if ((Hangar[i].Bomber || before != null && before.Bomber) && planes.GetValue(block) == Hangar[i].Bomber)
                    planes.SetValue(block, !Hangar[i].Bomber);
                return;
            }
        }

        // Only the aircraft that is loaded stands on the lift. WeaponCore hides the parked plane when it takes off and while the platform goes
        // down. After a change of ammo the other aircraft waits for that, so no plane turns into another in sight.
        void ShowLoaded(MyEntity lift)
        {
            var ammo = _getAmmo(lift, 0);
            Aircraft loaded = null;
            MyEntitySubpart plane = null, propeller = null;
            for (int i = 0; i < Hangar.Length && loaded == null; i++)
            {
                if (Hangar[i].TakeOff == ammo && FindParked(lift, Hangar[i], out plane, out propeller))
                    loaded = Hangar[i];
            }
            if (loaded == null)
                return;
            Paint(plane.Render, loaded.Paint); // painting the block paints its parts too
            Paint(propeller.Render, loaded.Paint);

            MyEntitySubpart other, itsPropeller;
            for (int i = 0; i < Hangar.Length && !plane.Render.Visible; i++)
            {
                if (Hangar[i] != loaded && FindParked(lift, Hangar[i], out other, out itsPropeller)
                    && other.Render.Visible && other.Render.IsRenderObjectAssigned(0))
                    return;
            }
            for (int i = 0; i < Hangar.Length; i++)
            {
                if (Hangar[i] == loaded || !FindParked(lift, Hangar[i], out other, out itsPropeller))
                    continue;
                Show(other.Render, false);
                Show(itsPropeller.Render, false);
            }
            Show(plane.Render, true);
            Show(propeller.Render, true);
        }

        static bool FindParked(MyEntity lift, Aircraft aircraft, out MyEntitySubpart plane, out MyEntitySubpart propeller)
        {
            propeller = null;
            return lift.TryGetSubpart(aircraft.Parked, out plane) && plane.TryGetSubpart(aircraft.Propeller, out propeller);
        }

        static void Show(MyRenderComponentBase part, bool show)
        {
            if (part.Visible == show)
                return;
            part.Visible = show;
            part.CastShadows = show;
        }

        static void Paint(MyRenderComponentBase part, Vector3? color)
        {
            if (color == null || part.EnableColorMaskHsv && part.ColorMaskHsv == color.Value)
                return;
            part.EnableColorMaskHsv = true;
            part.ColorMaskHsv = color.Value;
        }

        // The models of the planes in flight. WeaponCore makes each once and uses it again for later planes, so once is enough.
        void OnEntityAdd(IMyEntity entity)
        {
            var model = entity?.Model?.AssetName;
            if (model == null || !model.StartsWith(ModContext.ModPath, StringComparison.OrdinalIgnoreCase))
                return;
            for (int i = 0; i < Hangar.Length; i++)
            {
                if (model.IndexOf(Hangar[i].Models, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                Paint(entity.Render, Hangar[i].Paint);
                if (model.EndsWith(LandedModel, StringComparison.OrdinalIgnoreCase))
                    entity.PositionComp.OnPositionChanged += new Fade { Render = entity.Render }.Moved;
                return;
            }
        }

        // A landed plane fades out as it rolls on, instead of vanishing at once. WeaponCore cannot fade a flying round's model, and the
        // game's own fade leaves it standing where the round ended. The game calls this as the model moves: nothing runs without a landing.
        class Fade
        {
            public MyRenderComponentBase Render;

            int _start = -3 * FadeTicks;

            public void Moved(MyPositionComponentBase position)
            {
                var now = MyAPIGateway.Session.GameplayFrameCounter;
                if (now - _start > 2 * FadeTicks)
                    _start = now; // the next plane
                Render.Transparency = Math.Min(1f, (now - _start) / (float)FadeTicks);
                Render.UpdateTransparency();
            }
        }

        // An error ends the plane sounds, not the game, and not the deeds. The log says why.
        void Fail(Exception e)
        {
            _sound = false;
            MyLog.Default.WriteLineAndConsole("Carrier Elevator: error, plane sounds switched off: " + e);
            SilenceAll();
        }

        void SilenceAll()
        {
            for (int i = 0; i < _planes.Count; i++)
                _planes[i].Silence();
            _planes.Clear();
            foreach (var start in Starts.Values)
                start.Silence();
            _guns?.Silence();
        }
    }

    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false, "WitM_CarrierElevator", "WitM_CarrierElevator_Short")]
    public class EffectsLift : MyGameLogicComponent
    {
        // The game may load grids on several threads at once; the next frame is on the game's own.
        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            Effects.AddLift((MyEntity)Entity);
        }

        public override void Close()
        {
            Effects.RemoveLift((MyEntity)Entity);
        }
    }
}
