using System;
using System.Collections.Generic;
using static Scripts.Structure.WeaponDefinition;
using static Scripts.Structure.WeaponDefinition.AmmoDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.AoeShape;
using static Scripts.Structure.WeaponDefinition.AmmoDef.AreaOfDamageDef.Falloff;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.CustomScalesDef.SkipMode;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DamageTypes.Damage;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.DeformDef.DeformTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.DamageScaleDef.ShieldDef.ShieldType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EjectionDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EjectionDef.SpawnType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.EwarMode;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.EwarType;
using static Scripts.Structure.WeaponDefinition.AmmoDef.EwarDef.PushPullDef.Force;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.FragmentDef.TimedSpawnDef.PointTypes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.AdvBillboardsDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.DecalDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.FactionColor;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.Texture;
using static Scripts.Structure.WeaponDefinition.AmmoDef.GraphicDef.LineDef.TracerBaseDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.PatternDef.PatternModes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.ShapeDef.Shapes;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ConditionOperators;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.Conditions;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.FwdRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ReInitCondition;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.RelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.StageEvents;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.UpRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.ApproachDef.ModelRelativeTo;
using static Scripts.Structure.WeaponDefinition.AmmoDef.TrajectoryDef.GuidanceType;
using static VRageRender.MyBillboard.BlendTypeEnum;

namespace Scripts
{
    partial class Parts
    {
        // The airborne fighter: circles the ship, looks for a target every 3 seconds and attacks what it finds.
        // On the ground or water: level turn, run in 330 m up, dive from 1,500 m out, with the trigger held from 900 m, pull up at 300 m, fly on, again.
        // In the air: turn to the target, chase it, fire in bursts of 1 to 3 seconds, settle behind it, pull up over it from 60 m, turn back at once, again.
        // When its time is up, or when it has fought and finds nothing more, it goes home: WitM_CarrierElevator_Landing.cs.
        const int JoinId = 0;
        const int PatrolId = 1;
        const int LookId = 2;
        const int HeightId = 3;
        const int DecideId = 4;
        const int TurnId = 5;
        const int RunInId = 6;
        const int DiveId = 7;
        const int PullOutId = 8;
        const int AwayId = 9;
        const int ClimbId = 10;
        const int AirTurnId = 11;
        const int ChaseId = 12;
        const int AimCheckId = 13;
        const int BurstId = 14;
        const int MarkId = 15;
        const int FlyPastId = 16;
        const int IgnoreId = 17;
        const int HomeId = 18;
        const int AimAgainId = 19;
        const int DiveInId = 20;
        const int DiveRetargetId = 21;
        const int DiveCheckId = 22;
        const int BurstRetargetId = 23;
        const int HomeHeadingId = 24;
        const int RestId = 25;
        const int PlanesFirstId = 26;
        static int HeightAgainId => PlanesFirstId + 1;
        static int DiveOnId => HeightAgainId + 1; // the rest of the dive, of the firing pass and of the pull-up, see Steps
        static int FireOnId => DiveOnId + DiveIns.Length - 1;
        static int PullOnId => FireOnId + Dives.Length - 1;
        static int SlowDownId => PullOnId + PullOuts.Length - 1;
        static int ChaseOnId => SlowDownId + SlowDownSteps;
        static int TurnOnId => ChaseOnId + 1; // the later legs of turns and climbs, see Leg
        static int RunOnId => TurnOnId + Turns.Length - 1;
        static int AirTurnOnId => RunOnId + RunIns.Length - 1;
        static int FlyOnId => AirTurnOnId + AirTurns.Length - 1;
        static int ClimbOnId => FlyOnId + FlyPasts.Length - 1;
        static int CloseId => ClimbOnId + ClimbOns.Length;
        static int LookAgainId => CloseId + Closes.Length; // two stages for each further patrol height: circle, look
        static int HitFightingId => LookAgainId + (Patrols.Length - 1) * 2;
        static int HitLeavingId => HitFightingId + 1;
        static int BreakTurnId => HitLeavingId + 1;
        static int BreakAnyId => BreakTurnId + Breaks.Length;
        static int FallId => BreakAnyId + Breaks.Length;
        static int ExtendId => FallId + 1;
        static int ExtendOnId => ExtendId + 1;
        static int AsternId => ExtendId + 2;
        static int SideId => AsternId + 1;
        static int AcrossId => SideId + 3;
        static int NoseUpId => AcrossId + 1;
        static int SwingId => NoseUpId + 1; // two legs for each of four level directions
        static int BackId => SwingId + 4 * Swings.Length; // no target: back to the ship
        static int BackAsternId => BackId + 1;
        static int BackSideId => BackId + 2;
        static int BackAcrossId => BackSideId + 3;
        static int ToShipId => BackAcrossId + 1;
        static int OverMarkId => ToShipId + 2;
        static int HomeAsternId => OverMarkId + 2; // the turn home to land, with its own level turns
        static int HomeSideId => HomeAsternId + 1;
        static int HomeAcrossId => HomeSideId + 3;
        static int HomeSwingId => HomeAcrossId + 1;
        static int HomeMarkId => HomeSwingId + 4 * Swings.Length;
        static int BowAsternId => HomeMarkId + 1; // the last turn, along the deck
        static int LingerId => BowAsternId + 4; // straight on for a moment before the first look
        static int HandOverId => LingerId + 2;
        static int FollowId => HandOverId + 1; // behind an enemy plane, one for each of the Gaps
        static int FireId => FollowId + Gaps.Length; // the same with the guns on
        static int LookAheadId => FireId + Gaps.Length; // on the way in to a target on the ground
        static int AimLeadId => LookAheadId + 2;
        static int LeadAgainId => AimLeadId + 1;
        static int DiveEndId => LeadAgainId + 1;
        static int LeashAirId => DiveEndId + 1; // too far from the ship to go on: see InReach
        static int LeashGroundId => LeashAirId + 1;
        static int LeashRunInId => LeashAirId + 2;
        static int LeashChaseId => LeashAirId + 3;
        static int MarkBeyondId => LeashChaseId + 1;
        static int LastFighterId => MarkBeyondId;

        // The player-built Re.2001 flies 120 m/s level and 140 in a steep dive. WeaponCore gives a plane nothing for diving, and goes from
        // one speed limit to the next at once. So the dive and the pull-up are cut into steps, each a little faster or slower.
        const double LevelSpeed = 120, DiveSpeed = 140;
        const double LineUpSpeed = 72; // to join the landing circuit; below the landing round's 80, or WeaponCore would double that round's limit
        // Two planes launched together flew the whole sortie in step. So each is a little faster or slower than the next, in all of its flight, and on the
        // long legs to and from a target the point it steers for keeps moving: every WanderTicks to another place this many metres off.
        // The runs themselves stay exact. More speed spread, and the slowest would start slower than its take-off ended, see HandOver too.
        const float SpeedSpread = 4;
        const double WanderFrom = 400, WanderTo = 700;
        const int WanderTicks = 180;
        const int SlowDownSteps = 12, SlowDownTicks = 40; // 4 m/s each
        const int HandOverTicks = 20;

        struct Step { public double Until, Speed; }
        static Step Until(double metres, double speed) { return new Step { Until = metres, Speed = speed }; }
        static float Cap(double speed) { return (float)(speed / LevelSpeed); }

        // Turning and climbing cost speed, and flying straight wins it back. WeaponCore gives a plane neither, and it pulls at full
        // strength at once. So those stages are cut into legs. The first leg pulls gently, which rolls the plane into the turn, and the
        // hard pull comes when the wings are over.
        struct Leg { public int Ticks; public double Pull, Speed; }
        static Leg For(int ticks, double pull, double speed) { return new Leg { Ticks = ticks, Pull = pull, Speed = speed }; }

