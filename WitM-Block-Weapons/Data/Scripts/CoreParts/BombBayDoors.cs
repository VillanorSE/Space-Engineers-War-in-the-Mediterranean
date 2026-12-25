// Bomb bay doors: open while the block is switched on, closed while it is off. Not a WeaponCore animation, because
// WeaponCore plays its On/Off animations only for the player who clicks the switch, and only after a running reload.
using System;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;

namespace WitM.BombRack
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_ConveyorSorter), false,
        "WitM_BombBay_250_Small", "WitM_BombBay_250", "WitM_BombBay_500_Small",
        "WitM_BombBay_500", "WitM_BombBay_1000_Small", "WitM_BombBay_1000")]
    public class BombBayDoors : MyGameLogicComponent
    {
        private const float TravelTicks = 60f;
        private static readonly string[] Names = { "DoorLeft", "DoorRight" };

        private readonly MyEntitySubpart[] _doors = new MyEntitySubpart[2];
        private readonly Matrix[] _closed = new Matrix[2];
        private IMyFunctionalBlock _block;
        private float _open;    // 0 closed, 1 open

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            if (!MyAPIGateway.Utilities.IsDedicated)
                NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            if (_block == null)
            {
                _block = (IMyFunctionalBlock)Entity;
                if (_block.CubeGrid.Physics == null)    // projection or build preview
                    return;
                _block.EnabledChanged += OnEnabledChanged;
                _open = _block.Enabled ? 1f : 0f;
            }
            Pose();
        }

        public override void UpdateBeforeSimulation()
        {
            float goal = _block.Enabled ? 1f : 0f;
            _open = _open < goal ? Math.Min(goal, _open + 1f / TravelTicks) : Math.Max(goal, _open - 1f / TravelTicks);
            Pose();
            if (_open == goal)
                NeedsUpdate &= ~MyEntityUpdateEnum.EACH_FRAME;
        }

        private void OnEnabledChanged(IMyTerminalBlock block)
        {
            NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
        }

        // the game makes new door parts whenever the block's model changes (built, damaged)
        private void OnDoorClosed(IMyEntity door)
        {
            door.OnClose -= OnDoorClosed;
            if (Entity != null && !Entity.MarkedForClose)
                NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        private void Pose()
        {
            float angle = MathHelper.SmoothStep(0f, MathHelper.PiOver2, _open);
            for (int i = 0; i < 2; i++)
            {
                MyEntitySubpart door;
                if (!Entity.TryGetSubpart(Names[i], out door))
                    continue;
                if (door != _doors[i])
                {
                    _doors[i] = door;
                    _closed[i] = door.PositionComp.LocalMatrixRef;
                    ((IMyEntity)door).OnClose += OnDoorClosed;
                }

                // each door hangs from its hinge on the bay's outer edge and swings down
                Vector3 hinge = _closed[i].Translation;
                Matrix turned = _closed[i] * Matrix.CreateRotationZ(hinge.X > 0 ? angle : -angle);
                turned.Translation = hinge;
                door.PositionComp.SetLocalMatrix(ref turned);
            }
        }

        public override void Close()
        {
            if (_block != null)
                _block.EnabledChanged -= OnEnabledChanged;
            for (int i = 0; i < 2; i++)
                if (_doors[i] != null)
                    ((IMyEntity)_doors[i]).OnClose -= OnDoorClosed;
            _block = null;
        }
    }
}
