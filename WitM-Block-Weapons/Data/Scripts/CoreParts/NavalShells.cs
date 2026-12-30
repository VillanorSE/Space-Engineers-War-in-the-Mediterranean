// Naval shells, 57 mm and up: how fast they fly, how they arc, how they look and how the big ones sound when they land. MG and AA tracers are in WitM_Tracers.cs.
// SmallTargetSpread.cs applies this to the Workshop's ship guns; the 130 mm quad uses it in its own ammo files.
using System.Collections.Generic;
using VRageMath;
using static Scripts.Structure;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;

namespace Scripts
{
    internal static class NavalShells
    {
        // ===== SPEED, m/s: TUNE HERE (owner 2026-12-25) =====
        private const float BattleshipSpeed = 500f; // 250 mm and up
        private const float CruiserSpeed = 650f;    // 138 to 203 mm
        // Below 138 mm: 900 at 57 mm down to 760 at 130 mm.
        private const float Speed130 = 760f;
        private static readonly Dictionary<string, float> SmallSpeed = new Dictionary<string, float>
        {
            { "57 mm/60 1950", 900f },
            { "3 Inch 50 Mk 22", 885f },
            { "76.2mm 39K", 885f },
            { "85mm 92K", 875f },
            { "90 mm/50 OTO Model 1939", 865f },
            { "90 mm/50 OTO Model 1939 Twin Mount", 865f },
            { "CA90-45 Coastal Turret", 865f },
            { "100mm/45 MLE 1931 Remodel", 845f },
            { "100mm/45 MLE 1931 Twin Remodel", 845f },
            { "10.7cm SK C33", 830f },              // fires 105 mm
            { "4.5 Inch Mark 12 Remodel", 790f },   // fires the 120 mm shell
            { "4.7 Inch Mark 12 Remodel", 790f },
            { "12cm45TwinRNN", 790f },
            { "5-Inch 54 Mark 16", 770f },
            { "5-Inch MLE 1948", 770f },
            { "5-Inch Mark 12", 770f },
            { "5-Inch Mark 30 Remodel", 770f },
            { "5-Inch54Twin", 770f },
            { "12.7cm L45 Remodel", 770f },
            { "12.8cm SK C34 Remodel", 770f },
        };

        // ===== ARC: TUNE HERE =====
        // Bend = gravity x 9.81 / speed squared; gravity follows from it, so the arc stays when a speed changes.
        // Below 0.000033 (1 / planet radius) a shell never comes down behind the horizon.
        private const float DualBend = 0.00005f;   // 57 to 133 mm: also fire at planes, and WeaponCore aims low at high targets when shells bend a lot
        private const float MainBend = 0.0000958f; // 138 mm and up
        // ==========================

        // ===== LOOK: TUNE HERE =====
        // A deep red shell with dark smoke behind it. WeaponCore squares colours and more: 6 is bright, 36 is blinding white.
        private static readonly Vector4 Glow = new Vector4(6f, 0.4f, 0.1f, 1f);
        private static readonly Vector4 Smoke = new Vector4(0.1f, 0.1f, 0.1f, 0.95f); // light smoke would glow at night
        //                                          57-133 mm, 138-155 mm, 203 mm, 250 mm and up
        private static readonly float[] Length = { 16f, 22f, 28f, 40f };     // meters
        private static readonly float[] Width = { 0.8f, 1.1f, 1.5f, 2.2f };
        private static readonly float[] SmokeWidth = { 1.2f, 1.8f, 2.4f, 4f };
        private static readonly int[] SmokeTicks = { 15, 15, 20, 35 };       // 1/60 s of flight; each tick is one more line to draw
        // ===========================

        // ===== HITS =====
        // What a shell sounds like when it lands, by size as above: this name on a ship, with Ground and Water behind it elsewhere. null: as in its own mod.
        // Loudness and range: Audio_WitM_Hits.sbc.
        private static readonly string[] HitSounds = { null, "WitM_Blast_155mm", "WitM_Blast_203mm", null };
        // ================

        // Guns that only get the hit sound of a size; the rest of them stays as in their own mod.
        internal static readonly Dictionary<string, int> OnlyHits = new Dictionary<string, int>
        {
            { "NC228-60 Naval Gun", Heavy },
        };

        internal const int Dual = 0, Medium = 1, Heavy = 2, Battleship = 3;

        private static readonly HashSet<string> HeavyParts = new HashSet<string>
        {
            "20.3 cm 60 C34",
            "203mm 53 Model 1929",
            "203mm MLE 1931 Remodel",
            "203mm MLE 1931 Remodel RF",
            "8-Inch 50 BL",
            "8-Inch 55 MK 16",
            "8-Inch 55 MK 9",
        };

        private static readonly HashSet<string> MediumParts = new HashSet<string>
        {
            "138.6mm 40 MLE 1927 Remodel",
            "152mm MLE 1930",
            "152mm MLE 1930 RF Remodel",
            "152mm MLE 1930 Remodel",
            "152mm OTO Model 1936",
            "15Cm SKC28 Remodel",
            "15Cm SKC28 Remodel NRF",
            "15Cm Tbts KC36T Remodel",
            "15cm45 Casemate",
            "15cm55 Twin Casemate",
            "6 Inch 53 Mark 18 Twin",
            "6 Inch Dp Mark 16",
            "6 Inch Remodel",
            "6Inch50 Casemate",
            "6Inch53 Casemate",
        };

