using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Weapons;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WitM.HandWeapons
{
    // Client-side visual toggle for the PIAT Mk I bomb subpart ("magazine" -> WitM_PIAT_Bomb.mwm).
    // Vanilla SE only detaches subpart_magazine during reload animations; it never hides the subpart
    // when CurrentMagazineAmmunition reaches 0. This session component:
    //   - does zero work on dedicated servers
    //   - performs zero per-tick heap allocations (pre-allocated lists/maps, swap-remove)
    //   - tracks equipped PIATs held by any player (local or remote), cleans up when put away/closed,
    //     and applies initial visibility once to dropped floating PIAT items.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class PIATBombVisibilitySession : MySessionComponentBase
    {
        private const string PiatSubtypeName = "WitM_PIAT";
        private const string MagazineSubpartName = "magazine";
        private const string LogPrefix = "WitM-Hand-Weapons PIAT bomb visibility: ";

        private static readonly MyStringHash PiatSubtypeHash = MyStringHash.GetOrCompute(PiatSubtypeName);

        private struct TrackedGun
        {
            public IMyAutomaticRifleGun Gun;
            public MyEntitySubpart Subpart;
            public sbyte LastVisible;
        }

        private struct TrackedFloating
        {
            public IMyFloatingObject Floating;
            public bool ShowBomb;
            public byte AttemptsLeft;
        }

        private readonly List<TrackedGun> _guns = new List<TrackedGun>(8);
        private readonly Dictionary<long, int> _gunIndex = new Dictionary<long, int>(8);
        private readonly List<TrackedFloating> _floating = new List<TrackedFloating>(8);
        private readonly HashSet<IMyEntity> _initBuffer = new HashSet<IMyEntity>();

        private bool _isClient;
        private bool _registered;
        private bool _loggedError;

        public override void BeforeStart()
        {
            if (MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated)
                return;

            _isClient = true;
            if (MyAPIGateway.Entities == null)
                return;

            MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            MyAPIGateway.Entities.OnEntityRemove += OnEntityRemove;
            _registered = true;

            _initBuffer.Clear();
            MyAPIGateway.Entities.GetEntities(_initBuffer, null);
            foreach (IMyEntity entity in _initBuffer)
                TryTrackEntity(entity);
            _initBuffer.Clear();
        }

        protected override void UnloadData()
        {
            if (_registered && MyAPIGateway.Entities != null)
            {
                MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
                MyAPIGateway.Entities.OnEntityRemove -= OnEntityRemove;
                _registered = false;
            }
            _guns.Clear();
            _gunIndex.Clear();
            _floating.Clear();
            _initBuffer.Clear();
            _isClient = false;
        }

        private void OnEntityAdd(IMyEntity entity)
        {
            if (!_isClient || entity == null)
                return;
            try
            {
                TryTrackEntity(entity);
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }

        private void OnEntityRemove(IMyEntity entity)
        {
            if (!_isClient || entity == null)
                return;
            try
            {
                RemoveGunById(entity.EntityId);
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }

        private void TryTrackEntity(IMyEntity entity)
        {
            IMyAutomaticRifleGun gun = entity as IMyAutomaticRifleGun;
            if (gun != null)
            {
                bool match = gun.DefinitionId.SubtypeId == PiatSubtypeHash;
                if (!match && gun.PhysicalItemDefinition != null)
                    match = gun.PhysicalItemDefinition.Id.SubtypeId == PiatSubtypeHash;
                if (!match || _gunIndex.ContainsKey(gun.EntityId))
                    return;

                TrackedGun entry;
                entry.Gun = gun;
                entry.Subpart = null;
                entry.LastVisible = -1;
                _gunIndex[gun.EntityId] = _guns.Count;
                _guns.Add(entry);
                return;
            }

            IMyFloatingObject floating = entity as IMyFloatingObject;
            if (floating != null)
            {
                MyObjectBuilder_FloatingObject fOb = floating.GetObjectBuilder(false) as MyObjectBuilder_FloatingObject;
                if (fOb == null || fOb.Item == null)
                    return;
                MyObjectBuilder_PhysicalGunObject physGun = fOb.Item.PhysicalContent as MyObjectBuilder_PhysicalGunObject;
                if (physGun == null || physGun.SubtypeName != PiatSubtypeName)
                    return;

                bool show = true;
                MyObjectBuilder_AutomaticRifle gunOb = physGun.GunEntity as MyObjectBuilder_AutomaticRifle;
                if (gunOb != null)
                {
                    show = gunOb.CurrentAmmo > 0;
                    if (!show && gunOb.GunBase != null)
                        show = gunOb.GunBase.RemainingAmmo > 0;
                }

                TrackedFloating fEntry;
                fEntry.Floating = floating;
                fEntry.ShowBomb = show;
                fEntry.AttemptsLeft = 30;
                _floating.Add(fEntry);
            }
        }

        private void RemoveGunById(long entityId)
        {
            int idx;
            if (!_gunIndex.TryGetValue(entityId, out idx))
                return;
            RemoveGunAt(idx);
        }

        private void RemoveGunAt(int idx)
        {
            int last = _guns.Count - 1;
            long removedId = _guns[idx].Gun != null ? _guns[idx].Gun.EntityId : 0L;
            if (removedId != 0L)
                _gunIndex.Remove(removedId);

            if (idx != last)
            {
                TrackedGun moved = _guns[last];
                _guns[idx] = moved;
                if (moved.Gun != null)
                    _gunIndex[moved.Gun.EntityId] = idx;
            }
            _guns.RemoveAt(last);
        }

        public override void UpdateAfterSimulation()
        {
            if (!_isClient)
                return;

            try
            {
                UpdateGuns();
                UpdateFloating();
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }

        private void UpdateGuns()
        {
            for (int i = _guns.Count - 1; i >= 0; i--)
            {
                TrackedGun entry = _guns[i];
                IMyAutomaticRifleGun gun = entry.Gun;
                if (gun == null || gun.Closed || gun.MarkedForClose)
                {
                    RemoveGunAt(i);
                    continue;
                }

                MyEntitySubpart subpart = entry.Subpart;
                if (subpart == null || subpart.Closed || subpart.MarkedForClose)
                {
                    if (!gun.TryGetSubpart(MagazineSubpartName, out subpart))
                    {
                        entry.Subpart = null;
                        entry.LastVisible = -1;
                        _guns[i] = entry;
                        continue;
                    }
                    entry.Subpart = subpart;
                    entry.LastVisible = -1;
                }

                if (subpart.Render == null)
                {
                    _guns[i] = entry;
                    continue;
                }

                bool show = gun.CurrentMagazineAmmunition > 0 && !gun.IsReloading;
                sbyte want = show ? (sbyte)1 : (sbyte)0;
                if (entry.LastVisible != want || subpart.Render.Visible != show)
                {
                    subpart.Render.Visible = show;
                    entry.LastVisible = want;
                }
                _guns[i] = entry;
            }
        }

        private void UpdateFloating()
        {
            for (int i = _floating.Count - 1; i >= 0; i--)
            {
                TrackedFloating entry = _floating[i];
                IMyFloatingObject fl = entry.Floating;
                if (fl == null || fl.Closed || fl.MarkedForClose)
                {
                    RemoveFloatingAt(i);
                    continue;
                }

                MyEntitySubpart subpart;
                if (fl.TryGetSubpart(MagazineSubpartName, out subpart) && subpart != null && subpart.Render != null)
                {
                    subpart.Render.Visible = entry.ShowBomb;
                    RemoveFloatingAt(i);
                    continue;
                }

                if (entry.AttemptsLeft <= 1)
                {
                    RemoveFloatingAt(i);
                    continue;
                }
                entry.AttemptsLeft--;
                _floating[i] = entry;
            }
        }

        private void RemoveFloatingAt(int idx)
        {
            int last = _floating.Count - 1;
            if (idx != last)
                _floating[idx] = _floating[last];
            _floating.RemoveAt(last);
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
