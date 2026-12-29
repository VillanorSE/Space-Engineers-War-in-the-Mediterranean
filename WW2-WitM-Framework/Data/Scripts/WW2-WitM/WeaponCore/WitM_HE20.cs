using System.Collections.Generic;
using Sandbox.Definitions;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;

namespace Scripts
{
    partial class Parts
    {
        // The 20 mm HE round against KONTAKT tank parts. WeaponCore counts them as ordinary blocks, so they are named here.
        // The thin sheets (4 mm and the like) that planes use stay out by their integrity.
        private const float HE20TankArmor = 0.15f;
        private const float HE20ThinSheet = 100f;
        private static CustomScalesDef _he20Scales;

        private CustomScalesDef WitM_HE20Scales
        {
            get
            {
                if (_he20Scales.Types != null)
                    return _he20Scales;
                var types = new List<CustomBlocksDef>();
                var names = new HashSet<string>(); // WeaponCore stops at a name that comes twice
                foreach (var type in KineticModifer.Types)
                    if (names.Add(type.SubTypeId))
                        types.Add(type);
                foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
                {
                    var name = def.Id.SubtypeName;
                    var block = def as MyCubeBlockDefinition;
                    if (block != null && name.StartsWith("KGS_") && block.MaxIntegrity >= HE20ThinSheet && names.Add(name))
                        types.Add(new CustomBlocksDef { SubTypeId = name, Modifier = HE20TankArmor });
                }
                _he20Scales = new CustomScalesDef { IgnoreAllOthers = false, Types = types.ToArray() };
                return _he20Scales;
            }
        }
    }
}
