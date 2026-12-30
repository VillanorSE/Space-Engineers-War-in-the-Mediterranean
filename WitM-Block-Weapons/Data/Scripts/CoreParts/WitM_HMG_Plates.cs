using System.Collections.Generic;
using System.Text.RegularExpressions;
using Sandbox.Definitions;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;

namespace Scripts
{
    partial class Parts
    {
        // What the 12.7 mm HMG does to tank plates: about half the speed of the 20 mm AP at every thickness.
        // WeaponCore checks every entry against every block at world load, once for each HMG block and round: keep the list short.
        // The glazed turrets go without it: they are aircraft turrets, and their 8 blocks would add about 16 s to the 12 s.
        private const float HmgPlate = 0.5f;    // 25 to 74 mm
        private const float HmgPlate75 = 0.07f; // 75 mm and thicker
        private static CustomScalesDef _hmgPlates;

        private static AmmoDef[] WitM_WithoutPlates(params AmmoDef[] rounds)
        {
            for (int i = 0; i < rounds.Length; i++)
                rounds[i].DamageScales.Custom = default(CustomScalesDef);
            return rounds;
        }

        private CustomScalesDef WitM_HmgPlates
        {
            get
            {
                if (_hmgPlates.Types != null)
                    return _hmgPlates;
                var plates = new List<CustomBlocksDef>();
                var names = new HashSet<string>(); // WeaponCore stops at a name that comes twice
                var millimetres = new Regex(@"(\d+)mm");
                foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
                {
                    var block = def as MyCubeBlockDefinition;
                    if (block == null || !block.Public || def.Id.TypeId.ToString() != "MyObjectBuilder_CubeBlock")
                        continue;
                    var name = def.Id.SubtypeName;
                    var found = millimetres.Match(name);
                    int mm;
                    if (found.Success && int.TryParse(found.Groups[1].Value, out mm) && mm >= 25 && block.MaxIntegrity >= mm * 4 && names.Add(name))
                        plates.Add(new CustomBlocksDef { SubTypeId = name, Modifier = mm >= 75 ? HmgPlate75 : HmgPlate });
                }
                return _hmgPlates = new CustomScalesDef { IgnoreAllOthers = false, Types = plates.ToArray() };
            }
        }
    }
}
