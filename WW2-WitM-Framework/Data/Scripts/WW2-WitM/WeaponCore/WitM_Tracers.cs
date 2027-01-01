// Shared looks for the WitM rounds. Tracer textures and effects by Mike Dude (GV-Server-Mods), with permission.
// MG and HMG belts: tracer, ball, incendiary, or all tracers. Ball and incendiary are copies of the tracer; what they add is below.
// 20 mm belts: tracer and plain rounds in turn, equal but for the look.
// The pictures of the big guns and mortars come from make_shell_tracers.py in se-mod-production, design/tracers.
// This file is the same in WitM-Block-Weapons and WW2-WitM-Framework (coax MG): change both.
using System.Collections.Generic;
using VRageMath;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.AdvBillboardsDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;

namespace Scripts
{
    partial class Parts
    {
        // ===== PLAIN ROUNDS: TUNE HERE =====
        private const float WispGray = 0.7f;       // 0 = black, 1 = white; higher shows more at night
        private const float WispOpacity = 0.5f;    // 0 = nothing, 1 = solid; higher shows more by day
        private const float WispWidth = 0.02f;     // only counts close up, the game widens distant lines
        // Wisp length in 1/60 s of flight, fading; each is one more line to draw. Half the gap between two rounds
        // on a single gun, all of it on a twin; longer, and a burst looks like a beam.
        private const int WispTicksMg = 2;         // 24 of 49 m
        private const int WispTicksHmg = 3;        // 38 of 76 m
        internal const int WispTicks20mm = 3;      // 42 m
        private const float DashGray = 0.3f;       // the round itself, at the front of the wisp
        private const float DashOpacity = 0.8f;
        // ===================================

        // ===== MG AND HMG ROUNDS: TUNE HERE =====
        // The tracer's own damage is BaseDamage in each gun's ammo file. All three do the same damage to a player.
        private const float BallDamage = 1.2f;       // a hit of the ball round, 1 = the tracer's
        private const float IncendiaryBurst = 0.5f;  // the incendiary hits like the tracer, plus this much of it again as a burst
        private const float IncendiaryRadius = 0.4f; // meters; under 0.5 the burst stays in the block it hits
        // ========================================

        // ===== HOW FAR ROUNDS FLY, IN METERS: TUNE HERE =====
        private const float MgReach = 3000f;
        private const float HmgReach = 3000f;
        private const float Gun20Reach = 5000f; // the FC.20's gun; the Breda 20/65 has its 5000 in its own ammo file
        // ====================================================

