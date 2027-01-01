// Fletcher Armaments' 20 mm Oerlikons (Workshop 2844434226) fire the WitM 20 mm rounds from WitM 20 mm Belts. SmallTargetSpread.cs
// hands their definitions to ChangeOerlikon, so without that mod nothing here runs.
// Damage is our rounds', but AP does a quarter to large grids: about what the pack's drum did (owner 2026-12-30). Flight (range, speed, no drop) and casings stay the pack's.
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        private const string OerlikonDrum = "20mmDrum";

        private const float OerlikonAPLarge = 0.25f; // 60 a hit would make massed AA guns a threat to ships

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
                WeakOnShips(InPackLook(parts.YtD_SC20_AP_ammo, ap)), WeakOnShips(InPackLook(parts.YtD_SC20_AP_Plain, dark)),
            };
        }

        private static AmmoDef PackRound(WeaponDefinition gun, string name)
        {
            foreach (var ammo in gun.Ammos)
                if (ammo.AmmoRound == name)
                    return ammo;
            return gun.Ammos[0];
        }

        // The round ignores all grid and armor scales until NoGridOrArmorScaling is off; its unused heavy armor scale must not wake up with it.
        private static AmmoDef WeakOnShips(AmmoDef ap)
        {
            ap.NoGridOrArmorScaling = false;
            ap.DamageScales.Grids.Large = OerlikonAPLarge;
            ap.DamageScales.Armor.Heavy = -1f;
            return ap;
        }

        private static AmmoDef InPackLook(AmmoDef ours, AmmoDef pack)
        {
            ours.Trajectory = pack.Trajectory;
            if (ours.HardPointUsable) // with our tracer at the pack's speed, from PackTracers.cs; a round without one keeps its own wisp. Hits and their sounds are the round's own.
            {
                var hit = ours.AmmoGraphics.Particles.Hit;
                ours.AmmoGraphics = pack.AmmoGraphics;
                ours.AmmoGraphics.Particles.Hit = hit;
            }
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
