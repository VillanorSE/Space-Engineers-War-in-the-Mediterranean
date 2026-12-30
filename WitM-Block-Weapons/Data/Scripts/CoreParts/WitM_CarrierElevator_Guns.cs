// The plane's guns: the WitM weapon mod's fixed 7.7 mm MG and 12.7 mm HMG (Workshop 3852211496), as the real Re.2001 carries.
// Damage, speed, drop, spread, fire rate, belt, tracers and sounds are that mod's. When it changes, change them here too.
using System;
using System.Collections.Generic;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;

namespace Scripts
{
    partial class Parts
    {
        const float GunReach = 3000f; // metres
        const int GunVolley = 8; // rounds in one step of the fire order
        // A full cone in degrees, one value for all four guns of a plane. WitM's are 0.48 (7.7 mm) and 0.40 (12.7 mm).
        const float GunSpread = 0.44f;
        const string NoShot = "Re.2001 No Shot";

        private struct PlaneGun
        {
            public string Name;
            public Func<AmmoDef> Round; // a new one each time: the belt's rounds must not share one definition
            public double X, Y, Z; // the barrel on the model
            public string Flash; // made by muzzle_flash.py
        }

        private PlaneGun WingLeft => new PlaneGun { Name = "Re.2001 Wing Gun Left", Round = () => Mg77, X = -1.05, Y = 1.2, Z = -0.3, Flash = "WitM_CarrierElevator_MG_Flash" };
        private PlaneGun WingRight => new PlaneGun { Name = "Re.2001 Wing Gun Right", Round = () => Mg77, X = 1.05, Y = 1.2, Z = -0.3, Flash = "WitM_CarrierElevator_MG_Flash" };
        private PlaneGun NoseLeft => new PlaneGun { Name = "Re.2001 Nose Gun Left", Round = () => Hmg127, X = -0.38, Y = 2.1, Z = -1.2, Flash = "WitM_CarrierElevator_HMG_Flash" };
        private PlaneGun NoseRight => new PlaneGun { Name = "Re.2001 Nose Gun Right", Round = () => Hmg127, X = 0.38, Y = 2.1, Z = -1.2, Flash = "WitM_CarrierElevator_HMG_Flash" };

        private static readonly string[] BeltNames = { " Tracer", " Ball", " Incendiary" };

        // The plane can fire on one clock only. So it steps through a fixed order every 2 ticks. Both wing guns fire every 4 ticks
        // (900 rounds a minute each), both nose guns every 6 (600 each): the even beat of the gun blocks, which also fire
        // together. After 18 steps all belts are back at the start.
        private string[] GunOrder()
        {
            var order = new List<string>();
            for (var step = 0; step < 18; step++)
            {
                AddShots(order, step % 2 == 0, BeltNames[step / 2 % 3], WingLeft, WingRight);
                AddShots(order, step % 3 == 0, BeltNames[step / 3 % 3], NoseLeft, NoseRight);
            }
            // WeaponCore's first volley starts at entry 7, not 0.
            order.InsertRange(0, order.GetRange(order.Count - (GunVolley - 1), GunVolley - 1));
            order.RemoveRange(order.Count - (GunVolley - 1), GunVolley - 1);
            return order.ToArray();
        }

        private static void AddShots(List<string> order, bool fires, string belt, params PlaneGun[] guns)
        {
            foreach (var gun in guns)
            {
                order.Add(fires ? gun.Name + belt : NoShot);
                order.Add(fires ? gun.Name + " Flash" : NoShot);
            }
        }

        private AmmoDef[] WithGuns(params AmmoDef[] planes)
        {
            var ammos = new List<AmmoDef>(planes);
            foreach (var gun in new[] { WingLeft, WingRight, NoseLeft, NoseRight })
            {
                ammos.Add(OnPlane(gun.Round(), gun, BeltNames[0]));
                ammos.Add(OnPlane(Ball(gun.Round()), gun, BeltNames[1]));
                ammos.Add(OnPlane(Incendiary(gun.Round()), gun, BeltNames[2]));
                ammos.Add(MuzzleFlash(gun));
            }
            ammos.AddRange(RearGun(V156, 2.4, 3.92));
            ammos.Add(EmptyRound(NoShot));
            return ammos.ToArray();
        }

