// The non-tracer rounds of each belt, the all-tracer belts, and the 130 mm burst. Looks are tuned in WitM_Tracers.cs.
using static Scripts.Structure.WeaponDefinition;

namespace Scripts
{
    partial class Parts
    {
        private const string WitM_130BurstAA = "WitM_Explosion_130mm_AA";
        private const string WitM_130BurstSAP = "WitM_Explosion_130mm_SAP";

        private AmmoDef WitM_FixedMG_Ball => WitM_Ball(WitM_FixedMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_FixedMG_Incendiary => WitM_Incendiary(WitM_FixedMG_Ammo, 0.8f, 0.03f, WispTicksGun, 0.3f);
        private AmmoDef WitM_GlazedTurret_LMG_Ball => WitM_Ball(WitM_GlazedTurret_LMG_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_GlazedTurret_LMG_Incendiary => WitM_Incendiary(WitM_GlazedTurret_LMG_Ammo, 0.8f, 0.03f, WispTicksGun, 0.3f);
        private AmmoDef WitM_Breda38_Ball => WitM_Ball(WitM_Breda38_Ammo, 0.8f, 0.03f, WispTicksGun);
        private AmmoDef WitM_Breda38_Incendiary => WitM_Incendiary(WitM_Breda38_Ammo, 0.8f, 0.03f, WispTicksGun, 0.3f);
        private AmmoDef WitM_HMG127_Ball => WitM_Ball(WitM_HMG127_Ammo, 1f, 0.04f, WispTicksGun);
        private AmmoDef WitM_HMG127_Incendiary => WitM_Incendiary(WitM_HMG127_Ammo, 1f, 0.04f, WispTicksGun, 0.5f);
        private AmmoDef YtD_SC20_AP_Plain => WitM_Plain(YtD_SC20_AP_ammo, 1.2f, 0.06f, WispTicks20mm);
        private AmmoDef YtD_SC20_HE_Plain => WitM_Plain(YtD_SC20_HE_ammo, 1.2f, 0.06f, WispTicks20mm);

        // The all-tracer belt of each MG and HMG.
        private AmmoDef WitM_FixedMG_Tracers => WitM_AllTracer(WitM_FixedMG_Ammo);
        private AmmoDef WitM_GlazedTurret_LMG_Tracers => WitM_AllTracer(WitM_GlazedTurret_LMG_Ammo);
        private AmmoDef WitM_Breda38_Tracers => WitM_AllTracer(WitM_Breda38_Ammo);
        private AmmoDef WitM_HMG127_Tracers => WitM_AllTracer(WitM_HMG127_Ammo);
    }
}
