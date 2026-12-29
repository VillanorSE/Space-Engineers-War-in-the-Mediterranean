using System;
using System.Collections.Generic;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AnimationDef;
using static Scripts.Structure.WeaponDefinition.AnimationDef.PartAnimationSetDef.EventTriggers;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove.MoveType;
using static Scripts.Structure.WeaponDefinition.AnimationDef.RelMove;
using static Scripts.Structure.WeaponDefinition.AnimationDef.PartAnimationSetDef.ResetConditions;
using VRageMath;

namespace Scripts
{
    partial class Parts
    {
        // The lift rests at the deck. A reload takes it down, puts a plane on it at the bottom and brings it back up.
        // Every set ends where it began, so a cycle a client misses leaves nothing out of place.
        // Pictures only: the block's collision has a fixed floor at each level.
        const int LiftStartDelay = 300; // a plane launched from a rear lift at the same time is past this one after 2.6 s
        const int LiftDownTicks = 480;
        const int LiftWaitTicks = 120;
        const int LiftUpTicks = 540;
        const int LiftReloadTicks = LiftStartDelay + LiftDownTicks + LiftWaitTicks + LiftUpTicks + 30;
        const int StarterTicks = 45; // the starter turns the engine, then it catches
        const string ReadyLamp = "Emissive0", AwayLamp = "Emissive1"; // the lamps' materials in the model
        const int LiftStep = 10; // ticks per straight piece of the eased travel

        private AnimationDef WitM_CarrierElevatorAnimations
        {
            get
            {
                return new AnimationDef
                {
                    AnimationSets = new[]
                    {
                        LiftSet("Platform", LiftCycle(0, -_lift.Drop, 0)),
                        LiftSet("Counterweights", LiftCycle(0, _lift.Drop / 2, 0)), // starboard pair
                        LiftSet("Counterweights2", LiftCycle(0, _lift.Drop / 2, 0)), // port pair
                        // The ropes are drawn out like a telescope: each piece goes one step further than the one above it.
                        LiftSet("Rope", LiftCycle(0, -_lift.Drop * 1 / 8, 0)), // to the platform
                        LiftSet("Rope2", LiftCycle(0, -_lift.Drop * 2 / 8, 0)),
                        LiftSet("Rope3", LiftCycle(0, -_lift.Drop * 3 / 8, 0)),
                        LiftSet("Rope4", LiftCycle(0, -_lift.Drop * 4 / 8, 0)),
                        LiftSet("Rope5", LiftCycle(0, -_lift.Drop * 5 / 8, 0)),
                        LiftSet("Rope6", LiftCycle(0, -_lift.Drop * 6 / 8, 0)),
                        LiftSet("Rope7", LiftCycle(0, -_lift.Drop * 7 / 8, 0)),
                        LiftSet("Hoist", LiftCycle(0, _lift.Drop * 1 / 10, 0)), // to the counterweights
                        LiftSet("Hoist2", LiftCycle(0, _lift.Drop * 2 / 10, 0)),
                        LiftSet("Hoist3", LiftCycle(0, _lift.Drop * 3 / 10, 0)),
                        LiftSet("Hoist4", LiftCycle(0, _lift.Drop * 4 / 10, 0)),
                        LiftSet("Haul", LiftCycle(0, _lift.Drop * 0.3, 0)), // from the counterweights down to the drums
                        LiftSet("Rams", LiftCycle(0, 0, _lift.Drop / 4)),
                        LiftSet("Axles", LiftCycle(0, _lift.Drop / 2, 0)), // carry the counterweights' wheels, which cannot ride and turn by themselves
                        WheelSet("HeadWheels", -_lift.Drop, 0.5), // each wheel is a pair across the ship: the bow's, then the stern's
                        WheelSet("HeadWheels2", _lift.Drop, 0.5),
                        WheelSet("Drums", _lift.Drop / 2, 0.3),
                        WheelSet("Drums2", -_lift.Drop / 2, 0.3),
                        WheelSet("WeightWheels", _lift.Drop / 2, 0.3),
                        WheelSet("WeightWheels2", -_lift.Drop / 2, 0.3),
                        WheelSet("RamWheels", _lift.Drop / 4, 0.4),
                        PlaneSet("Plane"), // the parked aircraft all move alike: the script lets only the loaded one be seen (Hangar in Effects.cs)
                        PropellerSet("PlaneProp"),
                        PlaneSet("V156"),
                        PropellerSet("V156Prop"),
                        LightSet(),
                    },
                    Emissives = new[]
                    {
                        Lamp("ReadyOn", Color(0.1f, 1, 0.2f, 1), 1.5f, ReadyLamp),
                        Lamp("ReadyOff", Color(0, 0, 0, 0), 0, ReadyLamp),
                        Lamp("AwayOn", Color(1, 0.45f, 0.02f, 1), 2.6f, AwayLamp), // as bright as the game goes: the lamp texture passes 39 percent
                        Lamp("AwayOff", Color(0, 0, 0, 0), 0, AwayLamp),
                        Lamp("AllOff", Color(0, 0, 0, 0), 0, ReadyLamp, AwayLamp), // one lamp each would not do: WeaponCore skips the second of two equal ones
                    },
                    EventParticles = new Dictionary<PartAnimationSetDef.EventTriggers, EventParticle[]> { [PreFire] = new[] { StartUpSmoke() } },
                };
            }
        }

