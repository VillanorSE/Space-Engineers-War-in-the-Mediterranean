// Where a ship torpedo goes: the path the torpedo sight (TorpedoSight.cs) draws. All numbers come from the stages in
// WitM_ShipTorpedo.cs; WeaponCore's steering is followed closely enough to land within a few metres (checked in the engine).
// Everything runs on the round sea: a place is its direction from the planet's centre, a course is a great circle.
using System;
using System.Collections.Generic;
using VRageMath;
using static Scripts.Structure.WeaponDefinition;

namespace WitM.ShipTorpedo
{
    internal class TorpedoStage
    {
        public double Accel, Speed;
        public double Seconds;      // how long this stage lasts
        public double Length;       // metres in that time; every stage starts from rest
        public double Turn;         // radians a second it steers towards the selected ship, 0 = runs straight
        public double Cone;         // cosine of the angle at which it gives the ship up for good, -1 = never
        public double Reach;        // it finds the ship only this near; a hand-aimed torpedo has to look for it in the water
        public double Search;       // for so many seconds

        public double Travel(double t)
        {
            return t < Speed / Accel ? Accel * t * t / 2 : Speed * t - Speed * Speed / (2 * Accel);
        }
    }

    internal class TorpedoNumbers
    {
        internal const double SearchStep = 0.5;    // WeaponCore looks for the ship this often

        public bool Falls;          // leaves the tube through the air
        public double LaunchSpeed, Gravity, EntryOffset;
        public readonly List<TorpedoStage> Stages = new List<TorpedoStage>();

        // The fired round is the first one a launcher can use; the others follow through their fragments.
        public static TorpedoNumbers Read(AmmoDef[] ammos)
        {
            var n = new TorpedoNumbers();
            var next = Array.FindIndex(ammos, a => a.HardPointUsable);
            for (var guard = 0; next >= 0 && guard < ammos.Length; guard++)
            {
                var a = ammos[next];
                var t = a.Trajectory;
                if (t.Guidance == AmmoDef.TrajectoryDef.GuidanceType.None)
                {
                    n.Falls = true;
                    n.LaunchSpeed = t.DesiredSpeed;
                    n.Gravity = t.GravityMultiplier;
                    n.EntryOffset = a.Fragment.Offset;
                }
                else
                {
                    var s = new TorpedoStage { Accel = t.AccelPerSec, Speed = t.DesiredSpeed, Cone = -1 };
                    var timed = a.Fragment.TimedSpawns;
                    s.Seconds = timed.Enable ? timed.StartTime / 60d : (t.MaxTrajectory + s.Speed * s.Speed / (2 * s.Accel)) / s.Speed;
                    s.Length = s.Travel(s.Seconds);
                    s.Turn = MathHelperD.ToRadians(t.Smarts.DegreesPerSecLimit);
                    if (t.Smarts.MaxTargets > 0 && t.TargetLossDegree > 0)
                        s.Cone = Math.Cos(MathHelperD.ToRadians(t.TargetLossDegree));
                    // WeaponCore looks for a new target no farther than the stage's own MaxTrajectory
                    s.Reach = t.Smarts.FocusOnly ? t.MaxTrajectory : double.MaxValue;
                    s.Search = t.Smarts.MaxTargets > 0 ? (t.Smarts.MaxTargets - 1) * SearchStep : double.MaxValue;
                    n.Stages.Add(s);
                }
                var child = a.Fragment.AmmoRound;
                next = string.IsNullOrEmpty(child) ? -1 : Array.FindIndex(ammos, x => x.AmmoRound == child);
            }
            return n;
        }
    }

    // A ship that holds its present course and speed.
    internal struct Course
    {
        private readonly Vector3D _up, _ahead;
        private readonly double _turn;      // radians round the planet a second
        public readonly double Speed;

