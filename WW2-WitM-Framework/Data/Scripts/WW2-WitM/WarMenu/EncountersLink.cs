using System;
using Sandbox.ModAPI;
using VRage.Utils;
using IMyCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace WW2WitM.WarMenu
{
    // The line between the menu and the Encounters mod (WW2-WitM-MES, its MenuLink.cs) on this PC: mod messages, each an
    // object[] of a word and at most two values. The Encounters mod talks to its own server part itself.
    //   To the Encounters mod: hello + the War Map LCD's drawing; map + bool lcd; contracts; accept + int number; score; shown.
    //   From it: hello; prefs + key + territories; map, contracts, score, news + bytes (MenuData.cs); notice + text; open + int tab.
    // Both sides register in LoadData and say hello in BeforeStart, so either mod may load first.
    public static class Encounters
    {
        private const long ToEncounters = 4726804, ToMenu = 4726805;
        // An Encounters mod from before 2026-12-24 brings its own window; this file went to the Framework with the window.
        private const string OldFile = "Data/TransparentMaterials-Map.sbc";

        // The Encounters mod is loaded and answers.
        public static bool Linked { get; private set; }
        // It is loaded but has its own window: this one stays shut, keeps off the key and leaves /map alone.
        public static bool OldWindow { get; private set; }

        public static void Load()
        {
            Linked = OldWindow = false;
            MyAPIGateway.Utilities.RegisterMessageHandler(ToMenu, OnMessage);
        }

        public static void Unload()
        {
            MyAPIGateway.Utilities.UnregisterMessageHandler(ToMenu, OnMessage);
            Linked = OldWindow = false;
        }

        public static void Start()
        {
            if (!Linked)
                Hello();
            if (!Linked)
                OldWindow = FindOld();
            Log(Linked ? "Encounters mod linked" : OldWindow ? "the Encounters mod has its own map window, this one stays shut" : "no Encounters mod");
        }

        public static void Send(string word, object value = null)
        {
            MyAPIGateway.Utilities.SendModMessage(ToEncounters, new[] { word, value });
        }

        private static void Hello()
        {
            Send("hello", new Action<IMyTextSurface, IMyCubeBlock>(MapLcd.Draw));
        }

        private static bool FindOld()
        {
            foreach (var mod in MyAPIGateway.Session.Mods)
                try
                {
                    if (MyAPIGateway.Utilities.FileExistsInModLocation(OldFile, mod))
                        return true;
                }
                catch (Exception e)
                {
                    Log("looking for an older Encounters mod: " + e.Message);
                }
            return false;
        }

        private static void OnMessage(object message)
        {
            try
            {
                var m = message as object[];
                if (m == null || m.Length < 2)
                    return;
                var bytes = m[1] as byte[];
                switch (m[0] as string)
                {
                    case "hello":
                        if (Linked)
                            return;
                        Linked = true;
                        OldWindow = false;
                        Hello();
                        break;
                    case "prefs":
                        WarMap.Adopt(m[1] as string, m.Length > 2 ? m[2] as string : null);
                        break;
                    case "map":
                        WarMap.Load(Read<MapPacket>(bytes));
                        break;
                    case "contracts":
                        WarMap.ShowContracts(Read<ContractWindowData>(bytes));
                        Send("shown");
                        break;
                    case "score":
                        WarScorePanel.Shared.Load(Read<WarScoreTabData>(bytes));
                        break;
                    case "news":
                        WarScorePanel.Shared.Load(Read<NewsFeed>(bytes));
                        break;
                    case "notice":
                        ContractsPanel.Shared.Notice(m[1] as string);
                        break;
                    case "open":
                        WarMap.OpenTab((int)m[1]);
                        Send("shown");
                        break;
                }
            }
            catch (Exception e)
            {
                Log("message: " + e);
            }
        }

        private static T Read<T>(byte[] bytes)
        {
            return MyAPIGateway.Utilities.SerializeFromBinary<T>(bytes ?? new byte[0]);
        }

        private static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Menu: " + text);
        }
    }
}
