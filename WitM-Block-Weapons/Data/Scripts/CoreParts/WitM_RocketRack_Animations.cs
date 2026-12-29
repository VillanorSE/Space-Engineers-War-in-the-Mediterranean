// Each rocket leaves the rack when fired and comes back just before the 2700-tick reload ends.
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
        private RelMove RocketInstant(MoveType moveType, uint ticks = 1) => new RelMove
        {
            CenterEmpty = "",
            TicksToMove = ticks,
            MovementType = moveType,
            LinearPoints = moveType == Show ? new XYZ[0] : new[] { Transformation(0, 0, 0) },
            Rotation = Transformation(0, 0, 0),
            RotAroundCenter = Transformation(0, 0, 0),
        };

        private PartAnimationSetDef RocketHideShowSet(string subpartId, string barrelId, uint reloadDelayTicks) =>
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
                    [NoMagsToLoad] = new[] { RocketInstant(Hide) },
                    [EmptyOnGameLoad] = new[] { RocketInstant(Hide) },
                    [Firing] = new[] { RocketInstant(Hide) },
                    [Reloading] = new[]
                    {
                        RocketInstant(Hide),
                        RocketInstant(Delay, reloadDelayTicks),
                        RocketInstant(Show),
                    },
                },
            };

        private AnimationDef WitM_RocketRack_Anim => new AnimationDef
        {
            AnimationSets = new[]
            {
                RocketHideShowSet("Rocket_1", "muzzle_missile_1", 2695),
                RocketHideShowSet("Rocket_2", "muzzle_missile_2", 2695),
                RocketHideShowSet("Rocket_3", "muzzle_missile_3", 2695),
                RocketHideShowSet("Rocket_4", "muzzle_missile_4", 2695),
            },
        };
    }
}