        // ===== TRACER COLOURS: TUNE HERE =====
        // HE yellow and AP white as in World of Warships, tank guns pale amber as in World of Tanks; MGs amber, HMGs red.
        // Red, green, blue. WeaponCore raises them to about the square, so a small step shows. A thicker line needs smaller
        // numbers: the light adds up, and too much of it turns every colour white.
        internal static readonly Vector4 MgAmber = new Vector4(23.5f, 14.7f, 4.4f, 1f);
        internal static readonly Vector4 HmgRed = new Vector4(33.79f, 10.76f, 4.95f, 1f);
        internal static readonly Vector4 Yellow20mm = new Vector4(30.5f, 28.6f, 5.6f, 1f);
        internal static readonly Vector4 White20mm = new Vector4(28.2f, 28.2f, 28.2f, 1f);
        internal static readonly Vector4 Yellow37mm = new Vector4(22.5f, 21.1f, 4.1f, 1f);
        internal static readonly Vector4 White37mm = new Vector4(20.8f, 20.8f, 20.8f, 1f);
        internal static readonly Vector4 TankAmber = new Vector4(36f, 31.1f, 23.6f, 1f); // 30 to 54 mm; 22 was "way too low" (Mike Dude, 2027-01-01)
        // Guns of planes: seen from behind, where a tracer is at its smallest.
        internal static readonly Vector4 Yellow20mmPlane = new Vector4(36f, 33.8f, 6.6f, 1f);
        internal static readonly Vector4 White20mmPlane = new Vector4(33.3f, 33.3f, 33.3f, 1f);
        internal const float Width20mm = 0.22f, Width20mmPlane = 0.32f;
        internal static readonly Vector4 PelletGlow = new Vector4(4f, 3f, 2f, 1f);
        internal static readonly Vector4 TankAmber75mm = new Vector4(8f, 6.9f, 5.2f, 1f); // mortars too
        internal static readonly Vector4 TankAmber120mm = new Vector4(15f, 12.9f, 9.8f, 1f); // 60 mm HVMS and 105 to 165 mm guns
        internal static readonly Vector4 TankAmber120mmHE = new Vector4(18f, 15.5f, 11.7f, 1f);
        // 37 to 45 mm automatic guns: as wide for their calibre as the 20 mm. Smaller guns are DesiredSpeed / 40 long. From about
        // 300 m on the game draws every calibre equally wide, so only the length still tells this one from a 20 mm.
        internal const float Width37mm = 0.42f, SpeedToLength37mm = 1 / 30f, LengthBofors40mm = 19f; // the 40 mm Bofors: as long as the slower 40 mm aircraft cannon's (Mike Dude, 2027-01-01)
        // Shells of 57 mm and up: as long as they fly in 1/60 s, or a fast one is a short dash with gaps between two pictures. HE seven tenths of that. None is shorter than the M3's.
        internal static float ShellLength(float speed, bool he) { return he ? System.Math.Max(7f, speed / 60f * 0.7f) : System.Math.Max(10f, speed / 60f); }
        // Tank guns of 30 to 54 mm: length and width in meters.
        internal const float TankLength = 5f, TankWidth = 0.35f;     // 30 to 47 mm AP
        internal const float TankLengthHE = 6f, TankWidthHE = 0.42f;
        // Gray smoke, see SMOKE TRAILS below: how long it lasts in 1/60 s, how wide it is in meters. Red, green, blue, opacity.
        // Behind tank shells it starts at the nose: the tracer fades out toward its end, and smoke from there would leave a gap.
        internal static AdvBillboardsDef TankSmokeHE(TrajectoryDef path, bool fadeIn = true, float back = 0.4f) { return WitM_SoftTrail(path, 2, 30, new Vector4(0.48f, 0.48f, 0.48f, 0.8f), 0.4f, 0.2f, back, fadeIn); }
        internal static AdvBillboardsDef TankSmokeAP(TrajectoryDef path) { return WitM_SoftTrail(path, 2, 15, new Vector4(0.48f, 0.48f, 0.48f, 0.6f), 0.15f, 0f, 0.4f); }
        internal static AdvBillboardsDef TankSmoke75mmAP(TrajectoryDef path, float back = 0.6f) { return WitM_SoftTrail(path, 2, 20, new Vector4(0.48f, 0.48f, 0.48f, 0.6f), 0.2f, 0f, back); }
        // A canister round bursts 1 m from the gun, so its smoke is on the 60 to 250 pellets: a thin line each, as this is one more line to draw per pellet and tick.
        internal static readonly TrailDef PelletSmoke = new TrailDef
        {
            Enable = true,
            Textures = new[] { "WitM_SmokeTrail" },
            DecayTime = 10,
            Color = new Vector4(0.48f, 0.48f, 0.48f, 0.5f),
            CustomWidth = 0.03f,
            UseColorFade = true,
        };
        // Tells a 37 mm AA tracer from a 20 mm one. It starts at the end of the tracer.
        internal static AdvBillboardsDef Smoke37mm(TrajectoryDef path, float length = 0f) { return WitM_SoftTrail(path, 2, 10, new Vector4(0.35f, 0.35f, 0.35f, 0.5f), 0.17f, 0f, length > 0f ? length : path.DesiredSpeed * SpeedToLength37mm); }
        // =====================================

