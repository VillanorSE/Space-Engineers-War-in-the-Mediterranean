// The non-tracer rounds of each belt, the all-tracer belts, and the 130 mm burst. Looks are tuned in WitM_Tracers.cs.
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        // 130 mm burst. The test shows both: AA the Fletcher one, SAP the vanilla one.
        // Final choice: change the next line to BurstFletcher or BurstVanilla.
        private static readonly string BurstForBoth = "";
        private const string BurstFletcher = "WitM_Explosion_130mm_AA"; // same look as Fletcher's ExplosionSmall
        private const string BurstVanilla = "WitM_Explosion_130mm_SAP";
        private static string WitM_130BurstAA => BurstForBoth != "" ? BurstForBoth : BurstFletcher;
        private static string WitM_130BurstSAP => BurstForBoth != "" ? BurstForBoth : BurstVanilla;

        private AmmoDef WitM_FixedMG_Ball => WitM_Ball(WitM_FixedMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_FixedMG_Incendiary => WitM_Incendiary(WitM_FixedMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_GlazedTurret_LMG_Ball => WitM_Ball(WitM_GlazedTurret_LMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_GlazedTurret_LMG_Incendiary => WitM_Incendiary(WitM_GlazedTurret_LMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_Breda38_Ball => WitM_Ball(WitM_Breda38_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_Breda38_Incendiary => WitM_Incendiary(WitM_Breda38_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_HMG127_Ball => WitM_Ball(WitM_HMG127_Ammo, 1f, 0.04f, WispTicksGun);
        private AmmoDef WitM_HMG127_Incendiary => WitM_Incendiary(WitM_HMG127_Ammo, 1f, 0.04f, WispTicksGun);
        private AmmoDef YtD_SC20_AP_Plain => WitM_Plain(YtD_SC20_AP_ammo, 1.2f, 0.06f, WispTicks20mm);
        private AmmoDef YtD_SC20_HE_Plain => WitM_Plain(YtD_SC20_HE_ammo, 1.2f, 0.06f, WispTicks20mm);

        // The all-tracer belt of each MG and HMG.
        private AmmoDef WitM_FixedMG_Tracers => WitM_AllTracer(WitM_FixedMG_Ammo);
        private AmmoDef WitM_GlazedTurret_LMG_Tracers => WitM_AllTracer(WitM_GlazedTurret_LMG_Ammo);
        private AmmoDef WitM_Breda38_Tracers => WitM_AllTracer(WitM_Breda38_Ammo);
        private AmmoDef WitM_HMG127_Tracers => WitM_AllTracer(WitM_HMG127_Ammo);
    }
}
