using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Interfaces;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WitM.HandWeapons
{
    // Multi-block armor-piercing penetration for WitM_ATRifleBullet (Boys AT Rifle Mk I).
    // Vanilla Space Engineers projectiles stop on the first block hit. This interceptor captures the
    // projectile's block damage pool (leaving 1 damage so native hitmarkers, sparks, decals, hit sounds,
    // and safe-zone checks stay intact) and applies piercing damage along the shot ray on the next
    // AfterSimulation tick (never mutating physics mid-raycast).
    //
    // Tuned against Fiat 626 / Renault AHN trucks (1,000 mass damage, 1.75 m max depth on small and large grids):
    //   - KGS_APC_Wheel_3x3_1 (920 HP) destroyed in 1 shot (1,220 HP variant takes 2 shots)
    //   - 1-2 light armor blocks (100 HP each) or 1 HeavyHalfArmorBlock (420 HP) pierced with enough
    //     remaining pool to push CAP_InlineEngine (185 below func) below the functional line in 1 shot
    //   - SmallHydrogenEngine (1,110 below func) takes 2 shots
    //   - Heavy armor (740 HP small / 3,700 HP large) and 2.5 m large-grid blocks stop the round
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ATRiflePenetrationSession : MySessionComponentBase
    {
        private const string AmmoSubtypeName = "WitM_ATRifleBullet";
        private const float PerBlockLoss = 50f;
        private const int MaxBlocksHit = 4;
        private const double MaxDepth = 1.75;
        private const string LogPrefix = "WitM-Hand-Weapons AT penetration: ";

        private static readonly MyStringHash AmmoSubtypeHash = MyStringHash.GetOrCompute(AmmoSubtypeName);

        private struct PendingShot
        {
            public IMyCubeGrid Grid;
            public Vector3D HitPos;
            public Vector3 HitNormal;
            public Vector3D Dir;
            public float Budget;
            public long AttackerId;
        }

        private readonly List<PendingShot> _pending = new List<PendingShot>();
        private readonly List<IHitInfo> _rayHits = new List<IHitInfo>();
        private readonly List<IMyCubeGrid> _hitGrids = new List<IMyCubeGrid>();
        private readonly List<Vector3I> _cells = new List<Vector3I>();
        private readonly HashSet<IMySlimBlock> _visited = new HashSet<IMySlimBlock>();
        private bool _registered;
        private bool _loggedError;

        public override void BeforeStart()
        {
            if (!_registered && MyAPIGateway.Projectiles != null)
            {
                MyAPIGateway.Projectiles.AddOnHitInterceptor(0, OnProjectileHit);
                _registered = true;
            }
        }

        protected override void UnloadData()
        {
            if (_registered && MyAPIGateway.Projectiles != null)
            {
                MyAPIGateway.Projectiles.RemoveOnHitInterceptor(OnProjectileHit);
                _registered = false;
            }
            _pending.Clear();
            _rayHits.Clear();
            _hitGrids.Clear();
            _cells.Clear();
            _visited.Clear();
        }

        private void OnProjectileHit(ref MyProjectileInfo projectile, ref MyProjectileHitInfo info)
        {
            try
            {
                if (projectile.ProjectileAmmoDefinition == null ||
                    projectile.ProjectileAmmoDefinition.Id.SubtypeId != AmmoSubtypeHash)
                    return;

                if (info.Damage <= 0f || info.HitEntity == null || info.HitEntity is IMyCharacter)
                    return;

                IMyCubeGrid grid = ResolveGrid(info.HitEntity);
                if (grid == null || grid.Closed)
                    return;

                float pool = info.Damage;
                info.Damage = 1f;

                if (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer)
                    return;

                Vector3D dir = info.Velocity;
                if (dir.LengthSquared() < 1e-4)
                    dir = projectile.Velocity;
                if (dir.LengthSquared() < 1e-4)
                    dir = info.HitPosition - projectile.Origin;
                if (dir.LengthSquared() < 1e-4)
                    return;
                dir.Normalize();

                long attackerId = 0L;
                if (projectile.OwnerEntityAbsolute != null)
                    attackerId = projectile.OwnerEntityAbsolute.EntityId;
                else if (projectile.OwnerEntity != null)
                    attackerId = projectile.OwnerEntity.EntityId;

                float budget = pool - 1f;
                if (budget <= 0f)
                    return;

                PendingShot shot = new PendingShot();
                shot.Grid = grid;
                shot.HitPos = info.HitPosition;
                shot.HitNormal = info.HitNormal;
                shot.Dir = dir;
                shot.Budget = budget;
                shot.AttackerId = attackerId;
                _pending.Add(shot);
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }

        public override void UpdateAfterSimulation()
        {
            if (_pending.Count == 0)
                return;

            for (int i = 0; i < _pending.Count; i++)
            {
                try
                {
                    ProcessShot(_pending[i]);
                }
                catch (Exception ex)
                {
                    LogOnce(ex);
                }
            }
            _pending.Clear();
        }

        private void ProcessShot(PendingShot shot)
        {
            if (shot.Grid == null || shot.Grid.Closed || shot.Budget <= 0f)
                return;

            double maxDepth = MaxDepth;
            Vector3D rayStart = shot.HitPos - shot.Dir * 0.05;
            Vector3D rayEnd = shot.HitPos + shot.Dir * maxDepth;

            _hitGrids.Clear();
            _hitGrids.Add(shot.Grid);

            if (MyAPIGateway.Physics != null)
            {
                _rayHits.Clear();
                MyAPIGateway.Physics.CastRay(rayStart, rayEnd, _rayHits, 0);
                _rayHits.Sort(CompareHitFraction);
                for (int i = 0; i < _rayHits.Count; i++)
                {
                    IMyCubeGrid g = ResolveGrid(_rayHits[i].HitEntity);
                    if (g != null && !g.Closed && !_hitGrids.Contains(g))
                        _hitGrids.Add(g);
                }
            }

            _visited.Clear();
            float budget = shot.Budget;
            int blocksHit = 0;

            for (int gi = 0; gi < _hitGrids.Count && budget > 1f && blocksHit < MaxBlocksHit; gi++)
            {
                IMyCubeGrid g = _hitGrids[gi];
                if (g == null || g.Closed || g.Physics == null || !g.Physics.Enabled)
                    continue;

                _cells.Clear();
                g.RayCastCells(rayStart, rayEnd, _cells, null, false);

                if (gi == 0)
                {
                    Vector3I entryCell = g.WorldToGridInteger(shot.HitPos - (Vector3D)shot.HitNormal * 0.02);
                    if (_cells.Count == 0 || _cells[0] != entryCell)
                        _cells.Insert(0, entryCell);
                }

                for (int ci = 0; ci < _cells.Count && budget > 1f && blocksHit < MaxBlocksHit; ci++)
                {
                    IMySlimBlock slim = g.GetCubeBlock(_cells[ci]);
                    if (slim == null || _visited.Contains(slim) || IsDestroyed(g, slim))
                        continue;

                    _visited.Add(slim);

                    float before = slim.Integrity;
                    if (before <= 0f)
                        continue;

                    float step1 = Math.Min(budget, before + 1f);
                    slim.DoDamage(step1, MyDamageType.Bullet, true, (MyHitInfo?)null, shot.AttackerId, 0L, true, (MyStringHash?)AmmoSubtypeHash);
                    budget -= step1;

                    if (!IsDestroyed(g, slim) && budget > 1f)
                    {
                        float after = slim.Integrity;
                        float dealt = before - after;
                        if (dealt > 0.01f)
                        {
                            float effMult = dealt / step1;
                            float need = (after / effMult) + 1f;
                            float step2 = Math.Min(budget, need);
                            slim.DoDamage(step2, MyDamageType.Bullet, true, (MyHitInfo?)null, shot.AttackerId, 0L, true, (MyStringHash?)AmmoSubtypeHash);
                            budget -= step2;
                        }
                    }

                    blocksHit++;

                    if (!IsDestroyed(g, slim))
                    {
                        budget = 0f;
                        break;
                    }

                    budget -= PerBlockLoss;
                }
            }
        }

        private static int CompareHitFraction(IHitInfo a, IHitInfo b)
        {
            return a.Fraction.CompareTo(b.Fraction);
        }

        private static bool IsDestroyed(IMyCubeGrid grid, IMySlimBlock slim)
        {
            return slim == null || slim.IsDestroyed || grid.Closed || slim.Integrity <= 0.01f;
        }

        private static IMyCubeGrid ResolveGrid(IMyEntity entity)
        {
            IMyEntity current = entity;
            while (current != null)
            {
                IMyCubeGrid grid = current as IMyCubeGrid;
                if (grid != null)
                    return grid;
                IMyCubeBlock block = current as IMyCubeBlock;
                if (block != null)
                    return block.CubeGrid;
                current = current.Parent;
            }
            return null;
        }

        private void LogOnce(Exception ex)
        {
            if (!_loggedError)
            {
                _loggedError = true;
                MyLog.Default.WriteLine(LogPrefix + ex.ToString());
            }
        }
    }
}
