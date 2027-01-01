// The Workshop's guns up to 47 mm: the same spiral tracers, colours and flying sparks as WitM's own guns (WitM_Tracers.cs), and the same hits and bursts (PackHits.cs).
// Also the two 57 mm guns, the 60 mm HVMS, the SC75-40, the 75 mm aircraft cannon, the CN105, the 120 mm SA46 and L1A1 and the 165 mm L9A2 (flame with a spiral), the two mortars (glowing ball) and the NC228-60, the small grid's ship gun (burning shell).
// The other big tank guns, howitzers and recoilless guns keep their pack's tracer; only their trail line gets the soft fade (TrailOnly).
// Their other rounds and splinters keep their look; a trail line among them gets the picture of the soft smoke.
// Those of 7.5 to 20 mm, the 37 and 40 mm guns, the HVMS, the CN105, the 120 mm guns and the 10 cm mortar also have WitM's muzzle flash (Flashes), and two bigger guns the jets of their muzzle brake (Brakes).
// Looks and sounds only. SmallTargetSpread.cs applies this. The other ship guns are in NavalShells.cs.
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
        internal enum Size { Mg, Hmg, Mm20, Mm37, Tank, Mm57, Mm60, Mm75, Mm105, Mm120, Mm165, Mortar100, Mortar228, Ship }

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

            { "57mm Aircraft Cannon", Size.Mm57 }, // the 75 mm one has the same name: IsAircraft75
            { "Bofors L/70 57mm", Size.Mm57 },
            { "SC75-40 QF Support Gun", Size.Mm75 },
            { "60mm HVMS Gun", Size.Mm60 },
            { "CN105 F1 Tank Cannon", Size.Mm105 },
            { "QF L1A1 120mm Gun", Size.Mm105 },
            { "SA46 120mm Gun", Size.Mm120 }, // as Mm105, but it keeps the explosion of its pack
            { "L9A2 Demolition Howitzer", Size.Mm165 },
            { "ZM-10cm Mortar", Size.Mortar100 },
            { "SC228-42 Heavy Mortar", Size.Mortar228 },
            { "NC228-60 Naval Gun", Size.Ship },
        };

        // 20 mm guns of planes: a brighter, wider tracer, as on the FC.20.
        private static readonly HashSet<string> Planes = new HashSet<string> { "20mm Autocannon", "Wing Embedded 20mm Autocannon" };

        // Guns that share a magazine with smoke shells, which keep their look and hit.
        private static bool HasSmoke(Size size) { return size == Size.Mm60 || size == Size.Mm75 || size == Size.Mm105 || size == Size.Mm120 || size == Size.Mm165; }

        // Over 47 mm, with the tracer of their pack: only the trail line changes.
        private static readonly HashSet<string> TrailOnly = new HashSet<string>
        {
            "RC60-43 Recoilless Rifle",
            "HIW70-44 Recoilless Gun",
            "HIW70-44 Recoilless Weapon",
            "CC77-42 Tank Gun",
            "CC84-42 Tank Gun",
            "CC84-42[B] Tank Gun",
            "KwK36 88mm Rifled Gun",
            "CC90-43 Tank Gun",
            "CC90-49 Tank Gun",
            "SC105-34 Support Howitzer",
            "SC120-28 Support Howitzer",
            "CC122-45 Tank Gun",
            "CC127-44 Tank Gun",
            "CC127-55 Tank Gun",
            "SC140-31 Howitzer",
            "SC175-54 Heavy Howitzer",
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
        private const string SecondStage57 = "HE-VTS2"; // the same on the 57 mm one

        // Every round that shows a tracer, not its splinters. Returns how many.
        internal static int Change(WeaponDefinition gun)
        {
            Size size;
            if (gun.HardPoint.PartName == null || gun.Ammos == null || gun.HardPoint.DefinitionPriority > 0) // WitM's own version of a pack gun
                return 0;
            var aircraft75 = IsAircraft75(gun);
            if (!aircraft75)
                AddBrakeJets(gun);
            DropStar(gun);
            if (TrailOnly.Contains(gun.HardPoint.PartName))
                return ChangeTrails(gun);
            if (!Guns.TryGetValue(gun.HardPoint.PartName, out size))
                return 0;
            if (aircraft75)
                size = Size.Mm75;

            var splinters = Splinters(gun);
            var count = SmokePellets(gun);
            foreach (var ammo in gun.Ammos)
            {
                var second = ammo.AmmoRound == SecondStage || ammo.AmmoRound == SecondStage57;
                PackHits.Travel(ammo, size);
                if (!second && (splinters.Contains(ammo.AmmoRound) || ammo.AmmoMagazine == "Energy") || ammo.AmmoRound.Contains("Flare")
                    || HasSmoke(size) && ammo.AmmoRound.Contains("Smoke"))
                {
                    Parts.WitM_SoftPicture(ammo);
                    continue;
                }
                PackHits.Change(ammo, size, second);
                count++;
                if (ammo.AmmoGraphics.Lines.Tracer.Enable)
                    Look(ammo, size, second, Planes.Contains(gun.HardPoint.PartName), size == Size.Mm37 && gun.HardPoint.PartName.Contains("Bofors"));
                else // a belt's round without tracer
                    Parts.WitM_SoftPicture(ammo);
            }
            ChangeFlash(gun);
            return count;
        }

        private struct Flash
        {
            internal readonly string Name;
            internal readonly float Offset; // m along the barrel part's own Z axis, from the pack's muzzle point to the end of the barrel
            internal readonly float Scale;

            internal Flash(string name, float offset = 0f, float scale = 1f)
            {
                Name = name;
                Offset = offset;
                Scale = scale;
            }
        }

        // Pack guns of 7.5 to 40 mm, the HVMS, the CN105, the 120 mm guns and the 10 cm mortar, with our muzzle flash. The dark, thick smoke of Fletcher's on 37 and 40 mm guns is gone with it. Every name here must also be in Guns above.
        // Scale stays 1 but for the 37 and 75 mm ones: the others are streaks, whose length grows with its square, so that at 1.4 they start behind the gun.
        // Star and Side are for a flash hider or muzzle brake with openings all round or on both sides; Clean is a smooth, narrow flame.
        private static readonly Dictionary<string, Flash> Flashes = new Dictionary<string, Flash>
        {
            { "M1910 Maxim Machine Gun", new Flash("WitM_MG_Flash") },
            { "MG6-35 Light Machine Gun", new Flash("WitM_MG_Flash", -0.08f) },
            { "MG6-35 Light Machine Gun [Ball Mounted]", new Flash("WitM_MG_Flash") },
            { "MG6-35 Light Machine Gun [Mounted]", new Flash("WitM_MG_Flash") },

            { "12.7mm DSHK_2BU", new Flash("WitM_HMG_Star_Flash", 0.06f) },
            { "13mm Quad Hotchkiss", new Flash("WitM_HMG_Flash", 0.15f) },
            { "13mm Quad Hotchkiss Small", new Flash("WitM_HMG_Flash", 0.15f) },
            { "13mm Twin Hotchkiss", new Flash("WitM_HMG_Flash", 0.08f) },
            { "50Cal", new Flash("WitM_HMG_Clean_Flash") },
            { "M2 Turret FA", new Flash("WitM_HMG_Clean_Flash", 0.12f) },
            { "M2 Turret FA SG", new Flash("WitM_HMG_Clean_Flash", 0.12f) },
            { "MG14-56 Heavy Machine Gun", new Flash("WitM_HMG_Side_Flash") },

            { "20mm Autocannon", new Flash("WitM_20mm_Clean_Flash") },
            { "20mm Oerlikon Dual", new Flash("WitM_20mm_Clean_Flash", 0.11f) },
            { "20mm Oerlikon Dual Small", new Flash("WitM_20mm_Clean_Flash", 0.11f) },
            { "20mm Oerlikon Single", new Flash("WitM_20mm_Clean_Flash", 0.12f) },
            { "20mm Oerlikon Single Small", new Flash("WitM_20mm_Clean_Flash", 0.12f) },
            { "20mm Oerlikon Static", new Flash("WitM_20mm_Clean_Flash", 0.1f) },
            { "2Cm Flak 38", new Flash("WitM_20mm_Star_Flash") },
            { "2cm Flakvierling Remodel", new Flash("WitM_20mm_Star_Flash", 0.08f) },
            { "LATIR 20-40", new Flash("WitM_20mm_Side_Flash") },
            { "SC20-39 Automatic Turret", new Flash("WitM_20mm_Flash") },
            { "Wing Embedded 20mm Autocannon", new Flash("WitM_20mm_Clean_Flash") },

            { "37mm Flak", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "37mm Flak Single", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "37mm MLE 1933 Remodel", new Flash("WitM_37mm_Flash", 0.09f, 0.8f) },
            { "37mm MLE 1935 ACAD Remodel", new Flash("WitM_37mm_Flash", 0.06f, 0.8f) },
            { "37mm Quad 70k", new Flash("WitM_37mm_Flash", 0.11f, 0.8f) },
            { "40mm Bofors Quad G2", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "40mm Bofors Quad G3", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "40mm Bofors Quad G4", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "40mm Bofors Single", new Flash("WitM_37mm_Flash", 0.15f, 0.8f) },
            { "40mm Bofors Single Static", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "40mm Bofors Twin", new Flash("WitM_37mm_Flash", 0.16f, 0.8f) },
            { "40mm L/60 Bofors Quad", new Flash("WitM_37mm_Flash", 0.08f, 0.8f) },
            { "40MM Quad Bofors", new Flash("WitM_37mm_Flash", 0.26f, 0.8f) },
            { "QF4 Pom Pom Remodel", new Flash("WitM_37mm_Flash", 0.11f, 0.7f) },

            { "60mm HVMS Gun", new Flash("WitM_75mm_Flash", 0f, 0.45f) },
            { "QF L1A1 120mm Gun", new Flash("WitM_75mm_Flash", 0f, 0.7f) },
            { "CN105 F1 Tank Cannon", new Flash("WitM_105mm_Flash", 0.06f) },
            { "SA46 120mm Gun", new Flash("WitM_120mm_Brake_Flash", -0.35f) }, // its muzzle brake is open to both sides
            { "ZM-10cm Mortar", new Flash("WitM_100mm_Mortar_Flash") },
        };

        // Bigger guns with side openings in their muzzle brake keep their pack's flash and get a fire cloud to both sides beside it.
        private static readonly Dictionary<string, string> Brakes = new Dictionary<string, string>
        {
            { "57mm Aircraft Cannon", "WitM_57mm_Brake_Flash" },
            { "KwK36 88mm Rifled Gun", "WitM_88mm_Brake_Flash" },
        };

        private const string EjectsCases = "50Cal"; // its second effect

        private static ParticleDef Effect(string name, float offset, float scale)
        {
            return new ParticleDef
            {
                Name = name,
                Color = new Vector4(1f, 1f, 1f, 1f),
                Offset = new Vector3D(0, 0, offset),
                Extras = new ParticleOptionDef { MaxDistance = 1200, Scale = scale, },
            };
        }

        private static void ChangeFlash(WeaponDefinition gun)
        {
            Flash flash;
            if (!Flashes.TryGetValue(gun.HardPoint.PartName, out flash))
                return;
            gun.HardPoint.Graphics.Effect1 = Effect(flash.Name, flash.Offset, flash.Scale);
            if (gun.HardPoint.PartName != EjectsCases)
                gun.HardPoint.Graphics.Effect2 = new ParticleDef { Name = "" }; // the pack's extra smoke or flash; null would count as an effect
        }

        private static void AddBrakeJets(WeaponDefinition gun)
        {
            string jets;
            if (Brakes.TryGetValue(gun.HardPoint.PartName, out jets))
                gun.HardPoint.Graphics.Effect2 = Effect(jets, 0f, 1f);
        }

        // Yakobe's big howitzers: a star of the game's Gatling gun beside the flame, shown after it (Mike Dude, 2027-01-01). The flame alone stays, seen as far as ours.
        private static readonly HashSet<string> Stars = new HashSet<string> { "SC120-28 Support Howitzer", "SC175-54 Heavy Howitzer" };

        private static void DropStar(WeaponDefinition gun)
        {
            if (!Stars.Contains(gun.HardPoint.PartName))
                return;
            var flame = gun.HardPoint.Graphics.Effect2;
            flame.Extras.MaxDistance = 1200;
            gun.HardPoint.Graphics.Effect1 = flame;
            gun.HardPoint.Graphics.Effect2 = new ParticleDef { Name = "" };
        }

        private static HashSet<string> Splinters(WeaponDefinition gun)
        {
            var names = new HashSet<string>();
            foreach (var ammo in gun.Ammos)
                if (!string.IsNullOrEmpty(ammo.Fragment.AmmoRound))
                    names.Add(ammo.Fragment.AmmoRound);
            return names;
        }

        // The pellets of canister rounds. Returns how many kinds.
        private static int SmokePellets(WeaponDefinition gun)
        {
            var count = 0;
            foreach (var shell in gun.Ammos)
                if (shell.AmmoRound.Contains("Canister"))
                {
                    shell.AmmoGraphics.Lines = new LineDef(); // it bursts 1 m from the gun
                    foreach (var ammo in gun.Ammos)
                        if (ammo.AmmoRound == shell.Fragment.AmmoRound)
                        {
                            Parts.WitM_Pellet(ammo);
                            count++;
                        }
                }
            return count;
        }

        // The trail line alone, on every round but the splinters without one. Returns how many.
        private static int ChangeTrails(WeaponDefinition gun)
        {
            var splinters = Splinters(gun);
            var count = SmokePellets(gun);
            foreach (var ammo in gun.Ammos)
            {
                var trail = ammo.AmmoGraphics.Lines.Trail;
                var small = splinters.Contains(ammo.AmmoRound) || ammo.AmmoMagazine == "Energy" || ammo.Trajectory.MaxTrajectory < 50f; // over at once
                if (!trail.Enable && (small || !ammo.AmmoGraphics.Lines.Tracer.Enable))
                    continue;
                count++;
                if (small)
                {
                    Parts.WitM_SoftPicture(ammo);
                    continue;
                }
                var tracer = ammo.AmmoGraphics.Lines.Tracer;
                ammo.AmmoGraphics.Lines.Trail = new TrailDef();
                if (!trail.Enable || tracer.Length >= 10f) // no line in the pack, or a tracer long enough to see without a glowing one (88 mm): gray smoke from its end, as on 75 mm guns
                    ammo.AmmoGraphics.AdvancedLines = !ammo.AmmoRound.Contains("AP") && ammo.AmmoRound.Contains("HE")
                        ? Parts.TankSmokeHE(ammo.Trajectory, back: tracer.Length) : Parts.TankSmoke75mmAP(ammo.Trajectory, tracer.Length);
                else // a tracer of 0.5 to 2 m: the glowing streak behind it is what one sees, so it keeps its colour and width
                    ammo.AmmoGraphics.AdvancedLines = Parts.WitM_SoftTrail(ammo.Trajectory, trail.DecayTime < 10 ? 1 : 2, trail.DecayTime * 3 / 2, Glow(trail.Color), trail.CustomWidth > 0 ? trail.CustomWidth : tracer.Width);
            }
            return count;
        }

        // The packs' streaks are so bright (20 to 60) that they stay solid to the end and no fade would show. As bright as the 75 mm flame, in the
        // same hue, they fade; they last half as long again, as the end of a fading streak is hard to see.
        private const float StreakPeak = 8f;

        private static Vector4 Glow(Vector4 color)
        {
            var peak = System.Math.Max(color.X, System.Math.Max(color.Y, color.Z));
            var scale = peak > StreakPeak ? StreakPeak / peak : 1f;
            return new Vector4(color.X * scale, color.Y * scale, color.Z * scale, color.W);
        }

        private static void Look(AmmoDef ammo, Size size, bool second, bool plane, bool bofors40)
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
                    lines = plane ? Parts.WitM_TracerLines(length, Parts.Width20mmPlane, ap ? Parts.White20mmPlane : Parts.Yellow20mmPlane)
                        : Parts.WitM_TracerLines(length, Parts.Width20mm, ap ? Parts.White20mm : Parts.Yellow20mm);
                    sparks = ap ? "WitM_TracerSparks20mmAP" : "WitM_TracerSparks20mm";
                    break;
                case Size.Mm37:
                    length = bofors40 ? Parts.LengthBofors40mm : ammo.Trajectory.DesiredSpeed * Parts.SpeedToLength37mm;
                    lines = Parts.WitM_TracerLines(length, Parts.Width37mm, ap ? Parts.White37mm : Parts.Yellow37mm);
                    smoke = Parts.Smoke37mm(ammo.Trajectory, length);
                    sparks = ap ? "WitM_TracerSparks37mmAP" : "WitM_TracerSparks37mm";
                    break;
                case Size.Mm57:
                case Size.Mm75: // as the M3 75 mm and the F-34
                    var he = !ap && round.Contains("HE");
                    length = Parts.ShellLength(ammo.Trajectory.DesiredSpeed, he);
                    lines = Parts.WitM_ShellLines(length, size == Size.Mm57 ? 0.35f : 0.4f, Parts.TankAmber75mm);
                    smoke = he ? Parts.TankSmokeHE(ammo.Trajectory, !second) : Parts.TankSmoke75mmAP(ammo.Trajectory);
                    sparks = "";
                    break;
                case Size.Mm60:
                case Size.Mm105:
                case Size.Mm120:
                case Size.Mm165:
                    var shell = !ap && round.Contains("HE");
                    length = Parts.ShellLength(ammo.Trajectory.DesiredSpeed, shell);
                    lines = Parts.WitM_ShellLines(length, size == Size.Mm60 ? 0.45f : size == Size.Mm105 ? 0.5f : 0.55f, shell ? Parts.TankAmber120mmHE : Parts.TankAmber120mm);
                    smoke = shell ? Parts.TankSmokeHE(ammo.Trajectory, back: length / 2f) : Parts.TankSmoke75mmAP(ammo.Trajectory); // thick smoke from the nose on hid the HE tracer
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
                    if (!ap && round.Contains("HE"))
                    {
                        lines = Parts.WitM_TankLines(Parts.TankLengthHE, Parts.TankWidthHE, Parts.TankAmber);
                        smoke = Parts.TankSmokeHE(ammo.Trajectory);
                    }
                    else
                    {
                        lines = Parts.WitM_TankLines(Parts.TankLength, Parts.TankWidth, Parts.TankAmber);
                        smoke = Parts.TankSmokeAP(ammo.Trajectory);
                    }
                    sparks = "WitM_TracerSparksShell";
                    break;
            }
            ammo.AmmoGraphics.Lines = lines;
            ammo.AmmoGraphics.AdvancedLines = smoke;
            ammo.AmmoGraphics.Particles.Ammo = sparks == "" ? new ParticleDef() : new ParticleDef { Name = sparks, Extras = new ParticleOptionDef { Scale = 1f, }, };
        }
    }
}