        // Measured on the player's Re.2001, flown in the game's engine with WitM's flight script (2026-12-26): level 121 m/s; a roll
        // 60 degrees/s; full pull 7.8 g, but 121 falls to 78 m/s in 4 s and 57 in the end; 4.6 g holds 105 m/s; a climb of
        // 15 or 30 degrees 118 or 116 m/s.
        const double HardPull = 5; // times 15 m/s2: 7.6 g
        const double LevelOutPull = 6; // 9 g: a plane coming out of a dive is faster
        const double SavePull = 12; // only to get out of a steep dive near the ground: at 8, one plane in ten hit the water
        static readonly Leg[] Turns = { For(35, 1.5, 116), For(20, 2.2, 113), For(90, TurnPull, 109), For(95, TurnPull, 106) };
        static readonly Leg[] Swings = { For(35, 1.5, 115), For(110, TurnPull, 110) };
        static readonly Leg[] RunIns = { For(40, TurnPull, 110), For(40, TurnPull, 114), For(40, TurnPull, 117), For(LookAgainTicks, TurnPull, LevelSpeed) };
        static readonly Leg[] AirTurns = { For(35, 1, 117), For(15, 2.5, 114), For(35, HardPull, 111), For(35, HardPull, 106), For(30, HardPull, 101) };
        static readonly Leg[] FlyPasts = { For(20, HardPull, 108), For(5, 3, 112) }; // short: it comes back around at once
        static readonly Leg SaveLeg = For(8, SavePull, 113);
        static readonly Leg[] ClimbOns = { For(40, 1.5, 114), For(60, TurnPull, 114), For(60, TurnPull, 115), For(80, TurnPull, 116) };
        // Rolls in, turns hard until the target is ahead again, then catches up. The last one eases off. This also brings it back after a fly-past: with the
        // wide turn that starts a fight, it came out far behind, and two planes in a duel met head-on again and again.
        static readonly Leg[] Closes = { For(25, 1, 112), For(180, HardPull, 100), For(600, 3, LevelSpeed), For(20, 3, 114) };
        static readonly Leg[] Breaks = { For(25, 1.5, 112), For(40, HardPull, 107), For(40, HardPull, 102) };
        const double TooClose = 60, ClearAbove = 150; // metres to a target in the air, and over it
        const double ChaseSpeed = 106; // while it turns after its target. With the nose on it, it hardly turns, and wins speed back:
        // Behind an enemy plane it slows down in time and stays there, up to so many metres each. At one speed it flew past a bomber after a second or two.
        static readonly Step[] Gaps = { Until(260, 80), Until(360, 94), Until(460, 106), Until(double.MaxValue, 117) };
        const double FarBehind = 700, CloseEnough = 640; // metres to the target: from farther than the first it catches up, to the second
        // While it lines up, for each of the Gaps. At 106 m/s it crept up on a bomber that does 100, and took half a minute for 200 m.
        static readonly double[] LineUps = { 80, 94, 112, LevelSpeed };
        // A dogfight's guns open up between FireFrom - FireSpan and FireFrom + FireSpan metres. AimAhead: metres ahead of the target, about what the rounds need
        // for one that crosses at 450 m. Without that check it held its fire whenever it led its target as it should.
        const double FireFrom = 380, FireSpan = 275, AimAhead = 60;

        // Patrol: metres above the ship and radius. It stays with one for some time, then drifts to another. All of them are above
        // AirHeight: a plane that circled lower was strafed like a ship, not dogfought.
        struct Lap { public double Height, Radius; }
        static readonly Lap[] Patrols =
        {
            new Lap { Height = 230, Radius = 900 }, new Lap { Height = 300, Radius = 1200 }, new Lap { Height = 260, Radius = 1000 },
        };
        // Metres from its lift: farther out than this a plane begins no new attack. A fighter comes back to the second one and looks for another target, a bomber
        // goes home. The lift finds targets up to 6 km away.
        const double Leash = 8000, SearchAgainAt = 5000;
        const double HomeHeight = 180; // over the ship, and on the way home

        // The last part of a plane's health is the wreck's: from there on it is shot down, and falls burning. Hits on the
        // wreck use that part up too, and then it vanishes.
        const float WreckHealth = global::WitM_CarrierElevator.PlaneRecall.WreckHealth;

        // Metres to the target.
        static readonly Step[] DiveIns = { Until(970, 122), Until(835, 125), Until(GunRange - 10, 128) };
        static readonly Step[] Dives = { Until(740, 131), Until(590, 134), Until(440, 137), Until(DiveEnd, DiveSpeed) };
        // Metres to the point beyond the target, seen from above.
        const double Beyond = 2600; // it never gets there, so it does not swerve at the end
        static readonly Step[] PullOuts = { Until(2650, 136), Until(2480, 131), Until(2310, 126), Until(2140, 121), Until(1970, 117) };

        // WeaponCore aims at one block of a grid. When that block is shot off, the guns stop until it looks for another one, up
        // to half a second later. So both firing stages end when no round has
        // left for this many ticks (they leave every 2nd tick), pick a new block at once and go on.
        const double Stalled = 2;
        const double GunRange = 720; // metres to the target
        const double RunInHeight = 280, RunInEnd = 1180; // metres above the ground, and to the target
        const double TurnBack = 1250; // metres from the target: far enough for a run. At 1620 it was too far away
        const double DiveEnd = 300; // at 250 it came down to 33 m over hilly ground
        const double TurnPull = 3; // 4.6 g, in level turns
        const double PatrolPull = 3; // with 2, a change of circle now and then ended in a loop
        const double NearShip = 450; // metres: closer than this it flies on over the ship, and circles from the other side
        const double DivePull = 6; // times 15 m/s2: gets the nose on the target before the guns open up
        const double DiveFloor = 90; // metres above the ground: lower than this in a dive it lets go and pulls up
        // Dogfights: a burst is 1 to 3 seconds, now and then longer. After every second of it the plane checks its aim, and one time in two it lets go.
        // Then the trigger rests.
        const int BurstTicks = 60, TriggerRest = 50;
        const int LookAgainTicks = 120; // so long a plane on its way to a target on the ground flies before it looks for enemy planes again

        const int SortieTicks = 10800; // on patrol, or as long as it finds targets
        // A fighter that has had a target and finds no other for this long goes home. After an enemy plane WeaponCore never gives it a ship
        // or base again in that flight, so it would only circle. The next one off the lift can attack anything.
        const int NothingLeft = 1200;
        const double SteadyPull = 6, SteadyHeight = 500, SteadySlowDown = 100, SwingFloor = 140; // see WithSteadyWayBack
        const int StopFighting = 1500, TurnToHeading = 600; // ticks before the end of that
        const double AirHeight = 170; // a target higher than this above ground or water is dogfought, a lower one strafed
        const double Forced = double.MaxValue; // a stage list entry with this always wins when its condition is met

        // The guns fire where the nose points, so the flying does the aiming. Its settings come from a simulation of WeaponCore's steering.
        private AmmoDef Fighter(PlaneKind plane)
        {
            var stages = FighterStages(plane.Sortie);
            GoHomeAfter(stages, plane.Sortie - StopFighting);
            var fighter = Airborne(plane, HomeWhenNothingIsLeft(stages, plane.Sortie - StopFighting));
            fighter.Fragment.Degrees = GunSpread;
            fighter.Fragment.TimedSpawns = new TimedSpawnDef
            {
                Enable = true,
                Interval = 1, // a step of the fire order every 2 ticks
                MaxSpawns = 100000,
                Proximity = GunRange, // a dogfight has its own, shorter limit: the aim check
                PointAtTarget = false, // the rounds leave along the nose
                PointType = Lead,
            };
            fighter.Pattern = FiredFromPlane(GunVolley, GunOrder());
            return fighter;
        }

        // Adds a second way home, for a plane whose time is not up. WeaponCore counts how long the plane has been without a target, as long as
        // the stages it flies ask for that. A plane that never had one is not counted: it stays on patrol.
        private ApproachDef[] HomeWhenNothingIsLeft(List<ApproachDef> list, int fightUntil)
        {
            int again = list.Count, diving = 2 * again, levelOut = diving + 1;
            for (int id = 0; id < again; id++)
                list.Add(SecondCopy(list[id], again));
            HomeAtOnce(list, again);
            foreach (var id in new[] { HeightId, OverMarkId + 1 }) // on its way over the ship and back it comes past the first one all the time
            {
                var stage = list[id];
                stage.EndCondition5 = EnemyTargetLoss;
                stage.End5Value = NothingLeft;
                list[id] = First(stage, Go(again + HeightId, end5: Forced));
            }
            // It flies to and fro over the ship, not in a circle: see Steady.
            list[OverMarkId + 1] = Renumbered(list[OverMarkId + 1], id => id == LookId ? HeightId : id, id => id);
            list[HeightId] = Renumbered(list[HeightId], id => id == BackId ? diving : id, id => id);
            for (int copy = 0; copy <= again; copy += again)
                WithSteadyWayBack(list, copy);
            list.Add(Diving(levelOut));
            list.Add(LevelOutFirst);
            WhenOutOfReach(list, list.Count);
            AddWayBack(list, fightUntil);
            return OnlyReachable(list);
        }

        // From too far out back towards the ship, by the same level turns as on the way home. It keeps its target until it searches again: then WeaponCore
        // gives it the best one the lift can see, or none, and it patrols.
        private void AddWayBack(List<ApproachDef> list, int fightUntil)
        {
            int start = list.Count, turns = start + 1 - HomeAsternId, straight = HomeMarkId + turns;
            var mark = OneTick();
            mark.StartEvent = StorePositionA; // for Behind
            mark.StoredStartType = Nothing;
            list.Add(Branch(mark, Go(HomeAsternId + turns, 1)));
            Func<int, bool> turning = id => id >= HomeAsternId && id < HomeMarkId;
            for (int id = HomeAsternId; id < HomeMarkId; id++)
                list.Add(Renumbered(list[id], next => turning(next) ? next + turns : next == HomeId ? straight : next, stored => turning(stored) ? stored + turns : stored == HeightId ? start : stored));
            var back = Steady(StraightToShip(), SteadyHeight);
            back.EndCondition1 = DistanceFromPositionC;
            back.End1Value = SearchAgainAt;
            back.EndCondition4 = Lifetime;
            back.End4Value = fightUntil;
            PullUpBelow(ref back, 80);
            list.Add(WhenHit(Branch(back, Go(ClimbId, end5: Forced), Go(HeightId, end4: Forced), Go(ToShipId + 1, 1)), 3, HitLeavingId));
        }

