using System;
using Sandbox.Game.Entities;
using VRageMath;

namespace WitM_CarrierElevator
{
    // The sounds of one kind of engine. They are looked up when first needed: the game must know its sounds by then.
    // To add one: its recordings in engine_sounds.py, and its other sounds in Audio_WitM_CarrierElevator.sbc.
    public class EngineSounds
    {
        // The second number is the engine speed the slow loop was recorded at, as a share of the fast one's.
        public static readonly EngineSounds Griffon = new EngineSounds("Engine", 0.85), Wildcat = new EngineSounds("Radial", 0.83);

        // Each plane keeps one of these pitches from the start to the shutdown, so that two at once don't sound like one recording heard
        // twice. In this order, planes that start one after the other are well apart. Keep in step with engine_pitch.py.
        public static readonly double[] Tunes = { 0.98, 1.02, 1, 1.04 };
        static int _nextTune;

        public readonly double SlowEngine;
        public MySoundPair[] Start, RunUp, Shutdown, ShutdownFar; // at each tune
        public MySoundPair[,] Slow, Away, Rear, Far;
        readonly string _name;

        EngineSounds(string name, double slowEngine)
        {
            _name = "WitM_CarrierElevator" + name;
            SlowEngine = slowEngine;
        }

        public void Load()
        {
            if (Start != null)
                return;
            Start = Tuned("Start");
            RunUp = Tuned("RunUp");
            Shutdown = Tuned("Shutdown");
            ShutdownFar = Tuned("ShutdownFar");
            Slow = EngineLoop.Sounds(_name + "Slow");
            Away = EngineLoop.Sounds(_name + "Away");
            Rear = EngineLoop.Sounds(_name + "Rear");
            Far = EngineLoop.Sounds(_name + "Far");
        }

        MySoundPair[] Tuned(string sound)
        {
            var sounds = new MySoundPair[Tunes.Length];
            for (int i = 0; i < sounds.Length; i++)
                sounds[i] = new MySoundPair(_name + sound + "T" + i);
            return sounds;
        }

        public static int NextTune()
        {
            _nextTune = (_nextTune + 1) % Tunes.Length;
            return _nextTune;
        }
    }

    // The engine sound of one plane: loops by engine speed and side (slow, fast, fast from behind) and a distant one. Each
    // plays at the pitch that the engine and the Doppler effect call for. A close, fast pass adds a recorded one on top.
    // Sound takes time to arrive: the plane is heard where it was when the sound left it, 3 seconds ago at 1 km. The loops
    // themselves never pause or skip for that.
    public class EnginePlane
    {
        const double HearingRange = 2000; // MaxDistance of the sounds
        const int RunUpTicks = 185; // until here only the recorded run-up plays (the first two take-off stages)
        const float FadeInTicks = 78; // as long as the fade-out in the run-up sound
        const int HandOverTicks = 3; // a round that ended may be followed by the next this much later
        const int StopTicks = 370; // room for the engine stop sound
        // A landed plane's engine shuts down as it starts to fade out: the loops give way to the shutdown sound, which is gone
        // 3 seconds later, 1.8 after the plane.
        const float LoopsOutTicks = 24, ShutdownHoldTicks = 60, ShutdownTicks = 180;
        // The recording is louder than the engine at full power, and an engine that stops should be quieter. From afar it is another recording, as
        // for the loops, but much sooner. Both also fade with distance by themselves.
        const float ShutdownLoudness = 0.55f;
        const double ShutdownNear = 40, ShutdownFar = 200;
        const double SpeedOfSound = 343;
        const int Remembered = 400; // ticks of flight: more than sound needs for the hearing range (350)
        // The run-up is heard without delay, so the delay grows from nothing, by half a tick per tick, to what it should be.
        const double DelayGrowth = 0.5;
        // Between the slow and the fast loop. The change-over takes half a second, and the two limits keep it from flickering.
        const double ToFast = 0.94, ToSlow = 0.9;
        const float ChangeOver = 1f / 30f;
        // Near and far change over between these distances, 6 seconds of flight, and are even half way.
        const double NearOnly = 200, FarOnly = 880;
        // Distant planes share the loudness of so many, or a dozen would sound like a beehive.
        const float CrowdOf = 2f;
        // A pass is heard within PassDistance (loudest within a third of it), above PassSpeed, once in PassPause ticks.
        const double PassDistance = 80, PassSpeed = 65;
        const double PassPeak = 0.45; // seconds from the start of a pass sound to its loudest moment (engine_sounds.py)
        const int PassPause = 300, PassTicks = 204;

