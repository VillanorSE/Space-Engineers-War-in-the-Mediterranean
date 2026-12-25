// Hide/show subpart animations for the bomb racks (WitM_BombRack_*) and bomb bays (WitM_BombBay_*).
// Hides each hanging bomb immediately on Firing, NoMagsToLoad, and EmptyOnGameLoad, then reveals
// it 5 ticks before the reload timer finishes. The bay doors are not here: see BombBayDoors.cs.
using System.Collections.Generic;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AnimationDef;
using static Scripts.Structure.WeaponDefinition.AnimationDef.PartAnimationSetDef.EventTriggers;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove.MoveType;

namespace Scripts
{
    partial class Parts
    {
        private RelMove BombInstant(MoveType moveType, uint ticks = 1) => new RelMove
        {
            CenterEmpty = "",
            TicksToMove = ticks,
            MovementType = moveType,
            LinearPoints = moveType == Show ? new XYZ[0] : new[] { Transformation(0, 0, 0) },
            Rotation = Transformation(0, 0, 0),
            RotAroundCenter = Transformation(0, 0, 0),
        };

        private PartAnimationSetDef BombHideShowSet(string subpartId, string barrelId, uint reloadDelayTicks) =>
            new PartAnimationSetDef
            {
                SubpartId = Names(subpartId),
                BarrelId = barrelId,
                StartupFireDelay = 0,
                AnimationDelays = Delays(),
                Reverse = Events(),
                Loop = Events(),
                EventMoveSets = new Dictionary<PartAnimationSetDef.EventTriggers, RelMove[]>
                {
                    [NoMagsToLoad] = new[] { BombInstant(Hide) },
                    [EmptyOnGameLoad] = new[] { BombInstant(Hide) },
                    [Firing] = new[] { BombInstant(Hide) },
                    [Reloading] = new[]
                    {
                        BombInstant(Hide),
                        BombInstant(Delay, reloadDelayTicks),
                        BombInstant(Show),
                    },
                },
            };

        private AnimationDef WitM_BombRack_250_Anim => new AnimationDef
        {
            AnimationSets = new[]
            {
                BombHideShowSet("Bomb_1", "muzzle_bomb_1", 1795),
                BombHideShowSet("Bomb_2", "muzzle_bomb_2", 1795),
            },
        };

        private AnimationDef WitM_BombRack_500_Anim => new AnimationDef
        {
            AnimationSets = new[]
            {
                BombHideShowSet("Bomb_1", "muzzle_bomb_1", 2695),
            },
        };

        private AnimationDef WitM_BombRack_1000_Anim => new AnimationDef
        {
            AnimationSets = new[]
            {
                BombHideShowSet("Bomb_1", "muzzle_bomb_1", 3595),
            },
        };

        private AnimationDef BombBayAnim(int bombs, uint reloadTicks)
        {
            var sets = new PartAnimationSetDef[bombs];
            for (int i = 0; i < bombs; i++)
                sets[i] = BombHideShowSet("Bomb_" + (i + 1), "muzzle_bomb_" + (i + 1), reloadTicks - 5);
            return new AnimationDef { AnimationSets = sets };
        }

        private AnimationDef WitM_BombBay_250_Small_Anim => BombBayAnim(6, 3600);
        private AnimationDef WitM_BombBay_250_Anim => BombBayAnim(18, 5400);
        private AnimationDef WitM_BombBay_500_Small_Anim => BombBayAnim(3, 5400);
        private AnimationDef WitM_BombBay_500_Anim => BombBayAnim(9, 7200);
        private AnimationDef WitM_BombBay_1000_Small_Anim => BombBayAnim(3, 7200);
        private AnimationDef WitM_BombBay_1000_Anim => BombBayAnim(9, 9000);
    }
}
