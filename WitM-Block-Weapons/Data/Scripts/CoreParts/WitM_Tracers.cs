// Shared looks for the WitM rounds. Tracer textures and effects by Mike Dude (GV-Server-Mods), with permission.
// A belt mixes tracer and plain rounds; both are copies of one ammo, so damage, speed and range are always the same.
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
        private const float WispGray = 0.35f;      // 0 = black, 1 = white; higher shows more at night
        private const float WispOpacity = 0.5f;    // 0 = nothing, 1 = solid; higher shows more by day
        private const float WispWidth = 0.02f;     // only counts close up, the game widens distant lines
        private const float WispWidthShell = 0.05f;
        private const int WispTicksGun = 1;        // wisp length in 1/60 s of flight; 1 is the shortest (MG 12 m, HMG 13 m)
        private const int WispTicks20mm = 2;       // 28 m
        private const int WispTicksShell = 4;      // 37 mm and 130 mm, 28 to 56 m
        private const float DashGray = 0.2f;       // the round itself, at the front of the wisp
        private const float DashOpacity = 0.8f;
        // ===================================

        // Wave of the tracer: which pictures it picks from. The side swing is about 1 to 3 cm on every gun.
        private static readonly string[] WaveAll = { "WitM_Tracer_0", "WitM_Tracer_1", "WitM_Tracer_2", "WitM_Tracer_3", "WitM_Tracer_4", "WitM_Tracer_5", "WitM_Tracer_6", "WitM_Tracer_7", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_11", "WitM_Tracer_12", "WitM_Tracer_13", "WitM_Tracer_14", "WitM_Tracer_15" };
        private static readonly string[] WaveSmall = { "WitM_Tracer_0", "WitM_Tracer_1", "WitM_Tracer_2", "WitM_Tracer_3", "WitM_Tracer_4", "WitM_Tracer_5", "WitM_Tracer_7", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_11", "WitM_Tracer_12", "WitM_Tracer_13", "WitM_Tracer_14" };
        private static readonly string[] WaveCalm = { "WitM_Tracer_0", "WitM_Tracer_14", "WitM_Tracer_1", "WitM_Tracer_3", "WitM_Tracer_8", "WitM_Tracer_9", "WitM_Tracer_10", "WitM_Tracer_13" };
        private static readonly string[] WaveHeavy = { "WitM_TracerHeavy_0", "WitM_TracerHeavy_1", "WitM_TracerHeavy_2", "WitM_TracerHeavy_3", "WitM_TracerHeavy_4", "WitM_TracerHeavy_5", "WitM_TracerHeavy_6", "WitM_TracerHeavy_7" };

        private const string PlainSuffix = " Plain";

        // Every 4th round: 8 steps with tracers at 1 and 6, so two alternating barrels get one tracer in four each.
        private static PatternDef WitM_Belt(string tracer, int every)
        {
            var plain = tracer + PlainSuffix;
            return new PatternDef
            {
                Patterns = every == 2
                    ? new[] { plain }
                    : new[] { plain, plain, plain, plain, tracer, plain, plain },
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
                Trail = wispTicks > 0 ? WitM_Wisp(wispTicks, WispWidthShell, true) : new TrailDef(),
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
                Trail = WitM_Wisp(wispTicks, WispWidth),
            };
        }

        private TrailDef WitM_Wisp(int ticks, float width, bool behindTracer = false)
        {
            return new TrailDef
            {
                Enable = true,
                Textures = new[] { "WeaponLaser" },
                TextureMode = Normal,
                DecayTime = ticks,
                Color = Color(red: WispGray, green: WispGray, blue: WispGray, alpha: WispOpacity),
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

        private AmmoDef WitM_Plain(AmmoDef ammo, float length, float width, int wispTicks)
        {
            ammo.AmmoRound += PlainSuffix;
            ammo.TerminalName = ammo.AmmoRound;
            ammo.HardPointUsable = false; // keeps it out of the terminal's ammo list
            ammo.Pattern = new PatternDef();
            ammo.AmmoGraphics.Lines = WitM_PlainLines(length, width, wispTicks);
            ammo.AmmoGraphics.Particles.Ammo = new ParticleDef();
            return ammo;
        }
    }
}
