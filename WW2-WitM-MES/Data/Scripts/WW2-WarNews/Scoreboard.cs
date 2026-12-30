using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Weapons;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using WW2WitM.Supply;

namespace WW2WitM.WarNewsSystem
{
    [ProtoContract]
    public class ScoreRow
    {
        [ProtoMember(1)] public long Id;
        [ProtoMember(2)] public string Name = "";
        [ProtoMember(3)] public int Combat;
        [ProtoMember(4)] public int Cargo;
        [ProtoMember(5)] public int Recon;
        // Points earned while allied with each side (War Score tab). Older saves have none; the rest of Total counts for the current side.
        [ProtoMember(6)] public int GrayPoints;
        [ProtoMember(7)] public int GreenPoints;
        public int Total { get { return Combat + Cargo + Recon; } }
    }

    // Saved in the sandbox variable Scoreboard.StateVariable and sent whole to clients.
    [ProtoContract]
    public class ScoreState
    {
        [ProtoMember(1)] public List<ScoreRow> Factions = new List<ScoreRow>();
        [ProtoMember(2)] public List<ScoreRow> Players = new List<ScoreRow>();
        [ProtoMember(3)] public int Gray;
        [ProtoMember(4)] public int Green;
    }

    public enum ScoreKind { Combat, Cargo, Recon }

    // Campaign scoreboard (#81, owner 2026-12-04): the player faction with the most points at the end of the campaign wins.
    // Points for a disabled enemy grid are split by damage dealt, so finishing off someone else's kill does not take it.
    // Damage by NPCs counts in the split; crash and other damage without an attacker does not.
    // Separate from the war score (Gray_Score / Green_Score), which also counts NPC fights and moves the fronts.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class Scoreboard : MySessionComponentBase
    {
        private const ushort NetChannel = 47252;
        private const string StateVariable = "WW2-Scoreboard-State";
        private const int SyncTicks = 600;
        private const int PruneTicks = 3600;
        private const int AttackerCacheTicks = 120;
        private const int GrindSampleTicks = 15;
        private const int GrindMemoryTicks = 300;
        private const double GrindRange = 40;

        // Points per disabled grid: ten times the war score values in Territory-Points.sbc / Points-Ground.sbc, so shares of small
        // targets do not round to nothing. Truck and ArmoredCar are extra (trucks score as UtilityNaval there, armored cars not at all).
        private static readonly Dictionary<string, int> Values = new Dictionary<string, int>
        {
            { "Carrier", 1000 }, { "Battleship", 800 }, { "HeavyCruiser", 500 }, { "Cruiser", 400 }, { "Destroyer", 200 },
            { "Submarine", 150 }, { "Corvette", 100 }, { "UtilityNaval", 100 }, { "Factory", 100 }, { "Hangar", 20 },
            { "UtilityAir", 50 }, { "Bomber", 50 }, { "Attacker", 40 }, { "Fighter", 30 },
            { "HeavyTank", 20 }, { "MediumTank", 20 }, { "LightTank", 10 }, { "Emplacement", 10 }, { "ArmoredCar", 10 }, { "Truck", 10 },
        };

        private class Hits
        {
            public float Total;
            public float Npc;
            public readonly Dictionary<long, float> ByPlayer = new Dictionary<long, float>();
        }

        // Where and when a player was last seen grinding (hand grinder or ship grinder).
        private struct GrindMark
        {
            public Vector3D Position;
            public int Tick;
        }

        private struct Attacker
        {
            public long Identity;
            public int Tick;
        }

        public static ScoreState State = new ScoreState();

        private static Scoreboard instance;
        private readonly Dictionary<long, Hits> hits = new Dictionary<long, Hits>();
        private readonly Dictionary<long, Attacker> attackers = new Dictionary<long, Attacker>();
        private readonly HashSet<long> paid = new HashSet<long>();
        private readonly Dictionary<long, GrindMark> grinding = new Dictionary<long, GrindMark>();
        private readonly List<IMyPlayer> players = new List<IMyPlayer>();
        private readonly List<long> drop = new List<long>();
        private bool isServer;
        private bool dirty;
        private bool requested;
        private bool chatHooked;
        private int tick;

        // ---------------- session ----------------

        public override void LoadData()
        {
            instance = this;
            State = new ScoreState();
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            Load();
            MyAPIGateway.Session.DamageSystem.RegisterBeforeDamageHandler(1000, OnDamage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            if (chatHooked)
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
            State = new ScoreState();
            instance = null;
        }

        public override void SaveData()
        {
            if (isServer)
                Save();
        }

        public override void UpdateAfterSimulation()
        {
            tick++;
            if (!isServer)
            {
                if (!requested && tick > 120 && MyAPIGateway.Session.Player != null)
                {
                    requested = true;
                    MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { 0 });
                }
                return;
            }
            if (dirty && tick % SyncTicks == 0)
            {
                dirty = false;
                if (MyAPIGateway.Multiplayer.MultiplayerActive)
                    MyAPIGateway.Multiplayer.SendMessageToOthers(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(State));
            }
            if (tick % GrindSampleTicks == 0)
                SampleGrinding();
            if (tick % PruneTicks == 0)
                Prune();
        }

        // Grinding makes no damage event, so who ground a Remote Control out is found by who was grinding nearby (see GrinderOf).
        private void SampleGrinding()
        {
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => !p.IsBot);
            foreach (var p in players)
            {
                var character = p.Character;
                if (character == null || character.IsDead)
                    continue;
                var hand = character.EquippedTool as IMyAngleGrinder;
                if (hand != null && hand.IsShooting)
                {
                    grinding[p.IdentityId] = new GrindMark { Position = character.GetPosition(), Tick = tick };
                    continue;
                }
                var seat = p.Controller != null ? p.Controller.ControlledEntity as IMyCubeBlock : null;
                if (seat == null)
                    continue;
                var blocks = new List<IMySlimBlock>();
                seat.CubeGrid.GetBlocks(blocks, b => b.FatBlock is IMyShipGrinder && ((IMyShipGrinder)b.FatBlock).IsActivated);
                if (blocks.Count > 0)
                    grinding[p.IdentityId] = new GrindMark { Position = blocks[0].FatBlock.GetPosition(), Tick = tick };
            }
        }

