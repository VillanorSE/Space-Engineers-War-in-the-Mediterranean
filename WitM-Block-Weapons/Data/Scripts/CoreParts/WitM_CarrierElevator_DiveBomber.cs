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
        // The dive bomber: takes the ship or base the lift aims at, climbs to 800 m, dives on it at 65 degrees, drops its
        // one bomb 325 m away and pulls out. Its rear gunner (WitM_CarrierElevator_RearGun.cs) fires at what comes up behind it. Then it
        // flies straight home without the bomb and lands like the fighter.
        // The bomb is not guided: it flies on the way the plane was going. The numbers come from a simulation of WeaponCore's steering, and the
        // engine test in se-mod-production (tools/runbook/checks/carrier_elevator.py) checks the miss.
        const double BomberSpeed = 100, BomberDiveSpeed = 115; // Mike Dude's: WitM's bomber cores allow players 118
        const int BomberSortie = 9000; // ticks: bombs a target 8 km away in time. Then it goes home with its bomb, if it found nothing
        const double BombRunHeight = 800; // above the target
        const double PushOverAt = 490; // from the target, seen from above
        const double AimAbove = 29; // the nose points this far over the target: the bomb falls that much on its way down
        const double TakeAimAt = 616, DropAt = 331; // to the target. The bomb leaves 3 ticks later, 325 m away. How far it moves between the two says how far ahead to aim
        const double RoomForBombRun = 1400, TurnBackToBomb = 2000; // to the target
        const double DiveBomberPull = 6; // times 15 m/s2, to get the nose down
        const double BomberPatrolReach = 1500; // to the ship: closer than this it can go straight onto its circle
        const double SlowDownWithin = 1500; // to the ship, on the way home without the bomb
        const int LeashCheckTicks = 300; // so often on its way to the target it checks whether it is still near enough to its ship, see InReach
        const int LineUpTicks = 420; // the turn along the deck, and level there
        static readonly Leg[] BomberTurns = { For(35, 1.2, 98), For(25, 1.8, 96), For(90, 2.4, 94), For(95, 2.4, 92) };
        static readonly Leg[] BomberPullOuts = { For(30, 4, 113), For(30, 4, 109), For(30, 4, 105), For(90, 4, BomberSpeed) };

        // Its own stages follow the fighter's in the list. Those it does not need are left out at the end.
        static int IdleId => LastFighterId + 1;
        static int ReadyToBombId => IdleId + 1;
        static int OverheadId => IdleId + 2;
        static int StillThereId => IdleId + 3;
        static int MarkPastId => IdleId + 4;
        static int PushOverId => IdleId + 5;
        static int TakeAimId => IdleId + 6;
        static int LeadDiveId => IdleId + 7;
        static int DropId => IdleId + 8;
        static int BombedId => IdleId + 9; // pull-out without the bomb
        static int BreakOffId => BombedId + BomberPullOuts.Length; // and with it
        static int SearchId => BreakOffId + BomberPullOuts.Length; // one for each patrol height
        static int ExtendLevelId => SearchId + Patrols.Length;
        static int StillBelowId => ExtendLevelId + 1;
        static int WithoutBomb => StillBelowId + 1; // from here on, the way home once more: every stage has one model

        private AmmoDef DiveBomber(PlaneKind plane)
        {
            var bomber = Airborne(plane, BomberStages(plane));
            // The rear gunner and the bomb rack always go together, but the rack lets its bomb go only at the end of a dive.
            bomber.Fragment.TimedSpawns = new TimedSpawnDef
            {
                Enable = true, Interval = GunnerTicks - 1, MaxSpawns = 100000, GroupSize = GunnerBurst, GroupDelay = GunnerRest,
            };
            bomber.Pattern = FiredFromPlane(2, GunnerOf(plane), BombRackName);
            return bomber;
        }

        const string BombRackName = "V-156 Bomb Rack";

        // Rides along for 6 ticks and drops the bomb if the target is less than 380 m away, within 20 degrees of the nose, and so far below that
        // it takes a dive of 30 degrees or more to be pointed at it: that is only so in the Drop stage. There is one bomb because the plane pulls
        // out without its gunner, and so without a rack, until the target is well off the nose.
        private AmmoDef BombRack
        {
            get
            {
                var above = OneTick(); // is the plane in a ball of 200 m radius, 300 m above the target?
                above.LeadRotateElevatePositionC = false;
                above.LeadRotateElevatePositionB = true;
                above.Forward = ForwardRelativeToGravity;
                above.LeadDistance = 300;
                above.EndCondition1 = DistanceFromPositionB;
                above.End1Value = 200;
                above.EndCondition3 = EnemyTargetLoss;
                above.End3Value = 0.01;
                above = Branch(above, Go(2, end3: Forced), Go(1, end1: Forced), Go(2, 1));
                var rack = Rider(BombRackName, 6, DroppedBomb.AmmoRound, new[] { above, OpenFire, HoldFire });
                rack.Fragment.TimedSpawns = new TimedSpawnDef
                {
                    Enable = true, StartTime = 3, Interval = 1, MaxSpawns = 1, Proximity = 380, PointType = Direct, DirectAimCone = 20,
                };
                return rack;
            }
        }

        private AmmoDef DroppedBomb
        {
            get
            {
                var bomb = WitM_Bomb_1000_HE;
                bomb.AmmoMagazine = "Energy";
                bomb.AmmoRound = bomb.TerminalName = "V-156 Bomb";
                bomb.HardPointUsable = false;
                bomb.Fragment.AdvOffset = Vector(x: 0, y: 0.49, z: 0.5); // where it hangs on the model
                return bomb;
            }
        }

        private ApproachDef[] BomberStages(PlaneKind plane)
        {
            var list = FighterStages(plane.Sortie);
            for (int id = 0; id < list.Count; id++)
                list[id] = Slower(list[id]);

            // It keeps the target it got from the lift, and searches only when it has none. While any enemy round is near the ship, WeaponCore
            // finds nothing but planes in a search, gives up a ship for one, and never looks for ships again.
            var searches = new List<ApproachDef>();
            for (int lap = 0; lap < Patrols.Length; lap++)
            {
                list[LookStage(lap) - 1] = KeepsCircling(list[LookStage(lap) - 1]);
                var look = list[LookStage(lap)];
                searches.Add(look);
                look.StartEvent = DoNothing;
                look.EndCondition2 = ReaquiredTarget; // has a target
                look.End2Value = 0;
                list[LookStage(lap)] = Branch(look, Go(HeightId, end2: Forced), Go(SearchId + lap, 1));
            }
            list[ToShipId] = KeepsCircling(list[ToShipId]);
            var onTheWay = list[ToShipId + 1];
            onTheWay.StartEvent = DoNothing;
            list[ToShipId + 1] = onTheWay;
            list[HeightId] = Height(IdleId, LeashGroundId);
            list[LeashGroundId] = InReach(DecideId);
            list[LeashRunInId] = InReach(RunInId);
            list[LeashChaseId] = InReach(StillBelowId);

            // The way to the target.
            list[DecideId] = FarEnough(AsternId, ExtendId);
            for (int leg = 0; leg < BomberTurns.Length; leg++)
                list[leg == 0 ? TurnId : TurnOnId + leg - 1] = BomberTurn(leg);
            list[RunInId] = ClimbToBomb;
            list[ExtendOnId] = ExtendToBomb;
            GoHomeAfter(list, plane.Sortie - StopFighting);

            list.Add(Idle);
            list.Add(FarEnough(OverheadId, HeightId));
            list.Add(Overhead);
            list.Add(Height(IdleId, MarkPastId));
            list.Add(MarkPast);
            list.Add(PushOver);
            list.Add(TakeAim);
            list.Add(LeadDive);
            list.Add(Drop);
            for (int leg = 0; leg < BomberPullOuts.Length; leg++)
                list.Add(LevelOut(leg, BombedId, WithoutBomb + ClimbId, WithoutBomb + HeightId, WithoutBomb + FallId));
            for (int leg = 0; leg < BomberPullOuts.Length; leg++)
                list.Add(LevelOut(leg, BreakOffId, ClimbId, HeightId, FallId));
            list.AddRange(searches);
            list.Add(ExtendLevel);
            list.Add(Height(IdleId, OverheadId));
            for (int id = 0; id < list.Count; id++)
                list[id] = With(id >= DropId && id < BreakOffId ? plane.Empty : plane.Flying, list[id]);

            // The gunner is always at work, but for the last of the dive, the first second of the pull-out, and a wreck.
            for (int id = 0; id < list.Count; id++)
            {
                var stage = list[id];
                stage.NoTimedSpawns = id == FallId || id == TakeAimId || id == LeadDiveId || id == BombedId || id == BombedId + 1
                    || id == BreakOffId || id == BreakOffId + 1;
                list[id] = stage;
            }

            for (int id = 0; id < IdleId; id++)
                list.Add(With(plane.Empty, SecondCopy(list[id], WithoutBomb)));
            HomeAtOnce(list, WithoutBomb);
            WhenOutOfReach(list, WithoutBomb + HeightId); // home at once, and it gets rid of its bomb
            return OnlyReachable(list);
        }

        // A bomber without its bomb, or a fighter with nothing left to fight, does not wait for its time to be up: straight home, and each part
        // of the way there takes as long as it needs. These are the stages of the second copy, which begins at that number.
        private static void HomeAtOnce(List<ApproachDef> list, int copy)
        {
            list[copy + HeightId] = Branch(list[copy + HeightId], Go(copy + HomeAsternId, 1));
            var home = list[copy + HomeId];
            home.EndCondition2 = home.EndCondition1; // at the latest when its time is up
            home.End2Value = home.End1Value;
            home.EndCondition1 = DistanceFromPositionC;
            home.End1Value = SlowDownWithin;
            list[copy + HomeId] = home;
            for (int step = 0; step < SlowDownSteps; step++)
                list[copy + SlowDownId + step] = Lasting(list[copy + SlowDownId + step], SlowDownTicks);
            list[copy + HomeHeadingId] = Lasting(list[copy + HomeHeadingId], LineUpTicks);
        }

        private static ApproachDef Lasting(ApproachDef stage, int ticks)
        {
            stage.EndCondition1 = RelativeLifetime;
            stage.End1Value = ticks;
            return stage;
        }

        // The fighter's speeds, brought down to the bomber's. The speed it joins the landing circuit with stays as it is.
        private static ApproachDef Slower(ApproachDef stage)
        {
            var cap = stage.SpeedCapMulti;
            var landing = Cap(LineUpSpeed);
            if (cap > landing)
                stage.SpeedCapMulti = landing + (cap - landing) * (Cap(BomberSpeed) - landing) / (Cap(LevelSpeed) - landing);
            return stage;
        }

        // Without this it would break off its circle for every target it already knows of and cannot bomb.
        private static ApproachDef KeepsCircling(ApproachDef stage)
        {
            stage.EndCondition1 = Ignore;
            return stage;
        }

        // The same stage, going on to the second copies of the others. The ship's place and direction, stored at the start, stay where they are.
        // A level turn to the ship ends in a turn to the target: no longer.
        private static ApproachDef SecondCopy(ApproachDef stage, int copy)
        {
            return Renumbered(stage, id => (id == TurnOnId + 1 ? HeightId : id) + copy, id => id == JoinId || id == LookId ? id : id + copy);
        }

        private static ApproachDef Renumbered(ApproachDef stage, Func<int, int> next, Func<int, int> stored)
        {
            stage.StoredStartId = stored(stage.StoredStartId);
            stage.StoredEndId = stored(stage.StoredEndId);
            if (stage.RestartList != null)
            {
                var list = (WeightedIdListDef[])stage.RestartList.Clone();
                for (int i = 0; i < list.Length; i++)
                    list[i].ApproachId = next(list[i].ApproachId);
                stage.RestartList = list;
            }
            return stage;
        }

        // Leaves out the stages that nothing leads to.
        private static ApproachDef[] OnlyReachable(List<ApproachDef> all)
        {
            var place = new int[all.Count];
            var open = new Stack<int>();
            open.Push(0);
            place[0] = 1;
            while (open.Count > 0)
            {
                var next = all[open.Pop()].RestartList;
                for (int i = 0; next != null && i < next.Length; i++)
                {
                    if (place[next[i].ApproachId] > 0)
                        continue;
                    place[next[i].ApproachId] = 1;
                    open.Push(next[i].ApproachId);
                }
            }
            var kept = new List<ApproachDef>();
            for (int id = 0; id < place.Length; id++)
            {
                if (place[id] == 0)
                    continue;
                place[id] = kept.Count;
                kept.Add(all[id]);
            }
            for (int i = 0; i < kept.Count; i++)
                kept[i] = Renumbered(kept[i], id => place[id], id => place[id]);
            return kept.ToArray();
        }

        // One tick: back onto its circle, or to the ship first?
        private ApproachDef Idle
        {
            get
            {
                var stage = OneTick();
                stage.PositionC = Shooter;
                stage.EndCondition1 = DistanceFromPositionC;
                stage.End1Value = NearShip;
                stage.EndCondition3 = DistanceFromPositionC;
                stage.End3Value = BomberPatrolReach;
                return Branch(stage, Go(OverMarkId, end1: Forced), Go(PatrolId, end3: Forced), Go(BackAsternId, 1));
            }
        }

        // One tick: far enough from the target for a bomb run?
        private ApproachDef FarEnough(int yes, int no)
        {
            var stage = OneTick();
            stage.LeadRotateElevatePositionC = false;
            stage.EndCondition1 = EnemyTargetLoss;
            stage.End1Value = 0.01;
            stage.EndCondition3 = DistanceToTarget;
            stage.End3Value = RoomForBombRun;
            return Branch(stage, Go(HeightId, end1: Forced), Go(yes, end3: Forced), Go(no, 1));
        }

        // Four seconds of climbing turn towards the target.
        private ApproachDef BomberTurn(int leg)
        {
            var stage = Wandering(Toward(Fly(AtTarget(), BomberTurns[leg]), 3500, BombRunHeight + 200));
            stage.EndCondition2 = EnemyTargetLoss;
            stage.End2Value = 60;
            PullUpBelow(ref stage, 40);
            return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, end2: Forced),
                Go(leg < BomberTurns.Length - 1 ? TurnOnId + leg : RunInId, 1)), 3);
        }

        // Up to the height of the bomb run on the way to the target, at 14 to 24 degrees. When it gets there too high up or too close, it
        // flies on past it and comes back.
        private ApproachDef ClimbToBomb
        {
            get
            {
                var stage = Wandering(Toward(Fly(AtTarget(), For(0, 2, 95)), 3500, 2 * BombRunHeight));
                stage.EndCondition1 = DesiredElevation; // this high above the target, or higher
                stage.End1Value = 3 * BombRunHeight;
                stage.ElevationTolerance = 2 * BombRunHeight + 10;
                stage.EndCondition2 = DistanceFromTarget;
                stage.End2Value = 1000;
                stage.EndCondition5 = RelativeLifetime;
                stage.End5Value = LeashCheckTicks;
                return WhenShotDown(Branch(stage, Go(HeightId, end2: Forced), Go(ReadyToBombId, end1: Forced), Go(LeashRunInId, 1)), 3);
            }
        }

        // Too close or too low for a run: straight on, at 22 degrees up to 900 m above the target, then level until there is room. Both measure
        // from the target: held above the ground below, it sank into every valley, came back too low and never got to its run.
        private ApproachDef ExtendToBomb
        {
            get
            {
                var stage = StraightOn(600);
                stage.EndCondition1 = DesiredElevation;
                stage.End1Value = 3 * BombRunHeight;
                stage.ElevationTolerance = 3 * BombRunHeight - 900;
                stage.EndCondition2 = DistanceToTarget;
                stage.End2Value = 3500;
                stage.EndCondition4 = RelativeLifetime;
                stage.End4Value = 1800;
                return WhenShotDown(Branch(stage, Go(ExtendLevelId, end1: Forced), Go(HeightId, 1)), 3);
            }
        }

        private ApproachDef ExtendLevel
        {
            get
            {
                var stage = StraightOn(60); // the stored point is lower by now
                stage.EndCondition1 = RelativeLifetime;
                stage.End1Value = 1800;
                stage.EndCondition2 = DistanceToTarget;
                stage.End2Value = TurnBackToBomb;
                PullUpBelow(ref stage, 40);
                return WhenShotDown(Branch(stage, Go(ClimbId, end5: Forced), Go(HeightId, 1)), 3);
            }
        }

        // On towards the point stored ahead, gaining this many metres on every 1,500.
        private ApproachDef StraightOn(double climb)
        {
            var stage = Toward(AtTarget(), 1500, climb);
            stage.Forward = ForwardStoredStartPosition;
            stage.StoredStartId = ExtendId;
            stage.Elevation = Nothing;
            stage.AccelMulti = 2;
            stage.SpeedCapMulti = Cap(95);
            return stage;
        }

        // Straight at the point over the target.
        private ApproachDef Overhead
        {
            get
            {
                var stage = OverTarget(BombRunHeight);
                stage.AccelMulti = TurnPull;
                stage.SpeedCapMulti = Cap(BomberSpeed);
                stage.StartEvent = StorePositionA; // for MarkPast
                stage.StoredStartType = Nothing;
                stage.EndCondition1 = DistanceFromPositionC; // from the line straight up from the target
                stage.End1Value = PushOverAt;
                stage.EndCondition2 = EnemyTargetLoss;
                stage.End2Value = 60;
                stage.EndCondition4 = Lifetime;
                stage.End4Value = BomberSortie - StopFighting;
                stage.EndCondition5 = RelativeLifetime;
                stage.End5Value = LeashCheckTicks;
                return WhenShotDown(Branch(stage, Go(StillThereId, end1: Forced), Go(HeightId, end2: Forced), Go(HeightId, end4: Forced), Go(LeashChaseId, 1)), 3);
            }
        }

        // The goal is this far above the target, or below it.
        private ApproachDef OverTarget(double height)
        {
            const double Lead = 2.5; // WeaponCore leads a raised goal by 2.3 m at least: straight up here, and taken off the height
            var stage = AtTarget();
            stage.LeadRotateElevatePositionC = true;
            stage.Forward = ForwardRelativeToGravity;
            stage.LeadDistance = Lead;
            stage.DesiredElevation = height - Lead;
            return stage;
        }

        // One tick, to store where the pull-out goes: 3 km on, the way it came, and 500 m up.
        private ApproachDef MarkPast
        {
            get
            {
                var stage = OneTick();
                stage.PositionC = PositionA;
                stage.Up = UpStoredStartPosition; // back to where it began the run
                stage.StoredStartId = OverheadId;
                stage.DesiredElevation = -3150;
                stage.Forward = ForwardRelativeToGravity;
                stage.LeadDistance = 500;
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = Nothing;
                return Branch(stage, Go(PushOverId, 1));
            }
        }

        private ApproachDef Diving(ApproachDef stage, double until, int next)
        {
            stage.AccelMulti = DiveBomberPull;
            stage.SpeedCapMulti = Cap(BomberDiveSpeed);
            stage.ModelUp = ModelRelativeToGravity; // wings level all the way down
            stage.EndCondition1 = DistanceFromTarget;
            stage.End1Value = until;
            stage.EndCondition2 = RelativeLifetime;
            stage.End2Value = 400;
            stage.EndCondition3 = EnemyTargetLoss;
            stage.End3Value = 10;
            return WhenShotDown(Branch(stage, Go(next, end1: Forced), Go(BreakOffId, 1)), 4);
        }

        private ApproachDef PushOver
        {
            get
            {
                var stage = Diving(OverTarget(AimAbove), TakeAimAt, TakeAimId);
                PullUpBelow(ref stage, 200);
                return First(stage, Go(BreakOffId, end5: Forced));
            }
        }

        // One tick: stores the point as far below the target as the nose was pointing above it.
        private ApproachDef TakeAim
        {
            get
            {
                var stage = Diving(OverTarget(-AimAbove), 0, LeadDiveId);
                stage.AccelMulti = 0.1; // it does not steer there
                stage.StartEvent = StorePositionC;
                stage.StoredStartType = Nothing;
                stage.EndCondition2 = RelativeLifetime;
                stage.End2Value = 0;
                return Branch(stage, Go(LeadDiveId, 1));
            }
        }

        // The goal is as far beyond the target as the stored point is on this side of it. So it is above the target again, and ahead of a moving
        // one by as much as that has moved since: about what it moves while the bomb falls.
        private ApproachDef LeadDive => Diving(AheadOfTarget(), DropAt, DropId);

        private ApproachDef AheadOfTarget()
        {
            var stage = AtTarget();
            stage.PositionB = StoredStartPosition;
            stage.StoredStartId = TakeAimId;
            stage.Up = UpElevationDirection;
            stage.Elevation = Target;
            return stage;
        }

        // One tick. The bomb leaves at the start of it, at the speed and on the course of the plane.
        private ApproachDef Drop
        {
            get
            {
                var stage = Diving(AheadOfTarget(), 0, BombedId);
                stage.EndCondition2 = RelativeLifetime;
                stage.End2Value = 0;
                return Branch(stage, Go(BombedId, 1));
            }
        }

        // 6 g, and down to climbing speed. A bomb dropped as above lets it level out about 80 m up.
        private ApproachDef LevelOut(int leg, int first, int tooLow, int next, int shotDown)
        {
            var stage = Fly(FlightStage(), BomberPullOuts[leg]);
            stage.PositionC = StoredStartPosition;
            stage.StoredStartId = MarkPastId;
            stage.Elevation = Nothing;
            PullUpBelow(ref stage, 20);
            return OnHealth(Branch(stage, Go(tooLow, end5: Forced), Go(leg < BomberPullOuts.Length - 1 ? first + leg + 1 : next, 1)), 3, HealthRemaining, WreckHealth, shotDown);
        }
    }
}
