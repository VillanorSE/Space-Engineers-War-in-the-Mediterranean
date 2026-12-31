// Yakobe's M1910 Maxim (Workshop 3431829641) fires the WitM MG rounds from WitM MG Belts.
// SmallTargetSpread.cs hands its definition to ChangeMaxim, so without that mod nothing here runs.
// Against our fixed MG: water cooled, so it never overheats and feeds two belts a load, but fires slower, is longer and costs more.
// Look, sound and spread stay the pack's.
using static Scripts.Structure;

namespace Scripts
{
    partial class Parts
    {
        internal static bool IsMaxim(WeaponDefinition gun)
        {
            return gun.HardPoint.PartName == "M1910 Maxim Machine Gun";
        }

        internal static void ChangeMaxim(WeaponDefinition gun)
        {
            var parts = new Parts();
            gun.Ammos = new[]
            {
                parts.WitM_FixedMG_Ammo, parts.WitM_FixedMG_Ball, parts.WitM_FixedMG_Tracers, parts.WitM_FixedMG_Incendiary,
            };
            gun.HardPoint.Loading.RateOfFire = 550; // the pack's, so its shot sound still fits; our MGs do 900
            gun.HardPoint.Loading.MagsToLoad = 2;
            gun.HardPoint.Loading.ReloadTime = 300;
            gun.HardPoint.Loading.HeatPerShot = 0;
            gun.HardPoint.HardWare.InventorySize = 0.048f; // 6 MG Belts
            gun.HardPoint.Loading.InventoryFillAmount = 1f;
        }
    }
}