        public const int Landing = 2;
        public const double ApproachSpeed = 60, FadeSpeed = 55; // m/s: only a plane that has landed is slower than the approach
        public const double HandOverSpeed = 66; // m/s: only a plane about to land is this slow in the air

        public ulong Id;
        public long Lift;
        public int Leg; // 0 take-off, 1 fight, 2 landing: each is a round of its own
        public bool Ended;
        public Vector3D Position;

        EngineSounds _sounds;
        int _tune;
        static int _flights;
        readonly EngineLoop _slow = new EngineLoop(), _away = new EngineLoop(), _rear = new EngineLoop(), _far = new EngineLoop(40);
        readonly EngineLoop[] _loops;
        readonly MyEntity3DSoundEmitter _runUp = new MyEntity3DSoundEmitter(null), _pass = new MyEntity3DSoundEmitter(null),
            _shutdown = new MyEntity3DSoundEmitter(null), _shutdownFar = new MyEntity3DSoundEmitter(null);
        static readonly MySoundPair[] PassSounds =
        {
            new MySoundPair("WitM_CarrierElevatorEnginePass1"), new MySoundPair("WitM_CarrierElevatorEnginePass2"),
            new MySoundPair("WitM_CarrierElevatorEnginePass3"), new MySoundPair("WitM_CarrierElevatorEnginePass4"),
        };
        static int _nextPass;
        static float _heard, _crowd; // the distant planes heard, this tick so far and last tick
        readonly Vector3D[] _positions = new Vector3D[Remembered], _velocities = new Vector3D[Remembered];
        Vector3D _velocity;
        int _age, _endedFor, _endAge, _stoppedFor;
        float _fade;
        int _landedAge, _shutFor; // the age at which it had landed, and for how long its shutdown has been heard
        int _rollStart;
        double _engine, _pitch, _delay, _mostDelay, _behind;
        float _fast, _dopplerShare;
        bool _goingFast;
        Vector3D _up;
        int _upAge;
        int _sincePass;
        float _passLoudness;

        public EnginePlane()
        {
            _loops = new[] { _slow, _away, _rear, _far };
        }

        public void Start(EngineSounds sounds, int tune, long lift, ulong id, int leg, Vector3D position)
        {
            sounds.Load();
            _sounds = sounds;
            _tune = tune;
            _flights = (_flights + 1) % 1000;
            _slow.Use(sounds.Slow, _flights);
            _away.Use(sounds.Away, _flights);
            _rear.Use(sounds.Rear, _flights);
            _far.Use(sounds.Far, _flights);
            var airborne = leg > 0;
            Lift = lift;
            Id = id;
            Leg = leg;
            Position = position;
            Ended = false;
            _landedAge = _shutFor = 0;
            _velocity = Vector3D.Zero;
            _age = _endedFor = _endAge = _stoppedFor = 0;
            _fade = airborne ? 1f : 0f;
            _engine = _pitch = _delay = _mostDelay = _behind = 0;
            _goingFast = airborne;
            _rollStart = _flights * 1483 % 2400; // the swell is 2400 ticks long: no two planes in a row are in step
            _sincePass = PassPause;
            _fast = _dopplerShare = _fade;
            _positions[0] = position;
            _velocities[0] = Vector3D.Zero;
            if (airborne)
                return;
            _runUp.SetPosition(position);
            _runUp.VolumeMultiplier = 1f;
            _runUp.PlaySound(_sounds.RunUp[_tune], true);
        }

        public void HandOver(ulong id, int leg)
        {
            Id = id;
            Leg = leg;
            Ended = false;
            _endedFor = 0;
        }

        public void End()
        {
            if (!Ended)
                _endAge = _age;
            Ended = true;
        }

        public void Fly(ref Vector3D position, ref Vector3D velocity)
        {
            Position = position;
            _velocity = velocity;
            if (Leg == Landing && _landedAge == 0 && velocity.LengthSquared() < (ApproachSpeed - 1) * (ApproachSpeed - 1))
                _landedAge = _age;
        }

        // Once a tick, before the planes.
        public static void CountCrowd()
        {
            _crowd += (_heard - _crowd) * 0.02f;
            _heard = 0f;
        }

        public void Silence()
        {
            for (int i = 0; i < _loops.Length; i++)
                _loops[i].Silence();
            _runUp.StopSound(true);
            _pass.StopSound(true);
            _shutdown.StopSound(true);
            _shutdownFar.StopSound(true);
        }

