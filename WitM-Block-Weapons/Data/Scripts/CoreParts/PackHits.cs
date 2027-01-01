// The hits of the Workshop's guns: sparks, ricochets, bursts and their sounds as those of WitM's own rounds of that calibre. Damage stays the pack's.
// Fletcher's armour-piercing rounds had no hit at all, and his others a burst that was silent off screen. PackTracers.cs applies this to every round it gives a tracer.
using VRageMath;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;

namespace Scripts
{
    internal static class PackHits
    {
        private const string Bullet = "WitM_Hit_Bullet";
        private const string Shell20 = "WitM_Hit_AP20mm", Shell37 = "WitM_Hit_AP37mm";
        private const string Burst20 = "WitM_Burst_20mm", Burst37 = "WitM_Burst_37mm", Burst120 = "WitM_Hit_130mm";

        internal static void Change(AmmoDef ammo, PackTracers.Size size, bool airBurst)
        {
            var ap = ammo.AmmoRound.Replace("CAP_", "").Contains("AP"); // one without AP in its name is HE
            var solid = ammo.AmmoRound.Contains("APHE") ? Burst37 : Shell37; // a charge in the shell
            switch (size)
            {
                case PackTracers.Size.Mg:
                    Bullets(ammo, "WitM_MG_Hit", 0.8f, 0.75f);
                    break;
                case PackTracers.Size.Hmg:
                    Bullets(ammo, "WitM_HMG_Tracer_Hit", 0.65f, 0.6f);
                    break;
                case PackTracers.Size.Mm20:
                    if (ap)
                        Hit(ammo, "WitM_20mm_Hit", 0.8f, 0.75f, Shell20);
                    else
                        Hit(ammo, "WitM_20mm_HE_Hit", 1f, 1f, Burst20);
                    break;
                case PackTracers.Size.Mm37:
                case PackTracers.Size.Tank:
                    if (ap)
                        Hit(ammo, size == PackTracers.Size.Tank ? "WitM_Tank_Hit" : "WitM_37mm_Hit", 1f, 1f, solid); // each in the colour of its tracer
                    else if (!ammo.AmmoRound.Contains("Canister"))
                        Hit(ammo, "WitM_Explosion_37mm", 0.2f, 1f, Burst37);
                    break;
                case PackTracers.Size.Mm57:
                    if (ap)
                        Hit(ammo, "WitM_Tank_Hit", 1.25f, 1f, solid);
                    else if (airBurst || ammo.AmmoRound.Contains("VT"))
                        AirBurst(ammo);
                    else
                        Hit(ammo, "WitM_Explosion_37mm", 0.3f, 1f, Burst37);
                    break;
                case PackTracers.Size.Mm60:
                    if (ap)
                        Hit(ammo, "WitM_Tank_Hit", 1.25f, 1f, solid);
                    else
                        Hit(ammo, "WitM_Explosion_37mm", 0.35f, 1f, Burst37);
                    break;
                case PackTracers.Size.Mm105:
                    if (ap)
                        Hit(ammo, "WitM_Tank_Hit", 1.6f, 1f, solid);
                    else
                        Explosion(ammo, "WitM_Explosion_Shell", ammo.AmmoRound.Contains("HEAT") ? 0.8f : 1.2f, Burst120, false);
                    break;
                case PackTracers.Size.Mm165:
                    Explosion(ammo, "WitM_Explosion_Large", 0.85f, "WitM_Blast_155mm", true);
                    break;
                case PackTracers.Size.Mm120:
                    if (ap)
                        Hit(ammo, "WitM_Tank_Hit", 1.6f, 1f, solid);
                    else
                    {
                        Sounds(ammo, Burst120, "", "", 1f); // the pack's explosion is as big as it should be
                        ammo.AmmoGraphics.Particles.Hit.Offset = AlongShot;
                    }
                    break;
            }
        }

        // The game shows the effect along the flight of the shell, so that sparks fly on and off the plate. At 0 they always point the same way.
        private static readonly Vector3D AlongShot = Vector3D.MaxValue;

