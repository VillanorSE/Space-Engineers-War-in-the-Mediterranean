// The Workshop's guns up to 47 mm: the same spiral tracers, colours and flying sparks as WitM's own guns (WitM_Tracers.cs).
// Also the SC75-40 and the 75 mm aircraft cannon (flame with a spiral), the two mortars (glowing ball) and the NC228-60, the small grid's ship gun (burning shell).
// Their other rounds and splinters keep their look; a trail line among them gets the picture of the soft smoke.
// Looks only. SmallTargetSpread.cs applies this. The other ship guns are in NavalShells.cs.
using System.Collections.Generic;
using VRageMath;
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;

namespace Scripts
{
    internal static class PackTracers
    {
        private enum Size { Mg, Hmg, Mm20, Mm37, Tank, Mm75, Mortar100, Mortar228, Ship }

        // The gun's PartName in its pack.
        private static readonly Dictionary<string, Size> Guns = new Dictionary<string, Size>
        {
            { "M1910 Maxim Machine Gun", Size.Mg },
            { "MG6-35 Light Machine Gun", Size.Mg },
            { "MG6-35 Light Machine Gun [Ball Mounted]", Size.Mg },
            { "MG6-35 Light Machine Gun [Mounted]", Size.Mg },

            { "12.7mm DSHK_2BU", Size.Hmg },
            { "13mm Quad Hotchkiss", Size.Hmg },
            { "13mm Quad Hotchkiss Small", Size.Hmg },
            { "13mm Twin Hotchkiss", Size.Hmg },
            { "50Cal", Size.Hmg },
            { "M2 Turret FA", Size.Hmg },
            { "M2 Turret FA SG", Size.Hmg },
            { "MG14-56 Heavy Machine Gun", Size.Hmg },

            // 20 to 28 mm
            { "1.1mm Chicago Piano", Size.Mm20 },
            { "1.1mm Chicago Piano G2", Size.Mm20 },
            { "1.1mm Chicago Piano G3", Size.Mm20 },
            { "1.1mm Chicago Piano G4", Size.Mm20 },
            { "20mm Autocannon", Size.Mm20 }, // the FC.20's offset block; the normal one has WitM's own version
            { "20mm Oerlikon Dual", Size.Mm20 },
            { "20mm Oerlikon Dual Small", Size.Mm20 },
            { "20mm Oerlikon Single", Size.Mm20 },
            { "20mm Oerlikon Single Small", Size.Mm20 },
            { "20mm Oerlikon Static", Size.Mm20 },
            { "2Cm Flak 38", Size.Mm20 },
            { "2cm Flakvierling Remodel", Size.Mm20 },
            { "LATIR 20-40", Size.Mm20 },
            { "SC20-39 Automatic Turret", Size.Mm20 },
            { "Type96SingleMount", Size.Mm20 },
            { "Wing Embedded 20mm Autocannon", Size.Mm20 },

            // 37 to 45 mm, automatic
            { "37mm Flak", Size.Mm37 },
            { "37mm Flak Single", Size.Mm37 },
            { "37mm MLE 1933 Remodel", Size.Mm37 },
            { "37mm MLE 1935 ACAD Remodel", Size.Mm37 },
            { "37mm Quad 70k", Size.Mm37 },
            { "40mm Aircraft Cannon", Size.Mm37 },
            { "40mm Bofors Quad G2", Size.Mm37 },
            { "40mm Bofors Quad G3", Size.Mm37 },
            { "40mm Bofors Quad G4", Size.Mm37 },
            { "40mm Bofors Quad Remodel", Size.Mm37 },
            { "40mm Bofors Single", Size.Mm37 },
            { "40mm Bofors Single Static", Size.Mm37 },
            { "40mm Bofors Twin", Size.Mm37 },
            { "40mm L/60 Bofors Quad", Size.Mm37 },
            { "40MM Quad Bofors", Size.Mm37 },
            { "QF4 Pom Pom Remodel", Size.Mm37 },
            { "SC45-40 Autocannon", Size.Mm37 },
            { "SC45-40 Automatic Turret", Size.Mm37 },

            // 30 to 47 mm
            { "20-K 45mm Rifled Gun", Size.Tank },
            { "CC30-34 Tank Gun", Size.Tank },
            { "SC47-15 Tank Gun", Size.Tank },

            { "SC75-40 QF Support Gun", Size.Mm75 },
            { "ZM-10cm Mortar", Size.Mortar100 },
            { "SC228-42 Heavy Mortar", Size.Mortar228 },
            { "NC228-60 Naval Gun", Size.Ship },
        };

        // A mortar bomb: a glowing ball with a short flame, no smoke. 4 pictures, and each tick shows one of them at random.
        private static readonly string[] Ball = { "WitM_MortarBall_0", "WitM_MortarBall_1", "WitM_MortarBall_2", "WitM_MortarBall_3" };

        private static LineDef MortarLines(float length, float width)
        {
            return new LineDef
            {
                ColorVariance = new Randomize { Start = 0.75f, End = 1.25f },
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length,
                    Width = width,
                    Color = Parts.TankAmber75mm,
                    Textures = Ball,
                    TextureMode = Texture.Chaos,
                },
            };
        }