        // False when the plane is gone and quiet.
        public bool Update(ref Vector3D ear, ref Vector3D listenerVelocity)
        {
            _age++;
            if (Ended)
            {
                _endedFor++;
                if (_endedFor < HandOverTicks)
                    Position += _velocity / 60;
            }
            _positions[_age % Remembered] = Position;
            _velocities[_age % Remembered] = _velocity;

            var gone = Ended && _endedFor >= HandOverTicks;
            if (gone)
                _runUp.StopSound(true);
            else if (_age < RunUpTicks + FadeInTicks)
                _runUp.SetPosition(Position);
            if (Leg == 0 && _age < RunUpTicks)
                return !gone;

            // How long ago the sound that arrives now left the plane. Each round comes three times closer to the answer, and
            // the last tick's answer is a good start.
            _mostDelay = Math.Min(_mostDelay + DelayGrowth, Math.Min(_age, Remembered - 2));
            Vector3D source, velocity;
            for (int i = 0; i < 4; i++)
            {
                Remember(_delay, out source, out velocity);
                _delay = Math.Min((source - ear).Length() / SpeedOfSound * 60, _mostDelay);
            }
            Remember(_delay, out source, out velocity);
            var toPlane = source - ear;
            var distance = Math.Max(toPlane.Length(), 0.1);
            toPlane /= distance;

            // The engine is heard until the sound of its end arrives.
            if (_landedAge == 0 && (_stoppedFor > 0 || gone && _age - _delay >= _endAge))
            {
                var first = _stoppedFor++ == 0;
                for (int i = 0; i < _loops.Length; i++)
                {
                    if (first)
                        _loops[i].Stop();
                    _loops[i].Hold(ref source, ref toPlane);
                }
                return _stoppedFor < StopTicks;
            }
            if (_shutFor > 0 || _landedAge > 0 && _age - _delay >= _landedAge)
            {
                Shutdown(ref source, distance);
                if (_shutFor > ShutdownTicks)
                    return false;
                _fade = Math.Max(0f, _fade - 1f / LoopsOutTicks);
            }
            else
                _fade = Math.Min(1f, _fade + 1f / FadeInTicks);

            // Faster is higher, up to cruise at 120 m/s. Above that the propeller holds the engine back: 140 m/s 1.06. Up to 46 m/s,
            // the end of the take-off run, it rises faster, so the loops come in at the pitch of the recorded run-up. A climb
            // labours it more than a dive strains it.
            var speed = velocity.Length();
            var up = speed < 1 ? 0 : GravityUp(ref velocity) / speed;
            var engine = 0.55 + 0.0056 * Math.Min(speed, 46) + 0.0026 * MathHelper.Clamp(speed - 46, 0, 74) + 0.0028 * Math.Max(speed - 120, 0) - (up > 0 ? 0.12 : 0.06) * up;
            _engine = _engine == 0 ? engine : _engine + (engine - _engine) * 0.015;

            // Doppler: up to 1.4 on the way in, 0.8 on the way out. The run-up has none, so it grows from nothing over 5 seconds,
            // while the engine speeds up: at once, it sounds as if the engine slows down.
            _dopplerShare = Math.Min(1f, _dopplerShare + 1f / 300f);
            var opening = Vector3D.Dot(velocity - listenerVelocity, toPlane);
            var doppler = MathHelper.Clamp(SpeedOfSound / (SpeedOfSound + Math.Max(opening, -200)), 0.7, 1.5);
            doppler = 1 + (doppler - 1) * _dopplerShare;
            // No engine holds its speed to the hair: it wanders by half a percent, each plane's at its own time.
            var wander = 1 + 0.005 * Math.Sin((_rollStart + _age) / 130.0);
            var pitch = MathHelper.Clamp(_engine * doppler * EngineSounds.Tunes[_tune] * wander, EngineLoop.LowestPitch, EngineLoop.HighestPitch);
            var last = _pitch;
            // Close by, a pass bends the pitch within a second. Far off, a turn or a dive should be heard coming.
            var follow = MathHelper.Lerp(0.15, 0.02, MathHelper.Clamp((distance - 200) / 400, 0, 1));
            _pitch = _pitch == 0 ? pitch : _pitch + (pitch - _pitch) * follow;
            var rising = _pitch > last;

            if (_goingFast ? _engine < ToSlow : _engine > ToFast)
                _goingFast = !_goingFast;
            _fast = MathHelper.Clamp(_fast + (_goingFast ? ChangeOver : -ChangeOver), 0f, 1f);
            // From behind the plane sounds duller: from 80 degrees off its tail, fully at 40.
            var behind = speed < 1 ? 0 : MathHelper.Clamp((Vector3D.Dot(velocity, toPlane) / speed - 0.17) / 0.6, 0, 1);
            _behind += (behind - _behind) * 0.15;

            Pass(ref source, source - ear, velocity - listenerVelocity);
            // The engine makes a little room for the pass.
            var room = _fade * (1f - 0.2f * _passLoudness * MathHelper.Clamp((150 - _sincePass) / 90f, 0f, 1f));

            var close = MathHelper.Clamp((FarOnly - distance) / (FarOnly - NearOnly), 0, 1);
            var away = Near(close); // loudness squared
            var far = 1 - away;
            if (distance > HearingRange)
                away = far = 0;
            else
                _heard += _fade * (float)(1 - close);
            var share = MathHelper.Lerp((float)Math.Sqrt(CrowdOf / Math.Max(_crowd, CrowdOf)), 1f, (float)close);
            room *= share;
            _slow.Play(room * (float)Math.Sqrt(away * (1 - _fast)), _pitch / _sounds.SlowEngine, rising, ref source, ref toPlane);
            _away.Play(room * (float)Math.Sqrt(away * _fast * (1 - _behind)), _pitch, rising, ref source, ref toPlane);
            _rear.Play(room * (float)Math.Sqrt(away * _fast * _behind), _pitch, rising, ref source, ref toPlane);
            _far.Play(_fade * share * (float)Math.Sqrt(far) * MathHelper.Lerp(Roll(), 1f, (float)close), _pitch, rising, ref source, ref toPlane);
            return true;
        }

