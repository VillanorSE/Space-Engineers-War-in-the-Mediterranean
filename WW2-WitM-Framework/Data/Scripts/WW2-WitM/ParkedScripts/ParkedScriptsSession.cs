using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace WW2WitM.ParkedScripts
{
    // The vehicles standing in hangars, garages, factories and depot bays have their programmable blocks switched off by MES right
    // after they are placed (WW2-Trigger-PlacedPbsOff). This switches them back on the first time a player takes the driver's or
    // pilot's seat (owner 2026-12-29). Server only; nothing runs until somebody sits down.
    //   - MES writes a placed vehicle's behavior into its Remote Control, so that text shows our switch-off was used. Bought and
    //     respawned vehicles, player builds, NPC vehicles and vehicles placed before the switch-off existed do not have it.
    //   - Once only: the Remote Control is marked, so what a player switches off later stays off.
    //   - Only this vehicle (rotors, hinges, wheels), never what is docked to it.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class ParkedScriptsSession : MySessionComponentBase
    {
        const string PlacedTag = "[Triggers:WW2-Trigger-PlacedPbsOff]";
        const string LogPrefix = "WW2-WitM parked scripts: ";
        static readonly Guid DoneKey = new Guid("5B0C7C0E-3C0B-4C7B-9B0A-6D1E1B7A2F41");   // EntityComponents_ParkedScripts.sbc

        // The names in WW2-Action-PlacedPbsOff (Triggers-PlacedPbsOff.sbc). Keep both lists the same.
        static readonly HashSet<string> Names = new HashSet<string>
        {
            "PB - Aux", "PB - Dashboard", "PB - Drive Assist", "PB - Driving Assist", "PB - Flight Assist", "PB - Landing Gear",
            "PB - MART", "PB - MART Hull", "PB - Plane Assist", "PB - Skid Steering", "PB - Suspension Assist", "PB - Tank Drive",
            "PB - Tank Steering",
        };

        // The trucks are built with their turret script off, so on them it was not our switch-off.
        const string TurretName = "PB - MART";
        static readonly string[] TruckNames = { "PB - Driving Assist", "PB - Suspension Assist" };

        static readonly string[] OtherSeats = { "Passenger", "Gun", "Tail", "Rear" };

        bool registered;

        public override void BeforeStart()
        {
            if (!MyAPIGateway.Session.IsServer)
                return;
            MyVisualScriptLogicProvider.PlayerEnteredCockpit += PlayerEnteredCockpit;
            registered = true;
        }

        protected override void UnloadData()
        {
            if (registered)
                MyVisualScriptLogicProvider.PlayerEnteredCockpit -= PlayerEnteredCockpit;
        }

        void PlayerEnteredCockpit(string entityName, long playerId, string gridName)
        {
            try
            {
                // The event gives the seat's name, or its id when it has none.
                IMyEntity entity;
                long id;
                if (!MyAPIGateway.Entities.TryGetEntityByName(entityName, out entity)
                    && !(long.TryParse(entityName, out id) && MyAPIGateway.Entities.TryGetEntityById(id, out entity)))
                    return;
                var seat = entity as IMyCockpit;
                if (seat != null && MyAPIGateway.Players.TryGetSteamId(playerId) != 0)
                    SatDown(seat);
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole(LogPrefix + "error: " + e);
            }
        }

        // Public for tests.
        public static void SatDown(IMyCockpit seat)
        {
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(seat.CubeGrid, GridLinkTypeEnum.Mechanical, grids);
            if (!grids.Contains(seat.CubeGrid))
                grids.Add(seat.CubeGrid);

            IMyRemoteControl placed = null;
            bool otherMain = false;
            var off = new List<IMyProgrammableBlock>();
            var names = new HashSet<string>();
            foreach (var grid in grids)
                foreach (var block in ((MyCubeGrid)grid).GetFatBlocks())
                {
                    var remote = block as IMyRemoteControl;
                    if (remote != null && remote.CustomData.Contains(PlacedTag))
                        placed = remote;
                    var other = block as IMyCockpit;
                    if (other != null && other != seat && other.IsMainCockpit)
                        otherMain = true;
                    var pb = block as IMyProgrammableBlock;
                    if (pb == null || !Names.Contains(pb.CustomName))
                        continue;
                    names.Add(pb.CustomName);
                    if (!pb.Enabled)
                        off.Add(pb);
                }
            if (placed == null || !IsDriverSeat(seat, otherMain))
                return;
            if (placed.Storage == null)
                placed.Storage = new MyModStorageComponent();
            else if (placed.Storage.ContainsKey(DoneKey))
                return;
            placed.Storage[DoneKey] = "1";

            bool truck = false;
            foreach (var name in TruckNames)
                truck |= names.Contains(name);
            int count = 0;
            foreach (var pb in off)
                if (!truck || pb.CustomName != TurretName)
                {
                    pb.Enabled = true;
                    count++;
                }
            MyLog.Default.WriteLineAndConsole(LogPrefix + seat.CubeGrid.DisplayName + ": " + count + " programmable block(s) switched on");
        }

        // Every tank and plane seat of the block mods can steer, so the vehicle's main cockpit decides, or without one the seat's name.
        static bool IsDriverSeat(IMyCockpit seat, bool otherMain)
        {
            if (!seat.CanControlShip || seat.IsMainCockpit)
                return seat.CanControlShip;
            if (otherMain)
                return false;
            foreach (var word in OtherSeats)
                if (seat.CustomName.Contains(word))
                    return false;
            return true;
        }
    }
}
