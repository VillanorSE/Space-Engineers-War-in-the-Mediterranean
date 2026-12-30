using System.Collections.Generic;
using System.Text.RegularExpressions;
using Sandbox.Definitions;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;

namespace Scripts
{
    partial class Parts
    {
        // What the 20 mm AP and HE rounds do to plane skin, tank plates and functional blocks. The same file is in both weapon mods.
        // Keep the lists short: WeaponCore checks every entry against every block at world load, once for each gun block and round.
        // Plates: every pack writes the thickness in the name and gives 8 integrity (0.08 steel plates) per mm.
        private const float AP20Plate75 = 0.1f; // 75 mm and thicker
        // Functional blocks are seats, engines, tanks, batteries, thrusters and gyros. AP: up to this much per hit, set so that a
        // whole number of hits breaks the block and nothing of the last round is left for the blocks behind it.
        private const float AP20Functional = 100f;
        private const float AP20Damage = 60f; // BaseDamage of the round

        private const float HE20Thin = 0.63f; // light armor and all that WeaponCore does not count as armor, tank plates too; used in the HE round
        private const float HE20Skin = 1.5f;  // on top of HE20Thin: plane skin (armor blocks of interior plates)
        private const float HE20Plate50 = 0.6f; // on top of HE20Thin: 50 and 62 mm
        private const float HE20Plate75 = 0.0714f;
        // HE on functional blocks, on average over the block's faces. A burst counts once for each cell of a block it reaches,
        // so without this a large block would take several times as much.
        private const float HE20Functional = 69f;
        private const float HE20Root = 48f, HE20Beside = 26f; // direct hit and burst on the cell hit, burst on a cell beside it
        private static CustomScalesDef _ap20Scales, _he20Scales;
        private CustomScalesDef WitM_AP20Scales { get { WitM_20mmLists(); return _ap20Scales; } }
        private CustomScalesDef WitM_HE20Scales { get { WitM_20mmLists(); return _he20Scales; } }

        private void WitM_20mmLists()
        {
            if (_he20Scales.Types != null)
                return;
            var ap = new List<CustomBlocksDef>();
            var he = new List<CustomBlocksDef>();
            var names = new HashSet<string>(); // WeaponCore stops at a name that comes twice
            foreach (var type in KineticModifer.Types)
                if (names.Add(type.SubTypeId))
                {
                    ap.Add(type);
                    he.Add(type);
                }
            var millimetres = new Regex(@"(\d+)mm");
            foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
            {
                var block = def as MyCubeBlockDefinition;
                if (block == null)
                    continue;
                var name = def.Id.SubtypeName;
                var found = millimetres.Match(name);
                int mm;
                if (found.Success && int.TryParse(found.Groups[1].Value, out mm) && mm >= 50 && block.MaxIntegrity >= mm * 4 && def.Id.TypeId.ToString() == "MyObjectBuilder_CubeBlock")
                {
                    if (!names.Add(name))
                        continue;
                    if (mm >= 75)
                        ap.Add(new CustomBlocksDef { SubTypeId = name, Modifier = AP20Plate75 });
                    he.Add(new CustomBlocksDef { SubTypeId = name, Modifier = mm >= 75 ? HE20Plate75 : HE20Plate50 });
                }
                else if (block.CubeSize == VRage.Game.MyCubeSize.Small && block.MaxIntegrity < 50f && name.Contains("Armor") && def.Id.TypeId.ToString() == "MyObjectBuilder_CubeBlock")
                {
                    if (names.Add(name))
                        he.Add(new CustomBlocksDef { SubTypeId = name, Modifier = HE20Skin });
                }
                else if (def is MyCockpitDefinition || def is MyPowerProducerDefinition || def is MyGasTankDefinition || def is MyThrustDefinition || def is MyGyroDefinition)
                {
                    if (block.CubeSize == VRage.Game.MyCubeSize.Small && names.Add(name))
                    {
                        // cells beside the one hit, on average over the block's faces
                        var size = block.Size;
                        float beside = (3f - 1f / size.X - 1f / size.Y - 1f / size.Z) * 4f / 3f;
                        he.Add(new CustomBlocksDef { SubTypeId = name, Modifier = HE20Functional / ((HE20Root + HE20Beside * beside) * HE20Thin) });
                        float health = block.MaxIntegrity / System.Math.Max(0.01f, block.GeneralDamageMultiplier);
                        if (health > AP20Damage)
                            ap.Add(new CustomBlocksDef { SubTypeId = name, Modifier = health * 1.005f / (float)System.Math.Ceiling(health / AP20Functional) / AP20Damage });
                    }
                }
            }
            _ap20Scales = new CustomScalesDef { IgnoreAllOthers = false, Types = ap.ToArray() };
            _he20Scales = new CustomScalesDef { IgnoreAllOthers = false, Types = he.ToArray() };
        }
    }
}