        // A fighter follows the wreck of its enemy down. When that is gone, WeaponCore goes on steering as if every goal moved with the wreck's
        // last speed, straight down: the closer the goal and the gentler the pull, the more. Half of those planes flew into the sea. So the goals
        // on the way back are high up, and the pull is hard. A plane with nothing to correct flies that high.
        private static void WithSteadyWayBack(List<ApproachDef> list, int copy)
        {
            foreach (var id in new[] { ToShipId, OverMarkId + 1, HomeId })
                list[copy + id] = Steady(list[copy + id], SteadyHeight);
            for (int step = 1; step < SlowDownSteps; step++)
            {
                var stage = Steady(list[copy + SlowDownId + step], SteadySlowDown);
                stage.Elevation = Nothing; // straight on, whatever the ground ahead does
                list[copy + SlowDownId + step] = stage;
            }
            foreach (var id in new[] { BackAsternId, HomeAsternId })
            {
                var stage = list[copy + id];
                stage.End1Value = 1414; // level turns for all that is more than 90 degrees off, and not 130
                list[copy + id] = stage;
            }
            for (int leg = 0; leg < 4 * Swings.Length; leg++)
                foreach (var first in new[] { SwingId, HomeSwingId })
                {
                    var stage = list[copy + first + leg];
                    PullUpBelow(ref stage, SwingFloor);
                    list[copy + first + leg] = stage;
                }
            var last = list[copy + HomeHeadingId];
            PullUpBelow(ref last, 50); // around again
            list[copy + HomeHeadingId] = First(last, Go(copy + ClimbId, end5: Forced));
        }

        private static ApproachDef Steady(ApproachDef stage, double height)
        {
            stage.AccelMulti = SteadyPull;
            stage.DesiredElevation = height;
            return stage;
        }

        // One tick: does it go down by 10 degrees or more? A level turn does not end a dive.
        private ApproachDef Diving(int levelOut)
        {
            var stage = NoseUp;
            stage.StoredStartId = HeightId;
            stage.AccelMulti = 0.1;
            stage.SpeedCapMulti = Cap(ChaseSpeed);
            stage.End1Value = 1532;
            return Branch(stage, Go(BackId, end1: Forced), Go(levelOut, 1));
        }