        public Course(Vector3D fromCentre, Vector3D velocity, double radius)
        {
            _up = Vector3D.Normalize(fromCentre);
            var flat = Vector3D.Reject(velocity, _up);
            Speed = flat.Length();
            _ahead = Speed > 0.01 ? flat / Speed : Vector3D.Zero;
            if (Speed <= 0.01)
                Speed = 0;
            _turn = Speed / radius;
        }

        public Vector3D At(double t)
        {
            return _up * Math.Cos(_turn * t) + _ahead * Math.Sin(_turn * t);
        }

        public Vector3D Velocity(double t)
        {
            return (_ahead * Math.Cos(_turn * t) - _up * Math.Sin(_turn * t)) * Speed;
        }
    }

    internal class TorpedoPath
    {
        private struct Leg
        {
            public Vector3D Up, Ahead;
            public double From, Time;
        }

        private const double SteerStep = TorpedoNumbers.SearchStep;
        // Measured in the engine: keeping its depth uses up part of the turn, and it eases onto the course.
        private const double TurnShare = 0.97, Ease = 0.4;  // share of the stage's turn; radians a second per radian off the course
        private const double FirstTurn = 0.4;               // it only begins to turn in the first step

        private readonly List<Leg> _legs = new List<Leg>(48);
        private TorpedoNumbers _numbers;
        private double _radius, _fall;
        private double _seaFrom;                    // where it starts to run, in metres along the path

        public double Length { get; private set; }  // from under the tubes to the end of the run
        public double Seconds { get; private set; } // from firing to the end of the run

        // from: the tubes, seen from the planet's centre; dir: where they point; ship: the launcher's own speed
        public bool Set(TorpedoNumbers numbers, Vector3D from, Vector3D dir, Vector3D ship, double gravity, double radius, Course? target)
        {
            _legs.Clear();
            _numbers = numbers;
            _radius = radius;
            var up = Vector3D.Normalize(from);
            var ahead = Vector3D.Reject(dir, up);
            if (numbers.Stages.Count == 0 || ahead.LengthSquared() < 0.01)
                return false;
            ahead.Normalize();

            // It drifts with the ship while it falls, but enters the water with the tubes' heading.
            _fall = 0;
            var entry = up;
            if (numbers.Falls)
            {
                var speed = ship + dir * numbers.LaunchSpeed;
                var g = gravity * numbers.Gravity;
                var rise = Vector3D.Dot(speed, up);
                var height = from.Length() - radius;
                if (g < 0.1)
                    return false;
                if (height > 0)
                    _fall = (rise + Math.Sqrt(rise * rise + 2 * g * height)) / g;
                entry = Vector3D.Normalize(up * radius + Vector3D.Reject(speed, up) * _fall + ahead * numbers.EntryOffset);
            }
            var gap = entry - up;
            _seaFrom = gap.Length() * radius;
            if (_seaFrom > 0.1)
                Add(up, Vector3D.Normalize(Vector3D.Reject(gap, up)), 0, 0);
            ahead = Vector3D.Normalize(Vector3D.Reject(ahead, entry));
            up = entry;

            double at = _seaFrom, time = _fall;
            foreach (var s in numbers.Stages)
            {
                if (s.Turn > 0 && target.HasValue)
                    Steer(s, target.Value, ref up, ref ahead, at, time);
                else
                {
                    Add(up, ahead, at, time);
                    Move(ref up, ref ahead, s.Length);
                }
                at += s.Length;
                time += s.Seconds;
            }
            Length = at;
            Seconds = time;
            return true;
        }