        // Turns the barrel so its rounds meet the aim point at 400 m, drop included: WeaponCore's lead ignores the drop.
        private AmmoDef OnPlane(AmmoDef round, PlaneGun gun, string kind)
        {
            const double Meet = 400;
            const double PlaneSpeed = LevelSpeed;
            var speed = round.Trajectory.DesiredSpeed;
            var time = Meet / (speed + PlaneSpeed);
            var drop = 0.5 * 9.81 * round.Trajectory.GravityMultiplier * time * time;
            var degrees = 57.3 / (speed * time);
            round.AmmoRound = gun.Name + kind;
            round.Fragment.AdvOffset = Vector(gun.X, gun.Y, gun.Z);
            round.Fragment.AdvRotationOffset = new VRageMath.Vector2D(gun.X * degrees, (drop - gun.Y) * degrees);
            return round;
        }

        private AmmoDef EmptyRound(string name)
        {
            return new AmmoDef
            {
                AmmoMagazine = "Energy",
                AmmoRound = name,
                BaseDamage = 0.001f,
                HardPointUsable = false,
                Shape = new ShapeDef { Shape = LineShape, Diameter = 1 },
                Trajectory = new TrajectoryDef { Guidance = None, MaxLifeTime = 1, DesiredSpeed = 730f, MaxTrajectory = 1000f },
                DamageScales = new DamageScaleDef { HealthHitModifier = 0.001 },
            };
        }

        // Rides along at the barrel for 3 ticks, as long as the flame lasts: it speeds up so slowly that it keeps the plane's own
        // speed. Restart cuts the effect off with the round, so its smoke never hangs in the air behind the plane.
        private AmmoDef MuzzleFlash(PlaneGun gun)
        {
            var flash = EmptyRound(gun.Name + " Flash");
            flash.Fragment.AdvOffset = Vector(gun.X, gun.Y, gun.Z);
            flash.Trajectory.AccelPerSec = 1f;
            flash.Trajectory.MaxLifeTime = 3;
            flash.AmmoGraphics = new GraphicDef
            {
                VisualProbability = 1f,
                Particles = new AmmoParticleDef
                {
                    Ammo = new ParticleDef { Name = gun.Flash, Extras = new ParticleOptionDef { Scale = 1f, Restart = true } },
                },
            };
            return flash;
        }

        // The sound script plays the shots (GunSounds.cs). Without it WeaponCore does.
        private static string GunSound(string name) => global::WitM_CarrierElevator.Effects.ScriptedSound ? "" : name;

        // ----- From here on: WitM's own rounds. -----