        // A round that ends in an explosion shows only that one's effect, others only the hit's.
        private static void Hit(AmmoDef ammo, string effect, float scale, float chance, string sound)
        {
            Effect(ammo, effect, scale, chance, 3000);
            var burst = sound == Burst20 || sound == Burst37;
            Sounds(ammo, sound, burst ? "" : sound + "Ground", burst ? "" : "WitM_Hit_BulletWater", 1f);
        }

        private static void Explosion(AmmoDef ammo, string effect, float scale, string sound, bool grounds)
        {
            Effect(ammo, effect, scale, 1f, 3000);
            Sounds(ammo, sound, grounds ? sound + "Ground" : "", grounds ? sound + "Water" : "", 1f);
        }

        // The sound of a round flying past. Automatic guns have none: each would take a sound slot (Mike Dude, 2026-12-31). Yakobe's pack gives nearly every round the game's own looping one.
        internal static void Travel(AmmoDef ammo, PackTracers.Size size)
        {
            switch (size)
            {
                case PackTracers.Size.Mg:
                case PackTracers.Size.Hmg:
                case PackTracers.Size.Mm20:
                case PackTracers.Size.Mm37:
                case PackTracers.Size.Mm57:
                    ammo.AmmoAudio.TravelSound = "";
                    break;
                case PackTracers.Size.Mm60:
                    ammo.AmmoAudio.TravelSound = ammo.AmmoMagazine == "Energy" ? "" : "WitM_Flyby_Shell"; // splinters: none
                    break;
                case PackTracers.Size.Mm105:
                case PackTracers.Size.Mm120:
                case PackTracers.Size.Mm165:
                    ammo.AmmoAudio.TravelSound = ammo.AmmoMagazine == "Energy" ? "" : "WitM_Flyby_130mm";
                    break;
            }
        }

        private static void Bullets(AmmoDef ammo, string effect, float scale, float chance)
        {
            Effect(ammo, effect, scale, chance, 2000);
            Sounds(ammo, "WitM_Hit_BulletMetal", "WitM_Hit_BulletDirt", "WitM_Hit_BulletWater", 0.5f);
            ammo.AmmoAudio.ShieldHitSound = Bullet;
            ammo.AmmoAudio.PlayerHitSound = Bullet;
            ammo.AmmoAudio.FloatingHitSound = Bullet;
        }

        // Proximity fuse: it hits nothing, so its sound must be the explosion's. The picture stays the pack's.
        private static void AirBurst(AmmoDef ammo)
        {
            ammo.AreaOfDamage.EndOfLife.CustomSound = Burst37;
            ammo.AmmoGraphics.Particles.Hit.Offset = AlongShot;
        }

        private static void Effect(AmmoDef ammo, string effect, float scale, float chance, int distance)
        {
            var bursts = ammo.AreaOfDamage.EndOfLife.Enable;
            ammo.AmmoGraphics.Particles.Hit = new ParticleDef
            {
                Name = bursts ? "" : effect,
                Offset = AlongShot,
                Extras = new ParticleOptionDef { Scale = scale, HitPlayChance = chance, MaxDistance = distance, },
            };
            ammo.AreaOfDamage.EndOfLife.NoSound = true;
            if (!bursts)
                return;
            ammo.AreaOfDamage.EndOfLife.NoVisuals = false;
            ammo.AreaOfDamage.EndOfLife.CustomParticle = effect;
            ammo.AreaOfDamage.EndOfLife.ParticleScale = scale;
        }

        // The hit sound is heard even with the target off screen, the explosion's own is not.
        private static void Sounds(AmmoDef ammo, string hit, string ground, string water, float chance)
        {
            ammo.AmmoAudio.HitSound = hit;
            ammo.AmmoAudio.VoxelHitSound = ground;
            ammo.AmmoAudio.WaterHitSound = water;
            ammo.AmmoAudio.ShieldHitSound = "";
            ammo.AmmoAudio.PlayerHitSound = "";
            ammo.AmmoAudio.FloatingHitSound = "";
            ammo.AmmoAudio.HitPlayChance = chance;
            ammo.AmmoAudio.HitPlayShield = true;
            ammo.AreaOfDamage.EndOfLife.NoSound = true;
            ammo.AmmoGraphics.VisualProbability = 1f; // a round that isn't drawn is silent
        }
    }
}
