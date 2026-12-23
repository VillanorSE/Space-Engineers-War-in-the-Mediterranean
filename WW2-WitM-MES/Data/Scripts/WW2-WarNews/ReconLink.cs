using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRageMath;
using WW2WitM.Supply;

namespace WW2WitM.WarNewsSystem
{
    // One accepted recon photo, as the Framework's camera reports it (Framework Data/Scripts/WW2-WitM/Recon/Recon.cs).
    public class ReconPhoto
    {
        public long Identity;           // the photographer
        public string Side = "";        // the photographer's side
        public long Grid;               // the photographed grid (its biggest grid)
        public string TargetSide = "";
        public string Class = "";
        public bool Npc, Static;
        public int Pay;                 // what the camera paid (0: no pay, or a hook-only target)
        public Vector3D Position;
        public double Time;             // WarNewsSession.Now()
    }

    // The link to the recon camera, which lives in the Framework so it works without this mod (owner, 2026-12-19). The Framework sends
    // its API by mod message; this hands back the campaign's hooks: knocked-out grids (scoreboard, ground disable), recon points
    // (scoreboard), and every accepted photo for the intel desk below. Without the Framework nothing here runs.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class ReconLink : MySessionComponentBase
    {
        public const long ApiId = 3857490470001;     // Recon.ApiId in the Framework
        private const int ScorePer = 50000;          // SC of camera pay per recon point, as before the move

        // The Framework's API, null until it answers. Public for tests.
        public static Dictionary<string, Delegate> Api;

        public override void LoadData()
        {
            Api = null;
            MyAPIGateway.Utilities.RegisterMessageHandler(ApiId, OnMessage);
        }

        public override void BeforeStart()
        {
            // The Framework sends its API at its own start; ask as well, whichever session component starts first.
            MyAPIGateway.Utilities.SendModMessage(ApiId, "request");
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Utilities.UnregisterMessageHandler(ApiId, OnMessage);
            Api = null;
            IntelDesk.Clear();
        }

        private void OnMessage(object message)
        {
            try
            {
                var api = message as Dictionary<string, Delegate>;
                Delegate set;
                if (api == null || !api.TryGetValue("SetHooks", out set) || !(set is Action<Dictionary<string, Delegate>>))
                    return;
                Api = api;
                ((Action<Dictionary<string, Delegate>>)set)(new Dictionary<string, Delegate>
                {
                    { "KnockedOut", new Func<long, bool>(id => Scoreboard.IsPaid(id) || GroundDisable.IsDisabled(id)) },
                    { "Allow", new Func<long, string, bool>(IntelDesk.Allow) },
                    { "Points", new Func<long, int, int>(Points) },
                    { "Photo", new Func<Dictionary<string, object>, string>(Photo) },
                });
            }
            catch (Exception e)
            {
                WarNewsSession.Log("recon link: " + e);
            }
        }

        private static int Points(long identity, int pay)
        {
            if (pay <= 0)
                return 0;
            int points = Math.Max(1, pay / ScorePer);
            Scoreboard.Award(identity, points, ScoreKind.Recon);
            return points;
        }

        private static string Photo(Dictionary<string, object> e)
        {
            var p = new ReconPhoto
            {
                Identity = Get<long>(e, "Identity"), Side = Get<string>(e, "Side") ?? "", Grid = Get<long>(e, "Grid"),
                TargetSide = Get<string>(e, "TargetSide") ?? "", Class = Get<string>(e, "Class") ?? "", Npc = Get<bool>(e, "Npc"),
                Static = Get<bool>(e, "Static"), Pay = Get<int>(e, "Pay"), Position = Get<Vector3D>(e, "Position"), Time = WarNewsSession.Now(),
            };
            return IntelDesk.Report(p);
        }

        private static T Get<T>(Dictionary<string, object> e, string key)
        {
            object v;
            return e != null && e.TryGetValue(key, out v) && v is T ? (T)v : default(T);
        }

        // Whether the side has a live recon mark on the grid (the War Map shows enemy installations only then). Without the Framework
        // there is no camera to reveal anything, so everything shows.
        public static bool Marked(string side, long grid)
        {
            Delegate d;
            if (Api == null || !Api.TryGetValue("Marked", out d) || !(d is Func<string, long, bool>))
                return true;
            return ((Func<string, long, bool>)d)(side, grid);
        }

        // /witm recon, passed on to the Framework.
        public static string Command(string[] words)
        {
            Delegate d;
            if (Api == null || !Api.TryGetValue("Command", out d) || !(d is Func<string[], string>))
                return "Recon is not running: the WitM Framework's recon camera did not answer.";
            return ((Func<string[], string>)d)(words);
        }
    }

    // The intel desk (production repo design/recon-forward-installations-review.md 3.1): every accepted photo comes here once, and
    // whatever cares listens (recon contracts, site supply estimates, the War Map's revealed installations). It remembers each side's
    // last report per target for a while, so listeners can tell a first sighting from a repeat.
    public static class IntelDesk
    {
        public const double MemorySeconds = 3 * 3600;

        // Listeners: each returns text for the photographer, or "" / null.
        public static readonly List<Func<ReconPhoto, string>> Listeners = new List<Func<ReconPhoto, string>>();
        // Grids a listener wants photographable although the camera would refuse them (own side, wreck): grid id, photographer's side.
        public static readonly List<Func<long, string, bool>> Allowers = new List<Func<long, string, bool>>();

        private static readonly Dictionary<string, ReconPhoto> last = new Dictionary<string, ReconPhoto>();

        public static void Clear()
        {
            Listeners.Clear();
            Allowers.Clear();
            last.Clear();
        }

        // The side's last report of this grid within MemorySeconds, or null.
        public static ReconPhoto Last(string side, long grid)
        {
            ReconPhoto p;
            return last.TryGetValue(side + ":" + grid, out p) && WarNewsSession.Now() - p.Time < MemorySeconds ? p : null;
        }

        public static bool Allow(long grid, string side)
        {
            foreach (var a in Allowers)
                if (a(grid, side))
                    return true;
            return false;
        }

        public static string Report(ReconPhoto p)
        {
            var text = new StringBuilder();
            foreach (var l in Listeners.ToArray())
            {
                try
                {
                    var t = l(p);
                    if (!string.IsNullOrEmpty(t))
                        text.Append(text.Length > 0 ? "\n" : "").Append(t);
                }
                catch (Exception e)
                {
                    WarNewsSession.Log("intel desk: " + e);
                }
            }
            last[p.Side + ":" + p.Grid] = p;
            if (last.Count > 2000)
            {
                var now = WarNewsSession.Now();
                var old = new List<string>();
                foreach (var kv in last)
                    if (now - kv.Value.Time >= MemorySeconds)
                        old.Add(kv.Key);
                foreach (var k in old)
                    last.Remove(k);
            }
            return text.ToString();
        }
    }
}
