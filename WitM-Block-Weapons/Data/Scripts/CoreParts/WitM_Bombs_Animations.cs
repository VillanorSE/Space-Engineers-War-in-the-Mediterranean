// Hide/show subpart animations for WitM_BombRack_250, WitM_BombRack_500, and WitM_BombRack_1000.
// Hides each hanging bomb immediately on Firing, NoMagsToLoad, and EmptyOnGameLoad, then reveals
// it just before the rack's reload timer finishes (1795 / 2695 / 3595 ticks).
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
    }
}
