using System.Collections.Generic;
using Sandbox.Definitions;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;

namespace Scripts
{
    partial class Parts
    {
        // The 20 mm HE round against KONTAKT tank armor. WeaponCore counts those plates as ordinary blocks, so they are named here.
        private const float HE20TankArmor = 0.25f;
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
                    if (def is MyCubeBlockDefinition && name.StartsWith("KGS_Armour") && names.Add(name))
                        types.Add(new CustomBlocksDef { SubTypeId = name, Modifier = HE20TankArmor });
                }
                _he20Scales = new CustomScalesDef { IgnoreAllOthers = false, Types = types.ToArray() };
                return _he20Scales;
            }
        }
    }
}