        // Turns no faster than the stage's limit onto the course that meets the ship.
        private void Steer(TorpedoStage s, Course target, ref Vector3D up, ref Vector3D ahead, double at, double time)
        {
            var first = ahead;
            bool found = false, turning = false;
            var outside = 0;        // out of the cone at two looks: given up, back to the first heading
            for (double t = 0, gone = 0; t < s.Seconds - 1e-6; t += SteerStep)
            {
                var gap = target.At(time + t) - up;
                found |= t <= s.Search && gap.Length() * _radius < s.Reach;
                if (!found)
                {
                    if (t == 0)
                        Add(up, ahead, at, time);
                    var then = s.Travel(Math.Min(t + SteerStep, s.Seconds));
                    Move(ref up, ref ahead, then - gone);
                    gone = then;
                    continue;
                }
                var sight = Vector3D.Normalize(Vector3D.Reject(gap, up));
                if (outside < 2 && Vector3D.Dot(sight, ahead) < s.Cone)
                    outside++;
                Vector3D want;
                if (outside >= 2)
                    want = Vector3D.Reject(first, up);
                else
                {
                    var across = Vector3D.Reject(Vector3D.Reject(target.Velocity(time + t), up), sight);
                    var left = s.Speed * s.Speed - across.LengthSquared();
                    want = left > 0 ? sight * Math.Sqrt(left) + across : across;
                }
                want.Normalize();
                var off = Math.Atan2(Vector3D.Dot(Vector3D.Cross(ahead, want), up), Vector3D.Dot(ahead, want));
                var most = s.Turn * TurnShare * SteerStep * (turning ? 1 : FirstTurn);
                var turn = MathHelperD.Clamp(off * Ease * SteerStep, -most, most);
                turning = true;
                ahead = ahead * Math.Cos(turn) + Vector3D.Cross(up, ahead) * Math.Sin(turn);
                Add(up, ahead, at + gone, time + t);
                var now = s.Travel(Math.Min(t + SteerStep, s.Seconds));
                Move(ref up, ref ahead, now - gone);
                gone = now;
            }
        }

        private void Add(Vector3D up, Vector3D ahead, double from, double time)
        {
            _legs.Add(new Leg { Up = up, Ahead = ahead, From = from, Time = time });
        }

        private void Move(ref Vector3D up, ref Vector3D ahead, double metres)
        {
            var a = metres / _radius;
            double sin = Math.Sin(a), cos = Math.Cos(a);
            var was = up;
            up = was * cos + ahead * sin;
            ahead = ahead * cos - was * sin;
        }

        // The place this many metres along the path, as a direction from the planet's centre. leg speeds up a walk along it: start at 0.
        public Vector3D At(double metres, ref int leg, out Vector3D ahead)
        {
            while (leg + 1 < _legs.Count && _legs[leg + 1].From <= metres)
                leg++;
            var l = _legs[leg];
            var up = l.Up;
            ahead = l.Ahead;
            Move(ref up, ref ahead, metres - l.From);
            return up;
        }

        // Metres along the path this many seconds after firing.
        public double Travelled(double seconds)
        {
            if (seconds <= _fall)
                return _fall > 0 ? _seaFrom * Math.Max(0, seconds) / _fall : _seaFrom;
            var at = _seaFrom;
            seconds -= _fall;
            foreach (var s in _numbers.Stages)
            {
                if (seconds < s.Seconds)
                    return at + s.Travel(seconds);
                at += s.Length;
                seconds -= s.Seconds;
            }
            return at;
        }

        // Seconds after firing at which a torpedo sent the right way meets this ship; false if it cannot within its range.
        public bool Meets(Course target, out double seconds)
        {
            const double step = 3;
            for (seconds = step; seconds - step < Seconds; seconds += step)
            {
                if (!Reaches(target, seconds))
                    continue;
                double low = seconds - step, high = seconds;
                for (var i = 0; i < 9; i++)
                {
                    var middle = (low + high) / 2;
                    if (Reaches(target, middle))
                        high = middle;
                    else
                        low = middle;
                }
                seconds = high;
                return seconds <= Seconds;
            }
            return false;
        }

        private bool Reaches(Course target, double seconds)
        {
            var apart = Math.Acos(MathHelperD.Clamp(Vector3D.Dot(_legs[0].Up, target.At(seconds)), -1, 1)) * _radius;
            return Travelled(seconds) >= apart;
        }
    }
}
