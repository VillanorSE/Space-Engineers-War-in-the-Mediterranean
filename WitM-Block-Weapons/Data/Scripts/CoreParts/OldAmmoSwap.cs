// Guns of other mods that we gave our own ammo: any of the pack's ammo that still gets into one becomes ours. That happens to
// guns placed before the change, and to NPC guns if MES reads the pack's definition before ours (it takes the first of a name).
// The old ammo would fill the gun and never fire. Containers and pockets are left alone.
using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using static Scripts.Structure;

namespace Scripts
{
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class OldAmmoSwap : MySessionComponentBase
    {
        private class Seen
        {
            public int Priority;
            public readonly List<string> Magazines = new List<string>();
        }

        private class Swap
        {
            public readonly HashSet<string> Old = new HashSet<string>();
            public string Ours;
        }

        // Block subtype -> weapon name -> every version of its definition that went to WeaponCore.
        private static Dictionary<string, Dictionary<string, List<Seen>>> _seen = new Dictionary<string, Dictionary<string, List<Seen>>>();
        private readonly Dictionary<string, Swap> _swaps = new Dictionary<string, Swap>();
        private readonly HashSet<MyInventoryBase> _watched = new HashSet<MyInventoryBase>();
        private readonly HashSet<MyInventoryBase> _pending = new HashSet<MyInventoryBase>();
        private readonly List<MyInventoryBase> _work = new List<MyInventoryBase>();
        private bool _server;
        private int _tick;

        internal static void Remember(WeaponDefinition gun)
        {
            if (_seen == null || gun.Ammos == null || gun.HardPoint.PartName == null || gun.Assignments.MountPoints == null)
                return;
            var version = new Seen { Priority = gun.HardPoint.DefinitionPriority };
            foreach (var ammo in gun.Ammos)
                if (!string.IsNullOrEmpty(ammo.AmmoMagazine) && ammo.AmmoMagazine != "Energy" && !version.Magazines.Contains(ammo.AmmoMagazine))
                    version.Magazines.Add(ammo.AmmoMagazine);
            foreach (var mount in gun.Assignments.MountPoints)
            {
                Dictionary<string, List<Seen>> weapons;
                if (!_seen.TryGetValue(mount.SubtypeId, out weapons))
                    _seen[mount.SubtypeId] = weapons = new Dictionary<string, List<Seen>>();
                List<Seen> versions;
                if (!weapons.TryGetValue(gun.HardPoint.PartName, out versions))
                    weapons[gun.HardPoint.PartName] = versions = new List<Seen>();
                versions.Add(version);
            }
        }

        public override void BeforeStart()
        {
            _server = MyAPIGateway.Multiplayer.IsServer;
            if (_server)
                FindSwaps();
            _seen = null;
            if (!_server)
                return;
            MyLog.Default.WriteLine("WitM old ammo: swapped for ours in " + _swaps.Count + " gun blocks");
            MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            var all = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(all, e => e is IMyCubeGrid);
            foreach (var grid in all)
                OnEntityAdd(grid);
        }

        private void FindSwaps()
        {
            foreach (var block in _seen)
            {
                var swap = new Swap();
                var allowed = new HashSet<string>();
                foreach (var versions in block.Value.Values)
                {
                    var used = versions[0];
                    foreach (var version in versions)
                        if (version.Priority > used.Priority)
                            used = version;
                    foreach (var magazine in used.Magazines)
                        allowed.Add(magazine);
                    if (swap.Ours == null && used.Magazines.Count > 0 && used.Magazines[0].StartsWith("WitM_"))
                        swap.Ours = used.Magazines[0];
                }
                if (swap.Ours == null)
                    continue;
                foreach (var versions in block.Value.Values)
                    foreach (var version in versions)
                        foreach (var magazine in version.Magazines)
                            if (!allowed.Contains(magazine))
                                swap.Old.Add(magazine);
                if (swap.Old.Count > 0)
                    _swaps[block.Key] = swap;
            }
        }

        protected override void UnloadData()
        {
            _seen = new Dictionary<string, Dictionary<string, List<Seen>>>();
            if (!_server)
                return;
            MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
            foreach (var inventory in _watched)
                inventory.ContentsChanged -= OnContentsChanged;
            _watched.Clear();
        }

        private void OnEntityAdd(IMyEntity entity)
        {
            var grid = entity as IMyCubeGrid;
            if (grid == null)
                return;
            grid.OnBlockAdded -= OnBlockAdded;
            grid.OnBlockAdded += OnBlockAdded;
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, b => b.FatBlock != null);
            foreach (var block in blocks)
                OnBlockAdded(block);
        }

