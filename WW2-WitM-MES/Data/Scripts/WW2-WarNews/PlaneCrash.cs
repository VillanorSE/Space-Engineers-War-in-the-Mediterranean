using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // NPC plane crash (owner 2026-12-19). Watches every NPC plane whose MES behavior lists WW2-Trigger-PlaneDown-Air. It is down when:
    //   - more than EngineLossShare of its engines, or of its propellers, no longer work (destroyed or damaged past the red line);
    //   - its pilot seat is lost (the main cockpit, else every seat named Pilot that is not a co-pilot's, else its only seat);
    //   - AirframeLossShare of it is shot away. Every block counts the same, a wing panel as much as an engine: a destroyed or
    //     shot-off block counts whole, a damaged one by the share of integrity it lost. Grid integrity is no use for this: on our
    //     planes frame and wing blocks are 65-85% of the blocks but 16-33% of the integrity, so the whole airframe can go first;
    //   - its Remote Control stops working (MES scores that through its Compromised triggers, so no command is sent).
    // A downed plane gets the MES command WW2_Plane_Down (Triggers-Crash-Air.sbc: scores the kill once, ends the behavior), then
    // its propellers, engines, gyros and guns go off and it is spun nose-down until it hits the ground or the sea (speed nearly
    // gone, a sharp slowdown, or its centre at sea level). Then it is left alone for good, also after a reload.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class PlaneCrash : MySessionComponentBase
    {
        // ---- settings ----
        public const double EngineLossShare = 0.5;      // down when MORE than this share of engines (or of propellers) is lost
        public const double AirframeLossShare = 0.20;   // down at this share of blocks lost
        private const float SpinRoll = 1.5f;            // rad/s about the nose, either way
        private const float SpinPitch = 0.35f;          // rad/s nose down
        private const double StoppedSpeed = 3;          // m/s: on the ground or in the water
        private const double HitSlowdown = 20;          // m/s lost in one fall check (1/6 s), and at least half the speed
        private const double SeaRadius = 1.02862;       // times the planet's minimum radius (WW2-WitM-Planet WaterConfig.xml)

        private const string TriggerTag = "[Triggers:WW2-Trigger-PlaneDown-Air]";
        private const string CommandProfile = "WW2-Command-PlaneDown";
        private const string PrefabPrefix = "NPC-WW2-";
        private const string DownedVariable = "WW2-PlaneCrash-Downed";
        private const int ScanTicks = 300;
        private const int CheckTicks = 60;
        private const int FallTicks = 10;
        private const int SettleTicks = 600;
        private const int ImpactGraceTicks = 120;
        private const int MaxFallTicks = 7200;
        private const int MaxSends = 3;
        private const int ResendTicks = 600;

        private class Plane
        {
            public IMyCubeGrid Grid;
            public IMyRemoteControl Rc;
            public int FirstSeen;
            public bool Ready;
            public int Blocks, Engines, Props;
            public readonly List<IMySlimBlock> Seats = new List<IMySlimBlock>();
            public bool Down;
            public int DownTick, LastSend, Sends;
            public bool Command;
            public float RollSign;
            public double LastSpeed;
        }

        private static PlaneCrash instance;
        private readonly Dictionary<long, Plane> planes = new Dictionary<long, Plane>();
        private readonly HashSet<long> skip = new HashSet<long>();
        private readonly HashSet<long> downed = new HashSet<long>();
        private readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();
        private readonly List<IMySlimBlock> blocks = new List<IMySlimBlock>();
        private readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        private readonly List<long> drop = new List<long>();
        private readonly List<string> commandIds = new List<string> { CommandProfile };
        private bool isServer;
        private int tick;

        // Server: this NPC plane was downed (Recon and others may ask).
        public static bool IsDown(long gridId)
        {
            return instance != null && instance.downed.Contains(gridId);
        }

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            string text;
            if (MyAPIGateway.Utilities.GetVariable(DownedVariable, out text) && !string.IsNullOrEmpty(text))
                foreach (var part in text.Split(','))
                {
                    long id;
                    if (long.TryParse(part, out id))
                        downed.Add(id);
                }
        }

        public override void SaveData()
        {
            if (!isServer)
                return;
            drop.Clear();
            foreach (var id in downed)
                if (!MyAPIGateway.Entities.EntityExists(id))
                    drop.Add(id);
            foreach (var id in drop)
                downed.Remove(id);
            MyAPIGateway.Utilities.SetVariable(DownedVariable, string.Join(",", downed));
        }

        protected override void UnloadData()
        {
            planes.Clear();
            instance = null;
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer)
                return;
            try
            {
                tick++;
                if (tick % ScanTicks == 0)
                    Scan();
                drop.Clear();
                foreach (var kv in planes)
                {
                    var p = kv.Value;
                    if (p.Grid == null || p.Grid.MarkedForClose || p.Grid.Closed || p.Grid.Physics == null)
                        drop.Add(kv.Key);
                    else if (p.Down)
                    {
                        if (tick % FallTicks == 0 && Fall(p))
                            drop.Add(kv.Key);
                    }
                    else if ((tick + (int)(kv.Key & 63)) % CheckTicks == 0)
                        Check(p);
                }
                foreach (var id in drop)
                    planes.Remove(id);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("plane crash: " + e);
            }
        }

        // ---------------- finding planes ----------------

        private void Scan()
        {
            entities.Clear();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            foreach (var e in entities)
            {
                var grid = (IMyCubeGrid)e;
                long id = grid.EntityId;
                if (planes.ContainsKey(id) || skip.Contains(id) || downed.Contains(id) || grid.IsStatic || grid.Physics == null || grid.MarkedForClose)
                    continue;
                var prefab = SupplySites.PrefabOf(grid);
                if (prefab == null || !prefab.StartsWith(PrefabPrefix, StringComparison.Ordinal))
                {
                    skip.Add(id);
                    continue;
                }
                IMyRemoteControl rc = null;
                blocks.Clear();
                grid.GetBlocks(blocks, b => b.FatBlock is IMyRemoteControl);
                if (blocks.Count > 0)
                    rc = (IMyRemoteControl)blocks[0].FatBlock;
                blocks.Clear();
                if (rc == null)
                {
                    skip.Add(id);
                    continue;
                }
                var data = rc.CustomData ?? "";
                if (data.Contains(TriggerTag))
                    planes[id] = new Plane { Grid = grid, Rc = rc, FirstSeen = tick };
                else if (data.Contains("[RivalAI Behavior]"))
                    skip.Add(id);
                // An empty Remote Control: MES has not set the behavior up yet, look again next scan.
            }
            entities.Clear();
        }

        // ---------------- flying ----------------

        private void Check(Plane p)
        {
            if (tick - p.FirstSeen < SettleTicks || !IsNpc(p.Grid))
                return;
            bool rcWorks = p.Rc != null && !p.Rc.Closed && p.Rc.IsWorking;
            if (!p.Ready)
            {
                if (!rcWorks)
                    return;
                Setup(p);
                return;
            }

            int engines = 0, props = 0;
            double left = 0;
            Blocks(p.Grid);
            foreach (var b in blocks)
            {
                left += b.MaxIntegrity > 0 ? Math.Max(0, Math.Min(1, b.Integrity / b.MaxIntegrity)) : 1;
                var fat = b.FatBlock;
                if (fat == null || !fat.IsFunctional)
                    continue;
                if (fat is IMyThrust)
                    props++;
                else if (fat.BlockDefinition.TypeIdString == "MyObjectBuilder_HydrogenEngine")
                    engines++;
            }
            blocks.Clear();

            string why = null;
            double lost = 1 - left / p.Blocks;
            if (!rcWorks)
                why = "remote control lost";
            else if (p.Engines > 0 && p.Engines - engines > p.Engines * EngineLossShare)
                why = "engines " + engines + " of " + p.Engines;
            else if (p.Props > 0 && p.Props - props > p.Props * EngineLossShare)
                why = "propellers " + props + " of " + p.Props;
            else if (p.Seats.Count > 0 && p.Seats.TrueForAll(s => SeatLost(p, s)))
                why = "pilot seat lost";
            else if (lost >= AirframeLossShare)
                why = "airframe " + Math.Round(lost * 100) + "% shot away, " + Math.Round(lost * p.Blocks) + " of " + p.Blocks + " blocks";
            if (why == null)
                return;

            p.Down = true;
            p.DownTick = tick;
            p.Command = rcWorks;
            p.RollSign = SpinSign(p.Grid.EntityId);
            p.LastSpeed = p.Grid.Physics.LinearVelocity.Length();
            downed.Add(p.Grid.EntityId);
            WarNewsSession.Log("plane down: " + (SupplySites.PrefabOf(p.Grid) ?? p.Grid.CustomName) + " (" + why + ")");
            if (p.Command)
                Send(p);
            SupplyHooks.MarkLost(p.Grid);
            ShutDown(p.Grid);
            DownedBeacon.RemoveNpcBeacons(p.Grid);
        }

        private void Setup(Plane p)
        {
            p.Ready = true;
            Blocks(p.Grid);
            p.Blocks = Math.Max(1, blocks.Count);
            IMyCockpit main = null, only = null;
            int cockpits = 0;
            foreach (var b in blocks)
            {
                var fat = b.FatBlock;
                if (fat == null || !fat.IsFunctional)
                    continue;
                if (fat is IMyThrust)
                    p.Props++;
                else if (fat.BlockDefinition.TypeIdString == "MyObjectBuilder_HydrogenEngine")
                    p.Engines++;
                else if (fat is IMyCockpit)
                {
                    var c = (IMyCockpit)fat;
                    cockpits++;
                    only = c;
                    if (c.IsMainCockpit)
                        main = c;
                    else if (IsPilotSeat(c.CustomName))
                        p.Seats.Add(b);
                }
            }
            blocks.Clear();
            if (main != null)
            {
                p.Seats.Clear();
                p.Seats.Add(main.SlimBlock);
            }
            else if (p.Seats.Count == 0 && cockpits == 1)
                p.Seats.Add(only.SlimBlock);
        }

        private static bool IsPilotSeat(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            var n = name.ToLowerInvariant();
            return n.Contains("pilot") && !n.Contains("co-pilot") && !n.Contains("copilot");
        }

        private bool SeatLost(Plane p, IMySlimBlock seat)
        {
            if (seat.IsDestroyed || seat.FatBlock == null || seat.FatBlock.Closed || !seat.FatBlock.IsFunctional)
                return true;
            return seat.CubeGrid != p.Grid && !group.Contains(seat.CubeGrid);
        }

        // Fills blocks with the plane's grid and everything mechanically attached to it (group keeps the grids).
        private void Blocks(IMyCubeGrid grid)
        {
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(grid))
                group.Add(grid);
            blocks.Clear();
            foreach (var g in group)
                g.GetBlocks(blocks);
        }

        private static bool IsNpc(IMyCubeGrid grid)
        {
            return grid.BigOwners.Count > 0 && MyAPIGateway.Players.TryGetSteamId(grid.BigOwners[0]) == 0;
        }

        // Half the planes spin each way.
        private static float SpinSign(long seed)
        {
            return (seed & 1) == 0 ? 1f : -1f;
        }

        // ---------------- going down ----------------

        private void Send(Plane p)
        {
            p.Sends++;
            p.LastSend = tick;
            var news = WarNewsSession.Instance;
            var mes = news != null ? news.Mes : null;
            if (mes == null || !mes.Ready || p.Rc == null || p.Rc.Closed)
                return;
            mes.SendBehaviorCommand(commandIds, p.Rc.GetPosition(), "", -1, p.Rc.OwnerId);
        }

        // Propellers, engines, gyros and guns off, on the plane and its subgrids.
        private void ShutDown(IMyCubeGrid grid)
        {
            Blocks(grid);
            foreach (var b in blocks)
            {
                var f = b.FatBlock as IMyFunctionalBlock;
                if (f == null)
                    continue;
                if (f is IMyThrust || f is IMyGyro || f is IMyUserControllableGun || f is IMyConveyorSorter
                    || f.BlockDefinition.TypeIdString == "MyObjectBuilder_HydrogenEngine")
                    f.Enabled = false;
            }
            blocks.Clear();
        }

        // Keeps the spin going; true once it has hit the ground or the sea.
        private bool Fall(Plane p)
        {
            var physics = p.Grid.Physics;
            int falling = tick - p.DownTick;
            if (p.Command && p.Sends < MaxSends && tick - p.LastSend >= ResendTicks)
                Send(p);

            double speed = physics.LinearVelocity.Length();
            bool hit = falling >= ImpactGraceTicks && (speed < StoppedSpeed || (p.LastSpeed - speed >= HitSlowdown && speed < p.LastSpeed * 0.5));
            p.LastSpeed = speed;
            var centre = p.Grid.WorldAABB.Center;
            var planet = MyGamePruningStructure.GetClosestPlanet(centre);
            if (planet != null && Vector3D.Distance(centre, planet.PositionComp.WorldAABB.Center) <= planet.MinimumRadius * SeaRadius)
                hit = true;
            if (hit || falling >= MaxFallTicks)
            {
                WarNewsSession.Log("plane down: " + (SupplySites.PrefabOf(p.Grid) ?? p.Grid.CustomName) + (hit ? " hit the ground or sea" : " stopped falling") + " after " + falling / 60 + " s");
                return true;
            }

            var m = p.Rc != null && !p.Rc.Closed ? p.Rc.WorldMatrix : p.Grid.WorldMatrix;
            var target = (Vector3)(m.Forward * (SpinRoll * p.RollSign) - m.Right * SpinPitch);
            physics.AngularVelocity = Vector3.Lerp(physics.AngularVelocity, target, 0.5f);
            return false;
        }
    }
}
