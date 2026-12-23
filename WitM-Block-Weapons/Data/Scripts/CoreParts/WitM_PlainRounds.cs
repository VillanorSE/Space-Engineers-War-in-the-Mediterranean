// The plain (non-tracer) round of each belt, and the 130 mm burst. Looks are tuned in WitM_Tracers.cs.
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        // 130 mm burst. The test shows both: AA the Fletcher one, SAP the vanilla one.
        // Final choice: change the next line to BurstFletcher or BurstVanilla.
        private static readonly string BurstForBoth = "";
        private const string BurstFletcher = "ExplosionSmall"; // needs Fletcher Armaments
        private const string BurstVanilla = "Explosion_LargeCaliberShell";
        private static string WitM_130BurstAA => BurstForBoth != "" ? BurstForBoth : BurstFletcher;
        private static string WitM_130BurstSAP => BurstForBoth != "" ? BurstForBoth : BurstVanilla;

        private AmmoDef WitM_FixedMG_Plain => WitM_Plain(WitM_FixedMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_GlazedTurret_LMG_Plain => WitM_Plain(WitM_GlazedTurret_LMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_Breda38_Plain => WitM_Plain(WitM_Breda38_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_HMG127_Plain => WitM_Plain(WitM_HMG127_Ammo, 1f, 0.04f, WispTicksGun);
        private AmmoDef YtD_SC20_AP_Plain => WitM_Plain(YtD_SC20_AP_ammo, 1.2f, 0.06f, WispTicks20mm);
        private AmmoDef YtD_SC20_HE_Plain => WitM_Plain(YtD_SC20_HE_ammo, 1.2f, 0.06f, WispTicks20mm);
    }
}