        // Exhaust from both sides of the engine as it catches. The smoke is cut off when the plane rolls, so it has to be gone by then.
        // The effect itself waits for the engine to catch: WeaponCore throws away an effect with a StartDelay before it plays.
        private EventParticle StartUpSmoke()
        {
            return new EventParticle
            {
                EmptyNames = new[] { "muzzle_projectile_1" }, // on the block, where every parked plane stands: smoke on a part of a plane is gone when another plane is loaded
                MuzzleNames = new[] { "Any" },
                Particle = new ParticleDef
                {
                    Name = "WitM_CarrierElevator_EngineStartSmoke",
                    Offset = Vector(0, 1.66, -0.45), // the exhausts, 1.9 m behind the propeller. The planes differ by 0.15 m
                    Extras = new ParticleOptionDef { Scale = 1, MaxDistance = 1500, MaxDuration = EngineStartTicks, Restart = true },
                },
            };
        }

        private PartAnimationSetDef PlaneSet(string part)
        {
            var reload = new List<RelMove>
            {
                LiftWait(Hide, 1),
                LiftWait(Delay, LiftDownTicks + LiftWaitTicks / 2 - 2),
                LiftMove(0, -_lift.Drop, 0, 1),
                LiftFadeIn(),
                LiftWait(Delay, LiftWaitTicks / 2 - 1),
            };
            reload.AddRange(LiftTravel(0, _lift.Drop, 0, LiftUpTicks));

            var set = LiftSet(part, reload.ToArray());
            set.EventMoveSets[Firing] = new[] { LiftWait(Hide, 1) };
            set.EventMoveSets[EmptyOnGameLoad] = new[] { LiftWait(Hide, 1) };
            return set;
        }

        // The parked plane's propeller. It is a part of the plane, so it rides along, but it has to be hidden and shown on its own.
        // In flight the plane is a round, whose parts cannot move: its models carry a blurred disc.
        private PartAnimationSetDef PropellerSet(string part)
        {
            var set = LiftSet(part, new[]
            {
                LiftWait(Hide, 1),
                LiftWait(Delay, LiftDownTicks + LiftWaitTicks / 2 - 1),
                LiftFadeIn(),
            });
            set.EventMoveSets[PreFire] = SpinUp();
            set.EventMoveSets[Firing] = new[] { LiftWait(Hide, 1) };
            set.EventMoveSets[EmptyOnGameLoad] = new[] { LiftWait(Hide, 1) };
            return set;
        }

        // Green on the control boxes while the platform is at the deck. Amber there and at the corners of the deck opening while it is away.
        private PartAnimationSetDef LightSet()
        {
            var set = LiftSet("None", new[]
            {
                LiftLight("ReadyOff"),
                LiftLight("AwayOn"),
                LiftWait(Delay, LiftDownTicks + LiftWaitTicks + LiftUpTicks - 4),
                LiftLight("AwayOff"),
                LiftLight("ReadyOn"),
            });
            set.EventMoveSets[TurnOn] = new[] { LiftLight("ReadyOn") };
            set.EventMoveSets[TurnOff] = new[] { LiftLight("AllOff") };
            return set;
        }

        private RelMove LiftLight(string lamp)
        {
            var move = LiftWait(Delay, 1);
            move.EmissiveName = lamp;
            return move;
        }