        private ApproachDef LevelOutFirst
        {
            get
            {
                var stage = Fly(FlightStage(), For(12, LevelOutPull, 113));
                stage.PositionC = PositionA;
                stage.LeadRotateElevatePositionC = true;
                stage.DesiredElevation = 4000;
                stage.Elevation = Nothing;
                PullUpBelow(ref stage, SwingFloor);
                return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, 1)), 3);
            }
        }

        private static PatternDef FiredFromPlane(int perStep, params string[] rounds)
        {
            return new PatternDef
            {
                Patterns = rounds,
                PatternSteps = perStep,
                Mode = PatternDef.PatternModes.Fragment,
                TriggerChance = 1f,
                SkipParent = true,
            };
        }

        // Also what the dive bomber's stages are made from, see WitM_CarrierElevator_DiveBomber.cs.
        private List<ApproachDef> FighterStages(int sortie)
        {
            var list = new List<ApproachDef>
            {
                Join, Patrol(0), Look(0), Height(LeashAirId, LeashGroundId),
                Decide, Turn(0), RunIn(0), Dive(0), PullOut(0), Away, SteepClimb,
                AirTurn(0), Chase, AimCheck, Gap(FireId, true), Mark, FlyPast(0),
                IgnoreTarget, Wandering(Home(sortie)), AimAgain,
                DiveIn(0), Diving(Retarget(DiveCheckId)), Diving(DiveCheck), Retarget(AimAgainId), HomeHeading(sortie), Rest,
            };
            // Before every strafing pass it looks again: WeaponCore keeps a plane on its first ground target for good, and it
            // would never turn to an enemy plane that comes later. The search takes planes first, and else the same grid.
            list.Add(Retarget(HeightAgainId, false));
            list.Add(Height(AirTurnId, DecideId));
            for (int i = 1; i < DiveIns.Length; i++)
                list.Add(DiveIn(i));
            for (int i = 1; i < Dives.Length; i++)
                list.Add(Dive(i));
            for (int i = 1; i < PullOuts.Length; i++)
                list.Add(PullOut(i));
            for (int i = 0; i < SlowDownSteps; i++)
                list.Add(SlowDown(sortie, i));
            list.Add(Gap(FollowId, false));
            for (int i = 1; i < Turns.Length; i++)
                list.Add(Turn(i));
            for (int i = 1; i < RunIns.Length; i++)
                list.Add(RunIn(i));
            for (int i = 1; i < AirTurns.Length; i++)
                list.Add(AirTurn(i));
            for (int i = 1; i < FlyPasts.Length; i++)
                list.Add(FlyPast(i));
            for (int i = 0; i < ClimbOns.Length; i++)
                list.Add(ClimbOn(i));
            for (int i = 0; i < Closes.Length; i++)
                list.Add(Close(i));
            for (int i = 1; i < Patrols.Length; i++)
            {
                list.Add(Patrol(i));
                list.Add(Look(i));
            }
            list.Add(Hit(BreakTurnId, ChaseId));
            list.Add(Hit(BreakAnyId, BreakAnyId));
            for (int i = 0; i < Breaks.Length; i++)
                list.Add(BreakTurn(i));
            for (int i = 0; i < Breaks.Length; i++)
                list.Add(BreakAny(i));
            list.Add(Fall(sortie));
            list.Add(MarkAhead);
            list.Add(Extend);
            list.Add(Behind(ForwardTargetDirection, SideId, AcrossId, TurnId));
            list.Add(Side(0.25, SideId + 1, SideId + 2, AsternId));
            list.Add(Side(0.75, SwingStage(1, SwingId), SwingStage(0, SwingId), AsternId));
            list.Add(Side(0.75, SwingStage(2, SwingId), SwingStage(3, SwingId), AsternId));
            list.Add(Across(ForwardTargetDirection, SwingId));
            list.Add(NoseUp);
            for (int direction = 0; direction < 4; direction++)
                for (int leg = 0; leg < Swings.Length; leg++)
                    list.Add(Swing(direction, leg, SwingId, TurnOnId + 1));
            list.Add(NearTheShip);
            list.Add(Behind(ForwardStoredEndLocalPosition, BackSideId, BackAcrossId, ToShipId));
            list.Add(Side(0.25, BackSideId + 1, BackSideId + 2, BackAsternId));
            list.Add(Side(0.75, SwingStage(1, SwingId), SwingStage(0, SwingId), BackAsternId));
            list.Add(Side(0.75, SwingStage(2, SwingId), SwingStage(3, SwingId), BackAsternId));
            list.Add(Across(ForwardStoredEndLocalPosition, SwingId));
            list.Add(ToShip);
            list.Add(Retarget(HeightId, false));
            list.Add(MarkOver(HeightId, OverMarkId + 1));
            list.Add(OverShip);
            list.Add(Behind(ForwardStoredEndLocalPosition, HomeSideId, HomeAcrossId, HomeId));
            list.Add(Side(0.25, HomeSideId + 1, HomeSideId + 2, HomeAsternId));
            list.Add(Side(0.75, SwingStage(1, HomeSwingId), SwingStage(0, HomeSwingId), HomeAsternId));
            list.Add(Side(0.75, SwingStage(2, HomeSwingId), SwingStage(3, HomeSwingId), HomeAsternId));
            list.Add(Across(ForwardStoredEndLocalPosition, HomeSwingId));
            for (int direction = 0; direction < 4; direction++)
                for (int leg = 0; leg < Swings.Length; leg++)
                    list.Add(Swing(direction, leg, HomeSwingId, HomeId));
            list.Add(MarkOver(SlowDownId, SlowDownId + 1));
            list.Add(BowBehind);
            list.Add(BowAcross);
            list.Add(BowSwing(0));
            list.Add(BowSwing(1));
            list.Add(Linger(0));
            list.Add(Linger(1));
            list.Add(HandOver);
            for (int gap = 0; gap < Gaps.Length; gap++)
                list.Add(Follow(gap));
            for (int gap = 0; gap < Gaps.Length; gap++)
                list.Add(Burst(gap));
            list.Add(Retarget(LookAheadId + 1, false));
            list.Add(Height(LeashAirId, LeashRunInId));
            list.Add(AimLead(ChaseId, FireSpan, 25, ChaseId));
            list.Add(WithGunsOn(AimLead(BurstId, FireSpan + 20, 32, RestId)));
            list.Add(DiveEnds);
            list.Add(InReach(AirTurnId));
            list.Add(InReach(PlanesFirstId));
            list.Add(InReach(RunOnId + RunIns.Length - 2));
            list.Add(InReach(ChaseId));
            list.Add(MarkBeyond);
            return list;
        }

        // Any plane in the air, without its weapons.
        private AmmoDef Airborne(PlaneKind plane, ApproachDef[] stages)
        {
            return new AmmoDef
            {
                AmmoMagazine = "Energy",
                AmmoRound = plane.Airborne,
                BaseDamage = 1f,
                Mass = 0f,
                Health = PlaneHealth + WreckHealth,
                HardPointUsable = false,
                GridsTargetSeekersTargetingThis = true, // so ships and planes can find it
                Shape = new ShapeDef { Shape = LineShape, Diameter = 1 },
                DamageScales = PlaneDamage,
                Sync = PlaneSync,
                Fragment = new FragmentDef
                {
                    AmmoRound = plane.Landing, // follows when the time is up; what the plane fires or drops is in its Pattern
                    ArmWhenHit = true, // with timed spawns, WeaponCore sends the round above only with this on
                    Fragments = 1,
                },
                Trajectory = new TrajectoryDef
                {
                    Guidance = Smart,
                    MaxLifeTime = plane.Sortie + 60,
                    AccelPerSec = 15f,
                    DesiredSpeed = (float)LevelSpeed,
                    SpeedVariance = Random(-SpeedSpread, SpeedSpread),
                    MaxTrajectory = 40000f, // metres flown, not range: a sortie at full speed is over 20 km
                    GravityMultiplier = 0.001f, // lets the model bank against gravity; the plane itself does not sink
                    Smarts = new SmartsDef
                    {
                        Aggressiveness = 2.3, // turns the nose ahead of a crossing target by about what the bullets need
                        NavAcceleration = -1f,
                        MaxLateralThrust = 1,
                        SteeringLimit = 88, // it turns like a plane; without this it brakes and flips to reach a point behind it
                        NoTargetApproach = true,
                        KeepAliveAfterTargetLoss = true,
                        IgnoreAntiSmarts = true,
                    },
                    Approaches = stages,
                },
                AmmoGraphics = Crashing(PlaneGraphics(plane.Flying, plane.Lights)),
                AmmoAudio = new AmmoAudioDef
                {
                    TravelSound = global::WitM_CarrierElevator.Effects.ScriptedSound ? "" : "WitM_CarrierElevatorEngineFlying",
                    HitSound = "WepSmallWarheadExpl",
                    HitPlayChance = 1f,
                },
            };
        }

        private ApproachDef Join
        {
            get
            {
                // Stores a point far ahead of the bow, level with the deck and fixed to the ship: the plane comes out of the
                // take-off in the ship's direction, pitched up.
                var stage = FlightStage();
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = StoredStartLocalPosition;
                stage.EndEvent = StorePositionC; // once more, for BowBehind
                stage.StoredEndType = StoredEndLocalPosition;
                stage.Up = UpRelativeToShooter;
                stage.LeadRotateElevatePositionC = true;
                stage.LeadDistance = FarAhead;
                stage.DesiredElevation = -FarAhead * Math.Sin(Math.Atan(ParkedPitchSlope));
                stage.Elevation = Nothing;
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 1;
                stage.ModelUp = ModelOriginUp;
                stage.ModelMaximumAngleToRotate = 36000; // takes the climbing plane's attitude at once
                return Branch(stage, GoRandom(LookId), GoRandom(LingerId)); // looks before it circles: else it banks away from its target first
            }
        }

        // One plane in two goes straight on for 0.75 s before it looks for a target, and every second one of those for as long again. So planes
        // that take off together do not turn together.
        private ApproachDef Linger(int more)
        {
            var stage = Fly(FlightStage(), For(45, 2, 117));
            stage.PositionC = PositionA;
            stage.Forward = ForwardStoredStartLocalPosition;
            stage.StoredStartId = JoinId;
            stage.LeadRotateElevatePositionC = true;
            stage.LeadDistance = 1500;
            stage.DesiredElevation = 200; // still climbing a little
            stage.Elevation = Nothing;
            return WhenShotDown(more == 0 ? Branch(stage, GoRandom(LookId), GoRandom(LingerId + 1)) : Branch(stage, Go(LookId, 1)), 3);
        }

        private ApproachDef Patrol(int lap)
        {
            var stage = CircleShip(lap);
            stage.EndCondition1 = ReaquiredTarget; // has a target
            stage.End1Value = 0;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 45; // a look can miss a target in plain view: at 180 such a plane flew on for 350 m
            stage.AccelMulti = PatrolPull;
            PullUpBelow(ref stage, 40);
            return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end1: Forced), Go(LookStage(lap), 1)), 3, HitLeavingId);
        }

        // One tick, only to search: WeaponCore looks for a target once by itself. One time in twenty or so it picks another lap.
        private ApproachDef Look(int lap)
        {
            var stage = CircleShip(lap);
            stage.StartEvent = ForceRetarget;
            stage.EndEvent = StorePositionC; // the ship, for Behind
            stage.StoredEndType = StoredEndLocalPosition;
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = 1;
            var next = new List<WeightedIdListDef>();
            for (int i = 0; i < Patrols.Length; i++)
                next.Add(new WeightedIdListDef { ApproachId = LookStage(i) - 1, Weight = new Randomize { Start = 0.01f, End = i == lap ? 20 : 1 } });
            return Branch(stage, next.ToArray());
        }

        // Nothing to fight any more: over the ship first, straight on, and it circles from there. WeaponCore steers a plane away from a
        // goal that is close behind it, and on a circle met on the way in or the wrong way round the goal is just there: such planes
        // looped, and one in thirty hit the ground. One tick: is it near the ship?
        private ApproachDef NearTheShip
        {
            get
            {
                var stage = OneTick();
                stage.PositionC = Shooter;
                stage.EndCondition1 = DistanceFromPositionC;
                stage.End1Value = NearShip;
                return Branch(stage, Go(OverMarkId, end1: Forced), Go(BackAsternId, 1));
            }
        }

        // One tick: is the plane still near enough to its lift to fight on? If not: see WhenOutOfReach.
        private ApproachDef InReach(int next)
        {
            var stage = OneTick();
            stage.PositionC = Shooter;
            stage.EndCondition1 = DistanceToPositionC;
            stage.End1Value = Leash;
            return Branch(stage, Go(HomeAsternId, end1: Forced), Go(next, 1));
        }

        // Where a plane goes that is too far out.
        private static void WhenOutOfReach(List<ApproachDef> list, int stage)
        {
            for (int id = LeashAirId; id <= LeashChaseId; id++)
                list[id] = Renumbered(list[id], next => next == HomeAsternId ? stage : next, stored => stored);
        }

        private ApproachDef StraightToShip()
        {
            var stage = CircleShip();
            stage.Orbit = false;
            stage.DesiredElevation = HomeHeight;
            return stage;
        }

        private ApproachDef ToShip
        {
            get
            {
                var stage = StraightToShip();
                stage.AccelMulti = TurnPull;
                stage.EndCondition1 = ReaquiredTarget; // has a target
                stage.End1Value = 0;
                stage.EndCondition2 = RelativeLifetime;
                stage.End2Value = 45;
                stage.EndCondition4 = DistanceFromPositionC;
                stage.End4Value = NearShip;
                PullUpBelow(ref stage, 60);
                return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end1: Forced), Go(HeightId, end4: Forced), Go(ToShipId + 1, 1)), 3, HitLeavingId);
            }
        }

        // One tick, to store a point 10 km ahead. Then level over the ship towards it.
        private ApproachDef MarkOver(int from, int next)
        {
            var stage = MarkAhead;
            stage.StoredStartId = from;
            return Branch(stage, Go(next, 1));
        }

        private ApproachDef OverShip
        {
            get
            {
                var stage = FlightStage();
                stage.PositionB = PositionA;
                stage.PositionC = Shooter;
                stage.TrajectoryRelativeToB = true;
                stage.LeadRotateElevatePositionB = true;
                stage.Forward = ForwardStoredStartPosition;
                stage.StoredStartId = OverMarkId;
                stage.LeadDistance = 1500;
                stage.Elevation = Surface;
                stage.ElevationRelativeToC = false; // above the ground ahead, also when it comes out of a dive
                stage.DesiredElevation = HomeHeight;
                stage.AccelMulti = TurnPull;
                stage.EndCondition1 = DistanceToPositionC;
                stage.End1Value = NearShip + 30;
                return WhenHit(Branch(stage, Go(LookId, 1)), 3, HitLeavingId);
            }
        }

        // A lap's circle comes right before its look.
        private static int LookStage(int lap)
        {
            return lap == 0 ? LookId : LookAgainId + lap * 2 - 1;
        }

        // One tick: is the target in the air? The stage's goal is moved from the plane by the target's height above ground
        // or water, so the distance to that goal is the height. In space it counts as in the air.
        private ApproachDef Height(int airStage, int groundStage)
        {
            var stage = AtTarget();
            stage.PositionB = PositionA;
            stage.Elevation = Surface;
            stage.TrajectoryRelativeToB = true;
            stage.StartEvent = StorePositionA; // for Astern
            stage.StoredStartType = Nothing;
            stage.EndCondition1 = EnemyTargetLoss;
            stage.End1Value = 0.01;
            stage.EndCondition2 = DistanceToEndTrajectory;
            stage.End2Value = AirHeight;
            stage.EndCondition3 = RelativeLifetime;
            stage.End3Value = 0;
            stage.AccelMulti = 0.1;
            HoldWings(ref stage);
            return Branch(stage, Go(BackId, end1: Forced), Go(airStage, end2: Forced), Go(groundStage, 1));
        }

        // One tick, right before the dive: stores the point 2.6 km beyond the target that the plane flies to after its pass. Stored any earlier it could
        // belong to another target, behind the plane by now, and pulling up towards that is a dive into the sea.
        private ApproachDef MarkBeyond
        {
            get
            {
                var stage = OneTick();
                stage.Forward = ForwardTargetDirection;
                stage.LeadDistance = Beyond;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = Nothing;
                return Branch(stage, Go(DiveInId, 1));
            }
        }

        // One tick: is there room for a run?
        private ApproachDef Decide
        {
            get
            {
                var stage = AtTarget();
                stage.EndCondition1 = EnemyTargetLoss;
                stage.End1Value = 0.01;
                stage.EndCondition2 = DistanceToTarget; // far enough for a run
                stage.End2Value = RunInEnd + 100;
                stage.EndCondition3 = RelativeLifetime;
                stage.End3Value = 0;
                stage.AccelMulti = 0.1;
                HoldWings(ref stage);
                return Branch(stage, Go(HeightId, end1: Forced), Go(AsternId, end2: Forced), Go(ExtendId, 1));
            }
        }

        // One tick: is the target behind, more than 130 degrees off the nose? Then the shortest way round is a loop up and over.
        // The goal is 1000 m ahead and from there 1000 m in the target's direction: the more it is behind, the closer. Seen from the plane,
        // that goal is also on the side to turn to, so it is stored.
        private ApproachDef Behind(FwdRelativeTo goal, int side, int across, int ahead)
        {
            var stage = OneTick();
            stage.PositionC = PositionA;
            stage.Forward = goal;
            stage.StoredEndId = LookId; // the ship
            stage.LeadDistance = 1000;
            stage.Up = UpStoredStartPosition;
            stage.StoredStartId = HeightId;
            stage.DesiredElevation = -1000;
            stage.StartEvent = StorePositionC;
            stage.StoredStartType = Nothing;
            stage.EndCondition1 = DistanceFromEndTrajectory;
            stage.End1Value = 845;
            stage.EndCondition3 = DistanceFromEndTrajectory;
            stage.End3Value = 260; // 165 degrees: too little to tell a side by
            return Branch(stage, Go(across, end3: Forced), Go(side, end1: Forced), Go(ahead, 1));
        }

        // One tick: is that side on this end of a level line? An angle of its own makes WeaponCore turn Up level, into a direction that
        // is always the same in the world; 0.5 is a right angle. Far off that way, the stored point is farther than the plane.
        private ApproachDef Side(double angle, int yes, int no, int stored)
        {
            var stage = OneTick();
            stage.PositionC = StoredStartPosition;
            stage.StoredStartId = stored;
            stage.DesiredElevation = 100000;
            stage.AngleOffset = angle;
            stage.EndCondition1 = DistanceToEndTrajectory;
            stage.End1Value = 100000;
            return Branch(stage, Go(yes, end1: Forced), Go(no, 1));
        }

        // One tick, for a target dead astern: either side will do, as long as it is across. With this angle WeaponCore also turns Forward,
        // into a line straight up, as long as the target's direction lies across the other of the two level lines.
        private ApproachDef Across(FwdRelativeTo goal, int swings)
        {
            var stage = OneTick();
            stage.PositionC = PositionA;
            stage.Forward = goal;
            stage.StoredEndId = LookId; // the ship
            stage.LeadDistance = 1000;
            stage.DesiredElevation = 1000;
            stage.AngleOffset = SwingAngle(0);
            stage.EndCondition1 = DistanceFromPositionC;
            stage.End1Value = 707;
            return Branch(stage, Go(SwingStage(0, swings), end1: Forced), Go(SwingStage(1, swings), 1));
        }

        // Looks at the target for one tick, without steering.
        private ApproachDef OneTick()
        {
            var stage = HoldWings(AtTarget());
            stage.LeadRotateElevatePositionC = true;
            stage.AccelMulti = 0.1;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 0;
            return stage;
        }

        private static int SwingStage(int direction, int swings)
        {
            return swings + direction * Swings.Length;
        }

        private static double SwingAngle(int direction)
        {
            return direction * 0.5 + 0.00001; // WeaponCore takes 0 for none
        }

        // Level turn to that side, so the target is no longer behind.
        private ApproachDef Swing(int direction, int leg, int swings, int next)
        {
            var stage = Fly(FlightStage(), Swings[leg]);
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.DesiredElevation = 10000;
            stage.AngleOffset = SwingAngle(direction);
            stage.Elevation = Nothing;
            PullUpBelow(ref stage, leg == 0 ? 40 : 55);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(leg < Swings.Length - 1 ? SwingStage(direction, swings) + leg + 1 : next, 1)), 3);
        }

        // Four seconds of turn, the short way round. It aims at a point 3.5 km off in the target's direction: with a goal closer than
        // about 2 km, WeaponCore's lead for a passing target is stronger than a gentle pull, and rolls the plane the wrong way first.
        private ApproachDef Turn(int leg)
        {
            var stage = Wandering(Toward(Fly(AtTarget(), Turns[leg]), 3500, 550));
            stage.EndCondition2 = EnemyTargetLoss;
            stage.End2Value = 60;
            PullUpBelow(ref stage, leg < 2 ? 40 : 70); // it starts low, right after take-off
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end2: Forced),
                Go(leg < Turns.Length - 1 ? TurnOnId + leg : RunInId, 1)), 3);
        }

        // Straight at the target, winning speed back.
        private ApproachDef RunIn(int leg)
        {
            // The last leg repeats, and looks for enemy planes each time: also a target that was low when it was found can be a plane, just taking off.
            var last = leg == RunIns.Length - 1;
            var stage = Toward(Fly(AtTarget(), RunIns[leg]), 800, RunInHeight + 10);
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = RunIns[leg].Ticks;
            stage.EndCondition1 = DistanceFromTarget;
            stage.End1Value = RunInEnd;
            PullUpBelow(ref stage, 90);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(MarkBeyondId, end1: Forced), Go(last ? LookAheadId : RunOnId + leg, 1)), 3);
        }

        // In the target's direction, for a point this far ahead of the plane and this high above the ground there. The ground curves
        // away: 200 m on 3.5 km, 10 m on 800 m.
        private static ApproachDef Toward(ApproachDef stage, double metres, double height)
        {
            stage.PositionC = PositionA;
            stage.Forward = ForwardTargetDirection;
            stage.LeadRotateElevatePositionC = true;
            stage.LeadDistance = metres;
            stage.Elevation = Surface;
            stage.DesiredElevation = height;
            return stage;
        }

        // Points the nose at the target before the guns open up, and gathers speed.
        private ApproachDef DiveIn(int step)
        {
            var stage = AtTarget();
            stage.AccelMulti = DivePull;
            stage.ModelUp = ModelRelativeToGravity; // pushes over with level wings; banking by its pull, it rolled onto its back and up again
            stage.SpeedCapMulti = Cap(DiveIns[step].Speed);
            stage.EndCondition1 = DistanceFromTarget;
            stage.End1Value = DiveIns[step].Until;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 600;
            stage.EndCondition3 = EnemyTargetLoss;
            stage.End3Value = 30;
            PullUpBelow(ref stage, DiveFloor);
            return WhenShotDown(Branch(stage, Go(PullOutId, end5: Forced), Go(step < DiveIns.Length - 1 ? DiveOnId + step : DiveId, end1: Forced),
                Go(PullOutId, 1)), 4);
        }

        // Holds the trigger all the way down.
        private ApproachDef Dive(int step)
        {
            var stage = AtTarget();
            stage.AccelMulti = DivePull;
            stage.ModelUp = ModelRelativeToGravity;
            stage.SpeedCapMulti = Cap(Dives[step].Speed);
            stage.NoTimedSpawns = false;
            stage.StartEvent = StorePositionA; // for the check after a new block is picked
            stage.StoredStartType = Nothing;
            stage.EndCondition1 = DistanceFromTarget;
            stage.End1Value = Dives[step].Until;
            stage.EndCondition3 = EnemyTargetLoss;
            stage.End3Value = 30;
            stage.EndCondition4 = SinceTimedSpawn;
            stage.End4Value = Stalled;
            PullUpBelow(ref stage, DiveFloor);
            return WhenShotDown(Branch(stage, Go(PullOutId, end5: Forced), Go(step < Dives.Length - 1 ? FireOnId + step : DiveEndId, end1: Forced),
                Go(DiveRetargetId, end4: Forced), Go(PullOutId, 1)), 2);
        }

        // One tick: when its target died on the way in, WeaponCore gave it another one, and that can be a plane high up. The pull-up would fly
        // on past that for 15 s.
        private ApproachDef DiveEnds
        {
            get { return Branch(Height(AirTurnId, PullOutId), Go(PullOutId, end1: Forced), Go(AirTurnId, end2: Forced), Go(PullOutId, 1)); }
        }

        private static ApproachDef Diving(ApproachDef stage)
        {
            stage.SpeedCapMulti = Cap(DiveSpeed); // keeps the speed it has
            stage.ModelUp = ModelRelativeToGravity;
            return stage;
        }

        // One tick: picks a new block, and the next tick aims at it.
        private ApproachDef Retarget(int next, bool firing = true)
        {
            var stage = AtTarget();
            stage.NoTimedSpawns = !firing;
            stage.StartEvent = ForceRetarget;
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = 0;
            if (!firing)
            {
                stage.AccelMulti = 0.1;
                HoldWings(ref stage);
            }
            return Branch(stage, Go(next, 1));
        }

        // The new block can be on another grid: goes on only when that is ahead and within 120 m of the flight path.
        private ApproachDef DiveCheck
        {
            get
            {
                var stage = AimStage(DiveId, GunRange - 5 - 300, 120, DiveId, PullOutId);
                stage.NoTimedSpawns = false;
                return stage;
            }
        }

        private ApproachDef PullOut(int step)
        {
            // Climbs for a point above the height of the target, not of the ground out there: with a valley behind the
            // target, that was below the plane, and it flew on into the target or a hill.
            var stage = BeyondTarget();
            stage.LeadRotateElevatePositionC = true;
            stage.DesiredElevation = 1300;
            stage.Elevation = Nothing;
            stage.AccelMulti = LevelOutPull;
            stage.SpeedCapMulti = Cap(PullOuts[step].Speed);
            stage.End1Value = PullOuts[step].Until;
            PullUpBelow(ref stage, 20);
            return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(step < PullOuts.Length - 1 ? PullOnId + step : AwayId, 1)), 3, HitLeavingId);
        }

        // On past the target, until there is room for the next run.
        private ApproachDef Away
        {
            get
            {
                var stage = RoomForRun(BeyondTarget());
                stage.DesiredElevation = 400;
                return WhenHit(stage, 3, HitLeavingId);
            }
        }

        // Found a target too close for a run: straight on until there is room. One tick first, to store a point 10 km ahead.
        private ApproachDef MarkAhead
        {
            get
            {
                var stage = OneTick();
                stage.PositionC = PositionA;
                stage.Up = UpStoredStartPosition; // back to where it was a moment ago
                stage.StoredStartId = HeightId;
                stage.DesiredElevation = -10000;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = Nothing;
                return Branch(stage, Go(ExtendOnId, 1));
            }
        }

        private ApproachDef Extend
        {
            get
            {
                var stage = Toward(RoomForRun(AtTarget()), 1500, 335);
                stage.Forward = ForwardStoredStartPosition;
                stage.StoredStartId = ExtendId;
                return WhenHit(stage, 3, HitLeavingId);
            }
        }

        private ApproachDef RoomForRun(ApproachDef stage)
        {
            stage = Wandering(stage);
            stage.AccelMulti = TurnPull;
            stage.SpeedCapMulti = Cap(114);
            stage.EndCondition1 = DistanceToTarget;
            stage.End1Value = TurnBack;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = LookAgainTicks; // then it looks for enemy planes, and goes on if there are none
            PullUpBelow(ref stage, 40);
            return Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, 1));
        }

        // On in the direction it flies, and up. Up points back at where the stage began.
        private ApproachDef ClimbAhead()
        {
            var stage = FlightStage();
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.Up = UpStoredStartPosition;
            stage.DesiredElevation = -5000;
            stage.Forward = ForwardRelativeToGravity;
            stage.LeadDistance = 2000;
            stage.Elevation = Nothing;
            return stage;
        }

        // Out of a dive that ends in the ground: hard, a moment at a time, until the nose is up. Then on as below.
        private ApproachDef SteepClimb
        {
            get
            {
                var stage = Fly(FlightStage(), SaveLeg);
                stage.PositionC = PositionA;
                stage.LeadRotateElevatePositionC = true;
                stage.DesiredElevation = 4000; // at 400 the lead on a closing enemy outweighs it, and the plane pulls down into the sea
                stage.StartEvent = StorePositionA;
                stage.StoredStartType = Nothing;
                return Climbing(stage, NoseUpId);
            }
        }

        // One tick: does it climb by 5 degrees or more? The goal is 1000 m up and 1000 m back along the flight path: the more it climbs, the closer.
        private ApproachDef NoseUp
        {
            get
            {
                var stage = FlightStage();
                stage.PositionC = PositionA;
                stage.LeadRotateElevatePositionC = true;
                stage.Forward = ForwardRelativeToGravity;
                stage.LeadDistance = 1000;
                stage.Up = UpStoredStartPosition;
                stage.StoredStartId = ClimbId;
                stage.DesiredElevation = 1000;
                stage.Elevation = Nothing;
                stage.AccelMulti = SavePull;
                stage.SpeedCapMulti = Cap(SaveLeg.Speed);
                stage.EndCondition1 = DistanceFromEndTrajectory;
                stage.End1Value = 1351;
                stage.EndCondition2 = RelativeLifetime;
                stage.End2Value = 0;
                return Branch(stage, Go(ClimbOnId, end1: Forced), Go(ClimbId, 1));
            }
        }

        // Too low, but not in a dive: climbs away straight ahead, and slower the longer it lasts.
        private ApproachDef ClimbOn(int leg)
        {
            var stage = Fly(ClimbAhead(), ClimbOns[leg]);
            stage.StoredStartId = ClimbOnId;
            if (leg == 0)
            {
                stage.StartEvent = StorePositionA;
                stage.StoredStartType = Nothing;
            }
            return Climbing(stage, leg < ClimbOns.Length - 1 ? ClimbOnId + leg + 1 : HeightId);
        }

        private ApproachDef Climbing(ApproachDef stage, int next)
        {
            stage.Elevation = Nothing;
            stage.PositionB = Surface;
            stage.EndCondition2 = DesiredElevation; // 180 m up, or more
            stage.End2Value = 590;
            stage.ElevationTolerance = 410;
            return WhenShotDown(Branch(stage, Go(HeightId, end2: Forced), Go(next, 1)), 3);
        }

        // 2.3 seconds of turn towards the target at its own height.
        private ApproachDef AirTurn(int leg)
        {
            var stage = Fly(AtTarget(), AirTurns[leg]);
            stage.Orbit = true;
            stage.OrbitRadius = 1500;
            stage.EndCondition2 = EnemyTargetLoss;
            stage.End2Value = 60;
            PullUpBelow(ref stage, AirHeight);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end2: Forced),
                Go(leg < AirTurns.Length - 1 ? AirTurnOnId + leg : ChaseId, 1)), 3);
        }

        // Catches up with a target far ahead, faster and with less pull.
        private ApproachDef Close(int leg)
        {
            var ease = Closes.Length - 1;
            var stage = Fly(ChaseStage(0), Closes[leg]);
            if (leg != ease)
            {
                stage.EndCondition2 = DistanceFromTarget;
                stage.End2Value = CloseEnough;
            }
            return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end3: Forced), Go(leg == ease ? MarkId : CloseId + ease, end2: Forced),
                Go(leg < ease - 1 ? CloseId + leg + 1 : LeashChaseId, 1)), 4, HitFightingId);
        }

        // Chase and aim check repeat until the target is in front of the guns. Then it holds the trigger, checking its aim
        // after each part of the burst, until the burst is over, the target slips away or it is close.
        private ApproachDef Chase
        {
            get
            {
                var stage = HoldWings(ChaseStage(0));
                stage.StartEvent = StorePositionA; // where it was a moment ago, for the check
                stage.StoredStartType = Nothing;
                return Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end3: Forced), Go(MarkId, end2: Forced), Go(ChaseOnId, 1), Rarely(LeashChaseId));
            }
        }

        // One tick: how far ahead is it?
        private ApproachDef Gap(int stages, bool firing)
        {
            var stage = HoldWings(ChaseStage(0));
            stage.NoTimedSpawns = !firing;
            if (firing)
            {
                stage.StartEvent = StorePositionA; // for the next check
                stage.StoredStartType = Nothing;
            }
            stage.EndCondition2 = DistanceFromTarget;
            stage.End2Value = Gaps[0].Until;
            stage.EndCondition3 = DistanceFromTarget;
            stage.End3Value = Gaps[1].Until;
            stage.EndCondition4 = DistanceFromTarget;
            stage.End4Value = Gaps[2].Until;
            // The first one that is met wins. WeaponCore multiplies the other weights: next to a plain one, 1000 times nothing never won.
            return Branch(stage, Go(ClimbId, end5: Forced), Go(stages, end2: Forced), Go(stages + 1, end3: Forced), Go(stages + 2, end4: Forced), Go(stages + 3, 1));
        }

        private ApproachDef Follow(int gap)
        {
            var stage = ChaseStage(4, LineUps[gap]); // checks its aim 9 times a second
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end3: Forced), Go(MarkId, end2: Forced), Go(AimCheckId, 1)), 4);
        }

        // One tick. Up is the line back along the flight path, so the distance to C is how far the nose points past the
        // target, and the goal, a way back from the target, is near the plane only when the target is ahead and in range. First with the nose on the target,
        // then ahead of it: a slow target needs the one, a target that crosses the other.
        private ApproachDef AimCheck
        {
            get
            {
                var stage = Chasing(AimStage(ChaseId, FireSpan, 14, BurstId, AimLeadId));
                stage.EndCondition5 = DistanceToTarget;
                stage.End5Value = FarBehind;
                return First(stage, Go(CloseId, end5: Forced));
            }
        }

        // The same while firing, and less strict, so a burst does not end when the target sits on the edge.
        private ApproachDef AimAgain
        {
            get
            {
                return WithGunsOn(Chasing(AimStage(BurstId, FireSpan + 20, 22, BurstId, LeadAgainId)));
            }
        }

        private ApproachDef AimLead(int from, double fromGoal, double offNose, int bad)
        {
            var stage = Chasing(AimStage(from, fromGoal, offNose, BurstId, bad));
            stage.LeadDistance = AimAhead;
            return stage;
        }

        private static ApproachDef WithGunsOn(ApproachDef stage)
        {
            stage.NoTimedSpawns = false;
            return stage;
        }

        // The plane does not pull while it checks its aim, and it banks by its pull. So the wings dipped with every check, and
        // shook 9 times a second. Two ticks this slow, the check and the one after it, hide that.
        private static ApproachDef HoldWings(ApproachDef stage)
        {
            HoldWings(ref stage);
            return stage;
        }

        private static void HoldWings(ref ApproachDef stage)
        {
            stage.ModelMaximumAngleToRotate = 30;
        }

        private static ApproachDef Chasing(ApproachDef stage)
        {
            stage = HoldWings(stage);
            stage.SpeedCapMulti = Cap(ChaseSpeed);
            stage.DesiredElevation = FireFrom;
            stage.Forward = ForwardTargetVelocity;
            stage.LeadDistance = 6;
            return stage;
        }

        private ApproachDef AimStage(int from, double fromGoal, double offNose, int good, int bad)
        {
            var stage = AtTarget();
            stage.Up = UpStoredStartPosition;
            stage.StoredStartId = from;
            stage.DesiredElevation = 300;
            stage.LeadRotateElevatePositionC = true;
            stage.AccelMulti = 0.1; // the goal is not the target: more thrust would nudge the nose each time
            stage.EndCondition1 = DistanceToEndTrajectory;
            stage.End1Value = fromGoal;
            stage.EndCondition2 = DistanceFromPositionC;
            stage.End2Value = offNose;
            stage.EndCondition3 = RelativeLifetime;
            stage.End3Value = 0;
            stage.EndCondition4 = EnemyTargetLoss;
            stage.End4Value = 0.01;
            return Branch(stage, Go(bad, end1: Forced), Go(bad, end4: Forced), Go(good, end2: Forced), Go(bad, 1));
        }

        private ApproachDef Burst(int gap)
        {
            var stage = ChaseStage(BurstTicks, Gaps[gap].Speed);
            stage.NoTimedSpawns = false;
            stage = WhenShotDown(stage, 3); // no check for a lost target: then no round leaves, and it looks for a new one
            stage.EndCondition4 = SinceTimedSpawn;
            stage.End4Value = Stalled;
            return Then(stage, Go(ClimbId, end5: Forced), Go(MarkId, end2: Forced), Go(BurstRetargetId, end4: Forced), GoRandom(AimAgainId), GoRandom(RestId));
        }

        // Off the trigger for a moment, still chasing.
        private ApproachDef Rest
        {
            get
            {
                var stage = ChaseStage(TriggerRest, Gaps[1].Speed);
                return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end3: Forced), Go(MarkId, end2: Forced), Go(LeashChaseId, 1)), 4, HitFightingId);
            }
        }

        // One tick: stores the point beyond the target to fly past to.
        private ApproachDef Mark
        {
            get
            {
                var stage = AtTarget();
                stage.Forward = ForwardTargetDirection;
                stage.LeadRotateElevatePositionC = true;
                stage.LeadDistance = 1500;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = Nothing;
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 0;
                return Branch(stage, Go(FlyPastId, 1));
            }
        }

        // Wins its speed back. The height above ground keeps two duelling planes from climbing away together.
        private ApproachDef FlyPast(int leg)
        {
            var stage = FlyPastStage(FlyPasts[leg]);
            if (leg == 0)
            {
                // Over the top first: the way to the point behind the target leads through it, and the plane rammed what it chased.
                stage.PositionC = AtTarget().PositionC;
                stage.LeadRotateElevatePositionC = true;
                stage.Elevation = Nothing;
                stage.DesiredElevation = ClearAbove;
            }
            if (leg < FlyPasts.Length - 1)
                return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(FlyOnId + leg, 1)), 3, HitLeavingId);
            return WhenHit(Branch(stage, Go(ClimbId, end5: Forced), Go(CloseId, 1)), 3, HitLeavingId);
        }

        private ApproachDef FlyPastStage(Leg leg)
        {
            var stage = Fly(FlightStage(), leg);
            stage.PositionC = StoredStartPosition;
            stage.StoredStartId = MarkId;
            stage.Elevation = Surface;
            stage.DesiredElevation = 250;
            PullUpBelow(ref stage, AirHeight);
            return stage;
        }

        // Under fire. One tick: shot down, or does it break away? With the nose on its target it presses on whatever hits it. Between bursts and
        // while it catches up, one hit in four turns it away.
        private ApproachDef Hit(int breaks, int stays)
        {
            var stage = HoldWings(AtTarget());
            stage.AccelMulti = 0.1;
            stage.EndCondition1 = HealthRemaining;
            stage.End1Value = WreckHealth;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 0;
            return Branch(stage, Go(FallId, end1: Forced), GoRandom(breaks), new WeightedIdListDef { ApproachId = stays, Weight = new Randomize { Start = 0.01f, End = 2 } });
        }

        // Out of a dogfight: turns its back on its target, climbing a little. The goal is 8 km off, and the ground curves away below it.
        private ApproachDef BreakTurn(int leg)
        {
            var stage = Fly(AtTarget(), Breaks[leg]);
            stage.Orbit = true;
            stage.OrbitRadius = 8000;
            PullUpBelow(ref stage, AirHeight);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(leg < Breaks.Length - 1 ? BreakTurnId + leg + 1 : HeightId, 1)), 3);
        }

        // Anywhere else: a level turn to a compass direction picked at random.
        private ApproachDef BreakAny(int leg)
        {
            var stage = Fly(FlightStage(), Breaks[leg]);
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.DesiredElevation = 10000; // along the up direction, which the angle lays flat
            stage.AngleOffset = 0.001; // an angle of its own switches the turning on
            if (leg == 0)
                stage.AngleVariance = new Randomize { Start = 0, End = 2 }; // the later legs keep it
            stage.Elevation = Nothing;
            PullUpBelow(ref stage, 90);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(leg < Breaks.Length - 1 ? BreakAnyId + leg + 1 : HeightId, 1)), 3);
        }

        // Shot down: falls like a stone, rolling onto its back and burning, until it hits something. It has to be gone before its time is
        // up, or the landing round would follow.
        private ApproachDef Fall(int sortie)
        {
            var stage = FlightStage();
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.DesiredElevation = -FarAhead;
            stage.Elevation = Nothing;
            stage.AccelMulti = 0.7; // 10.5 m/s2
            stage.SpeedCapMulti = Cap(160);
            stage.ModelMaximumAngleToRotate = 60;
            stage.SelfPhasing = false;
            stage.AlternateParticle = new ParticleDef
            {
                Name = "WitM_CarrierElevator_PlaneBurning",
                Offset = Vector(x: 0, y: 1.5, z: -1.3), // the engine
                Extras = new ParticleOptionDef { Scale = 1f, MaxDistance = 5000 },
            };
            stage.EndCondition1 = Lifetime;
            stage.End1Value = sortie - 2;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 1800;
            stage.EndEvent = EndProjectile;
            return stage;
        }

        // WeaponCore plays the smoke of the fall in place of the plane's lights.
        private static GraphicDef Crashing(GraphicDef graphics)
        {
            var bang = new ParticleDef
            {
                Name = "Explosion_Warhead_02",
                ApplyToShield = true,
                Extras = new ParticleOptionDef { Scale = 1f, MaxDistance = 5000, HitPlayChance = 1f },
            };
            graphics.Particles.Hit = bang;
            graphics.Particles.VoxelHit = bang;
            graphics.Particles.WaterHit = bang;
            return graphics;
        }

        // Test planes only: circles the ship for 3 seconds, then looks again.
        private ApproachDef IgnoreTarget
        {
            get
            {
                var stage = CircleShip();
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 180;
                PullUpBelow(ref stage, 40);
                return Branch(stage, Go(ClimbOnId, end5: Forced), Go(LookId, 1));
            }
        }

        // Each of these stages may be the last of the fight. A dive or a burst that has begun is finished first.
        private static void GoHomeAfter(List<ApproachDef> stages, int ticks)
        {
            var last = new List<int> { HeightId, RunInId, AwayId, ChaseId, IgnoreId };
            for (int lap = 0; lap < Patrols.Length; lap++)
                last.Add(LookStage(lap) - 1);
            foreach (var id in last)
            {
                var stage = stages[id];
                stage.EndCondition4 = Lifetime;
                stage.End4Value = ticks;
                var next = new List<WeightedIdListDef> { Go(id == HeightId ? HomeAsternId : HeightId, end4: Forced) };
                next.AddRange(stage.RestartList);
                stages[id] = Branch(stage, next.ToArray());
            }
        }

        // Back to the ship, until it is time for the last turn.
        private ApproachDef Home(int sortie)
        {
            var stage = StraightToShip();
            stage.EndCondition1 = Lifetime;
            stage.End1Value = sortie - TurnToHeading - SlowDownSteps * SlowDownTicks;
            PullUpBelow(ref stage, 80); // it can come straight out of a fight, and turn round through a dive
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(SlowDownId, 1)), 3);
        }

        // Down to the speed of the landing circuit, a little at a time. Straight on and level: it may have passed the ship already.
        private ApproachDef SlowDown(int sortie, int step)
        {
            var stage = Home(sortie);
            if (step == 0)
            {
                stage.AccelMulti = 0.1;
                stage.StartEvent = StorePositionA; // for the mark
                stage.StoredStartType = Nothing;
            }
            else
            {
                stage = Toward(stage, 1500, HomeHeight);
                stage.Forward = ForwardStoredStartPosition;
                stage.StoredStartId = HomeMarkId;
                stage.AccelMulti = TurnPull;
            }
            stage.SpeedCapMulti = Cap(LevelSpeed - (LevelSpeed - LineUpSpeed) * (step + 1) / SlowDownSteps);
            stage.End1Value = sortie - TurnToHeading - (SlowDownSteps - 1 - step) * SlowDownTicks;
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(step == 0 ? HomeMarkId : step < SlowDownSteps - 1 ? SlowDownId + step + 1 : BowAsternId, 1)), 3);
        }

        // One tick: does it fly almost straight towards the ship's stern? Then the turn to the bow would be a loop, down into the sea.
        private ApproachDef BowBehind
        {
            get
            {
                var stage = Behind(ForwardStoredEndLocalPosition, BowAsternId + 1, BowAsternId + 1, HomeHeadingId);
                stage.StoredEndId = JoinId; // far ahead of the bow
                stage.StoredStartId = SlowDownId; // straight on since then
                stage.End1Value = 433; // 155 degrees
                return stage;
            }
        }

        private ApproachDef BowAcross
        {
            get
            {
                var stage = Across(ForwardStoredEndLocalPosition, SwingId);
                stage.StoredEndId = JoinId;
                return Branch(stage, Go(BowAsternId + 2, end1: Forced), Go(BowAsternId + 3, 1));
            }
        }

        private ApproachDef BowSwing(int direction)
        {
            var stage = Swing(direction, Swings.Length - 1, SwingId, HomeHeadingId);
            stage.SpeedCapMulti = Cap(LineUpSpeed);
            return stage;
        }

        // Flies level in the direction of the ship's bow. The landing round knows nothing of what this one stored, but it gets
        // its direction, and so learns which way the deck runs.
        private ApproachDef HomeHeading(int sortie)
        {
            var stage = FlightStage();
            stage.Forward = ForwardStoredStartLocalPosition;
            stage.StoredStartId = JoinId;
            stage.PositionC = PositionA;
            stage.LeadRotateElevatePositionC = true;
            stage.LeadDistance = FarAhead;
            stage.Elevation = Nothing;
            stage.AccelMulti = 6;
            stage.SpeedCapMulti = Cap(LineUpSpeed);
            stage.EndCondition1 = Lifetime;
            stage.End1Value = sortie + 2 - HandOverTicks;
            return WhenShotDown(Branch(stage, Go(HandOverId, 1)), 3);
        }

        // The landing round takes over. WeaponCore also sends that round after a plane that is shot down, so the last
        // third of a second is flown slower than anything else in the air, and Effects.cs ends a landing round that starts faster.
        private ApproachDef HandOver
        {
            get
            {
                var stage = HomeHeading(0);
                stage.SpeedCapMulti = Cap(global::WitM_CarrierElevator.EnginePlane.HandOverSpeed);
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = HandOverTicks;
                stage.EndCondition3 = Ignore;
                stage.EndEvent = EndProjectile;
                return Branch(stage, Go(HandOverId, 1));
            }
        }

        private ApproachDef CircleShip(int lap = 0)
        {
            var stage = FlightStage();
            stage.DesiredElevation = Patrols[lap].Height;
            stage.Orbit = true;
            stage.OrbitRadius = Patrols[lap].Radius; // WeaponCore adds the ship's own radius
            stage.AccelMulti = 4; // with less, one in a hundred turned home into the water
            return stage;
        }

        private ApproachDef AtTarget()
        {
            var stage = FlightStage();
            stage.PositionB = Target;
            stage.PositionC = Target;
            stage.Elevation = Nothing;
            return stage;
        }

        // Flies at the target itself.
        private ApproachDef ChaseStage(int ticks, double speed = ChaseSpeed)
        {
            var stage = AtTarget();
            stage.Up = UpTargetVelocity;
            stage.LeadRotateElevatePositionC = true;
            stage.AccelMulti = HardPull;
            stage.SpeedCapMulti = Cap(speed);
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = ticks;
            stage.EndCondition2 = DistanceFromTarget;
            stage.End2Value = TooClose; // flies past
            stage.EndCondition3 = EnemyTargetLoss;
            stage.End3Value = 60;
            PullUpBelow(ref stage, AirHeight);
            return stage;
        }

        private ApproachDef BeyondTarget()
        {
            var stage = FlightStage();
            stage.PositionC = StoredStartPosition;
            stage.StoredStartId = MarkBeyondId;
            stage.Elevation = Surface;
            stage.EndCondition1 = DistanceFromPositionC;
            stage.End1Value = 150;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 1800;
            return stage;
        }

        // Only for a goal that is far away and measured above the ground: the offset goes up and down too.
        private static ApproachDef Wandering(ApproachDef stage)
        {
            stage.OffsetMinRadius = WanderFrom;
            stage.OffsetMaxRadius = WanderTo;
            stage.OffsetTime = WanderTicks;
            return stage;
        }

        // One leg of a turn or a climb: how hard it pulls, how fast it goes, and on condition 1 how long.
        private static ApproachDef Fly(ApproachDef stage, Leg leg)
        {
            stage.AccelMulti = leg.Pull;
            stage.SpeedCapMulti = Cap(leg.Speed);
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = leg.Ticks;
            return stage;
        }

        // Ends the stage when the plane is shot down. A plane on its way to a target on the ground presses on until then.
        private static ApproachDef WhenShotDown(ApproachDef stage, int condition)
        {
            return OnHealth(stage, condition, HealthRemaining, WreckHealth, FallId);
        }

        // Ends the stage at the first hit. The lightest one takes 0.15.
        private static ApproachDef WhenHit(ApproachDef stage, int condition, int next)
        {
            return OnHealth(stage, condition, RelativeHealthLost, 0.1, next);
        }

        private static ApproachDef OnHealth(ApproachDef stage, int number, Conditions condition, double health, int next)
        {
            switch (number)
            {
                case 2: stage.EndCondition2 = condition; stage.End2Value = health; return First(stage, Go(next, end2: Forced));
                case 3: stage.EndCondition3 = condition; stage.End3Value = health; return First(stage, Go(next, end3: Forced));
                default: stage.EndCondition4 = condition; stage.End4Value = health; return First(stage, Go(next, end4: Forced));
            }
        }

        // Puts a choice before the others.
        private static ApproachDef First(ApproachDef stage, WeightedIdListDef choice)
        {
            var list = new List<WeightedIdListDef> { choice };
            if (stage.RestartList != null)
                list.AddRange(stage.RestartList);
            return Branch(stage, list.ToArray());
        }

        private static ApproachDef Then(ApproachDef stage, params WeightedIdListDef[] next)
        {
            var list = new List<WeightedIdListDef>(stage.RestartList);
            list.AddRange(next);
            return Branch(stage, list.ToArray());
        }

        // Ends the stage on condition 5 when the plane is lower than this above the ground or water. Needs a planet.
        private static void PullUpBelow(ref ApproachDef stage, double metres)
        {
            stage.PositionB = Surface;
            stage.EndCondition5 = DesiredElevation;
            stage.End5Value = metres / 2;
            stage.ElevationTolerance = metres / 2;
        }

        private static ApproachDef Branch(ApproachDef stage, params WeightedIdListDef[] next)
        {
            stage.RestartCondition = ForceRestart;
            stage.RestartList = next;
            return stage;
        }

        private static WeightedIdListDef Go(int stage, float weight = 0, double end1 = 0, double end2 = 0, double end3 = 0, double end4 = 0, double end5 = 0)
        {
            return new WeightedIdListDef
            {
                ApproachId = stage,
                Weight = new Randomize { Start = weight, End = weight },
                End1WeightMod = end1,
                End2WeightMod = end2,
                End3WeightMod = end3,
                End4WeightMod = end4,
                End5WeightMod = end5,
            };
        }

        // One time in four, next to one GoRandom.
        private static WeightedIdListDef Sometimes(int stage)
        {
            return new WeightedIdListDef { ApproachId = stage, Weight = new Randomize { Start = 0.01f, End = 0.5f } };
        }

        // One time in 20, next to one with a weight of 1.
        private static WeightedIdListDef Rarely(int stage)
        {
            return new WeightedIdListDef { ApproachId = stage, Weight = new Randomize { Start = 0, End = 1.05f } };
        }

        private static WeightedIdListDef GoRandom(int stage)
        {
            return new WeightedIdListDef { ApproachId = stage, Weight = new Randomize { Start = 0.01f, End = 1 } };
        }
    }
}
