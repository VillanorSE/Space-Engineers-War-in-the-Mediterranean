// Shared looks for the WitM rounds. Tracer textures and effects by Mike Dude (GV-Server-Mods), with permission.
// MG and HMG belts: tracer, ball, incendiary, or all tracers. Ball and incendiary are copies of the tracer; what they add is below.
// 20 mm belts: tracer and plain rounds in turn, equal but for the look.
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

        // Wave of the tracer: which pictures it picks from. The side swing is about 1 to 3 cm on every gun.
        private static readonly string[] WaveAll = { "WitM_Tracer_0", "WitM_Tracer_1", "WitM_Tracer_2", "WitM_Tracer_3", "WitM_Tracer_4", "WitM_Tracer_5", "WitM_Tracer_6", "WitM_Tracer_7", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_11", "WitM_Tracer_12", "WitM_Tracer_13", "WitM_Tracer_14", "WitM_Tracer_15" };
        private static readonly string[] WaveSmall = { "WitM_Tracer_0", "WitM_Tracer_1", "WitM_Tracer_2", "WitM_Tracer_3", "WitM_Tracer_4", "WitM_Tracer_5", "WitM_Tracer_7", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_11", "WitM_Tracer_12", "WitM_Tracer_13", "WitM_Tracer_14" };
        private static readonly string[] WaveCalm = { "WitM_Tracer_0", "WitM_Tracer_14", "WitM_Tracer_1", "WitM_Tracer_3", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_13" };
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

        private LineDef WitM_TracerLines(float length, float width, float widthVariance, Vector4 color, string[] wave, int wispTicks)
        {
            return new LineDef
            {
                ColorVariance = Random(start: 0.75f, end: 1.25f),
                WidthVariance = Random(start: -widthVariance, end: widthVariance),
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length, // DesiredSpeed / 40
                    Width = width,
                    Color = color,
                    FactionColor = DontUse,
                    Textures = wave,
                    TextureMode = Chaos,
                },
                Trail = wispTicks > 0 ? WitM_Wisp(wispTicks, WispWidthShell, WispGrayShell, WispOpacityShell, true) : new TrailDef(),
            };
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

        private TrailDef WitM_Wisp(int ticks, float width, float gray, float opacity, bool behindTracer = false)
        {
            return new TrailDef
            {
                Enable = true,
                Textures = new[] { "WeaponLaser" },
                TextureMode = Normal,
                DecayTime = ticks,
                Color = Color(red: gray, green: gray, blue: gray, alpha: opacity),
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