        // Mike Dude's spiral: 16 pictures of one burning round, and each tick shows one of them at random. Each has a slight
        // tint of its own, on purpose: it varies the hue a little. Every gun up to 47 mm uses all 16.
        private static readonly string[] Spiral = { "WitM_Tracer_0", "WitM_Tracer_1", "WitM_Tracer_2", "WitM_Tracer_3", "WitM_Tracer_4", "WitM_Tracer_5", "WitM_Tracer_6", "WitM_Tracer_7", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_11", "WitM_Tracer_12", "WitM_Tracer_13", "WitM_Tracer_14", "WitM_Tracer_15" };
        private static readonly string[] WaveHeavy = { "WitM_TracerHeavy_0", "WitM_TracerHeavy_1", "WitM_TracerHeavy_2", "WitM_TracerHeavy_3", "WitM_TracerHeavy_4", "WitM_TracerHeavy_5", "WitM_TracerHeavy_6", "WitM_TracerHeavy_7" };

        private const string PlainSuffix = " Plain";
        private const string BallSuffix = " Ball";
        private const string IncendiarySuffix = " Incendiary";
        private const string AllTracerSuffix = " Tracers"; // at the end: WeaponCore mixes up two rounds when one name ends with the other

        // every = 2: tracer, plain. every = 3: tracer, ball, incendiary.
        private static PatternDef WitM_Belt(string tracer, int every)
        {
            return new PatternDef
            {
                Patterns = every == 2
                    ? new[] { tracer + PlainSuffix }
                    : new[] { tracer + BallSuffix, tracer + IncendiarySuffix },
                Mode = PatternDef.PatternModes.Weapon,
                TriggerChance = 1f,
                Random = false,
                RandomMin = 1,
                RandomMax = 1,
                SkipParent = false,
                PatternSteps = 1,
            };
        }

        internal static LineDef WitM_TracerLines(float length, float width, Vector4 color)
        {
            return new LineDef
            {
                ColorVariance = new Randomize { Start = 0.75f, End = 1.25f },
                WidthVariance = new Randomize { Start = -0.08f * width, End = 0.08f * width },
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length, // DesiredSpeed / 40, but 37 mm and tank guns have their own
                    Width = width,
                    Color = color,
                    FactionColor = DontUse,
                    Textures = Spiral,
                    TextureMode = Chaos,
                },
            };
        }

        // ===== SMOKE TRAILS =====
        // Mike Dude's soft trails, set up as on his Kharak cannons: the smoke fades in and widens over its first piece at the gun, then
        // fades out and narrows as it ages. A piece keeps the picture it was made with, so the first picture does the fade-in.
        // WeaponCore goes round the list of pictures, so it has to outlast the flight, or the smoke fades in again in mid-air.
        // Fade times follow Kharak too, a quarter of the calibre in ticks (155 mm 40, 480 mm 120), but none is shorter than it was before.
        //   every  ticks between pieces    fade  ticks a piece lasts      width  meters at 400 m and beyond
        //   near   meters within 150 m, thin enough to hide the square front end; 0 = the same width at every distance
        //   back   meters behind the nose where the smoke starts        fadeIn  false: goes on from the smoke of the round before
        internal static AdvBillboardsDef WitM_SoftTrail(TrajectoryDef path, int every, int fade, Vector4 color, float width, float near = 0f, float back = 0f, bool fadeIn = true)
        {
            var perTick = path.DesiredSpeed / 60f;
            var wait = 0; // empty pieces, so that no smoke starts behind the gun
            while (perTick > 0 && perTick * System.Math.Max(1, wait * every) < back)
                wait++;

            var flight = perTick > 0 ? path.MaxTrajectory / perTick * 1.4f : float.MaxValue; // shells slow down on their way up
            if (path.RangeVariance.End < 0) // flies on past its range, to the end of its life
                flight = float.MaxValue;
            if (path.MaxLifeTime > 0 && path.MaxLifeTime < flight)
                flight = path.MaxLifeTime;
            var pictures = new string[(int)System.Math.Min(flight, 3600f) / every + wait + 2];
            for (var i = 0; i < pictures.Length; i++)
                pictures[i] = i < wait ? "WitM_SmokeBlank" : i == wait && fadeIn ? "WitM_SmokeStart" : "WitM_SmokeTrail";

            var piece = new Trail
            {
                P0 = new Vector3(0, 0, back),
                Color = color,
                Materials = pictures,
                ColorFade = true,
                DelayBetweenSpawns = (uint)every - 1,
                TimeRendered = (uint)fade,
            };
            var trails = new List<Trail>();
            if (near > 0)
            {
                AddTrail(trails, piece, near, 150);
                AddTrail(trails, piece, (float)System.Math.Sqrt(near * width), 400);
            }
            // The game draws no plain trail thinner than its distance / 1400; a soft one needs wider copies for that.
            var to = width * 1400;
            AddTrail(trails, piece, width, to);
            for (; to < 2000; to *= 2) AddTrail(trails, piece, to / 1000, to * 2);
            AddTrail(trails, piece, to / 1000, 0);
            return new AdvBillboardsDef { Enable = true, UseModelRotation = true, AdvTrails = trails.ToArray() };
        }

