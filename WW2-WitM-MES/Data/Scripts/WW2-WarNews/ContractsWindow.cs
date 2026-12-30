using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using WW2WitM.WarNewsSystem;

namespace WW2WitM.Supply
{
    // The /contracts window (owner 2026-12-20): the Contracts tab of the Framework's menu (WarMenu/ContractsPanel.cs there), reached
    // through MenuLink.cs. The server sends the rows ('W' packet); Accept sends "/contracts accept N", which runs the same checks as
    // /contracts take. The Framework reads these classes from bytes: only add members, with new numbers.

    [ProtoContract]
    public class ContractLine
    {
        [ProtoMember(1)] public int Order;        // 0 cargo, 1 recon, 2 bounty
        [ProtoMember(2)] public string Type = "";
        [ProtoMember(3)] public int Number;
        [ProtoMember(4)] public int Pay;
        [ProtoMember(5)] public int Km;
        [ProtoMember(6)] public string Time = "";
        [ProtoMember(7)] public string Job = "";
        [ProtoMember(8)] public string Full = "";   // the Contract block's text
    }

    [ProtoContract]
    public class ContractWindowData
    {
        [ProtoMember(1)] public List<ContractLine> Mine = new List<ContractLine>();
        [ProtoMember(2)] public List<ContractLine> Open = new List<ContractLine>();
        [ProtoMember(3)] public string Text = "";   // the same list as text, for a client that cannot open the window
        [ProtoMember(4)] public string SideNotice = "";   // why the war contracts are missing, for a player without a side
    }

    public partial class CargoContracts
    {
        private static ContractLine ToLine(ContractRow r)
        {
            return new ContractLine { Order = r.Order, Type = r.Type, Number = r.Number, Pay = r.Pay,
                Km = r.Distance < 0 ? -1 : (int)Math.Round(r.Distance / 1000), Time = r.Time, Job = r.Job, Full = r.Full };
        }

        // Sends the player their window; a hosting player's own client gets it directly.
        private void SendWindow(ulong steamId, IMyPlayer player)
        {
            // Spanish contracts are open to everyone: no side only leaves the war contracts out, and the window says why.
            var side = Scoreboard.SideOf(player.IdentityId);
            var mine = new List<ContractRow>();
            var rows = new List<ContractRow>();
            Collect(player.IdentityId, side, player.GetPosition(), mine, rows);
            var data = new ContractWindowData { Text = List(player.IdentityId, player.GetPosition()),
                SideNotice = side.Length == 0 ? NoSide : "" };
            foreach (var r in mine)
                data.Mine.Add(ToLine(r));
            foreach (var r in rows)
                data.Open.Add(ToLine(r));
            if (steamId == 0)
                return;
            if (!MyAPIGateway.Utilities.IsDedicated && steamId == MyAPIGateway.Multiplayer.MyId)
                ShowWindow(data);
            else
                MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, Packet('W', MyAPIGateway.Utilities.SerializeToBinary(data)), steamId);
        }

        // Without the menu (a Framework from before it, or one that could not open the window) the list shows as text.
        private static void ShowWindow(ContractWindowData data)
        {
            if (data == null || MyAPIGateway.Utilities.IsDedicated)
                return;
            if (!MenuLink.Show("contracts", MyAPIGateway.Utilities.SerializeToBinary(data)))
                MyAPIGateway.Utilities.ShowMissionScreen("Contracts", "", "", data.Text, null, "Close");
        }

        // The Contracts tab asks for a fresh list.
        public static void Request()
        {
            if (MyAPIGateway.Multiplayer.IsServer)
            {
                if (instance != null)
                    instance.Run(MyAPIGateway.Multiplayer.MyId, "/contracts");
                return;
            }
            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes("/contracts"));
        }

        // The window's Accept button. A hosting player's client is also the server, so it runs the command itself.
        public static void Accept(int number)
        {
            var text = "/contracts accept " + number;
            if (MyAPIGateway.Multiplayer.IsServer)
            {
                if (instance != null)
                    instance.Run(MyAPIGateway.Multiplayer.MyId, text);
                return;
            }
            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, Encoding.UTF8.GetBytes(text));
        }
    }
}
