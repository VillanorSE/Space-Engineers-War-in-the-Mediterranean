// Joins split bomb stacks in the 250 lb rack and the bomb bays. WeaponCore loads all bombs but takes them from one stack only,
// so two single bombs in separate slots gave two drops for one bomb.
using Sandbox.Common.ObjectBuilders;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using Sandbox.ModAPI;

namespace WitM.BombRack
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false, "WitM_BombRack_250",
        "WitM_BombBay_250_Small", "WitM_BombBay_250", "WitM_BombBay_500_Small",
        "WitM_BombBay_500", "WitM_BombBay_1000_Small", "WitM_BombBay_1000")]
    public class BombRackStacks : MyGameLogicComponent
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