        private static void AddTrail(List<Trail> trails, Trail piece, float width, float to)
        {
            piece.Width = width;
            piece.MinViewDistance = trails.Count > 0 ? trails[trails.Count - 1].MaxViewDistance : 0;
            piece.MaxViewDistance = to;
            trails.Add(piece);
        }

        // The pellets of canister rounds: a cloud of 60 to 250 thin, dim lines, and small sparks without a ricochet where they hit. Few of them sound, or they would crowd out the guns.
        internal static AmmoDef WitM_Pellet(AmmoDef ammo)
        {
            ammo.AmmoGraphics.Lines.Tracer.Length = 1.5f;
            ammo.AmmoGraphics.Lines.Tracer.Width = 0.03f;
            ammo.AmmoGraphics.Lines.Tracer.Color = PelletGlow;
            ammo.AmmoGraphics.Lines.Trail = PelletSmoke;
            ammo.AmmoGraphics.Particles.Hit = new ParticleDef
            {
                Name = "WitM_Pellet_Hit",
                Offset = Vector3D.MaxValue, // along the shot
                Extras = new ParticleOptionDef { Scale = 0.8f, HitPlayChance = 0.4f, MaxDistance = 1000, },
            };
            ammo.AmmoAudio.HitSound = "WitM_Hit_BulletMetal";
            ammo.AmmoAudio.VoxelHitSound = "WitM_Hit_BulletDirt";
            ammo.AmmoAudio.HitPlayChance = 0.1f;
            return ammo;
        }

        // The CC54-38's canister (Mike Dude, 2026-12-31): brighter streaks, and pellets that string out on the way and stop at 270 to 420 m, not all at one distance.
        internal static AmmoDef WitM_Pellet54(AmmoDef ammo)
        {
            ammo = WitM_Pellet(ammo);
            ammo.AmmoGraphics.Lines.Tracer.Width = 0.04f;
            ammo.AmmoGraphics.Lines.Tracer.Color = TankAmber75mm;
            ammo.Trajectory.SpeedVariance = new Randomize { Start = -30f, End = 30f };
            ammo.Trajectory.RangeVariance = new Randomize { Start = -75f, End = 75f };
            return ammo;
        }

        // Yakobe's splinters are lines of 5 to 7 m in red with more blue than green, which glows magenta (60, 10, 15). Ours are in the amber of the tracers.
        internal static bool WitM_AmberSplinters(AmmoDef[] ammos)
        {
            var changed = false;
            if (ammos == null)
                return false;
            foreach (var ammo in ammos)
            {
                var color = ammo.AmmoGraphics.Lines.Tracer.Color;
                if (ammo.AmmoMagazine != "Energy" || color.X <= 3f * color.Y || color.Z <= color.Y + 2f)
                    continue;
                ammo.AmmoGraphics.Lines.Tracer.Color = SplinterAmber;
                changed = true;
            }
            return changed;
        }
        private static readonly Vector4 SplinterAmber = new Vector4(20f, 14.6f, 8f, 1f);

        // Splinters and other small rounds: their plain trail line keeps its colour, size and time, and gets the soft picture.
        internal static void WitM_SoftPicture(AmmoDef ammo)
        {
            if (ammo.AmmoGraphics.Lines.Trail.Enable)
                ammo.AmmoGraphics.Lines.Trail.Textures = new[] { "WitM_SmokeTrail" };
        }

