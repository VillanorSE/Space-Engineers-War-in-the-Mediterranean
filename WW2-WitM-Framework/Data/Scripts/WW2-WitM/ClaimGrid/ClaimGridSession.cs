using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.ClaimGrid
{
    // /claim (owner 2026-12-26): a faction's founder or leader takes over the grid of a member of their own faction, also while
    // that member is offline. Look at the grid (or sit in it), type /claim, and again within 30 s to confirm. The grid and
    // everything on its rotors, pistons and hinges (not what is docked by a connector) goes to them, shared with the faction.
    // The client only says which grid it means; the server checks everything. Refused when any block belongs to someone
    // outside the faction, NPCs included.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class ClaimGridSession : MySessionComponentBase
    {
        const ushort NetChannel = 47282;
        const double LookRange = 100, ServerRange = 150, ConfirmSeconds = 30;
        const string Sender = "Claim";

        class Pending
        {
            public long Grid;
            public DateTime Until;
        }

        readonly Dictionary<ulong, Pending> pending = new Dictionary<ulong, Pending>();
        bool isServer, client;

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer.IsServer;
            client = !MyAPIGateway.Utilities.IsDedicated;
            if (isServer)
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (client)
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
        }

        protected override void UnloadData()
        {
            if (isServer)
                MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (client)
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            pending.Clear();
        }

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            if (text == null || !text.Trim().Equals("/claim", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            IMyCubeGrid grid = Target();
            if (grid == null)
            {
                MyAPIGateway.Utilities.ShowMessage(Sender, "Look at the grid from within " + LookRange + " m, or sit in it, and type /claim.");
                return;
            }
            if (isServer)
                Claim(MyAPIGateway.Multiplayer.MyId, grid.EntityId);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, BitConverter.GetBytes(grid.EntityId));
        }

        // The grid the player sits in, else the first one in the middle of the view.
        static IMyCubeGrid Target()
        {
            var seat = MyAPIGateway.Session.ControlledObject as IMyCubeBlock;
            if (seat != null)
                return seat.CubeGrid;
            MatrixD view = MyAPIGateway.Session.Camera.WorldMatrix;
            var hits = new List<IHitInfo>();
            MyAPIGateway.Physics.CastRay(view.Translation, view.Translation + view.Forward * LookRange, hits);
            foreach (IHitInfo hit in hits.OrderBy(h => Vector3D.DistanceSquared(h.Position, view.Translation)))
            {
                var grid = hit.HitEntity as IMyCubeGrid;
                if (grid != null)
                    return grid;
            }
            return null;
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data != null && data.Length == 8)
                    Claim(sender, BitConverter.ToInt64(data, 0));
            }
            catch (Exception e)
            {
                Log("error: " + e);
            }
        }

        void Claim(ulong steamId, long gridId)
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players);
            IMyPlayer player = players.FirstOrDefault(p => p.SteamUserId == steamId && !p.IsBot);
            if (player == null)
                return;
            long me = player.IdentityId;

            IMyFaction faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(me);
            if (faction == null || !(faction.IsFounder(me) || faction.IsLeader(me)))
            {
                Tell(me, "Only a faction's founder and leaders can claim grids.");
                return;
            }
            var grid = MyAPIGateway.Entities.GetEntityById(gridId) as IMyCubeGrid;
            if (grid == null || grid.MarkedForClose || grid.Physics == null
                || grid.WorldAABB.Distance(player.GetPosition()) > ServerRange)
            {
                Tell(me, "That grid is too far away.");
                return;
            }

            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(grid))
                group.Add(grid);

            var from = new HashSet<long>();
            int outside = 0;
            long outsider = 0;
            foreach (IMyCubeGrid member in group)
            {
                var g = member as MyCubeGrid;
                if (g == null || member.MarkedForClose)
                    continue;
                foreach (MyCubeBlock b in g.GetFatBlocks())
                {
                    long owner = b.OwnerId;
                    if (b.IDModule == null || owner == 0 || owner == me)
                        continue;
                    if (faction.IsMember(owner))
                        from.Add(owner);
                    else
                    {
                        outside++;
                        outsider = owner;
                    }
                }
            }
            if (outside > 0)
            {
                Tell(me, "You can't claim " + grid.CustomName + ": " + outside + (outside == 1 ? " block belongs" : " blocks belong")
                    + " to someone outside your faction (" + Name(outsider) + ").");
                return;
            }
            if (from.Count == 0)
            {
                Tell(me, "No block of " + grid.CustomName + " belongs to another member of your faction.");
                return;
            }

            string owners = string.Join(", ", from.Select(Name));
            Pending asked;
            if (!pending.TryGetValue(steamId, out asked) || asked.Until < DateTime.UtcNow || !group.Any(g => g.EntityId == asked.Grid))
            {
                pending[steamId] = new Pending { Grid = grid.EntityId, Until = DateTime.UtcNow.AddSeconds(ConfirmSeconds) };
                Tell(me, "Take over " + grid.CustomName + " from " + owners + "? Type /claim again within " + ConfirmSeconds + " seconds.");
                return;
            }
            pending.Remove(steamId);

            foreach (IMyCubeGrid member in group)
                if (!member.MarkedForClose)
                    member.ChangeGridOwnership(me, MyOwnershipShareModeEnum.Faction);
            Log(player.DisplayName + " (" + me + ", " + faction.Tag + ") claimed " + grid.CustomName + " (" + grid.EntityId + ", "
                + group.Count + " grids) from " + owners);
            Tell(me, grid.CustomName + " is now yours, shared with your faction.");
            foreach (IMyPlayer p in players)
                if (!p.IsBot && from.Contains(p.IdentityId))
                    Tell(p.IdentityId, player.DisplayName + " took over your grid " + grid.CustomName + ". It is shared with the faction.");
        }

        static string Name(long identity)
        {
            var found = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(found, i => i.IdentityId == identity);
            return found.Count > 0 ? found[0].DisplayName : "unknown";
        }

        static void Tell(long identity, string text)
        {
            MyVisualScriptLogicProvider.SendChatMessage(text, Sender, identity, "White");
        }

        static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM claim: " + text);
        }
    }
}