        void Shutdown(ref Vector3D source, double distance)
        {
            _shutdown.SetPosition(source);
            _shutdownFar.SetPosition(source);
            var left = MathHelper.Clamp((ShutdownTicks - _shutFor) / (ShutdownTicks - ShutdownHoldTicks), 0f, 1f);
            var loudness = ShutdownLoudness * (float)Math.Sin(left * MathHelper.PiOver2);
            var near = Near(MathHelper.Clamp((ShutdownFar - distance) / (ShutdownFar - ShutdownNear), 0, 1));
            _shutdown.VolumeMultiplier = loudness * (float)Math.Sqrt(near);
            _shutdownFar.VolumeMultiplier = loudness * (float)Math.Sqrt(1 - near);
            if (_shutFor++ > 0)
                return;
            _shutdown.PlaySound(_sounds.Shutdown[_tune], true);
            _shutdownFar.PlaySound(_sounds.ShutdownFar[_tune], true);
        }

        // An S-curve: whichever comes in, near or far, starts softly.
        static double Near(double close)
        {
            return close * close * (3 - 2 * close);
        }

        // Starts the sound of a pass so that its loudest moment is heard together with the closest point of the pass.
        void Pass(ref Vector3D source, Vector3D toPlane, Vector3D velocity)
        {
            _sincePass++;
            if (_sincePass <= PassTicks)
                _pass.SetPosition(source);
            var speedSquared = velocity.LengthSquared();
            if (_fade < 1f || _sincePass < PassPause || toPlane.LengthSquared() > 300 * 300 || speedSquared < PassSpeed * PassSpeed)
                return;
            var closest = -Vector3D.Dot(toPlane, velocity) / speedSquared;
            if (closest <= 0)
                return;
            var miss = (toPlane + velocity * closest).Length();
            // The sound of the closest point has a shorter way to go than the one heard now.
            if (miss > PassDistance || closest + (miss - toPlane.Length()) / SpeedOfSound > PassPeak)
                return;
            _sincePass = 0;
            _passLoudness = MathHelper.Clamp((float)((PassDistance - miss) / (PassDistance * 2 / 3)), 0.1f, 1f);
            _pass.SetPosition(source);
            _pass.VolumeMultiplier = _passLoudness;
            _pass.PlaySound(PassSounds[_nextPass++ % PassSounds.Length], true);
        }

