using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRageMath;

namespace WitM_CarrierElevator
{
    // The planes' guns, one sound a shot like the gun blocks. Each shot is heard when its sound arrives, 3 seconds late at 1 km:
    // the close sound up to 700 m, the distant one from 250 m on, and both between, so nothing jumps as the plane flies in.
    public class GunSounds
    {
        const double SpeedOfSound = 343;
        const double HearingRange = 3000; // MaxDistance of the distant sounds
        const double FarFrom = 250, NearTo = 700;
        const int MostVoices = 64; // the game has 128 for everything
        // A tick is a third of the time between two shots of a fast gun, too coarse for an even beat when the plane flies in
        // or away. So every sound is also listed a third and two thirds of a tick late (gun_sounds.py).
        const int Parts = 3;

        class Gun
        {
            public readonly MySoundPair[] Near = new MySoundPair[Parts], Far = new MySoundPair[Parts];

            public Gun(string name)
            {
                for (int i = 0; i < Parts; i++)
                {
                    Near[i] = new MySoundPair("WitM_CarrierElevator_" + name + "_Near" + i);
                    Far[i] = new MySoundPair("WitM_CarrierElevator_" + name + "_Far" + i);
                }
            }
        }

        struct Shot
        {
            public Gun Gun;
            public bool Leads;
            public Vector3D Position;
            public int Tick;
        }

        struct Sound
        {
            public Gun Gun;
            public bool Leads; // the left gun of a pair. They fire together: a little way off, one sound does for both
        }

        readonly Gun _wing = new Gun("MG77"), _nose = new Gun("HMG");
        readonly Dictionary<string, Sound> _rounds = new Dictionary<string, Sound>();
        readonly List<Shot> _travelling = new List<Shot>();
        readonly List<MyEntity3DSoundEmitter> _playing = new List<MyEntity3DSoundEmitter>();
        readonly Stack<MyEntity3DSoundEmitter> _spare = new Stack<MyEntity3DSoundEmitter>();
        int _tick;

        // Every round of a lift comes by here. The names are from WitM_CarrierElevator_Guns.cs.
        public void Fired(string round, ref Vector3D position)
        {
            Sound sound;
            if (!_rounds.TryGetValue(round, out sound))
            {
                if (!round.EndsWith(" Flash"))
                    sound.Gun = round.Contains(" Wing Gun ") || round.Contains(" Rear Gun ") ? _wing : round.Contains(" Nose Gun ") ? _nose : null;
                sound.Leads = !round.Contains(" Right ");
                _rounds[round] = sound;
            }
            if (sound.Gun != null)
                _travelling.Add(new Shot { Gun = sound.Gun, Leads = sound.Leads, Position = position, Tick = _tick });
        }

        public void Update(ref Vector3D ear)
        {
            _tick++;
            for (int i = _playing.Count - 1; i >= 0; i--)
            {
                if (_playing[i].IsPlaying)
                    continue;
                _spare.Push(_playing[i]);
                _playing.RemoveAtFast(i);
            }
            for (int i = _travelling.Count - 1; i >= 0; i--)
            {
                var shot = _travelling[i];
                var distance = Vector3D.Distance(shot.Position, ear);
                var wait = distance / SpeedOfSound * 60 - (_tick - shot.Tick);
                if (wait >= 1)
                    continue;
                _travelling.RemoveAtFast(i);
                if (distance >= HearingRange)
                    continue;
                var part = (int)(MathHelper.Clamp(wait, 0, 0.99) * Parts);
                var far = MathHelper.Clamp((distance - FarFrom) / (NearTo - FarFrom), 0, 1);
                if (far <= 0)
                    Play(shot.Gun.Near[part], 1f, ref shot.Position);
                else if (shot.Leads)
                {
                    Play(shot.Gun.Near[part], (float)Math.Sqrt(2 * (1 - far)), ref shot.Position);
                    Play(shot.Gun.Far[part], (float)Math.Sqrt(far), ref shot.Position);
                }
            }
        }

        void Play(MySoundPair sound, float volume, ref Vector3D position)
        {
            if (volume < 0.05f || _playing.Count >= MostVoices)
                return;
            var emitter = _spare.Count > 0 ? _spare.Pop() : new MyEntity3DSoundEmitter(null, false, 0.001f);
            emitter.SetPosition(position);
            emitter.VolumeMultiplier = volume;
            emitter.PlaySound(sound, true);
            _playing.Add(emitter);
        }

        public void Silence()
        {
            _travelling.Clear();
            for (int i = 0; i < _playing.Count; i++)
            {
                _playing[i].StopSound(true);
                _spare.Push(_playing[i]);
            }
            _playing.Clear();
        }
    }
}
