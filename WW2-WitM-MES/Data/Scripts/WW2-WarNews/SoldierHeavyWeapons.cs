using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WW2WarNews
{
    // A dead soldier keeps no Boys rifle, PIAT or their ammo, so killing guards doesn't hand them out.
    // His body can be searched for 30 s; rifles and SMGs stay on it as before. Server only.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class SoldierHeavyWeapons : MySessionComponentBase
    {
        private static readonly HashSet<string> Stripped = new HashSet<string>
        {
            "WitM_BoysAT", "WitM_ATRifleAmmo", "WitM_PIAT", "WitM_PIATBomb"
        };

        private readonly HashSet<IMyCharacter> _watched = new HashSet<IMyCharacter>();
        private readonly List<VRage.Game.ModAPI.Ingame.MyInventoryItem> _items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
        private bool _registered;

        public override void BeforeStart()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;
            MyAPIGateway.Entities.OnEntityAdd += Watch;
            _registered = true;
            var existing = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(existing, e => e is IMyCharacter);
            foreach (var entity in existing)
                Watch(entity);
        }

        protected override void UnloadData()
        {
            if (!_registered)
                return;
            MyAPIGateway.Entities.OnEntityAdd -= Watch;
            foreach (var character in _watched)
            {
                character.CharacterDied -= OnDied;
                character.OnMarkForClose -= Forget;
            }
            _watched.Clear();
        }

        private void Watch(IMyEntity entity)
        {
            var character = entity as IMyCharacter;
            if (character == null || !IsSoldier(character) || !_watched.Add(character))
                return;
            character.CharacterDied += OnDied;
            character.OnMarkForClose += Forget;
        }

        // The soldier bodies of WitM-Characters; players never wear them (UsableByPlayer false).
        private static bool IsSoldier(IMyCharacter character)
        {
            if (character.Definition == null)
                return false;
            var body = character.Definition.Id.SubtypeName;
            return body == "WW2_ItalianRifleman_NPC" || body == "WW2_FrenchRifleman_NPC";
        }

        private void Forget(IMyEntity entity)
        {
            var character = entity as IMyCharacter;
            if (character == null)
                return;
            character.CharacterDied -= OnDied;
            character.OnMarkForClose -= Forget;
            _watched.Remove(character);
        }

        private void OnDied(IMyCharacter character)
        {
            try
            {
                var inventory = character.GetInventory() as VRage.Game.ModAPI.IMyInventory;
                if (inventory == null)
                    return;
                _items.Clear();
                inventory.GetItems(_items);
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    if (Stripped.Contains(_items[i].Type.SubtypeId))
                        inventory.RemoveItemAmount(inventory.GetItemByID(_items[i].ItemId), _items[i].Amount);
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine("WW2-WitM soldier weapons: " + e);
            }
        }
    }
}