        // Far off, the air lets the sound swell and fade: second by second as in a recording of a distant plane. Done
        // here, not in the file: there, every pitch step would jump to another loudness.
        static readonly float[] Swell =
        {
            0.45f, 0.45f, 0.58f, 0.71f, 0.92f, 0.74f, 0.77f, 0.8f, 0.8f, 0.92f,
            0.99f, 1f, 0.91f, 0.7f, 0.75f, 0.55f, 0.29f, 0.3f, 0.28f, 0.28f,
            0.28f, 0.41f, 0.65f, 0.79f, 0.89f, 0.96f, 0.85f, 0.61f, 0.87f, 0.83f,
            0.67f, 0.82f, 0.8f, 0.71f, 0.56f, 0.63f, 0.64f, 0.5f, 0.42f, 0.45f,
        };

        float Roll()
        {
            var time = (_rollStart + _age) / 60f;
            var second = (int)time;
            return MathHelper.Lerp(Swell[second % Swell.Length], Swell[(second + 1) % Swell.Length], time - second);
        }

        // Where the plane was, and how it flew, some ticks ago.
        void Remember(double ticksAgo, out Vector3D position, out Vector3D velocity)
        {
            var whole = (int)ticksAgo;
            var part = ticksAgo - whole;
            var newer = (_age - whole) % Remembered;
            var older = Math.Max(_age - whole - 1, 0) % Remembered;
            position = _positions[newer] + (_positions[older] - _positions[newer]) * part;
            velocity = _velocities[newer] + (_velocities[older] - _velocities[newer]) * part;
        }

        // Metres per second away from the planet; none in space.
        double GravityUp(ref Vector3D velocity)
        {
            if (_upAge-- <= 0)
            {
                _upAge = 60;
                float strength;
                var gravity = Sandbox.ModAPI.MyAPIGateway.Physics.CalculateNaturalGravityAt(Position, out strength);
                _up = gravity.LengthSquared() < 0.01f ? Vector3D.Zero : -Vector3D.Normalize(gravity);
            }
            return Vector3D.Dot(velocity, _up);
        }
    }

    // One loop at any pitch. A mod may not set a sound's pitch. But the game lowers it by up to a tenth for a sound that
    // moves away, and believes any speed it is told. So the loop is listed at 29 pitches 3.5% apart (Audio_EnginePitch.sbc,
    // made by engine_pitch.py), each covers the tenth below it, and each handover takes the one with the most room ahead.
    // A sound always starts at its beginning. A fly-past takes a dozen handovers a second or two, and the ear hears the same
    // opening again and again. So every pitch is also listed with 8 starting points, and each handover takes another one.
    public class EngineLoop
    {
        // Keep in step with engine_pitch.py.
        const int Rungs = 29;
        const double LowestRung = 0.65, RungStep = 1.035;
        const int Starts = 8, NextStart = 3;
        public const double LowestPitch = 0.6, HighestPitch = 1.65;

        const double Deepest = 0.9; // the game's own limit
        const int Voices = 4;
        const double GameSpeedOfSound = 343.5;
        // The game scales every speed by this, the listener's too. So small that the listener's own speed drops out, and
        // the speeds told to the game are made as much larger.
        const float DopplerScale = 0.001f;

        static readonly double[] Pitches = MakePitches();

        class Voice
        {
            public readonly MyEntity3DSoundEmitter Emitter = new MyEntity3DSoundEmitter(null, false, DopplerScale);
            public int Rung;
            public float Level;
            public double Bend = 1;
        }

        readonly Voice[] _voices = new Voice[Voices];
        MySoundPair[,] _sounds;
        readonly float _handOver; // a tick's share of the fade between two rungs
        int _active = -1;
        int _start;
        int _retry;

        public EngineLoop(int handOverTicks = 18)
        {
            _handOver = 1f / handOverTicks;
            for (int i = 0; i < Voices; i++)
                _voices[i] = new Voice();
        }

        // Only while it is silent.
        public void Use(MySoundPair[,] sounds, int start)
        {
            _sounds = sounds;
            _start = start % Starts;
        }

        // Named as in Audio_WitM_CarrierElevator_EnginePitch.sbc.
        public static MySoundPair[,] Sounds(string name)
        {
            var sounds = new MySoundPair[Rungs, Starts];
            for (int i = 0; i < Rungs; i++)
            {
                for (int k = 0; k < Starts; k++)
                    sounds[i, k] = new MySoundPair(name + i.ToString("00") + "s" + k);
            }
            return sounds;
        }

        static double[] MakePitches()
        {
            var pitches = new double[Rungs];
            for (int i = 0; i < Rungs; i++)
                pitches[i] = LowestRung * Math.Pow(RungStep, i);
            return pitches;
        }

