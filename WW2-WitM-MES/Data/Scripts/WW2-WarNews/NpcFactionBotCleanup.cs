using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace WW2WitM.Supply
{
    // Fixes Problem 2 root cause without patching MES:
    // SE adds Keen combat bots (Triggers-BotProfile.sbc, Behaviors-Recon.sbc) to NPC factions (GRAY/GREEN)
    // with SteamId = Sync.MyId and without calling MarkIdentityAsNPC. When a bot dies (MyAgentBot.cs:441)
    // or despawns >400 m from players (MyEnvironmentBotSpawningSystem.cs:102-103), SE removes it from online
    // players immediately but leaves its identity in faction.Members for up to 120 s before
    // MyAIComponent.CleanUnusedIdentities() kicks it. If an MES grid initializes during that window,
    // MES OwnerSystem.CheckIfNpcOwned calls FactionHelper.IsIdentityNPC (player == null && steamId != 0),
    // mistakes the dead server bot for an offline human, and permanently sets Owner.NpcOwned = false.
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation | MyUpdateOrder.AfterSimulation, 1001)]
    public class NpcFactionBotCleanup : MySessionComponentBase
    {
        private const int PeriodicTicks = 60;
        private const int GridWatchTicks = 30;
        private const int BotRemoveWatchTicks = 5;

        private bool isServer;
        private int tick;
        private int watchTicks;
        private static readonly List<long> toKick = new List<long>();

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.IsServer;
            if (!isServer)
                return;
            MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            MyAPIGateway.Entities.OnEntityRemove += OnEntityRemove;
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            SweepStaleBots();
        }

        protected override void UnloadData()
        {
            if (!isServer)
                return;
            MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
            MyAPIGateway.Entities.OnEntityRemove -= OnEntityRemove;
            toKick.Clear();
        }

        public override void UpdateBeforeSimulation()
        {
            if (!isServer || watchTicks <= 0)
                return;
            try
            {
                SweepStaleBots();
            }
            catch (Exception e)
            {
                SupplySession.Log("bot cleanup (before sim): " + e);
            }
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer)
                return;
            try
            {
                tick++;
                if (watchTicks > 0)
                {
                    watchTicks--;
                    SweepStaleBots();
                }
                else if (tick % PeriodicTicks == 0)
                {
                    SweepStaleBots();
                }
            }
            catch (Exception e)
            {
                SupplySession.Log("bot cleanup: " + e);
            }
        }

        private void OnEntityAdd(IMyEntity entity)
        {
            if (!(entity is IMyCubeGrid))
                return;
            try
            {
                SweepStaleBots();
                if (watchTicks < GridWatchTicks)
                    watchTicks = GridWatchTicks;
            }
            catch (Exception e)
            {
                SupplySession.Log("bot cleanup (entity add): " + e);
            }
        }

        private void OnEntityRemove(IMyEntity entity)
        {
            if (!(entity is IMyCharacter))
                return;
            if (watchTicks < BotRemoveWatchTicks)
                watchTicks = BotRemoveWatchTicks;
        }

        // True when memberId is an offline server-owned bot identity sitting in a closed NPC faction.
        // Never matches player factions (AcceptHumans), faction founders, living/online players or bots,
        // normal NPC identities (steamId == 0), or unrelated human Steam accounts.
        public static bool IsStaleServerBot(IMyFaction faction, long memberId, ulong serverId, bool isDedicated)
        {
            if (faction == null || faction.AcceptHumans)
                return false;
            if (memberId == 0 || memberId == faction.FounderId)
                return false;
            if (MyAPIGateway.Players.TryGetIdentityId(memberId) != null)
                return false;
            ulong steamId = MyAPIGateway.Players.TryGetSteamId(memberId);
            if (steamId == 0)
                return false;
            return IsServerBotSteamId(steamId, serverId, isDedicated);
        }

        public static bool IsServerBotSteamId(ulong steamId, ulong serverId, bool isDedicated)
        {
            ulong acctType = (steamId >> 52) & 0xFUL;
            if (acctType == 3UL || acctType == 4UL)
                return true;
            if (steamId == serverId)
                return true;
            return false;
        }

        public static int SweepStaleBots()
        {
            if (MyAPIGateway.Session == null || MyAPIGateway.Session.Factions == null || MyAPIGateway.Players == null)
                return 0;

            ulong serverId = MyAPIGateway.Multiplayer != null ? MyAPIGateway.Multiplayer.ServerId : 0UL;
            bool isDedicated = MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated;
            int totalKicked = 0;

            var factions = MyAPIGateway.Session.Factions.Factions;
            foreach (var faction in factions.Values)
            {
                if (faction == null || faction.AcceptHumans)
                    continue;

                toKick.Clear();
                foreach (var member in faction.Members)
                {
                    if (IsStaleServerBot(faction, member.Key, serverId, isDedicated))
                        toKick.Add(member.Key);
                }

                if (toKick.Count == 0)
                    continue;

                for (int i = 0; i < toKick.Count; i++)
                    MyAPIGateway.Session.Factions.KickMember(faction.FactionId, toKick[i]);

                totalKicked += toKick.Count;
                SupplySession.Log("removed " + toKick.Count + " stale bot identity(s) from NPC faction " + faction.Tag);
                toKick.Clear();
            }

            return totalKicked;
        }
    }
}
