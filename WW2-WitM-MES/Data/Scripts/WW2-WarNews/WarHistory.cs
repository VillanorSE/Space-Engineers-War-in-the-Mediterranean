using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using WW2WitM.Supply;

namespace WW2WitM.WarNewsSystem
{
    // Server: one log line per real hour for the war graph at the end of the campaign (se-mod-production
    // design/season-history; collect-season.ps1 turns the lines into history.csv). Key=value split by |, no player names.
    public static class WarHistory
    {
        private static readonly string[] Anchors = { "LaSpezia", "Toulon", "Oran", "Tripoli", "Alexandria", "Rome" };

        public static void Write()
        {
            try
            {
                var line = new StringBuilder("history v=1");
                Add(line, "utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
                Add(line, "war_level", Counter("WarLevel"));
                Add(line, "gray_score", Counter("Gray_Score"));
                Add(line, "green_score", Counter("Green_Score"));
                foreach (var anchor in Anchors)
                    Add(line, "points_" + anchor, Counter(anchor + "_Points"));
                foreach (var site in SupplySites.Tracked)
                    if (!site.Depot)
                        Add(line, (site.Airfield ? "airfield_" : "port_") + site.Name.Replace(" ", ""), SupplyApi.GetOwner(site.Group));
                var factions = Scoreboard.Ranked(Scoreboard.State.Factions);
                for (int i = 0; i < 5; i++)
                {
                    var faction = i < factions.Count ? MyAPIGateway.Session.Factions.TryGetFactionById(factions[i].Id) : null;
                    // A deleted faction keeps its points but has no tag any more. A tag may hold any character.
                    Add(line, "top" + (i + 1), i < factions.Count ? Safe(faction != null ? faction.Tag : "?") + ":" + factions[i].Total : "");
                }
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players, p => p != null && !p.IsBot && p.SteamUserId != 0);
                Add(line, "players", players.Count.ToString());
                WarNewsSession.Log(line.ToString());
            }
            catch (Exception e)
            {
                WarNewsSession.Log("history failed: " + e);
            }
        }

        private static void Add(StringBuilder line, string key, string value)
        {
            line.Append('|').Append(key).Append('=').Append(value);
        }

        // A counter never set reads 0, as MES takes it. Whole numbers, so no culture can change them.
        private static string Counter(string name)
        {
            int value;
            MyAPIGateway.Utilities.GetVariable(name, out value);
            return value.ToString();
        }

        private static string Safe(string tag)
        {
            return tag.Replace('|', '_').Replace('=', '_').Replace(':', '_').Replace('\r', '_').Replace('\n', '_');
        }
    }
}