        // For a round's own ammo file: speed in m/s, reach in meters.
        private static TrajectoryDef Path(float speed, float reach) { return new TrajectoryDef { DesiredSpeed = speed, MaxTrajectory = reach }; }

        // The same 16 for tank guns of 30 to 47 mm, moved so that the nose is at the very end of each. Above it is not, which makes
        // a single slow round seem to jump back and forth.
        private static readonly string[] TankSpiral = { "WitM_TankTracer_0", "WitM_TankTracer_1", "WitM_TankTracer_2", "WitM_TankTracer_3", "WitM_TankTracer_4", "WitM_TankTracer_5", "WitM_TankTracer_6", "WitM_TankTracer_7", "WitM_TankTracer_8", "WitM_TankTracer_9", "WitM_TankTracer_10", "WitM_TankTracer_11", "WitM_TankTracer_12", "WitM_TankTracer_13", "WitM_TankTracer_14", "WitM_TankTracer_15" };

        internal static LineDef WitM_TankLines(float length, float width, Vector4 color)
        {
            var lines = WitM_TracerLines(length, width, color);
            lines.Tracer.Textures = TankSpiral;
            return lines;
        }

        // 75 and 76 mm guns: 16 pictures of a flame streaming back with a turning spiral in it, one a tick, in this order and round again.
        private static readonly string[] FlameSpiral = { "WitM_FlameSpiral_0", "WitM_FlameSpiral_1", "WitM_FlameSpiral_2", "WitM_FlameSpiral_3", "WitM_FlameSpiral_4", "WitM_FlameSpiral_5", "WitM_FlameSpiral_6", "WitM_FlameSpiral_7", "WitM_FlameSpiral_8", "WitM_FlameSpiral_9", "WitM_FlameSpiral_10", "WitM_FlameSpiral_11", "WitM_FlameSpiral_12", "WitM_FlameSpiral_13", "WitM_FlameSpiral_14", "WitM_FlameSpiral_15" };

        internal static LineDef WitM_ShellLines(float length, float width, Vector4 color)
        {
            var lines = WitM_TracerLines(length, width, color);
            lines.ColorVariance = new Randomize(); // random every tick, which would hide the movement
            lines.WidthVariance = new Randomize();
            lines.DropParentVelocity = false;
            lines.Tracer.Textures = FlameSpiral;
            lines.Tracer.TextureMode = Cycle;
            return lines;
        }

        // Dark dash with a very thin, light, fading wisp behind it: visible, but far dimmer than a tracer.
        private LineDef WitM_PlainLines(float length, float width, int wispTicks)
        {
            return new LineDef
            {
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length,
                    Width = width,
                    Color = Color(red: DashGray, green: DashGray, blue: DashGray, alpha: DashOpacity),
                    FactionColor = DontUse,
                    Textures = new[] { "ProjectileTrailLine" },
                    TextureMode = Normal,
                },
                Trail = WitM_Wisp(wispTicks),
            };
        }

        // The soft trail's picture on a plain trail. It fades out; it lasts 2 or 3 ticks, so a fade-in would be over inside the muzzle flash.
        // The plain trail also keeps the wisp from getting too thin to see far away, with one line where a soft trail needs seven sets.
        internal static TrailDef WitM_Wisp(int ticks)
        {
            return new TrailDef
            {
                Enable = true,
                Textures = new[] { "WitM_SmokeTrail" },
                TextureMode = Normal,
                DecayTime = ticks,
                Color = new Vector4(WispGray, WispGray, WispGray, WispOpacity),
                FactionColor = DontUse,
                CustomWidth = WispWidth,
                UseColorFade = true,
            };
        }

        private AmmoParticleDef WitM_TracerParticles(string sparks, string hit, float scale, float chance, int distance, bool alongShot = true)
        {
            return new AmmoParticleDef
            {
                Ammo = new ParticleDef
                {
                    Name = sparks,
                    Offset = Vector(x: 0, y: 0, z: 0),
                    Extras = new ParticleOptionDef { Scale = 1f, },
                },
                Hit = new ParticleDef
                {
                    Name = hit,
                    ApplyToShield = false,
                    Offset = alongShot ? Vector(x: double.MaxValue, y: double.MaxValue, z: double.MaxValue) : Vector(x: 0, y: 0, z: 0),
                    Extras = new ParticleOptionDef { Scale = scale, HitPlayChance = chance, MaxDistance = distance, },
                },
            };
        }