        private void OnBlockAdded(IMySlimBlock block)
        {
            var gun = block.FatBlock as MyEntity;
            if (gun == null || !_swaps.ContainsKey(block.BlockDefinition.Id.SubtypeName))
                return;
            var inventory = gun.GetInventoryBase();
            if (inventory == null || !_watched.Add(inventory))
                return;
            inventory.ContentsChanged += OnContentsChanged;
            gun.OnClose += OnGunClose;
            OnContentsChanged(inventory);
        }

        private void OnGunClose(MyEntity gun)
        {
            gun.OnClose -= OnGunClose;
            var inventory = gun.GetInventoryBase();
            if (inventory != null && _watched.Remove(inventory))
                inventory.ContentsChanged -= OnContentsChanged;
        }

        private void OnContentsChanged(MyInventoryBase inventory)
        {
            if (HasOld(inventory))
                _pending.Add(inventory);
        }

        public override void UpdateAfterSimulation()
        {
            if (_pending.Count == 0 || ++_tick % 30 != 0)
                return;
            _work.AddRange(_pending);
            foreach (var inventory in _work)
                Exchange(inventory);
            _work.Clear();
        }

        private bool HasOld(MyInventoryBase inventory)
        {
            var block = inventory.Entity as IMyCubeBlock;
            Swap swap;
            if (block == null || !_swaps.TryGetValue(block.BlockDefinition.SubtypeId, out swap))
                return false;
            foreach (var item in inventory.GetItems())
                if (swap.Old.Contains(item.Content.SubtypeName))
                    return true;
            return false;
        }

        private void Exchange(MyInventoryBase any)
        {
            var inventory = any as MyInventory;
            var block = any.Entity as IMyCubeBlock;
            Swap swap;
            if (inventory == null || block == null || block.Closed || !_swaps.TryGetValue(block.BlockDefinition.SubtypeId, out swap))
            {
                _pending.Remove(any);
                return;
            }
            // WeaponCore sets the gun's room and what it takes a little after the block appears: wait for that.
            var oursId = new MyDefinitionId(typeof(MyObjectBuilder_AmmoMagazine), swap.Ours);
            if (inventory.Constraint == null || !inventory.Constraint.Check(oursId))
                return;
            _pending.Remove(any);
            var ours = MyDefinitionManager.Static.GetAmmoMagazineDefinition(oursId);
            if (ours == null)
                return;
            var shots = 0.0;
            foreach (var name in swap.Old)
            {
                var id = new MyDefinitionId(typeof(MyObjectBuilder_AmmoMagazine), name);
                var amount = inventory.GetItemAmount(id);
                if (amount <= 0)
                    continue;
                var old = MyDefinitionManager.Static.GetAmmoMagazineDefinition(id);
                shots += (double)amount * (old == null ? 1 : old.Capacity);
                inventory.RemoveItemsOfType(amount, id);
            }
            // Shot for shot, as far as there is room; the rest is lost.
            var room = (double)(inventory.MaxVolume - inventory.CurrentVolume) / ours.Volume + 0.001;
            var count = Math.Floor(Math.Min(Math.Ceiling(shots / Math.Max(1, ours.Capacity)), room));
            if (count >= 1)
                inventory.AddItems((MyFixedPoint)count, new MyObjectBuilder_AmmoMagazine { SubtypeName = swap.Ours });
        }
    }
}
