using System.Collections.Generic;
using System.Text.RegularExpressions;
using Sandbox.Definitions;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;

namespace Scripts
{
    partial class Parts
    {
        // What the 7.7 mm MG does to tank plates: about 1.5 times as long as the 12.7 mm HMG. The same file is in both weapon mods.
        // WeaponCore checks every entry against every block at world load, once for each MG block and round: keep the list short.
        // Blocks above 600 integrity (100 mm plates) are not listed: the rounds' MaxIntegrity of 600 already stops the MG there.
        private const float MgPlate = 0.45f;   // 25 to 74 mm
        private const float MgPlate75 = 0.06f; // 75 mm and thicker
        private const float MgHeavy = 0.47f;   // heavy armor; used in the MG rounds
        private static CustomScalesDef _mgPlates;

        private CustomScalesDef WitM_MgPlates
        {
            get
            {
                if (_mgPlates.Types != null)
                    return _mgPlates;
                var plates = new List<CustomBlocksDef>();
                var names = new HashSet<string>(); // WeaponCore stops at a name that comes twice
                var millimetres = new Regex(@"(\d+)mm");
                foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
                {
                    var block = def as MyCubeBlockDefinition;
                    if (block == null || !block.Public || block.MaxIntegrity > 601 || def.Id.TypeId.ToString() != "MyObjectBuilder_CubeBlock")
                        continue;
                    var name = def.Id.SubtypeName;
                    var found = millimetres.Match(name);
                    int mm;
                    if (found.Success && int.TryParse(found.Groups[1].Value, out mm) && mm >= 25 && block.MaxIntegrity >= mm * 4 && names.Add(name))
                        plates.Add(new CustomBlocksDef { SubTypeId = name, Modifier = mm >= 75 ? MgPlate75 : MgPlate });
                }
                return _mgPlates = new CustomScalesDef { IgnoreAllOthers = false, Types = plates.ToArray() };
            }
        }
    }
}