        private PartEmissive Lamp(string name, Vector4 color, float brightness, params string[] lamps)
        {
            return Emissive(name, false, true, new[] { color }, brightness, brightness, lamps);
        }

        // The starter turns it slowly, then the engine catches. Clockwise, seen from the cockpit.
        // 36 degrees a tick is the most: three blades faster than that seem to turn backwards at a low frame rate.
        private RelMove[] SpinUp()
        {
            const int catches = 90;
            var moves = new List<RelMove> { LiftWait(Delay, 1) };
            for (var tick = 1; tick < EngineStartTicks - 2; tick++)
            {
                var speed = tick < StarterTicks ? 4 : Math.Min(36, 4 + 32.0 * (tick - StarterTicks) / catches);
                var turn = LiftRelMove(Linear, 1, new XYZ[0]);
                turn.Rotation = Transformation(0, 0, -speed);
                moves.Add(turn);
            }
            return moves.ToArray();
        }

        private PartAnimationSetDef LiftSet(string part, RelMove[] reload)
        {
            return new PartAnimationSetDef
            {
                SubpartId = new[] { part },
                BarrelId = "Any",
                AnimationDelays = Delays(ReloadingDelay: LiftStartDelay),
                Reverse = Events(),
                Loop = Events(),
                TriggerOnce = Events(),
                EventMoveSets = new Dictionary<PartAnimationSetDef.EventTriggers, RelMove[]> { [Reloading] = reload },
            };
        }

        private RelMove[] LiftCycle(double x, double y, double z)
        {
            var moves = LiftTravel(x, y, z, LiftDownTicks);
            moves.Add(LiftWait(Delay, LiftWaitTicks));
            moves.AddRange(LiftTravel(-x, -y, -z, LiftUpTicks));
            return moves.ToArray();
        }

        // Turns a wheel as far as its rope runs over it while the platform goes down, and back on the way up.
        private PartAnimationSetDef WheelSet(string part, double rope, double radius)
        {
            var angle = rope / radius * 180 / Math.PI;
            var moves = WheelTurn(angle, LiftDownTicks);
            moves.Add(LiftWait(Delay, LiftWaitTicks));
            moves.AddRange(WheelTurn(-angle, LiftUpTicks));
            return LiftSet(part, moves.ToArray());
        }

        // A move for every tick: WeaponCore leaves a longer turn standing still for its first tick.
        private List<RelMove> WheelTurn(double angle, int ticks)
        {
            var moves = new List<RelMove>();
            for (var t = 0; t < ticks; t++)
            {
                var turn = LiftRelMove(Linear, 1, new XYZ[0]);
                turn.Rotation = Transformation(angle * (LiftEase(t + 1, ticks) - LiftEase(t, ticks)), 0, 0);
                moves.Add(turn);
            }
            return moves;
        }

        private List<RelMove> LiftTravel(double x, double y, double z, int ticks)
        {
            var moves = new List<RelMove>();
            for (var t = 0; t < ticks; t += LiftStep)
            {
                var part = LiftEase(t + LiftStep, ticks) - LiftEase(t, ticks);
                moves.Add(LiftMove(x * part, y * part, z * part, LiftStep));
            }
            return moves;
        }

        private static double LiftEase(int tick, int ticks)
        {
            var t = tick / (double)ticks;
            return t * t * (3 - 2 * t);
        }

        private RelMove LiftMove(double x, double y, double z, int ticks)
        {
            return LiftRelMove(Linear, ticks, new[] { Transformation(x, y, z) });
        }

        private RelMove LiftWait(MoveType type, int ticks)
        {
            return LiftRelMove(type, ticks, new XYZ[0]);
        }

        // The game fades it in over 0.4 s (Environment.sbc). One tick only: every tick of a Show starts it again.
        private RelMove LiftFadeIn()
        {
            var move = LiftWait(Show, 1);
            move.Fade = true;
            return move;
        }

        private RelMove LiftRelMove(MoveType type, int ticks, XYZ[] path)
        {
            return new RelMove
            {
                CenterEmpty = "",
                TicksToMove = (uint)ticks,
                MovementType = type,
                LinearPoints = path,
                Rotation = Transformation(0, 0, 0),
                RotAroundCenter = Transformation(0, 0, 0),
            };
        }
    }
}