        private AmmoDef WitM_Plain(AmmoDef ammo, float length, float width, int wispTicks, string suffix = PlainSuffix)
        {
            ammo.AmmoRound += suffix;
            ammo.TerminalName = ammo.AmmoRound;
            ammo.HardPointUsable = false; // keeps it out of the terminal's ammo list
            ammo.Pattern = new PatternDef();
            ammo.AmmoGraphics.Lines = WitM_PlainLines(length, width, wispTicks);
            ammo.AmmoGraphics.Particles.Ammo = new ParticleDef();
            if (ammo.AmmoGraphics.Particles.Hit.Name == "WitM_20mm_Hit")
                ammo.AmmoGraphics.Particles.Hit.Name = "WitM_20mm_Ball_Hit"; // only a tracer leaves a bright ricochet
            return ammo;
        }

        private AmmoDef WitM_Ball(AmmoDef ammo, float length, float width, int wispTicks)
        {
            ammo = WitM_Plain(ammo, length, width, wispTicks, BallSuffix);
            ammo.BaseDamage *= BallDamage;
            ammo.DamageScales.Characters /= BallDamage;
            ammo.AmmoGraphics.Particles.Hit = new ParticleDef(); // only tracers and incendiaries show their hits
            return ammo;
        }

        private AmmoDef WitM_Incendiary(AmmoDef ammo, float length, float width, int wispTicks, float hitScale)
        {
            ammo = WitM_Plain(ammo, length, width, wispTicks, IncendiarySuffix);
            ammo.AreaOfDamage.ByBlockHit = new AreaOfDamageDef.ByBlockHitDef
            {
                Enable = true,
                Radius = IncendiaryRadius,
                Depth = IncendiaryRadius,
                Damage = ammo.BaseDamage * IncendiaryBurst,
                Falloff = AreaOfDamageDef.Falloff.NoFalloff,
                Shape = AreaOfDamageDef.AoeShape.Diamond,
            };
            ammo.DamageScales.Characters -= IncendiaryBurst * IncendiaryRadius * 0.5f; // WeaponCore gives a player burst x radius / 2
            ammo.AmmoGraphics.Particles.Hit.Name = "WitM_MG_Incendiary_Hit";
            ammo.AmmoGraphics.Particles.Hit.Extras = new ParticleOptionDef { Scale = hitScale, HitPlayChance = 1f, MaxDistance = 1500, };
            return ammo;
        }

        // The fragments of the SA 18 and Sh.37 HE (the 20 mm HE has none): the 30 mm ones without their own flash, as the round's burst is the picture.
        private AmmoDef WitM_20mm_Fragment
        {
            get
            {
                var ammo = YtD_CC30_Secondary;
                ammo.AmmoRound = "20mm Fragmentation";
                ammo.AreaOfDamage.EndOfLife.NoVisuals = true;
                return ammo;
            }
        }

        // How far a round flies is set by its flight time. MaxTrajectory cannot do it: WeaponCore also takes the slope of the
        // damage over distance and the targeting distance from it. RangeVariance lifts that limit for the flight alone.
        private TrajectoryDef WitM_Reach(float meters, TrajectoryDef path)
        {
            path.MaxLifeTime = (int)(meters / path.DesiredSpeed * 60f);
            path.RangeVariance = Random(start: 1f, end: -1e8f);
            return path;
        }

        // Every round a tracer: a second choice in the terminal, from the same magazine.
        // Keep it THIRD in a gun's Ammos: guns save their choice as a position, and position 0 (the mixed belt) is the default.
        private AmmoDef WitM_AllTracer(AmmoDef ammo)
        {
            ammo.TerminalName = "All-Tracer " + ammo.AmmoRound;
            ammo.AmmoRound += AllTracerSuffix;
            ammo.Pattern = new PatternDef();
            return ammo;
        }
    }
}