        public void Play(float volume, double pitch, bool rising, ref Vector3D position, ref Vector3D away)
        {
            if (volume < 0.003f)
            {
                if (_active >= 0)
                    Silence();
                return;
            }
            _retry--;
            if (_active < 0)
                Begin(pitch, rising, 1f, ref position, ref away, volume);
            else
            {
                var bend = pitch / Pitches[_voices[_active].Rung];
                if (bend < Deepest || bend > 1)
                    Begin(pitch, rising, 0f, ref position, ref away, volume);
                else if (!_voices[_active].Emitter.IsPlaying && _retry <= 0)
                    Begin(pitch, rising, 1f, ref position, ref away, volume); // the game stopped it, for example out of air
            }

            var loudness = 0f;
            for (int i = 0; i < Voices; i++)
            {
                var voice = _voices[i];
                if (i == _active)
                    voice.Level = Math.Min(1f, voice.Level + _handOver);
                else if (voice.Level > 0)
                {
                    voice.Level -= _handOver;
                    if (voice.Level <= 0.001f)
                    {
                        voice.Level = 0;
                        voice.Emitter.StopSound(true);
                    }
                }
                loudness += Amplitude(voice.Level) * Amplitude(voice.Level);
            }
            // In a close pass three rungs can overlap: together they stay as loud as one.
            loudness = (float)Math.Sqrt(loudness);
            for (int i = 0; i < Voices; i++)
            {
                var voice = _voices[i];
                if (voice.Level <= 0)
                    continue;
                voice.Bend = MathHelper.Clamp(pitch / Pitches[voice.Rung], Deepest, 1);
                voice.Emitter.VolumeMultiplier = volume * Amplitude(voice.Level) / loudness;
                Place(voice, ref position, ref away);
            }
        }

        // Two crossing voices add up to an even loudness, and each starts and ends at nothing: no edge to hear.
        static float Amplitude(float level)
        {
            return (float)Math.Sin(level * MathHelper.PiOver2);
        }

        void Begin(double pitch, bool rising, float level, ref Vector3D position, ref Vector3D away, float volume)
        {
            _retry = 60;
            if (level >= 1f)
                Silence();
            var next = -1;
            for (int i = 0; i < Voices; i++)
            {
                if (i != _active && (next < 0 || _voices[i].Level < _voices[next].Level))
                    next = i;
            }

            // Of the one or two rungs that reach this pitch, the one with the most room ahead.
            var rung = rising ? 0 : Rungs - 1;
            if (rising)
            {
                while (rung + 1 < Rungs && Pitches[rung + 1] * (Deepest + 0.005) <= pitch)
                    rung++;
            }
            else
            {
                while (rung > 0 && Pitches[rung - 1] * 0.997 >= pitch)
                    rung--;
            }
            var voice = _voices[next];
            voice.Rung = rung;
            voice.Level = level;
            voice.Bend = MathHelper.Clamp(pitch / Pitches[rung], Deepest, 1);
            voice.Emitter.VolumeMultiplier = volume * Amplitude(level);
            Place(voice, ref position, ref away);
            _start = (_start + NextStart) % Starts;
            voice.Emitter.PlaySound(_sounds[rung, _start], true);
            _active = next;
        }

        static void Place(Voice voice, ref Vector3D position, ref Vector3D away)
        {
            voice.Emitter.SetPosition(position);
            voice.Emitter.SetVelocity((Vector3)(away * (GameSpeedOfSound * (1 / voice.Bend - 1) / DopplerScale)));
        }

        // Ends with the engine stop sound, at the loudness and pitch the loop had.
        public void Stop()
        {
            for (int i = 0; i < Voices; i++)
            {
                if (_voices[i].Level > 0)
                    _voices[i].Emitter.StopSound(i != _active);
                if (i != _active)
                    _voices[i].Level = 0;
            }
            _active = -1;
        }

        // Keeps the stop sound where the plane was while the player moves.
        public void Hold(ref Vector3D position, ref Vector3D away)
        {
            for (int i = 0; i < Voices; i++)
            {
                if (_voices[i].Level > 0)
                    Place(_voices[i], ref position, ref away);
            }
        }

        public void Silence()
        {
            for (int i = 0; i < Voices; i++)
            {
                if (_voices[i].Level > 0)
                    _voices[i].Emitter.StopSound(true);
                _voices[i].Level = 0;
            }
            _active = -1;
        }
    }
}