        // No bullet holes, unlike WitM's guns: the game crashes when a hole lands on a piece that breaks off in the same moment
        // (MyScreenDecals.GetDecalCameraSqDistance; a crash of 2026-12-26).
        private AmmoDef Mg77 => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "Re.2001 7.7 mm",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 10f,
            Mass = 0.25f,
            Health = 0f,
            BackKickForce = 120f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            HeatModifier = -1f,
            NpcSafe = false,
            NoGridOrArmorScaling = false, // off, or MgHeavy would not count
            Sync = new SynchronizeDef
            {
                Full = false,
                PointDefense = false,
                OnHitDeath = false,
            },
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 0,
                CountBlocks = false,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 600f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.15,
                VoxelHitModifier = 1f,
                Characters = 10f,
                FallOff = new FallOffDef
                {
                    Distance = 400f,
                    MinMultipler = 0.8f,
                },
                Grids = new GridSizeDef
                {
                    Large = -0.8f,
                    Small = 1f, // WitM: -1. The lift is a large grid block, and both below 0 would cut damage to small grids to a quarter
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = -1f,
                    Heavy = MgHeavy, // tank plates: as the aircraft turrets, without the list of WitM_MG_Plates.cs, which costs loading time
                    NonArmor = -1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            Trajectory = Reach(GunReach, new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 900,
                AccelPerSec = 0f,
                DesiredSpeed = 730f,
                MaxTrajectory = 2400f,
                GravityMultiplier = 1.25f,
            }),
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = GunHit("WitM_CarrierElevator_MG_Hit", 1f, 0.2f, 2000),
                Lines = TracerLines(18.25f, 0.1f, 0.008f, Color(red: 21.16f, green: 15.88f, blue: 5.34f, alpha: 1f), WaveAll),
            },
            AmmoAudio = new AmmoAudioDef
            {
                ShotSound = GunSound("WitM_CarrierElevator_MG77_Shot"),
                HitSound = "ArcImpMetalMetalCat0",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };
        private AmmoDef Hmg127 => new AmmoDef
        {
            AmmoMagazine = "Energy",
            AmmoRound = "Re.2001 12.7 mm",
            HybridRound = false,
            EnergyCost = 0f,
            BaseDamage = 20f,
            Mass = 0.35f,
            Health = 0f,
            BackKickForce = 125f,
            DecayPerShot = 0f,
            HardPointUsable = false,
            EnergyMagazineSize = 1,
            IgnoreWater = false,
            IgnoreVoxels = false,
            HeatModifier = -1f,
            NpcSafe = false,
            NoGridOrArmorScaling = false,
            Sync = new SynchronizeDef
            {
                Full = false,
                PointDefense = false,
                OnHitDeath = false,
            },
            Shape = new ShapeDef
            {
                Shape = LineShape,
                Diameter = 1f,
            },
            ObjectsHit = new ObjectsHitDef
            {
                MaxObjectsHit = 0,
                CountBlocks = false,
            },
            DamageScales = new DamageScaleDef
            {
                MaxIntegrity = 0f,
                DamageVoxels = false,
                SelfDamage = false,
                HealthHitModifier = 0.5,
                VoxelHitModifier = 1f,
                Characters = 5f,
                FallOff = new FallOffDef
                {
                    Distance = 800f,
                    MinMultipler = 0.7f,
                },
                Grids = new GridSizeDef
                {
                    Large = -1f,
                    Small = 1f, // WitM: -1. The lift is a large grid block, and both below 0 would cut damage to small grids to a quarter
                },
                Armor = new ArmorDef
                {
                    Armor = -1f,
                    Light = -1f,
                    Heavy = 0.5f,
                    NonArmor = -1f,
                },
                Shields = new ShieldDef
                {
                    Modifier = 1f,
                    Type = Default,
                    BypassModifier = -1f,
                },
                DamageType = new DamageTypes
                {
                    Base = Kinetic,
                    AreaEffect = Kinetic,
                    Detonation = Kinetic,
                    Shield = Kinetic,
                },
                Deform = new DeformDef
                {
                    DeformType = HitBlock,
                    DeformDelay = 30,
                },
            },
            Trajectory = Reach(GunReach, new TrajectoryDef
            {
                Guidance = None,
                MaxLifeTime = 900,
                AccelPerSec = 0f,
                DesiredSpeed = 760f,
                MaxTrajectory = 2000f,
                GravityMultiplier = 1f,
            }),
            AmmoGraphics = new GraphicDef
            {
                ModelName = "",
                VisualProbability = 1f,
                ShieldHitDraw = false,
                Particles = GunHit("WitM_CarrierElevator_HMG_Hit", 0.6f, 0.15f, 2000),
                Lines = TracerLines(19f, 0.15f, 0.012f, Color(red: 33.79f, green: 10.76f, blue: 4.95f, alpha: 1f), WaveSmall),
            },
            AmmoAudio = new AmmoAudioDef
            {
                ShotSound = GunSound("WitM_CarrierElevator_HMG_Shot"),
                HitSound = "WepShipGatlingImpMetal",
                HitPlayChance = 1f,
                HitPlayShield = true,
            },
        };
        private LineDef TracerLines(float length, float width, float widthVariance, VRageMath.Vector4 color, string[] wave)
        {
            return new LineDef
            {
                ColorVariance = Random(start: 0.75f, end: 1.25f),
                WidthVariance = Random(start: -widthVariance, end: widthVariance),
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length,
                    Width = width,
                    Color = color,
                    FactionColor = DontUse,
                    Textures = wave,
                    TextureMode = Chaos,
                },
            };
        }

        // Dark dash with a gray wisp behind it: visible, but far dimmer than a tracer.
        private LineDef PlainLines(float length, float width)
        {
            return new LineDef
            {
                DropParentVelocity = true,
                Tracer = new TracerBaseDef
                {
                    Enable = true,
                    Length = length,
                    Width = width,
                    Color = Color(red: 0.3f, green: 0.3f, blue: 0.3f, alpha: 0.8f),
                    FactionColor = DontUse,
                    Textures = new[] { "ProjectileTrailLine" },
                    TextureMode = Normal,
                },
                Trail = new TrailDef
                {
                    Enable = true,
                    Textures = new[] { "WeaponLaser" },
                    TextureMode = Normal,
                    DecayTime = 1,
                    Color = Color(red: 0.48f, green: 0.48f, blue: 0.48f, alpha: 0.6f),
                    FactionColor = DontUse,
                    CustomWidth = 0.02f,
                    UseColorFade = true,
                },
            };
        }

        private AmmoParticleDef GunHit(string hit, float scale, float chance, int distance)
        {
            return new AmmoParticleDef
            {
                Hit = new ParticleDef
                {
                    Name = hit,
                    Offset = Vector(x: double.MaxValue, y: double.MaxValue, z: double.MaxValue), // along the shot
                    Extras = new ParticleOptionDef { Scale = scale, HitPlayChance = chance, MaxDistance = distance },
                },
            };
        }

        private AmmoDef Plain(AmmoDef round)
        {
            var heavy = round.BaseDamage > 15f;
            round.AmmoGraphics.Lines = PlainLines(heavy ? 1f : 0.8f, heavy ? 0.04f : 0.03f);
            return round;
        }

        // A fifth more damage to blocks, the same to a player.
        private AmmoDef Ball(AmmoDef round)
        {
            round = Plain(round);
            round.BaseDamage *= 1.2f;
            round.DamageScales.Characters /= 1.2f;
            return round;
        }

        // Hits like the tracer, plus half of it again as a burst in the block it hits.
        private AmmoDef Incendiary(AmmoDef round)
        {
            round = Plain(round);
            round.AreaOfDamage.ByBlockHit = new AreaOfDamageDef.ByBlockHitDef
            {
                Enable = true,
                Radius = 0.4f,
                Depth = 0.4f,
                Damage = round.BaseDamage * 0.5f,
                Falloff = AreaOfDamageDef.Falloff.NoFalloff,
                Shape = AreaOfDamageDef.AoeShape.Diamond,
            };
            round.DamageScales.Characters -= 0.1f; // WeaponCore gives a player burst x radius / 2
            round.AmmoGraphics.Particles.Hit.Name = "WitM_CarrierElevator_Incendiary_Hit";
            round.AmmoGraphics.Particles.Hit.Extras = new ParticleOptionDef { Scale = 1f, HitPlayChance = 1f, MaxDistance = 1500 };
            return round;
        }

        // The flight time sets the range. MaxTrajectory also sets the slope of the damage over distance, so it cannot;
        // RangeVariance lifts its limit for the flight alone.
        private TrajectoryDef Reach(float meters, TrajectoryDef path)
        {
            path.MaxLifeTime = (int)(meters / path.DesiredSpeed * 60f);
            path.RangeVariance = Random(start: 1f, end: -1e8f);
            return path;
        }
    }
}
