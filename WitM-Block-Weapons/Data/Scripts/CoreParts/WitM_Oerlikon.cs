// Fletcher Armaments' 20 mm Oerlikons (Workshop 2844434226) fire the WitM 20 mm rounds from WitM 20 mm Belts. SmallTargetSpread.cs
// hands their definitions to ChangeOerlikon, so without that mod nothing here runs.
// Damage is our rounds'; flight (range, speed, no drop), tracers, sounds and casings stay the pack's.
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        private const string OerlikonDrum = "20mmDrum";

        internal static bool IsOerlikon(WeaponDefinition gun)
        {
            return gun.Ammos != null && gun.Ammos.Length > 0 && gun.Ammos[0].AmmoMagazine == OerlikonDrum;
        }

        internal static void ChangeOerlikon(WeaponDefinition gun)
        {
            var parts = new Parts();
            var he = PackRound(gun, "20mm HE-T");
            var ap = PackRound(gun, "20mm AP-T");
            var dark = PackRound(gun, "20mm HE-I");
            // HE first: it is what an anti-aircraft gun fires until someone switches.
            gun.Ammos = new[]
            {
                InPackLook(parts.YtD_SC20_HE_ammo, he), InPackLook(parts.YtD_SC20_HE_Plain, dark),
                InPackLook(parts.YtD_SC20_AP_ammo, ap), InPackLook(parts.YtD_SC20_AP_Plain, dark),
            };
        }

        private static AmmoDef PackRound(WeaponDefinition gun, string name)
        {
            foreach (var ammo in gun.Ammos)
                if (ammo.AmmoRound == name)
                    return ammo;
            return gun.Ammos[0];
        }

        private static AmmoDef InPackLook(AmmoDef ours, AmmoDef pack)
        {
            ours.Trajectory = pack.Trajectory;
            ours.AmmoGraphics = pack.AmmoGraphics;
            ours.AmmoAudio = pack.AmmoAudio;
            ours.Ejection = pack.Ejection;
            // WeaponCore cuts a large grid gun's hits on small grids to a quarter unless a round sets one of its grid scales.
            if (ours.DamageScales.Grids.Large < 0 && ours.DamageScales.Grids.Small < 0)
                ours.DamageScales.Grids.Small = 1f;
            // One round in four without a tracer, as in the pack.
            if (ours.HardPointUsable)
                ours.Pattern.Patterns = new[] { ours.AmmoRound, ours.AmmoRound + PlainSuffix, ours.AmmoRound };
            return ours;
        }
    }
}
