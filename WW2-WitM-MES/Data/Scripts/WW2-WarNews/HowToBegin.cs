using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace WW2WitM.WarNewsSystem
{
    // Opens the Start Here tab of the Framework's menu (WarMenu/TextPanel.cs there) by itself, once, for a player who has no side
    // yet; the map key brings it back.
    // The server decides (it knows the sides) and keeps who has seen it in the world, by Steam ID.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class HowToBegin : MySessionComponentBase
    {
        public const int Tab = 4;
        private const ushort NetChannel = 47255;
        private const string SeenVariable = "WW2-HowToBegin-Seen";
        // Client to server: Ask, Seen. Server to client: Show, Skip.
        private const byte Ask = 1, Seen = 2, Show = 3, Skip = 4;
        private const int CheckTicks = 30;
        private const int SteadyChecks = 6;     // 3 seconds in the character with nothing else open
        private const double AskAgainSeconds = 15;

        private static HowToBegin instance;
        private readonly HashSet<ulong> seen = new HashSet<ulong>();
        private bool isServer, wanted, done;
        private int tick, steady;
        private DateTime asked = DateTime.MinValue;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        public override void BeforeStart()
        {
            string text;
            if (!isServer || !MyAPIGateway.Utilities.GetVariable(SeenVariable, out text) || string.IsNullOrEmpty(text))
                return;
            ulong id;
            foreach (var part in text.Split(','))
                if (ulong.TryParse(part, out id))
                    seen.Add(id);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            instance = null;
        }

        // ---------------- server ----------------

        // Public for tests.
        public static bool ShouldShow(ulong steamId)
        {
            if (instance == null || steamId == 0 || instance.seen.Contains(steamId))
                return false;
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId && !p.IsBot);
            return players.Count > 0 && Scoreboard.SideOf(players[0].IdentityId).Length == 0;
        }

        private void MarkSeen(ulong steamId)
        {
            if (steamId != 0 && seen.Add(steamId))
                MyAPIGateway.Utilities.SetVariable(SeenVariable, string.Join(",", seen));
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length != 1)
                    return;
                if (isServer)
                {
                    if (data[0] == Ask)
                        MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, new[] { ShouldShow(sender) ? Show : Skip }, sender);
                    else if (data[0] == Seen)
                        MarkSeen(sender);
                }
                else if (fromServer && !done)
                    Answer(data[0] == Show);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("how to begin message: " + e);
            }
        }

        // ---------------- client ----------------

        public override void UpdateAfterSimulation()
        {
            if (done || ++tick % CheckTicks != 0 || MyAPIGateway.Utilities.IsDedicated)
                return;
            steady = Playing() ? steady + 1 : 0;
            if (steady < SteadyChecks)
                return;
            if (wanted)
                Open();
            else if ((DateTime.UtcNow - asked).TotalSeconds >= AskAgainSeconds)
            {
                asked = DateTime.UtcNow;
                if (isServer)
                    Answer(ShouldShow(MyAPIGateway.Multiplayer.MyId));
                else
                    MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { Ask });
            }
        }

        // In a living character, past the respawn screen, with no other screen open.
        private static bool Playing()
        {
            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            return player != null && player.Character != null && !player.Character.IsDead
                && !MyAPIGateway.Gui.ChatEntryVisible && !MyAPIGateway.Gui.IsCursorVisible
                && MyAPIGateway.Gui.GetCurrentScreen == MyTerminalPageEnum.None;
        }

        private void Answer(bool show)
        {
            wanted = show;
            done = !show;
        }

        private void Open()
        {
            done = true;
            // Not shown (a Framework without the menu): not marked as seen, so it opens on a later visit.
            if (!MenuLink.Show("open", Tab))
                return;
            if (isServer)
                MarkSeen(MyAPIGateway.Multiplayer.MyId);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { Seen });
        }
    }
}
