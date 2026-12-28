using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;

namespace WitM.JetpackSpeed
{
    // Caps players' speed while their jetpack is on. The game has no jetpack setting: it uses the world's ship speed limit.
    // Runs on the server for every player and on each client for its own character, so both sides agree and nobody rubber-bands.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class JetpackSpeedSession : MySessionComponentBase
    {
        private const float MaxSpeed = 20f;

        // Someone who switches the jetpack on above the cap loses this much speed per second instead of stopping dead.
        private const float SlowdownPerTick = 40f / 60f;
        private const int PlayerRefreshTicks = 60;

        private readonly List<IMyPlayer> _players = new List<IMyPlayer>();

        // Allowed speed last tick, only for characters that are above the cap.
        private readonly Dictionary<long, float> _slowing = new Dictionary<long, float>();
        private int _timer;

        public override void UpdateAfterSimulation()
        {
            if (MyAPIGateway.Session.IsServer)
            {
                if (_timer++ % PlayerRefreshTicks == 0)
                {
                    _players.Clear();
                    MyAPIGateway.Players.GetPlayers(_players);
                }
                foreach (var player in _players)
                    Limit(player.Character);
            }
            else
                Limit(MyAPIGateway.Session.Player?.Character);
        }

        private void Limit(IMyCharacter character)
        {
            if (character == null)
                return;

            var physics = character.Physics;
            // A seated character has the seat as its parent and moves with the vehicle.
            if (character.Closed || character.IsDead || character.Parent != null || !character.EnabledThrusts || physics == null || !physics.Enabled)
            {
                _slowing.Remove(character.EntityId);
                return;
            }

            Vector3 velocity = physics.LinearVelocity;
            float speed = velocity.Length();
            if (speed <= MaxSpeed)
            {
                _slowing.Remove(character.EntityId);
                return;
            }

            // Counting down from the last allowed speed keeps the jetpack's own thrust from winning against the slowdown.
            float last;
            float allowed = _slowing.TryGetValue(character.EntityId, out last) ? last : speed;
            allowed = MathHelper.Max(MaxSpeed, MathHelper.Min(allowed, speed) - SlowdownPerTick);
            _slowing[character.EntityId] = allowed;
            physics.LinearVelocity = velocity * (allowed / speed);
        }

        protected override void UnloadData()
        {
            _players.Clear();
            _slowing.Clear();
        }
    }
}