        // Heavy anti-aircraft shells of guns that also have a shell for ships: they stay flat and keep their speed.
        private const string FlatShell = "Anti-Air Shell";

        internal static int Size(string part, bool dual)
        {
            if (dual || part == "CA90-45 Coastal Turret") return Dual;
            return MediumParts.Contains(part) ? Medium : HeavyParts.Contains(part) ? Heavy : Battleship;
        }

        // Every shell of a gun, not its splinters. Returns how many.
        internal static int Change(WeaponDefinition gun, bool dual)
        {
            var splinters = Splinters(gun);
            var size = Size(gun.HardPoint.PartName, dual);
            var speed = Speed(gun.HardPoint.PartName, size);
            var count = 0;
            ChangeHits(gun, size);
            foreach (var ammo in gun.Ammos)
            {
                if (splinters.Contains(ammo.AmmoRound) || ammo.AmmoMagazine == "Energy")
                    continue;
                if (ammo.AmmoRound != FlatShell)
                    ammo.Trajectory = Arc(ammo.Trajectory, speed, dual ? DualBend : MainBend);
                if (size == Heavy && ammo.Trajectory.MaxTrajectory < 4200f) // 203 mm: the shell must outlast its 4,000 m, the arc is longer
                    ammo.Trajectory.RangeVariance = new Randomize { Start = 1f, End = -10000f };
                ammo.AmmoGraphics.Lines = Lines(size, ammo.AmmoGraphics.Lines.DropParentVelocity);
                ammo.AmmoGraphics.Particles.Ammo = new ParticleDef();
                count++;
            }
            return count;
        }

        private static HashSet<string> Splinters(WeaponDefinition gun)
        {
            var splinters = new HashSet<string>();
            foreach (var ammo in gun.Ammos)
                if (!string.IsNullOrEmpty(ammo.Fragment.AmmoRound))
                    splinters.Add(ammo.Fragment.AmmoRound);
            return splinters;
        }

        internal static void ChangeHits(WeaponDefinition gun, int size)
        {
            if (HitSounds[size] == null)
                return;
            var splinters = Splinters(gun);
            foreach (var ammo in gun.Ammos)
                SetHit(ammo, splinters.Contains(ammo.AmmoRound) || ammo.AmmoMagazine == "Energy" ? "" : HitSounds[size]);
        }

        // The explosion is the hit sound: heard even off screen, as the end of life sound is not. The picture of the explosion stays. No sound: silent splinters.
        private static void SetHit(AmmoDef ammo, string sound)
        {
            var silent = sound == "";
            ammo.AmmoAudio.HitSound = sound;
            ammo.AmmoAudio.VoxelHitSound = silent ? "" : sound + "Ground";
            ammo.AmmoAudio.WaterHitSound = silent ? "" : sound + "Water";
            ammo.AmmoAudio.ShieldHitSound = ""; // these three play the ship's
            ammo.AmmoAudio.PlayerHitSound = "";
            ammo.AmmoAudio.FloatingHitSound = "";
            ammo.AmmoAudio.HitPlayChance = 1f;
            ammo.AmmoAudio.HitPlayShield = true;
            ammo.AreaOfDamage.EndOfLife.NoSound = true;
            if (!silent)
                ammo.AmmoGraphics.VisualProbability = 1f; // a shell that isn't drawn is silent
        }

        private static float Speed(string part, int size)
        {
            float speed;
            if (SmallSpeed.TryGetValue(part, out speed))
                return speed;
            return size == Battleship ? BattleshipSpeed : CruiserSpeed;
        }

        internal static TrajectoryDef Arc130(TrajectoryDef path) { return Arc(path, Speed130, DualBend); }

        private static TrajectoryDef Arc(TrajectoryDef path, float speed, float bend)
        {
            path.DesiredSpeed = speed;
            path.GravityMultiplier = bend * speed * speed / 9.81f;
            var life = (int)(72f * path.MaxTrajectory / speed); // ticks to the end of its path and a fifth more
            if (path.MaxLifeTime > 0 && path.MaxLifeTime < life)
                path.MaxLifeTime = life;
            return path;
        }

        // offScreen: drawn even out of view, or a shell that bursts behind you is silent
        internal static LineDef Lines(int size, bool dropParentVelocity, bool offScreen = false)
        {
            return new LineDef
            {
                DropParentVelocity = dropParentVelocity,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = Length[size],
                    Width = Width[size],
                    Color = Glow,
                    Textures = new[] { "ProjectileTrailLine" },
                    AlwaysDraw = offScreen,
                },
                Trail = new TrailDef
                {
                    Enable = true,
                    Textures = new[] { "WeaponLaser" },
                    DecayTime = SmokeTicks[size],
                    Color = Smoke,
                    Back = true,
                    CustomWidth = SmokeWidth[size],
                    UseColorFade = true,
                },
            };
        }
    }
}
