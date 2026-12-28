// Shared looks for the WitM rounds. Tracer textures and effects by Mike Dude (GV-Server-Mods), with permission.
// MG and HMG belts: tracer, ball, incendiary, or all tracers. Ball and incendiary are copies of the tracer; what they add is below.
// 20 mm belts: tracer and plain rounds in turn, equal but for the look.
// The pictures of the big guns and mortars come from make_shell_tracers.py in se-mod-production, design/tracers.
// This file is the same in WitM-Block-Weapons and WW2-WitM-Framework (coax MG): change both.
using VRageMath;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;

namespace Scripts
{
    partial class Parts
    {
        // ===== PLAIN ROUNDS: TUNE HERE =====
        private const float WispGray = 0.48f;      // 0 = black, 1 = white; higher shows more at night
        private const float WispOpacity = 0.6f;    // 0 = nothing, 1 = solid; higher shows more by day
        private const float WispGrayShell = 0.35f; // the smoke behind 37 mm and 130 mm tracers
        private const float WispOpacityShell = 0.5f;
        private const float WispWidth = 0.02f;     // only counts close up, the game widens distant lines
        private const float WispWidthShell = 0.05f;
        private const int WispTicksGun = 1;        // wisp length in 1/60 s of flight; 1 is the shortest (MG 12 m, HMG 13 m)
        private const int WispTicks20mm = 2;       // 28 m
        private const int WispTicksShell = 4;      // 37 mm and 130 mm, 28 to 56 m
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
        internal static readonly Vector4 Yellow37mm = new Vector4(22.1f, 20.7f, 4.1f, 1f);
        internal static readonly Vector4 White37mm = new Vector4(20.4f, 20.4f, 20.4f, 1f);
        internal static readonly Vector4 TankAmber = new Vector4(26.4f, 22.7f, 17.2f, 1f);  // 30 to 47 mm
        internal static readonly Vector4 TankOrange = new Vector4(28f, 17.5f, 10.5f, 1f);   // 47 mm canister, the hue of the 75 mm's
        internal static readonly Vector4 TankAmber75mm = new Vector4(8f, 6.9f, 5.2f, 1f); // mortars too
        // Tank guns: length and width in meters.
        internal const float TankLength = 5f, TankWidth = 0.2f;     // 30 to 47 mm AP
        internal const float TankLengthHE = 6f, TankWidthHE = 0.25f;
        // Gray smoke behind tank shells: length in 1/60 s of flight (each is one more line to draw), width in meters.
        // It starts at the nose: the spiral fades out toward its end, and smoke from there would leave a gap.
        private const float TankSmokeGray = 0.48f;
        internal static readonly TrailDef TankSmokeHE = WitM_Wisp(30, 0.4f, TankSmokeGray, 0.8f);
        internal static readonly TrailDef TankSmoke75mmAP = WitM_Wisp(15, 0.2f, TankSmokeGray, 0.6f);
        // =====================================

        // The smoke that tells a 37 mm AA tracer from a 20 mm one.
        internal static readonly TrailDef ShellWisp = WitM_Wisp(WispTicksShell, WispWidthShell, WispGrayShell, WispOpacityShell, true);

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

        internal static LineDef WitM_TracerLines(float length, float width, Vector4 color, TrailDef smoke = default(TrailDef))
        {
            return new LineDef
            {
                ColorVariance = new Randomize { Start = 0.75f, End = 1.25f },
                WidthVariance = new Randomize { Start = -0.08f * width, End = 0.08f * width },
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length, // DesiredSpeed / 40, but tank guns have their own
                    Width = width,
                    Color = color,
                    FactionColor = DontUse,
                    Textures = Spiral,
                    TextureMode = Chaos,
                },
                Trail = smoke,
            };
        }

        // The same 16 for tank guns of 30 to 47 mm, moved so that the nose is at the very end of each. Above it is not, which makes
        // a single slow round seem to jump back and forth.
        private static readonly string[] TankSpiral = { "WitM_TankTracer_0", "WitM_TankTracer_1", "WitM_TankTracer_2", "WitM_TankTracer_3", "WitM_TankTracer_4", "WitM_TankTracer_5", "WitM_TankTracer_6", "WitM_TankTracer_7", "WitM_TankTracer_8", "WitM_TankTracer_9", "WitM_TankTracer_10", "WitM_TankTracer_11", "WitM_TankTracer_12", "WitM_TankTracer_13", "WitM_TankTracer_14", "WitM_TankTracer_15" };

        internal static LineDef WitM_TankLines(float length, float width, Vector4 color, TrailDef smoke = default(TrailDef))
        {
            var lines = WitM_TracerLines(length, width, color, smoke);
            lines.Tracer.Textures = TankSpiral;
            return lines;
        }

        // 75 and 76 mm guns: 16 pictures of a flame streaming back with a turning spiral in it, one a tick, in this order and round again.
        private static readonly string[] FlameSpiral = { "WitM_FlameSpiral_0", "WitM_FlameSpiral_1", "WitM_FlameSpiral_2", "WitM_FlameSpiral_3", "WitM_FlameSpiral_4", "WitM_FlameSpiral_5", "WitM_FlameSpiral_6", "WitM_FlameSpiral_7", "WitM_FlameSpiral_8", "WitM_FlameSpiral_9", "WitM_FlameSpiral_10", "WitM_FlameSpiral_11", "WitM_FlameSpiral_12", "WitM_FlameSpiral_13", "WitM_FlameSpiral_14", "WitM_FlameSpiral_15" };

        internal static LineDef WitM_ShellLines(float length, float width, Vector4 color, TrailDef smoke)
        {
            var lines = WitM_TracerLines(length, width, color, smoke);
            lines.ColorVariance = new Randomize(); // random every tick, which would hide the movement
            lines.WidthVariance = new Randomize();
            lines.DropParentVelocity = false;
            lines.Tracer.Textures = FlameSpiral;
            lines.Tracer.TextureMode = Cycle;
            return lines;
        }

        // Dark dash with a gray wisp behind it: visible, but far dimmer than a tracer.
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
                Trail = WitM_Wisp(wispTicks, WispWidth, WispGray, WispOpacity),
            };
        }

        private static TrailDef WitM_Wisp(int ticks, float width, float gray, float opacity, bool behindTracer = false)
        {
            return new TrailDef
            {
                Enable = true,
                Textures = new[] { "WeaponLaser" },
                TextureMode = Normal,
                DecayTime = ticks,
                Color = new Vector4(gray, gray, gray, opacity),
                FactionColor = DontUse,
                Back = behindTracer,
                CustomWidth = width,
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

        // The fragments of 20 mm HE rounds and of the SA 18 and Sh.37 HE: the 30 mm ones without their own flash, as the round's burst is the picture.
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
