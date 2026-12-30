using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace WW2WitM.Referrals
{
    // Server-authoritative player referral system (/refer). Replaces the broken Referral Torch plugin.
    // All validation, balance payouts, and XML world-storage writes run on the server only.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ReferralSession : MySessionComponentBase
    {
        const ushort NetChannel = 47283;             // 47281 ShipControl, 47282 ClaimGrid
        const string CommandPrefix = "/refer";
        const string SenderName = "Referrals";
        const string LogPrefix = "[WitM Referrals] ";
        const string ConfigFileName = "ReferralConfig.xml";
        const string DataFileName = "ReferralData.xml";
        const int NoticeCheckTicks = 100;
        const int MaxListEntries = 10;
        const int MaxPacketBytes = 512;

        internal static ReferralSession Instance;
        internal static readonly Dictionary<ulong, string> TestNameOverrides = new Dictionary<ulong, string>();

        struct PlayerRecord
        {
            public ulong SteamId;
            public long IdentityId;
            public string DisplayName;
            public bool IsDead;
        }

        ReferralConfig config = new ReferralConfig();
        ReferralData data = new ReferralData();
        readonly List<IMyPlayer> onlinePlayers = new List<IMyPlayer>();
        readonly List<IMyIdentity> allIdentities = new List<IMyIdentity>();

        bool isServer, isClient, netHooked, chatHooked, loaded, dirty;
        int noticeTick;

        internal int ClaimCount
        {
            get { return data.Claims.Count; }
        }

        internal int PendingNoticeCount
        {
            get { return data.PendingNotices.Count; }
        }

        internal void ResetForTest()
        {
            config = new ReferralConfig();
            data = new ReferralData();
            TestNameOverrides.Clear();
            dirty = false;
            noticeTick = 0;
            SaveConfig();
            SaveDataFile();
        }

        public override void LoadData()
        {
            Instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            isClient = !MyAPIGateway.Utilities.IsDedicated;
            if (isServer)
            {
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
                netHooked = true;
            }
            if (isClient)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
            }
        }

        public override void BeforeStart()
        {
            if (!isServer)
                return;
            string error;
            LoadConfig(true, out error);
            LoadDataFile();
            loaded = true;
        }

        public override void SaveData()
        {
            if (isServer && loaded && dirty)
                SaveDataFile();
        }

        protected override void UnloadData()
        {
            if (isServer && loaded && dirty)
                SaveDataFile();
            if (netHooked)
            {
                MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
                netHooked = false;
            }
            if (chatHooked)
            {
                MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
                chatHooked = false;
            }
            onlinePlayers.Clear();
            allIdentities.Clear();
            TestNameOverrides.Clear();
            if (Instance == this)
                Instance = null;
        }

        public override void UpdateAfterSimulation()
        {
            if (!isServer || !loaded || data.PendingNotices.Count == 0)
                return;
            if (++noticeTick < NoticeCheckTicks)
                return;
            noticeTick = 0;
            DeliverPendingNotices();
        }

        void DeliverPendingNotices()
        {
            onlinePlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePlayers);
            bool changed = false;
            for (int i = data.PendingNotices.Count - 1; i >= 0; i--)
            {
                PendingReferralNotice notice = data.PendingNotices[i];
                if (notice == null || notice.TargetSteamId == 0)
                {
                    data.PendingNotices.RemoveAt(i);
                    changed = true;
                    continue;
                }
                IMyPlayer recipient = FindOnlineSpawnedPlayer(notice.TargetSteamId);
                if (recipient == null)
                    continue;
                Say(recipient.IdentityId, notice.Message ?? "");
                data.PendingNotices.RemoveAt(i);
                changed = true;
                Log("delivered pending notice to " + recipient.DisplayName + " (" + notice.TargetSteamId + ")");
            }
            onlinePlayers.Clear();
            if (changed)
            {
                dirty = true;
                SaveDataFile();
            }
        }

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            try
            {
                if (text == null)
                    return;
                string trimmed = text.Trim();
                if (!trimmed.Equals(CommandPrefix, StringComparison.OrdinalIgnoreCase) &&
                    !trimmed.StartsWith(CommandPrefix + " ", StringComparison.OrdinalIgnoreCase))
                    return;
                sendToOthers = false;
                string args = trimmed.Length > CommandPrefix.Length
                    ? trimmed.Substring(CommandPrefix.Length).Trim()
                    : "";
                if (isServer)
                {
                    IMyPlayer local = MyAPIGateway.Session.Player;
                    ulong callerSteamId = local != null && local.SteamUserId != 0 ? local.SteamUserId : sender;
                    HandleCommand(callerSteamId, args);
                }
                else
                {
                    byte[] payload = Encoding.UTF8.GetBytes(args);
                    if (payload.Length <= MaxPacketBytes)
                        MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, payload);
                    else
                        MyAPIGateway.Utilities.ShowMessage(SenderName, "That command is too long.");
                }
            }
            catch (Exception e)
            {
                Log("chat error: " + e.Message);
            }
        }

        void OnMessage(ushort channel, byte[] payload, ulong sender, bool fromServer)
        {
            if (!isServer || fromServer || payload == null || payload.Length > MaxPacketBytes || sender == 0)
                return;
            try
            {
                string args = Encoding.UTF8.GetString(payload).Trim();
                HandleCommand(sender, args);
            }
            catch (Exception e)
            {
                Log("network error: " + e.Message);
            }
        }

        void HandleCommand(ulong callerSteamId, string rawArgs)
        {
            if (callerSteamId == 0)
                return;

            long callerIdentityId;
            string callerName;
            if (!ResolveCaller(callerSteamId, out callerIdentityId, out callerName))
                return;

            try
            {
                string args = (rawArgs ?? "").Trim();
                bool quoted = HasSurroundingQuotes(args);

                if (!quoted)
                {
                    if (args.Length == 0 || args.Equals("help", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowHelp(callerIdentityId, callerSteamId);
                        return;
                    }
                    if (args.Equals("status", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowStatus(callerIdentityId, callerSteamId);
                        return;
                    }
                    if (args.Equals("list", StringComparison.OrdinalIgnoreCase))
                    {
                        AdminList(callerIdentityId, callerSteamId);
                        return;
                    }
                    if (args.Equals("reload", StringComparison.OrdinalIgnoreCase))
                    {
                        AdminReload(callerIdentityId, callerSteamId);
                        return;
                    }
                    if (args.Equals("mark", StringComparison.OrdinalIgnoreCase) ||
                        args.StartsWith("mark ", StringComparison.OrdinalIgnoreCase))
                    {
                        string markArg = args.Length > 4 ? args.Substring(4).Trim() : "";
                        AdminMark(callerIdentityId, callerSteamId, markArg);
                        return;
                    }
                    if (args.Equals("reset", StringComparison.OrdinalIgnoreCase) ||
                        args.StartsWith("reset ", StringComparison.OrdinalIgnoreCase))
                    {
                        string resetArg = args.Length > 5 ? args.Substring(5).Trim() : "";
                        AdminReset(callerIdentityId, callerSteamId, resetArg);
                        return;
                    }
                }

                ClaimReferral(callerSteamId, callerIdentityId, callerName, Unquote(args));
            }
            catch (Exception e)
            {
                Log("command error for " + callerSteamId + ": " + e.Message);
                Say(callerIdentityId, "Could not complete that command. Please try again.");
            }
        }

        bool ResolveCaller(ulong steamId, out long identityId, out string displayName)
        {
            identityId = 0;
            displayName = steamId.ToString(CultureInfo.InvariantCulture);

            onlinePlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePlayers);
            for (int i = 0; i < onlinePlayers.Count; i++)
            {
                IMyPlayer p = onlinePlayers[i];
                if (p != null && !p.IsBot && p.SteamUserId == steamId)
                {
                    identityId = p.IdentityId;
                    displayName = EffectiveName(steamId, p.DisplayName);
                    break;
                }
            }
            onlinePlayers.Clear();

            if (identityId == 0)
            {
                identityId = MyAPIGateway.Players.TryGetIdentityId(steamId);
                if (identityId != 0)
                {
                    allIdentities.Clear();
                    MyAPIGateway.Players.GetAllIdentites(allIdentities);
                    for (int i = 0; i < allIdentities.Count; i++)
                    {
                        if (allIdentities[i].IdentityId == identityId)
                        {
                            displayName = EffectiveName(steamId, allIdentities[i].DisplayName);
                            break;
                        }
                    }
                    allIdentities.Clear();
                }
            }
            return identityId != 0;
        }

        void ShowHelp(long callerIdentityId, ulong callerSteamId)
        {
            string credits = FormatCredits(EffectiveReward());
            string statusNote = config.Enabled ? "" : " Referrals are currently disabled.";
            Say(callerIdentityId,
                "Referrals: type /refer <player name or SteamID64>. You and your referrer each receive "
                + credits + " credits (even if they are offline). Each player can be referred once. "
                + "Type /refer status to check your record." + statusNote);
            if (IsAdmin(callerSteamId))
            {
                Say(callerIdentityId,
                    "Admin commands: /refer list, /refer mark <SteamID64>, /refer reset <name or SteamID64>, /refer reload.");
            }
        }

        void ShowStatus(long callerIdentityId, ulong callerSteamId)
        {
            ReferralClaim own = FindClaimByClaimant(callerSteamId);
            int referredCount = 0;
            for (int i = 0; i < data.Claims.Count; i++)
            {
                if (data.Claims[i].ReferrerSteamId == callerSteamId)
                    referredCount++;
            }

            string usedPart;
            if (own == null)
                usedPart = "You have not used your referral yet.";
            else if (own.ReferrerSteamId == 0)
                usedPart = "Your referral is already marked as used.";
            else
                usedPart = "You used your referral and listed " + own.ReferrerName + ".";

            string friendWord = referredCount == 1 ? "friend" : "friends";
            Say(callerIdentityId, usedPart + " You have referred " + referredCount + " " + friendWord + ".");
        }

        void ClaimReferral(ulong callerSteamId, long callerIdentityId, string callerName, string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                ShowHelp(callerIdentityId, callerSteamId);
                return;
            }
            if (!config.Enabled)
            {
                Say(callerIdentityId, "Referrals are disabled on this server.");
                return;
            }
            if (FindClaimByClaimant(callerSteamId) != null)
            {
                Say(callerIdentityId, "You have already used your referral.");
                return;
            }

            PlayerRecord found;
            bool ambiguous;
            if (!FindTargetPlayer(target, out found, out ambiguous))
            {
                if (ambiguous)
                    Say(callerIdentityId, "More than one player uses the name \"" + target + "\". Use their SteamID64 instead.");
                else
                    Say(callerIdentityId, "Player \"" + target + "\" was not found. They must have joined the server at least once. You can also use their SteamID64.");
                return;
            }

            if (found.SteamId == callerSteamId)
            {
                Say(callerIdentityId, "You cannot refer yourself.");
                return;
            }
            if (config.BlockMutualReferral && HasClaim(found.SteamId, callerSteamId))
            {
                Say(callerIdentityId, "You cannot refer " + found.DisplayName + " because they already listed you as their referrer.");
                return;
            }

            long reward = EffectiveReward();
            if (reward > 0)
            {
                MyAPIGateway.Players.RequestChangeBalance(callerIdentityId, reward);
                MyAPIGateway.Players.RequestChangeBalance(found.IdentityId, reward);
            }

            data.Claims.Add(new ReferralClaim
            {
                ClaimantSteamId = callerSteamId,
                ClaimantName = callerName,
                ReferrerSteamId = found.SteamId,
                ReferrerName = found.DisplayName,
                UtcTimestamp = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            });

            string credits = FormatCredits(reward);
            string referrerMessage = callerName + " listed you as their referrer! You received " + credits + " credits.";

            onlinePlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePlayers);
            IMyPlayer onlineReferrer = FindOnlineSpawnedPlayer(found.SteamId);
            if (onlineReferrer != null)
            {
                Say(onlineReferrer.IdentityId, referrerMessage);
            }
            else
            {
                data.PendingNotices.Add(new PendingReferralNotice
                {
                    TargetSteamId = found.SteamId,
                    Message = referrerMessage
                });
            }
            onlinePlayers.Clear();

            dirty = true;
            SaveDataFile();

            Say(callerIdentityId, "Referral recorded! You and " + found.DisplayName + " each received " + credits + " credits.");
            Log(callerName + " (" + callerSteamId + ") referred by " + found.DisplayName + " (" + found.SteamId + "), reward " + reward + " each" + (onlineReferrer != null ? "" : " (referrer offline, notice queued)"));
        }

        void AdminList(long callerIdentityId, ulong callerSteamId)
        {
            if (!RequireAdmin(callerIdentityId, callerSteamId))
                return;

            int total = data.Claims.Count;
            int pending = data.PendingNotices.Count;
            string header = total + (total == 1 ? " referral recorded" : " referrals recorded");
            if (pending > 0)
                header += " (" + pending + (pending == 1 ? " pending notice" : " pending notices") + ")";
            if (total == 0)
            {
                Say(callerIdentityId, header + ".");
                return;
            }

            int shown = Math.Min(total, MaxListEntries);
            Say(callerIdentityId, header + ". Showing " + shown + " most recent:");
            for (int i = total - 1; i >= total - shown; i--)
            {
                ReferralClaim c = data.Claims[i];
                if (c.ReferrerSteamId == 0)
                {
                    Say(callerIdentityId, c.ClaimantName + " (" + c.ClaimantSteamId + ") - admin mark");
                }
                else
                {
                    Say(callerIdentityId, c.ClaimantName + " (" + c.ClaimantSteamId + ") -> " + c.ReferrerName + " (" + c.ReferrerSteamId + ")");
                }
            }
        }

        void AdminMark(long callerIdentityId, ulong callerSteamId, string rawArg)
        {
            if (!RequireAdmin(callerIdentityId, callerSteamId))
                return;

            string target = Unquote(rawArg);
            ulong steamId;
            if (!ulong.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out steamId) || steamId == 0)
            {
                Say(callerIdentityId, "Usage: /refer mark <SteamID64>");
                return;
            }
            if (FindClaimByClaimant(steamId) != null)
            {
                Say(callerIdentityId, "SteamID64 " + steamId + " already has a referral record.");
                return;
            }

            PlayerRecord existing;
            bool ambiguous;
            string knownName = FindTargetPlayer(target, out existing, out ambiguous) ? existing.DisplayName : "(marked)";

            data.Claims.Add(new ReferralClaim
            {
                ClaimantSteamId = steamId,
                ClaimantName = knownName,
                ReferrerSteamId = 0,
                ReferrerName = "(admin mark)",
                UtcTimestamp = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            });

            dirty = true;
            SaveDataFile();
            Say(callerIdentityId, "Marked " + knownName + " (" + steamId + ") as having used their referral.");
            Log("admin " + callerSteamId + " marked " + steamId + " (" + knownName + ")");
        }

        void AdminReset(long callerIdentityId, ulong callerSteamId, string rawArg)
        {
            if (!RequireAdmin(callerIdentityId, callerSteamId))
                return;

            string target = Unquote(rawArg);
            if (string.IsNullOrEmpty(target))
            {
                Say(callerIdentityId, "Usage: /refer reset <name or SteamID64>");
                return;
            }

            ulong parsedSteamId;
            int index = -1;
            if (ulong.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out parsedSteamId) && parsedSteamId != 0)
            {
                index = FindClaimIndexByClaimant(parsedSteamId);
                if (index < 0)
                {
                    Say(callerIdentityId, "No referral record found for SteamID64 " + parsedSteamId + ".");
                    return;
                }
            }
            else
            {
                PlayerRecord player;
                bool ambiguous;
                if (FindTargetPlayer(target, out player, out ambiguous))
                {
                    index = FindClaimIndexByClaimant(player.SteamId);
                    if (index < 0)
                    {
                        Say(callerIdentityId, "No referral record found for " + player.DisplayName + ".");
                        return;
                    }
                }
                else if (ambiguous)
                {
                    Say(callerIdentityId, "More than one player uses the name \"" + target + "\". Use their SteamID64 instead.");
                    return;
                }
                else
                {
                    int matches = 0;
                    for (int i = 0; i < data.Claims.Count; i++)
                    {
                        if (string.Equals(data.Claims[i].ClaimantName, target, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            matches++;
                        }
                    }
                    if (matches > 1)
                    {
                        Say(callerIdentityId, "More than one record uses the name \"" + target + "\". Use their SteamID64 instead.");
                        return;
                    }
                    if (matches == 0)
                    {
                        Say(callerIdentityId, "No referral record found for \"" + target + "\".");
                        return;
                    }
                }
            }

            ReferralClaim removed = data.Claims[index];
            data.Claims.RemoveAt(index);
            dirty = true;
            SaveDataFile();
            Say(callerIdentityId, "Cleared referral record for " + removed.ClaimantName + " (" + removed.ClaimantSteamId + ").");
            Log("admin " + callerSteamId + " reset " + removed.ClaimantSteamId + " (" + removed.ClaimantName + ")");
        }

        void AdminReload(long callerIdentityId, ulong callerSteamId)
        {
            if (!RequireAdmin(callerIdentityId, callerSteamId))
                return;

            string error;
            if (!LoadConfig(true, out error))
            {
                Say(callerIdentityId, "Could not reload " + ConfigFileName + ": " + error + " Keeping previous settings.");
                return;
            }
            Say(callerIdentityId, "Reloaded " + ConfigFileName + ": Enabled=" + config.Enabled
                + ", RewardCredits=" + FormatCredits(EffectiveReward())
                + ", BlockMutualReferral=" + config.BlockMutualReferral + ".");
        }

        bool RequireAdmin(long callerIdentityId, ulong callerSteamId)
        {
            if (IsAdmin(callerSteamId))
                return true;
            Say(callerIdentityId, "Only an admin can use that command.");
            return false;
        }

        static bool IsAdmin(ulong steamId)
        {
            return MyAPIGateway.Session.GetUserPromoteLevel(steamId) >= MyPromoteLevel.Admin;
        }

        List<PlayerRecord> GetRealPlayerIdentities()
        {
            var bySteam = new Dictionary<ulong, PlayerRecord>();
            allIdentities.Clear();
            MyAPIGateway.Players.GetAllIdentites(allIdentities);
            for (int i = 0; i < allIdentities.Count; i++)
            {
                IMyIdentity id = allIdentities[i];
                if (id == null || id.IdentityId == 0)
                    continue;
                ulong steamId = MyAPIGateway.Players.TryGetSteamId(id.IdentityId);
                if (steamId == 0)
                    continue;

                var candidate = new PlayerRecord
                {
                    SteamId = steamId,
                    IdentityId = id.IdentityId,
                    DisplayName = EffectiveName(steamId, id.DisplayName),
                    IsDead = id.IsDead
                };

                PlayerRecord existing;
                if (!bySteam.TryGetValue(steamId, out existing))
                {
                    bySteam[steamId] = candidate;
                    continue;
                }

                long primaryId = MyAPIGateway.Players.TryGetIdentityId(steamId);
                if (candidate.IdentityId == primaryId || (existing.IdentityId != primaryId && existing.IsDead && !candidate.IsDead))
                    bySteam[steamId] = candidate;
            }
            allIdentities.Clear();
            return new List<PlayerRecord>(bySteam.Values);
        }

        bool FindTargetPlayer(string target, out PlayerRecord found, out bool ambiguous)
        {
            found = default(PlayerRecord);
            ambiguous = false;
            List<PlayerRecord> players = GetRealPlayerIdentities();

            ulong parsedSteamId;
            if (ulong.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out parsedSteamId) && parsedSteamId != 0)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i].SteamId == parsedSteamId)
                    {
                        found = players[i];
                        return true;
                    }
                }
            }

            int matchCount = 0;
            for (int i = 0; i < players.Count; i++)
            {
                if (string.Equals(players[i].DisplayName, target, StringComparison.OrdinalIgnoreCase))
                {
                    found = players[i];
                    matchCount++;
                }
            }
            if (matchCount == 1)
                return true;
            if (matchCount > 1)
                ambiguous = true;
            return false;
        }

        IMyPlayer FindOnlineSpawnedPlayer(ulong steamId)
        {
            for (int i = 0; i < onlinePlayers.Count; i++)
            {
                IMyPlayer p = onlinePlayers[i];
                if (p != null && !p.IsBot && p.SteamUserId == steamId && p.Character != null && p.IdentityId != 0)
                    return p;
            }
            return null;
        }

        ReferralClaim FindClaimByClaimant(ulong steamId)
        {
            int index = FindClaimIndexByClaimant(steamId);
            return index >= 0 ? data.Claims[index] : null;
        }

        int FindClaimIndexByClaimant(ulong steamId)
        {
            for (int i = 0; i < data.Claims.Count; i++)
            {
                if (data.Claims[i].ClaimantSteamId == steamId)
                    return i;
            }
            return -1;
        }

        bool HasClaim(ulong claimantSteamId, ulong referrerSteamId)
        {
            for (int i = 0; i < data.Claims.Count; i++)
            {
                ReferralClaim c = data.Claims[i];
                if (c.ClaimantSteamId == claimantSteamId && c.ReferrerSteamId == referrerSteamId)
                    return true;
            }
            return false;
        }

        long EffectiveReward()
        {
            return config.RewardCredits > 0 ? config.RewardCredits : 0;
        }

        static string EffectiveName(ulong steamId, string fallback)
        {
            string testName;
            if (TestNameOverrides.TryGetValue(steamId, out testName) && !string.IsNullOrEmpty(testName))
                return testName;
            return string.IsNullOrEmpty(fallback) ? steamId.ToString(CultureInfo.InvariantCulture) : fallback;
        }

        static bool HasSurroundingQuotes(string text)
        {
            return text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"';
        }

        static string Unquote(string text)
        {
            string trimmed = (text ?? "").Trim();
            if (HasSurroundingQuotes(trimmed))
                return trimmed.Substring(1, trimmed.Length - 2).Trim();
            return trimmed;
        }

        static string FormatCredits(long credits)
        {
            return credits.ToString("N0", CultureInfo.InvariantCulture);
        }

        bool LoadConfig(bool writeIfMissing, out string error)
        {
            error = null;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(ConfigFileName, typeof(ReferralSession)))
                {
                    if (writeIfMissing)
                        SaveConfig();
                    Log("created default " + ConfigFileName);
                    return true;
                }
                string text;
                using (TextReader reader = MyAPIGateway.Utilities.ReadFileInWorldStorage(ConfigFileName, typeof(ReferralSession)))
                    text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text))
                {
                    error = "file is empty.";
                    Log(ConfigFileName + " is empty; keeping current settings");
                    return false;
                }
                ReferralConfig parsed = MyAPIGateway.Utilities.SerializeFromXML<ReferralConfig>(text);
                if (parsed == null)
                {
                    error = "XML could not be parsed.";
                    Log(ConfigFileName + " could not be parsed; keeping current settings");
                    return false;
                }
                if (parsed.RewardCredits < 0)
                {
                    Log(ConfigFileName + " has negative RewardCredits; clamping to 0");
                    parsed.RewardCredits = 0;
                }
                config = parsed;
                Log("loaded " + ConfigFileName + ": Enabled=" + config.Enabled + ", RewardCredits=" + config.RewardCredits + ", BlockMutualReferral=" + config.BlockMutualReferral);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                Log("could not read " + ConfigFileName + ": " + e.Message);
                return false;
            }
        }

        void SaveConfig()
        {
            try
            {
                string xml = MyAPIGateway.Utilities.SerializeToXML(config);
                using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(ConfigFileName, typeof(ReferralSession)))
                    writer.Write(xml);
            }
            catch (Exception e)
            {
                Log("could not write " + ConfigFileName + ": " + e.Message);
            }
        }

        void LoadDataFile()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(DataFileName, typeof(ReferralSession)))
                {
                    data = new ReferralData();
                    dirty = false;
                    return;
                }
                string text;
                using (TextReader reader = MyAPIGateway.Utilities.ReadFileInWorldStorage(DataFileName, typeof(ReferralSession)))
                    text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text))
                {
                    Log(DataFileName + " is empty; starting with empty referral data");
                    data = new ReferralData();
                    dirty = false;
                    return;
                }
                ReferralData parsed = MyAPIGateway.Utilities.SerializeFromXML<ReferralData>(text);
                if (parsed == null)
                {
                    Log(DataFileName + " could not be parsed; starting with empty referral data");
                    data = new ReferralData();
                    dirty = false;
                    return;
                }
                if (parsed.Claims == null)
                    parsed.Claims = new List<ReferralClaim>();
                if (parsed.PendingNotices == null)
                    parsed.PendingNotices = new List<PendingReferralNotice>();
                data = parsed;
                dirty = false;
                Log("loaded " + DataFileName + ": " + data.Claims.Count + " claim(s), " + data.PendingNotices.Count + " pending notice(s)");
            }
            catch (Exception e)
            {
                Log("could not read " + DataFileName + ": " + e.Message);
                data = new ReferralData();
                dirty = false;
            }
        }

        void SaveDataFile()
        {
            try
            {
                string xml = MyAPIGateway.Utilities.SerializeToXML(data);
                using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(DataFileName, typeof(ReferralSession)))
                    writer.Write(xml);
                dirty = false;
            }
            catch (Exception e)
            {
                Log("could not write " + DataFileName + ": " + e.Message);
            }
        }

        static void Say(long identityId, string text)
        {
            if (identityId != 0)
                MyVisualScriptLogicProvider.SendChatMessage(text, SenderName, identityId, "White");
        }

        static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole(LogPrefix + text);
        }
    }
}
