// Joins split rocket stacks in the 4-rocket racks. WeaponCore loads four rockets but takes them from one stack only,
// so split stacks gave free shots (same fix as BombRackStacks.cs).
using Sandbox.Common.ObjectBuilders;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using Sandbox.ModAPI;

namespace WitM.RocketRack
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false, "127HvarMain", "WitM_RocketRack_A", "WitM_RocketRack_B")]
    public class RocketRackStacks : MyGameLogicComponent
    {
        private MyInventoryBase _inventory;

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;

            if (_inventory == null)
            {
                _inventory = Entity.GetInventory() as MyInventoryBase;
                if (_inventory == null)
                    return;
                _inventory.ContentsChanged += OnContentsChanged;
            }

            var inventory = (IMyInventory)_inventory;
            for (int i = inventory.ItemCount - 1; i > 0; i--)
                inventory.TransferItemTo(inventory, i, 0, true, null, false);
        }

        private void OnContentsChanged(MyInventoryBase inventory)
        {
            if (((IMyInventory)inventory).ItemCount > 1)
                NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void Close()
        {
            if (_inventory != null)
                _inventory.ContentsChanged -= OnContentsChanged;
            _inventory = null;
        }
    }
}