        // The human who was grinding closest to the grid in the last few seconds, or 0.
        private long GrinderOf(IMyCubeGrid grid)
        {
            long best = 0;
            double bestDistance = GrindRange;
            foreach (var kv in grinding)
            {
                if (tick - kv.Value.Tick > GrindMemoryTicks)
                    continue;
                double d = grid.WorldAABB.Distance(kv.Value.Position);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = kv.Key;
                }
            }
            return best;
        }

        // ---------------- points ----------------

        // Server: gives a player points, and the same points to their faction and to the side they are allied with.
        public static void Award(long identity, int points, ScoreKind kind)
        {
            if (instance == null || !instance.isServer || identity == 0 || points <= 0)
                return;
            var player = Row(State.Players, identity, PlayerName(identity));
            Add(player, points, kind);
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            if (faction != null && faction.Tag != "GRAY" && faction.Tag != "GREEN")
                Add(Row(State.Factions, faction.FactionId, faction.Name), points, kind);
            var side = SideOf(identity);
            if (side == "Gray")
            {
                State.Gray += points;
                player.GrayPoints += points;
            }
            else if (side == "Green")
            {
                State.Green += points;
                player.GreenPoints += points;
            }
            instance.dirty = true;
        }

        // Server: an enemy grid was disabled (MES WW2-Territory-Action-Loss-{victim}-{type}, posted once per grid).
        public static void OnLoss(IMyCubeGrid grid, string victim, string type)
        {
            if (instance == null || grid == null)
                return;
            // Convoy trucks use the cargo ships' points group.
            if (type == "UtilityNaval" && !HasBlock(grid, b => b.FatBlock is IMyMotorSuspension))
                instance.PayOut(grid, victim, "UtilityNaval");
            else
                instance.PayOut(grid, victim, type == "UtilityNaval" ? "Truck" : type);
        }

        // Server: a ground vehicle lost its engine or a wheel (GroundDisable). Its Remote Control may never die, so it is paid here.
        public static void OnGroundDisabled(IMyCubeGrid grid)
        {
            if (instance == null || grid == null || grid.BigOwners.Count == 0)
                return;
            var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(grid.BigOwners[0]);
            if (owner == null || (owner.Tag != "GRAY" && owner.Tag != "GREEN"))
                return;
            var type = "Truck";
            foreach (var t in new[] { "ArmoredCar", "LightTank", "MediumTank", "HeavyTank" })
                if (HasBlock(grid, b => b.BlockDefinition.Id.SubtypeName == "WW2-Core-Ground-" + t))
                    type = t;
            instance.PayOut(grid, owner.Tag == "GRAY" ? "Gray" : "Green", type);
        }

        // Server: the scoreboard already paid for this grid's kill (Recon refuses to photograph it).
        public static bool IsPaid(long gridId)
        {
            return instance != null && instance.paid.Contains(gridId);
        }

        // Server: told first when a disabled grid is paid out (bounties): the grid, damage per player and the total, both summed over
        // the grid and its subgrids (turrets), NPC damage in the total. Own-side damage is still in; the listener drops it.
        public static Action<IMyCubeGrid, Dictionary<long, float>, float> Disabled;

        private void PayOut(IMyCubeGrid grid, string victim, string type)
        {
            int value;
            Hits h;
            if (!Values.TryGetValue(type, out value) || !paid.Add(grid.EntityId))
                return;
            CreditGrinder(grid, victim);
            if (Disabled != null)
            {
                try
                {
                    float total;
                    var byPlayer = Damage(grid, out total);
                    Disabled(grid, byPlayer, total);
                }
                catch (Exception e)
                {
                    WarNewsSession.Log("scoreboard listener: " + e);
                }
            }
            if (!hits.TryGetValue(grid.EntityId, out h))
                return;
            hits.Remove(grid.EntityId);
            var record = new StringBuilder();
            foreach (var kv in h.ByPlayer)
                record.Append(" ").Append(PlayerName(kv.Key)).Append(" ").Append((int)kv.Value);
            WarNewsSession.Log("scoreboard: damage record for " + grid.CustomName + ": total " + (int)h.Total + ", NPCs " + (int)h.Npc + ", players" + (record.Length == 0 ? " none" : record.ToString()));
            foreach (var kv in h.ByPlayer)
            {
                if (SideOf(kv.Key) == victim)
                    continue;
                int points = (int)Math.Round(value * kv.Value / h.Total);
                if (points > 0)
                {
                    Award(kv.Key, points, ScoreKind.Combat);
                    WarNewsSession.Log("scoreboard: " + PlayerName(kv.Key) + " +" + points + " for " + victim + " " + type + " " + grid.CustomName);
                }
                if (kv.Value >= h.Total / 3f)
                    KillReputation(kv.Key, victim, type, grid);
            }
        }

        // Kill reputation (owner design, #95): a plane or ship disabled costs the killer -100 (-250 for a warship) with the victim's side
        // and gives half of that back with the other side. The MES triggers for this never run with an attacker, so it is paid here.
        // Needs a third of the damage, like bounties, so finishing off someone else's kill is not punished.
        private const int KillRepCivilian = 100;
        private const int KillRepMilitary = 250;
        private static readonly HashSet<string> WarshipTypes = new HashSet<string> { "Carrier", "Battleship", "HeavyCruiser", "Cruiser", "Destroyer", "Corvette" };
        private static readonly HashSet<string> CivilianKillTypes = new HashSet<string> { "UtilityNaval", "UtilityAir", "Bomber", "Attacker", "Fighter" };

        private static void KillReputation(long killer, string victim, string type, IMyCubeGrid grid)
        {
            int amount = WarshipTypes.Contains(type) ? KillRepMilitary : CivilianKillTypes.Contains(type) ? KillRepCivilian : 0;
            if (amount == 0 || (victim != "Gray" && victim != "Green"))
                return;
            var factions = MyAPIGateway.Session.Factions;
            var enemy = factions.TryGetFactionByTag(victim.ToUpperInvariant());
            var friend = factions.TryGetFactionByTag(victim == "Gray" ? "GREEN" : "GRAY");
            // Same as the light tier: the whole faction of the killer takes the change.
            var people = new List<long> { killer };
            var own = factions.TryGetPlayerFaction(killer);
            if (own != null)
                foreach (var member in own.Members.Keys)
                    if (member != 0 && !people.Contains(member))
                        people.Add(member);
            foreach (var id in people)
            {
                Change(id, enemy, -amount);
                Change(id, friend, amount / 2);
            }
            WarNewsSession.Log("scoreboard: kill reputation " + PlayerName(killer) + " -" + amount + " " + victim + " (" + type + " " + grid.CustomName + ")");
        }

        private static void Change(long identity, IMyFaction faction, int amount)
        {
            if (faction == null)
                return;
            var factions = MyAPIGateway.Session.Factions;
            int rep = factions.GetReputationBetweenPlayerAndFaction(identity, faction.FactionId);
            factions.SetReputationBetweenPlayerAndFaction(identity, faction.FactionId, Math.Max(-1500, Math.Min(1500, rep + amount)));
        }

        // The owner's rule: a player who grinds out or otherwise removes a ship's Remote Control (the AI block) gets the kill. Grinding
        // makes no damage event, so the grinder is added to the damage record with as much damage as the ship already took.
        private void CreditGrinder(IMyCubeGrid grid, string victim)
        {
            if (HasBlock(grid, b => b.FatBlock is IMyRemoteControl && b.FatBlock.IsFunctional))
                return;
            var grinder = GrinderOf(grid);
            if (grinder == 0 || SideOf(grinder) == victim)
                return;
            Hits h;
            if (!hits.TryGetValue(grid.EntityId, out h))
                hits[grid.EntityId] = h = new Hits();
            float add = Math.Max(h.Total, 1f);
            h.Total += add;
            float had;
            h.ByPlayer.TryGetValue(grinder, out had);
            h.ByPlayer[grinder] = had + add;
            WarNewsSession.Log("scoreboard: " + PlayerName(grinder) + " ground out the Remote Control of " + grid.CustomName + " and gets the kill");
        }

        private Dictionary<long, float> Damage(IMyCubeGrid grid, out float total)
        {
            var result = new Dictionary<long, float>();
            total = 0;
            var group = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            if (!group.Contains(grid))
                group.Add(grid);
            foreach (var g in group)
            {
                Hits h;
                if (!hits.TryGetValue(g.EntityId, out h))
                    continue;
                total += h.Total;
                foreach (var kv in h.ByPlayer)
                {
                    float had;
                    result.TryGetValue(kv.Key, out had);
                    result[kv.Key] = had + kv.Value;
                }
            }
            return result;
        }

        // "Gray" / "Green" for the side a player is in or allied with (/alliance), or "".
        public static string SideOf(long identity)
        {
            if (identity == 0)
                return "";
            var factions = MyAPIGateway.Session.Factions;
            var own = factions.TryGetPlayerFaction(identity);
            if (own != null && own.Tag == "GRAY")
                return "Gray";
            if (own != null && own.Tag == "GREEN")
                return "Green";
            int toGray = Rep(identity, own, factions.TryGetFactionByTag("GRAY"));
            int toGreen = Rep(identity, own, factions.TryGetFactionByTag("GREEN"));
            if (toGray > FriendlyRep && toGray >= toGreen)
                return "Gray";
            return toGreen > FriendlyRep ? "Green" : "";
        }

        // SE shows a faction as friendly above 500 reputation.
        private const int FriendlyRep = 500;

        // The higher of personal rep and the faction's rep: /alliance sets the faction rep, and personal rep can be reset at load.
        private static int Rep(long identity, IMyFaction own, IMyFaction side)
        {
            if (side == null)
                return 0;
            var factions = MyAPIGateway.Session.Factions;
            int rep = factions.GetReputationBetweenPlayerAndFaction(identity, side.FactionId);
            if (own != null)
                rep = Math.Max(rep, factions.GetReputationBetweenFactions(own.FactionId, side.FactionId));
            return rep;
        }

        // ---------------- damage ----------------

        private void OnDamage(object target, ref MyDamageInformation info)
        {
            try
            {
                var block = target as IMySlimBlock;
                if (block == null || info.Amount <= 0 || info.AttackerId == 0)
                    return;
                var grid = block.CubeGrid;
                if (grid == null || grid.BigOwners.Count == 0 || paid.Contains(grid.EntityId) || !IsNpc(grid.BigOwners[0]))
                    return;
                long attacker = AttackerOf(info.AttackerId);
                if (attacker == 0 || attacker == grid.BigOwners[0])
                    return;

                Hits h;
                if (!hits.TryGetValue(grid.EntityId, out h))
                    hits[grid.EntityId] = h = new Hits();
                // A shell does more damage than a small block can take; only what the block had left counts.
                float amount = Math.Min(info.Amount, block.Integrity);
                h.Total += amount;
                if (IsNpc(attacker))
                {
                    h.Npc += amount;
                    return;
                }
                float had;
                h.ByPlayer.TryGetValue(attacker, out had);
                h.ByPlayer[attacker] = had + amount;
                if (!IsCollision(info.Type))
                    NpcCleanupSession.PlayerHit(grid.EntityId);
            }
            catch (Exception e)
            {
                WarNewsSession.Log("scoreboard damage: " + e);
            }
        }

        // Ramming is no attack: it does not keep an NPC in the fight (NpcCleanupSession).
        private static bool IsCollision(MyStringHash type)
        {
            return type == MyDamageType.Deformation || type == MyDamageType.Fall || type == MyDamageType.Destruction
                || type == MyDamageType.Environment || type == MyDamageType.Squeez;
        }

        // Server: a player grinds at or near the grid right now. Grinding makes no damage event.
        public static bool IsGround(IMyCubeGrid grid)
        {
            return instance != null && instance.GrinderOf(grid) != 0;
        }

        private static bool IsNpc(long identity)
        {
            return MyAPIGateway.Players.TryGetSteamId(identity) == 0;
        }

        private long AttackerOf(long entityId)
        {
            Attacker a;
            if (attackers.TryGetValue(entityId, out a) && tick - a.Tick < AttackerCacheTicks)
                return a.Identity;
            a.Identity = ResolveAttacker(entityId);
            a.Tick = tick;
            attackers[entityId] = a;
            return a.Identity;
        }

        // The player at the controls, else the owner of the weapon (same idea as MES DamageHelper.GetAttackOwnerId).
        private static long ResolveAttacker(long entityId)
        {
            IMyEntity entity;
            if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out entity))
                return 0;
            var gun = entity as IMyGunBaseUser;
            if (gun != null && !(entity is IMyCubeBlock))
                return gun.OwnerId;
            var tool = entity as IMyEngineerToolBase;
            if (tool != null)
                return tool.OwnerIdentityId;
            var block = entity as IMyCubeBlock;
            var grid = block != null ? block.CubeGrid : entity as IMyCubeGrid;
            var player = MyAPIGateway.Players.GetPlayerControllingEntity(grid ?? entity);
            if (player != null)
                return player.IdentityId;
            if (block != null && block.OwnerId != 0)
                return block.OwnerId;
            return grid != null && grid.BigOwners.Count > 0 ? grid.BigOwners[0] : 0;
        }

        private void Prune()
        {
            attackers.Clear();
            drop.Clear();
            foreach (var id in hits.Keys)
                if (!MyAPIGateway.Entities.EntityExists(id))
                    drop.Add(id);
            foreach (var id in drop)
                hits.Remove(id);
        }

        // ---------------- /score, admin reset and sync ----------------

        private void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            if (text == null || !text.Trim().Equals("/score", StringComparison.OrdinalIgnoreCase))
                return;
            sendToOthers = false;
            MyAPIGateway.Utilities.ShowMissionScreen("Campaign Scoreboard", "", "", Report(), null, "Close");
        }

        // Server, from /witm score reset (admins only, checked by RefreshSession).
        public static string Command(string[] words)
        {
            if (instance == null || words.Length != 3 || !words[2].Equals("reset", StringComparison.OrdinalIgnoreCase))
                return "/witm score reset clears the campaign scoreboard for everyone. It can't be undone.";
            State = new ScoreState();
            instance.hits.Clear();
            instance.dirty = true;
            instance.Save();
            return "Campaign scoreboard cleared.";
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            sb.Append(WarNewsText.Nation("Gray")).Append(": ").Append(State.Gray).Append("    ");
            sb.Append(WarNewsText.Nation("Green")).Append(": ").Append(State.Green).Append("\n");
            List(sb, "Player factions", Ranked(State.Factions));
            List(sb, "Players", Ranked(State.Players));
            return sb.ToString();
        }

        private static void List(StringBuilder sb, string title, List<ScoreRow> rows)
        {
            sb.Append("\n").Append(title).Append("\n");
            if (rows.Count == 0)
                sb.Append("  No points yet.\n");
            for (int i = 0; i < rows.Count; i++)
                sb.Append("  ").Append(i + 1).Append(". ").Append(rows[i].Name).Append("  ").Append(rows[i].Total)
                    .Append("  (combat ").Append(rows[i].Combat).Append(", cargo ").Append(rows[i].Cargo).Append(", recon ").Append(rows[i].Recon).Append(")\n");
        }

        public static List<ScoreRow> Ranked(List<ScoreRow> rows)
        {
            var list = new List<ScoreRow>(rows);
            list.Sort((a, b) => b.Total.CompareTo(a.Total));
            return list;
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (isServer)
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(State), sender);
                else if (fromServer)
                    State = MyAPIGateway.Utilities.SerializeFromBinary<ScoreState>(data) ?? new ScoreState();
            }
            catch (Exception e)
            {
                WarNewsSession.Log("scoreboard message: " + e);
            }
        }

        // ---------------- helpers ----------------

        private void Load()
        {
            try
            {
                string text;
                if (MyAPIGateway.Utilities.GetVariable(StateVariable, out text) && !string.IsNullOrEmpty(text))
                    State = MyAPIGateway.Utilities.SerializeFromBinary<ScoreState>(Convert.FromBase64String(text)) ?? new ScoreState();
            }
            catch (Exception e)
            {
                WarNewsSession.Log("scoreboard load: " + e);
            }
        }

        private void Save()
        {
            MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(MyAPIGateway.Utilities.SerializeToBinary(State)));
        }

        private static void Add(ScoreRow row, int points, ScoreKind kind)
        {
            if (kind == ScoreKind.Combat) row.Combat += points;
            else if (kind == ScoreKind.Cargo) row.Cargo += points;
            else row.Recon += points;
        }

        private static ScoreRow Row(List<ScoreRow> rows, long id, string name)
        {
            var row = rows.Find(r => r.Id == id);
            if (row == null)
            {
                row = new ScoreRow { Id = id };
                rows.Add(row);
            }
            row.Name = name;
            return row;
        }

        private static string PlayerName(long identity)
        {
            var list = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(list, i => i.IdentityId == identity);
            return list.Count > 0 ? list[0].DisplayName : "Unknown";
        }

        private static bool HasBlock(IMyCubeGrid grid, Func<IMySlimBlock, bool> match)
        {
            var blocks = new List<IMySlimBlock>();
            grid.GetBlocks(blocks, match);
            return blocks.Count > 0;
        }
    }
}