        // The 75 mm aircraft cannon has the 57 mm one's PartName, so its block tells it.
        private static bool IsAircraft75(WeaponDefinition gun)
        {
            foreach (var mount in gun.Assignments.MountPoints)
                if (mount.SubtypeId == "CAP_75AircraftCannon")
                    return true;
            return false;
        }

        // The 75 mm aircraft cannon's proximity shell flies most of its way as this second round, which takes over in mid-air.
        private const string SecondStage = "HE-VT75";

        // Every round that shows a tracer, not its splinters. Returns how many.
        internal static int Change(WeaponDefinition gun)
        {
            Size size;
            if (gun.HardPoint.PartName == null || gun.Ammos == null || gun.HardPoint.DefinitionPriority > 0 // WitM's own version of a pack gun
                || !Guns.TryGetValue(gun.HardPoint.PartName, out size) && !IsAircraft75(gun))
                return 0;
            if (IsAircraft75(gun))
                size = Size.Mm75;

            var splinters = new HashSet<string>();
            foreach (var ammo in gun.Ammos)
                if (!string.IsNullOrEmpty(ammo.Fragment.AmmoRound))
                    splinters.Add(ammo.Fragment.AmmoRound);

            var count = 0;
            foreach (var ammo in gun.Ammos)
            {
                var second = ammo.AmmoRound == SecondStage;
                if (!second && (splinters.Contains(ammo.AmmoRound) || ammo.AmmoMagazine == "Energy") || ammo.AmmoRound.Contains("Flare")
                    || !ammo.AmmoGraphics.Lines.Tracer.Enable || size == Size.Mm75 && ammo.AmmoRound.Contains("Smoke"))
                {
                    Parts.WitM_SoftPicture(ammo);
                    continue;
                }
                Look(ammo, size, second);
                count++;
            }
            return count;
        }

        private static void Look(AmmoDef ammo, Size size, bool second)
        {
            var round = ammo.AmmoRound.Replace("CAP_", "");
            var ap = round.Contains("AP"); // one without AP in its name is HE
            var length = ammo.Trajectory.DesiredSpeed / 40f;
            LineDef lines;
            var smoke = new AdvBillboardsDef();
            string sparks;
            switch (size)
            {
                case Size.Mg:
                    lines = Parts.WitM_TracerLines(length, 0.1f, Parts.MgAmber);
                    sparks = "WitM_TracerSparksMG";
                    break;
                case Size.Hmg:
                    lines = Parts.WitM_TracerLines(length, 0.15f, Parts.HmgRed);
                    sparks = "WitM_TracerSparksHMG";
                    break;
                case Size.Mm20:
                    lines = Parts.WitM_TracerLines(length, 0.22f, ap ? Parts.White20mm : Parts.Yellow20mm);
                    sparks = ap ? "WitM_TracerSparks20mmAP" : "WitM_TracerSparks20mm";
                    break;
                case Size.Mm37:
                    lines = Parts.WitM_TracerLines(length, 0.3f, ap ? Parts.White37mm : Parts.Yellow37mm);
                    smoke = Parts.Smoke37mm(ammo.Trajectory);
                    sparks = ap ? "WitM_TracerSparks37mmAP" : "WitM_TracerSparks37mm";
                    break;
                case Size.Mm75: // as the M3 75 mm and the F-34
                    var he = !ap && round.Contains("HE");
                    lines = Parts.WitM_ShellLines(he ? 7f : 10f, 0.4f, Parts.TankAmber75mm);
                    smoke = he ? Parts.TankSmokeHE(ammo.Trajectory, !second) : Parts.TankSmoke75mmAP(ammo.Trajectory);
                    sparks = "";
                    break;
                case Size.Mortar100:
                    lines = MortarLines(6f, 0.4f);
                    sparks = "";
                    break;
                case Size.Mortar228:
                    lines = MortarLines(9f, 0.6f);
                    sparks = "";
                    break;
                case Size.Ship: // drawn like the 203 mm
                    lines = NavalShells.Lines(NavalShells.Heavy, false, colour: NavalShells.Colour(round));
                    smoke = NavalShells.SmokeTrail(NavalShells.Heavy, ammo.Trajectory);
                    sparks = "";
                    break;
                default:
                    if (round.Contains("Canister"))
                        lines = Parts.WitM_TankLines(Parts.TankLength, Parts.TankWidth, Parts.TankOrange);
                    else if (!ap && round.Contains("HE"))
                    {
                        lines = Parts.WitM_TankLines(Parts.TankLengthHE, Parts.TankWidthHE, Parts.TankAmber);
                        smoke = Parts.TankSmokeHE(ammo.Trajectory);
                    }
                    else
                        lines = Parts.WitM_TankLines(Parts.TankLength, Parts.TankWidth, Parts.TankAmber);
                    sparks = "WitM_TracerSparksShell";
                    break;
            }
            ammo.AmmoGraphics.Lines = lines;
            ammo.AmmoGraphics.AdvancedLines = smoke;
            ammo.AmmoGraphics.Particles.Ammo = sparks == "" ? new ParticleDef() : new ParticleDef { Name = sparks, Extras = new ParticleOptionDef { Scale = 1f, }, };
        }
    }
}
