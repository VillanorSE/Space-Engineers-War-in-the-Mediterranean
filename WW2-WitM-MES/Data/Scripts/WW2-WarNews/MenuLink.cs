using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Utils;
using IMyCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace WW2WitM.WarNewsSystem
{
    [ProtoContract]
    public class NewsFeed
    {
        [ProtoMember(1)] public List<NewsItem> Items = new List<NewsItem>();
    }

    // The line to the Framework's menu (the = key; its WarMenu/EncountersLink.cs lists the messages), on a player's PC only. The
    // menu asks, this mod answers from its own server part and hands over the news as it changes. The war's data and rules stay
    // in this mod; the menu only shows them.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class MenuLink : MySessionComponentBase
    {
        private const long ToEncounters = 4726804, ToMenu = 4726805;
        private const int WarnTicks = 900;
        private const string TooOld = "The map and contracts window is now in the WW2-WitM-Framework mod, and yours is an older version."
            + " Restart the game so that Steam updates it. /contracts text lists the contracts until then.";
        // Written by this mod while the window was its own.
        private const string KeyFile = "map-key.txt", TerritoryFile = "map-territories.txt";

        // The menu has answered.
        public static bool Ready { get; private set; }
        // Draws the War Map LCD; null until the menu has answered.
        public static Action<IMyTextSurface, IMyCubeBlock> DrawMap { get; private set; }

        private static bool shown;
        private bool client;
        private int tick, newsSent = -1;

        public override void LoadData()
        {
            Ready = false;
            DrawMap = null;
            client = !MyAPIGateway.Utilities.IsDedicated;
            if (!client)
                return;
            MyAPIGateway.Utilities.RegisterMessageHandler(ToEncounters, OnMessage);
            MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
        }

        public override void BeforeStart()
        {
            if (client && !Ready)
                Send("hello");
        }

        protected override void UnloadData()
        {
            if (client)
            {
                MyAPIGateway.Utilities.UnregisterMessageHandler(ToEncounters, OnMessage);
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            }
            Ready = false;
            DrawMap = null;
        }

        public static void Send(string word, object value = null, object more = null)
        {
            MyAPIGateway.Utilities.SendModMessage(ToMenu, new[] { word, value, more });
        }

        // Has the menu open its window; false when there is no menu or it could not.
        public static bool Show(string word, object value)
        {
            shown = false;
            Send(word, value);
            return shown;
        }

        public override void UpdateAfterSimulation()
        {
            if (!client)
                return;
            if (Ready)
            {
                if (newsSent == WarNews.FeedVersion)
                    return;
                newsSent = WarNews.FeedVersion;
                var feed = new NewsFeed();
                feed.Items.AddRange(WarNews.Items);
                Send("news", MyAPIGateway.Utilities.SerializeToBinary(feed));
            }
            else if (tick < WarnTicks && MyAPIGateway.Session.Player != null && ++tick == WarnTicks)
                MyAPIGateway.Utilities.ShowMessage("Map", TooOld);
        }

        private void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            // The menu answers /map itself.
            if (Ready || text == null || !(text.Trim() + " ").StartsWith("/map ", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            MyAPIGateway.Utilities.ShowMessage("Map", TooOld);
        }

        private void OnMessage(object message)
        {
            try
            {
                var m = message as object[];
                if (m == null || m.Length < 2)
                    return;
                switch (m[0] as string)
                {
                    case "hello":
                        DrawMap = m[1] as Action<IMyTextSurface, IMyCubeBlock>;
                        if (Ready)
                            return;
                        Ready = true;
                        Send("hello");
                        Send("prefs", Saved(KeyFile), Saved(TerritoryFile));
                        break;
                    case "map":
                        WarMap.Ask((bool)m[1]);
                        break;
                    case "contracts":
                        WW2WitM.Supply.CargoContracts.Request();
                        break;
                    case "accept":
                        WW2WitM.Supply.CargoContracts.Accept((int)m[1]);
                        break;
                    case "score":
                        WarScoreTabSession.Ask();
                        break;
                    case "shown":
                        shown = true;
                        break;
                }
            }
            catch (Exception e)
            {
                WarNewsSession.Log("menu message: " + e);
            }
        }

        // The player's choice from before the move, or null.
        private static string Saved(string file)
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(file, typeof(MenuLink)))
                    return null;
                using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(file, typeof(MenuLink)))
                    return reader.ReadLine();
            }
            catch (Exception e)
            {
                WarNewsSession.Log("old " + file + ": " + e.Message);
                return null;
            }
        }
    }
}
