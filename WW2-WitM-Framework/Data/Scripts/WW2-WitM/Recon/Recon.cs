using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using SpaceEngineers.Game.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.ReconCamera
{
    [ProtoContract]
    public class ReconPacket
    {
        [ProtoMember(1)] public int Kind;        // 0 start a photo, 1 finish it (3 s later), 2 reply text to the client
        [ProtoMember(2)] public long Camera;
        [ProtoMember(3)] public double X;
        [ProtoMember(4)] public double Y;
        [ProtoMember(5)] public double Z;
        [ProtoMember(6)] public string Text = "";
        [ProtoMember(7)] public bool HasEye;     // the view camera's position (third person sits away from the plane)
        [ProtoMember(8)] public double EyeX;
        [ProtoMember(9)] public double EyeY;
        [ProtoMember(10)] public double EyeZ;
        [ProtoMember(12)] public List<double> Aims;  // more aim directions, x y z each: the game's dot, the screen centre
    }

    [ProtoContract]
    public class ReconMark
    {
        [ProtoMember(1)] public string Side = "";
        [ProtoMember(2)] public long Target;         // the grid the mark follows
        [ProtoMember(3)] public string Key = "";     // target key (cooldowns use the same one)
        [ProtoMember(4)] public string Name = "";    // GPS name shown now
        [ProtoMember(5)] public string What = "";
        [ProtoMember(6)] public string By = "";
        [ProtoMember(7)] public double Created;
        [ProtoMember(8)] public double X;
        [ProtoMember(9)] public double Y;
        [ProtoMember(10)] public double Z;
        [ProtoMember(11)] public List<long> SentTo = new List<long>();
        [ProtoMember(12)] public bool LastSeen;
    }

    [ProtoContract]
    public class ReconTime
    {
        [ProtoMember(1)] public string Key = "";
        [ProtoMember(2)] public double Until;
    }

    [ProtoContract]
    public class ReconCore
    {
        [ProtoMember(1)] public long Id;
        [ProtoMember(2)] public double First;
    }

    [ProtoContract]
    public class ReconState
    {
        [ProtoMember(1)] public List<ReconMark> Marks = new List<ReconMark>();
        [ProtoMember(2)] public List<ReconTime> Cooldowns = new List<ReconTime>();
        [ProtoMember(3)] public List<ReconCore> Cores = new List<ReconCore>();
        [ProtoMember(4)] public int Number;
    }

    // Recon planes and spotting pay, phase 1 (production repo design/plan-recon.md, owner 2026-12-09).
    // A player in a plane with a working Recon Core and Recon Camera presses Take Photo (the camera's toolbar action) while looking at an
    // enemy grid; the client sends its view direction, the server checks plane, range, cone and line of sight, and again 3 s later.
    // A good photo puts a GPS on the target for the photographer's side (follows it for 15 min) and pays by target class.
    // Player targets pay only under the anti-farming rules in plan section 3.1. Every payout goes to the server log.
    // Lives in the Framework so the camera works on its own (owner, 2026-12-19). The campaign (recon points, recon contracts, War News,
    // War Map) is in the MES mod, which links in through ApiId below; without it nothing else changes.
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class Recon : MySessionComponentBase
    {
        // Mod message channel. The Framework sends its API (a Dictionary<string, Delegate>) at start and again whenever "request"
        // arrives; a listener hands its hooks back through API["SetHooks"]. Hooks, all optional, server only:
        //   "KnockedOut"  Func<long, bool>                          grid id: already knocked out, refuse the photo
        //   "Allow"       Func<long, string, bool>                  grid id, photographer's side: photograph it even if own side or knocked out
        //   "Points"      Func<long, int, int>                      identity, SC paid: recon points awarded (0 = none)
        //   "Photo"       Func<Dictionary<string, object>, string>  an accepted photo; returns text added to the reply ("" for none)
        public const long ApiId = 3857490470001;
        public const string CameraSubtype = "WW2-Recon-Camera";
        public const string CoreSubtype = "WW2-Core-Air-Recon";
        private const ushort NetChannel = 47267;     // 47263-47266 used by Flight Assist, deeds, cargo, tank handling
        private const string StateVariable = "WW2-Recon-State";
        private const double Range = 4000;
        private const double ConeDegrees = 3;
        private const double MaxEyeOffset = 300;     // the view may sit this far from the Recon Camera (third person)
        private const double HoldSeconds = 3, HoldLate = 6;
        private const double MinSpeed = 30, MinHeight = 20;
        private const double CameraCooldown = 15;
        private const double TargetCooldown = 3 * 3600, StaticCooldown = 24 * 3600;
        private const double OwnerCooldown = 3 * 3600, PairCooldown = 24 * 3600;
        private const double FollowSeconds = 15 * 60, MarkSeconds = 3 * 3600;
        private const int MinBlocks = 50;
        private const int UpdateTicks = 1800;        // 30 s: move marks
        private const int HoldTicks = 180;

        // MES writes its NpcData under this key on every grid it spawns (MES Spawning/Manipulation/StorageTools.cs).
        private static readonly Guid MesNpcKey = new Guid("29FFD684-13D7-4045-BF76-CD48BF80E36A");

        private static readonly int[] TierPay = { 0, 25000, 50000, 100000, 200000, 300000 };
        private static readonly Dictionary<string, int> Tiers = new Dictionary<string, int>
        {
            { "Truck", 1 }, { "ArmoredCar", 1 }, { "Emplacement", 1 }, { "LightTank", 1 }, { "Fighter", 1 }, { "Recon", 1 },
            { "Miner", 1 }, { "Vehicle", 1 },
            { "MediumTank", 2 }, { "HeavyTank", 2 }, { "Attacker", 2 }, { "Bomber", 2 }, { "UtilityAir", 2 }, { "Corvette", 2 },
            { "UtilityNaval", 2 }, { "Hangar", 2 }, { "Installation", 2 }, { "Base", 2 }, { "Outpost", 2 },
            { "Destroyer", 3 }, { "Submarine", 3 }, { "Factory", 3 },
            { "Cruiser", 4 }, { "HeavyCruiser", 4 },
            { "Battleship", 5 }, { "Carrier", 5 },
        };

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "ArmoredCar", "Armored Car" }, { "LightTank", "Light Tank" }, { "MediumTank", "Medium Tank" }, { "HeavyTank", "Heavy Tank" },
            { "UtilityAir", "Transport Plane" }, { "UtilityNaval", "Cargo Ship" }, { "HeavyCruiser", "Heavy Cruiser" },
            { "Recon", "Recon Plane" }, { "Miner", "Mining Site" },
        };

        // Player cores: class and SCF MaxMass (Framework Data/Cores/*_core.xml, 2026-12-27; -1 = no mass cap).
        private static readonly Dictionary<string, string> CoreClass = new Dictionary<string, string>
        {
            { "WW2-Core-Air-Fighter", "Fighter" }, { "WW2-Core-Air-Recon", "Recon" }, { "WW2-Core-Air-Attacker", "Attacker" },
            { "WW2-Core-Air-Bomber", "Bomber" }, { "WW2-Core-Air-Utility", "UtilityAir" },
            { "WW2-Core-Naval-Utility", "UtilityNaval" }, { "WW2-Core-Naval-Corvette", "Corvette" }, { "WW2-Core-Naval-Destroyer", "Destroyer" },
            { "WW2-Core-Naval-Cruiser", "Cruiser" }, { "WW2-Core-Naval-HeavyCruiser", "HeavyCruiser" },
            { "WW2-Core-Naval-Battleship", "Battleship" }, { "WW2-Core-Naval-Carrier", "Carrier" },
            { "WW2-Core-Ground-Utility", "Truck" }, { "WW2-Core-Ground-ArmoredCar", "ArmoredCar" }, { "WW2-Core-Ground-LightTank", "LightTank" },
            { "WW2-Core-Ground-MediumTank", "MediumTank" }, { "WW2-Core-Ground-HeavyTank", "HeavyTank" },
            { "WW2-Core-Base", "Base" }, { "WW2-Core-Outpost", "Outpost" }, { "WW2-Core-Miner", "Miner" },
        };
        private static readonly Dictionary<string, double> CoreMass = new Dictionary<string, double>
        {
            { "WW2-Core-Air-Fighter", 9750 }, { "WW2-Core-Air-Recon", 12250 }, { "WW2-Core-Air-Attacker", 14050 },
            { "WW2-Core-Air-Bomber", 23250 }, { "WW2-Core-Air-Utility", 101250 },
            { "WW2-Core-Naval-Utility", 1000000 }, { "WW2-Core-Naval-Corvette", 218000 }, { "WW2-Core-Naval-Destroyer", 890000 },
            { "WW2-Core-Naval-Cruiser", 1530000 }, { "WW2-Core-Naval-HeavyCruiser", 2500000 },
            { "WW2-Core-Naval-Battleship", 4000000 }, { "WW2-Core-Naval-Carrier", 4070000 },
            { "WW2-Core-Ground-Utility", 81250 }, { "WW2-Core-Ground-ArmoredCar", 22250 }, { "WW2-Core-Ground-LightTank", 25750 },
            { "WW2-Core-Ground-MediumTank", 46550 }, { "WW2-Core-Ground-HeavyTank", 81750 },
        };

        public static ReconState State = new ReconState();
        // Tests and admins: minimum player-grid age (/witm recon age), extra seconds added to the clock, flight check off.
        public static double MinAgeSeconds = 2 * 3600;
        public static double ClockSkew;
        public static bool SkipFlightCheck;

        private static Recon instance;
        private static Func<long, bool> knockedOut;
        private static Func<long, string, bool> allow;
        private static Func<long, int, int> points;
        private static Func<Dictionary<string, object>, string> photo;
        private bool isServer;
        private int tick;
        private readonly Dictionary<long, Pending> pending = new Dictionary<long, Pending>();
        private readonly Dictionary<long, double> cameraUsed = new Dictionary<long, double>();
        private readonly Dictionary<long, ReconCore> cores = new Dictionary<long, ReconCore>();
        private readonly Dictionary<string, double> cooldowns = new Dictionary<string, double>();
        private readonly List<IMyPlayer> players = new List<IMyPlayer>();
        private readonly List<IMySlimBlock> blocks = new List<IMySlimBlock>();
        private readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        private readonly List<IMyGps> gpsList = new List<IMyGps>();

        // Client: the photo being held.
        private long holdCamera;
        private int holdTick = -1;

        private class Pending
        {
            public long Camera;
            public long Target;
            public double Start;
        }

        // What the server found for a photo.
        public class Target
        {
            public IMyCubeGrid Grid;          // the group's biggest grid
            public bool Npc;
            public string Side = "";          // the target's side
            public long Owner;
            public string Class = "Vehicle";
            public bool Static;
            public string Key = "";           // cooldown and mark key
            public bool NotTarget;            // debris, a wreck, no core: no mark, no pay
            public string Why = "";           // why it pays nothing (empty: it pays)
            public bool Small;                // a player grid lighter than a quarter of its core's mass cap: tier 1
            public bool HookOnly;             // allowed by the Allow hook only: no pay, no mark here
            public double Distance;
        }

        // ---------------- session ----------------

        public override void LoadData()
        {
            instance = this;
            State = new ReconState();
            MinAgeSeconds = 2 * 3600;
            ClockSkew = 0;
            SkipFlightCheck = false;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            MyAPIGateway.Utilities.RegisterMessageHandler(ApiId, OnApiMessage);
        }

        public override void BeforeStart()
        {
            MyAPIGateway.Utilities.SendModMessage(ApiId, Api());
            if (!isServer)
                return;
            Load();
            MyAPIGateway.Entities.GetEntities(null, e => { Track(e); return false; });
            MyAPIGateway.Entities.OnEntityAdd += Track;
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            MyAPIGateway.Utilities.UnregisterMessageHandler(ApiId, OnApiMessage);
            if (isServer)
                MyAPIGateway.Entities.OnEntityAdd -= Track;
            State = new ReconState();
            knockedOut = null;
            allow = null;
            points = null;
            photo = null;
            instance = null;
        }

        // ---------------- link to other mods ----------------

        private void OnApiMessage(object message)
        {
            if (message as string == "request")
                MyAPIGateway.Utilities.SendModMessage(ApiId, Api());
        }

        private Dictionary<string, Delegate> Api()
        {
            return new Dictionary<string, Delegate>
            {
                { "SetHooks", new Action<Dictionary<string, Delegate>>(SetHooks) },
                { "Command", new Func<string[], string>(Command) },
                // Whether a side has a live mark on a grid (the MES mod's War Map hides enemy installations without one).
                { "Marked", new Func<string, long, bool>((side, grid) => State.Marks.Exists(m => m.Side == side && m.Target == grid && Now() - m.Created <= MarkSeconds)) },
                // Tests: a photo phase, the clock, the flying check, player grid age, the number of marks.
                { "Request", new Func<long, int, long, Vector3D, Vector3D?, List<Vector3D>, string>((i, p, c, d, e, m) => Request(i, p, c, d, e, m)) },
                { "Skew", new Action<double>(s => ClockSkew += s) },
                { "FlightCheck", new Action<bool>(on => SkipFlightCheck = !on) },
                { "MinAge", new Action<double>(s => MinAgeSeconds = s) },
                { "Marks", new Func<int>(() => State.Marks.Count) },
            };
        }

        private static void SetHooks(Dictionary<string, Delegate> hooks)
        {
            if (hooks == null)
                return;
            Delegate d;
            knockedOut = hooks.TryGetValue("KnockedOut", out d) ? d as Func<long, bool> : null;
            allow = hooks.TryGetValue("Allow", out d) ? d as Func<long, string, bool> : null;
            points = hooks.TryGetValue("Points", out d) ? d as Func<long, int, int> : null;
            photo = hooks.TryGetValue("Photo", out d) ? d as Func<Dictionary<string, object>, string> : null;
            Log("hooks set: " + string.Join(", ", hooks.Keys));
        }

        public override void SaveData()
        {
            if (isServer)
                Save();
        }

        public override void UpdateAfterSimulation()
        {
            tick++;
            if (MyAPIGateway.Session.Player != null)
                TrackDot();
            if (holdTick >= 0 && tick - holdTick >= HoldTicks)
            {
                holdTick = -1;
                SendRequest(1, holdCamera);
            }
            if (isServer && tick % UpdateTicks == 0)
            {
                try
                {
                    UpdateMarks();
                }
                catch (Exception e)
                {
                    Log("recon marks: " + e);
                }
            }
        }

        // Game time, the clock War News uses (stops while the server is down).
        private static readonly DateTime ClockBase = new DateTime(2081, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static double Now()
        {
            return (MyAPIGateway.Session.GameDateTime - ClockBase).TotalSeconds + ClockSkew;
        }

        private static void Log(string text)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Recon: " + text);
        }

        // "Gray" / "Green" / "": the player's faction is GRAY or GREEN, or their own or their faction's reputation with one is
        // above 500 (/alliance). The same rule as the MES mod's scoreboard.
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
            if (toGray > 500 && toGray >= toGreen)
                return "Gray";
            return toGreen > 500 ? "Green" : "";
        }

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

        // ---------------- toolbar action (every machine) ----------------

        private static bool actionMade;

        public static void MakeAction()
        {
            if (actionMade)
                return;
            actionMade = true;
            var a = MyAPIGateway.TerminalControls.CreateAction<IMyCameraBlock>("WW2_ReconTakePhoto");
            a.Name = new StringBuilder("Take Photo");
            a.Icon = @"Textures\GUI\Icons\Actions\Start.dds";
            a.Enabled = b => b.BlockDefinition.SubtypeId == CameraSubtype;
            a.ValidForGroups = false;
            a.Action = b =>
            {
                if (instance != null && b.BlockDefinition.SubtypeId == CameraSubtype)
                    instance.Press(b.EntityId);
            };
            a.Writer = (b, sb) => sb.Append("Photo");
            MyAPIGateway.TerminalControls.AddAction<IMyCameraBlock>(a);
        }

        private void Press(long camera)
        {
            if (holdTick >= 0)
            {
                MyAPIGateway.Utilities.ShowNotification("Photo already in progress: hold the target in view.", 2000);
                return;
            }
            holdCamera = camera;
            holdTick = tick;
            if (!SendRequest(0, camera))
                holdTick = -1;
        }

        // The game's aiming dot (MyShipController.DrawHud): in a seat it sits where a point 1000 m ahead of the seat lands
        // on screen, and it stays put while that point is behind the view; looking through a camera it is the centre.
        // dotLocal is the dot's direction in view space (forward is -Z), followed every tick like the game does.
        private Vector3D dotLocal = new Vector3D(0, 0, -1);

        private void TrackDot()
        {
            var view = MyAPIGateway.Session.Camera;
            if (view == null)
                return;
            var controller = MyAPIGateway.Session.CameraController;
            var seat = MyAPIGateway.Session.ControlledObject as IMyShipController;
            if (seat == null || controller is IMyCameraBlock || !(controller is IMyEntity))
            {
                dotLocal = new Vector3D(0, 0, -1);
                return;
            }
            var ahead = seat.GetPosition() + 1000.0 * seat.WorldMatrix.Forward;
            var local = Vector3D.TransformNormal(ahead - view.WorldMatrix.Translation, MatrixD.Transpose(view.WorldMatrix));
            if (local.Z < 0)
                dotLocal = Vector3D.Normalize(local);

            // WeaponCore's third-person dot (CoreSystems TargetUiDraw.DrawSelector / InitPointerOffset): fixed on screen,
            // above the centre by default (0.5), moved 0.05 per Ctrl + mouse-wheel step, between -1.25 and 1.25.
            if (!controller.IsInFirstPersonView && MyAPIGateway.Input != null && MyAPIGateway.Gui != null
                && !MyAPIGateway.Gui.ChatEntryVisible && !MyAPIGateway.Gui.IsCursorVisible && MyAPIGateway.Input.IsAnyCtrlKeyPressed())
            {
                int wheel = MyAPIGateway.Input.DeltaMouseScrollWheelValue();
                if (wheel != 0)
                    wcDotY = MathHelper.Clamp(wcDotY + (wheel > 0 ? 0.05f : -0.05f), -1.25f, 1.25f);
            }
        }

        private float wcDotY = 0.5f;

        // WeaponCore's dot in view space; the screen centre in first person or through a camera.
        private Vector3D WcDotLocal()
        {
            var view = MyAPIGateway.Session.Camera;
            var controller = MyAPIGateway.Session.CameraController;
            if (view == null || controller == null || controller.IsInFirstPersonView || controller is IMyCameraBlock)
                return new Vector3D(0, 0, -1);
            double y = wcDotY * 0.075 * Math.Tan(view.FovWithZoom * 0.5);
            return Vector3D.Normalize(new Vector3D(0, y, -0.1));
        }

        // Three aims go to the server, any of them may take the photo: WeaponCore's dot, the game's dot and the
        // screen centre (first person and through the camera they agree). Also the view's position (owner 2026-12-11).
        private bool SendRequest(int kind, long camera)
        {
            var view = MyAPIGateway.Session.Camera;
            if (view == null)
                return false;
            TrackDot();
            var w = view.WorldMatrix;
            var dir = Vector3D.TransformNormal(WcDotLocal(), w);
            var game = Vector3D.TransformNormal(dotLocal, w);
            var centre = w.Forward;
            var eye = w.Translation;
            var packet = new ReconPacket { Kind = kind, Camera = camera, X = dir.X, Y = dir.Y, Z = dir.Z,
                HasEye = true, EyeX = eye.X, EyeY = eye.Y, EyeZ = eye.Z,
                Aims = new List<double> { game.X, game.Y, game.Z, centre.X, centre.Y, centre.Z } };
            var local = MyAPIGateway.Session.Player;
            if (isServer && local != null)
                Handle(local.SteamUserId, packet);
            else
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(packet));
            return true;
        }

        private void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                var packet = MyAPIGateway.Utilities.SerializeFromBinary<ReconPacket>(data);
                if (packet == null)
                    return;
                if (isServer && !fromServer)
                    Handle(sender, packet);
                else if (fromServer && packet.Kind == 2)
                    Show(packet.Text);
            }
            catch (Exception e)
            {
                Log("recon message: " + e);
            }
        }

        private void Show(string text)
        {
            if (text.StartsWith("!"))
            {
                // the start failed: stop the hold
                holdTick = -1;
                text = text.Substring(1);
            }
            // one short notification per line (owner 2026-12-19: one long line ran off the screen)
            foreach (var line in text.Split('\n'))
                if (line.Length > 0)
                    MyAPIGateway.Utilities.ShowNotification(line, 6000);
            MyAPIGateway.Utilities.ShowMessage("Recon", text);
        }

        private void Reply(ulong steamId, string text)
        {
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == steamId)
            {
                Show(text);
                return;
            }
            var packet = new ReconPacket { Kind = 2, Text = text };
            MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, MyAPIGateway.Utilities.SerializeToBinary(packet), steamId);
        }

        private void Handle(ulong steamId, ReconPacket packet)
        {
            if (!isServer || (packet.Kind != 0 && packet.Kind != 1))
                return;
            var identity = MyAPIGateway.Players.TryGetIdentityId(steamId);
            string reply;
            try
            {
                Vector3D? eye = packet.HasEye ? new Vector3D(packet.EyeX, packet.EyeY, packet.EyeZ) : (Vector3D?)null;
                List<Vector3D> more = null;
                if (packet.Aims != null && packet.Aims.Count >= 3)
                {
                    more = new List<Vector3D>();
                    for (int i = 0; i + 2 < packet.Aims.Count && more.Count < 4; i += 3)
                        more.Add(new Vector3D(packet.Aims[i], packet.Aims[i + 1], packet.Aims[i + 2]));
                }
                reply = Request(identity, packet.Kind, packet.Camera, new Vector3D(packet.X, packet.Y, packet.Z), eye, more);
            }
            catch (Exception e)
            {
                Log("recon: " + e);
                reply = "!Photo failed (server error).";
            }
            if (reply != null)
                Reply(steamId, reply);
        }

        // ---------------- server: a photo ----------------

        // Server: phase 0 starts a photo, phase 1 (3 s later) takes it. Returns the reply; a leading "!" ends the client's hold.
        // eye: where the player's view sits (null: the Recon Camera itself). more: other aims from the eye; any one may hit.
        public static string Request(long identity, int phase, long cameraId, Vector3D dir, Vector3D? eye = null, List<Vector3D> more = null)
        {
            if (instance == null || !instance.isServer)
                return null;
            return instance.DoRequest(identity, phase, cameraId, dir, eye, more);
        }

        private string DoRequest(long identity, int phase, long cameraId, Vector3D dir, Vector3D? eye, List<Vector3D> more)
        {
            var now = Now();
            if (phase == 0)
            {
                pending.Remove(identity);
                double used;
                if (cameraUsed.TryGetValue(cameraId, out used) && now - used < CameraCooldown)
                    return "!The camera is still winding on: wait " + Math.Ceiling(CameraCooldown - (now - used)) + " s.";
            }
            string why;
            var camera = CheckPlane(identity, cameraId, out why);
            if (camera == null)
            {
                pending.Remove(identity);
                return "!" + why;
            }
            var side = SideOf(identity);
            var target = FindTarget(camera, eye, dir, more, side, out why);
            if (target == null)
            {
                pending.Remove(identity);
                return "!" + why;
            }
            if (target.NotTarget)
            {
                pending.Remove(identity);
                return "!" + target.Why;
            }
            if (phase == 0)
            {
                pending[identity] = new Pending { Camera = cameraId, Target = target.Grid.EntityId, Start = now };
                return "Hold on the " + (target.Side == side ? "" : "enemy ") + Pretty(target.Class) + " for 3 seconds...";
            }

            Pending p;
            if (!pending.TryGetValue(identity, out p) || p.Camera != cameraId)
                return "!Photo failed: press Take Photo again.";
            pending.Remove(identity);
            if (now - p.Start < HoldSeconds - 0.5 || now - p.Start > HoldLate)
                return "!Photo failed: hold the target in view for 3 seconds.";
            if (p.Target != target.Grid.EntityId)
                return "!Photo failed: the target left your view.";
            cameraUsed[cameraId] = now;
            return TakePhoto(identity, side, target, now);
        }

        // The photographer's plane: seated (or viewing through the camera) on a grid with a working Recon Core and Recon Camera, flying.
        private IMyCameraBlock CheckPlane(long identity, long cameraId, out string why)
        {
            why = "";
            if (SideOf(identity) == "")
            {
                why = "Photo refused: you are not on either side of the war.";
                return null;
            }
            var camera = MyAPIGateway.Entities.GetEntityById(cameraId) as IMyCameraBlock;
            if (camera == null || camera.BlockDefinition.SubtypeId != CameraSubtype)
            {
                why = "Photo refused: no Recon Camera.";
                return null;
            }
            var player = Player(identity);
            var seat = player != null && player.Controller != null ? player.Controller.ControlledEntity as IMyCubeBlock : null;
            Group(camera.CubeGrid);
            if (seat == null || !group.Contains(seat.CubeGrid))
            {
                why = "Photo refused: you must sit in the recon plane.";
                return null;
            }
            if (!camera.IsWorking)
            {
                why = "Photo refused: the Recon Camera is off or damaged (it only works on a Recon Core).";
                return null;
            }
            bool core = false, gearLocked = false;
            foreach (var g in group)
            {
                blocks.Clear();
                g.GetBlocks(blocks, b => b.FatBlock != null);
                foreach (var b in blocks)
                {
                    var f = b.FatBlock as IMyFunctionalBlock;
                    if (f != null && f.BlockDefinition.SubtypeId == CoreSubtype && f.IsFunctional && f.Enabled)
                        core = true;
                    var gear = b.FatBlock as IMyLandingGear;
                    if (gear != null && gear.IsLocked)
                        gearLocked = true;
                }
            }
            blocks.Clear();
            if (!core)
            {
                why = "Photo refused: the plane needs a working Recon Core.";
                return null;
            }
            if (SkipFlightCheck)
                return camera;
            var grid = camera.CubeGrid;
            double speed = grid.Physics != null ? grid.Physics.LinearVelocity.Length() : 0;
            if (gearLocked || speed < MinSpeed || HeightAboveGround(camera.GetPosition()) < MinHeight)
            {
                why = "Photo refused: the plane must be flying (over " + MinSpeed + " m/s, off the ground).";
                return null;
            }
            return camera;
        }

        private static double HeightAboveGround(Vector3D at)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(at);
            if (planet == null)
                return double.MaxValue;
            var surface = planet.GetClosestSurfacePointGlobal(ref at);
            return Vector3D.Distance(at, surface);
        }

        // The nearest enemy grid within range, cone and line of sight; a real target is preferred over debris in front of it.
        // The cone is aimed from the player's view (eye); range and line of sight are measured from the Recon Camera.
        private Target FindTarget(IMyCameraBlock camera, Vector3D? eye, Vector3D dir, List<Vector3D> more, string side, out string why)
        {
            why = "";
            if (!dir.IsValid() || dir.LengthSquared() < 0.5)
            {
                why = "Photo failed: no view direction.";
                return null;
            }
            dir.Normalize();
            var aims = new List<Vector3D> { dir };
            if (more != null)
                foreach (var m in more)
                    if (m.IsValid() && m.LengthSquared() > 0.5)
                        aims.Add(Vector3D.Normalize(m));
            var origin = camera.GetPosition();
            var aimFrom = eye ?? origin;
            double eyeOffset = aimFrom.IsValid() ? Vector3D.Distance(aimFrom, origin) : double.MaxValue;
            if (eyeOffset > MaxEyeOffset)
            {
                why = "Photo failed: your view is too far from the plane.";
                return null;
            }
            var own = new HashSet<long>();
            foreach (var g in group)
                own.Add(g.EntityId);
            var sphere = new BoundingSphereD(origin, Range);
            var found = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
            var seen = new HashSet<long>();
            Target best = null, bestReal = null;
            double cosLimit;
            foreach (var e in found)
            {
                var grid = e as IMyCubeGrid;
                if (grid == null || own.Contains(grid.EntityId) || grid.MarkedForClose || grid.Physics == null)
                    continue;
                var volume = grid.WorldVolume;
                var to = volume.Center - origin;
                double dist = to.Length();
                if (dist > Range || dist < 1)
                    continue;
                var look = volume.Center - aimFrom;
                double lookDist = look.Length();
                if (lookDist < 1)
                    continue;
                // 3 degrees, widened by half the target's angular radius so the hull of a big ship counts, not only its middle.
                double cone = MathHelper.ToRadians(ConeDegrees) + Math.Atan(0.5 * volume.Radius / lookDist);
                cosLimit = Math.Cos(Math.Min(cone, MathHelper.PiOver2));
                double dot = -1;
                foreach (var a in aims)
                    dot = Math.Max(dot, Vector3D.Dot(look / lookDist, a));
                if (dot < cosLimit)
                    continue;
                var main = MainGrid(grid);
                if (!seen.Add(main.EntityId))
                    continue;
                var t = Describe(main);
                if (t == null || t.Side == "")
                    continue;
                // A hook may ask for a grid that is normally refused (a recon contract's downed plane: own side, or a wreck).
                // Such a photo pays nothing here and leaves no mark; the hook's mod pays for it.
                if ((t.Side == side || t.NotTarget) && allow != null && allow(main.EntityId, side))
                {
                    t.HookOnly = true;
                    t.NotTarget = false;
                }
                else if (t.Side == side)
                    continue;
                if (!InSight(origin, grid))
                    continue;
                t.Distance = dist;
                if (best == null || dist < best.Distance)
                    best = t;
                if (!t.NotTarget && (bestReal == null || dist < bestReal.Distance))
                    bestReal = t;
            }
            var pick = bestReal ?? best;
            Group(camera.CubeGrid);
            if (pick == null)
                why = "Photo failed: no enemy in view within " + (Range / 1000) + " km.";
            return pick;
        }

        // Terrain between the camera and the grid's middle or its top half blocks the photo.
        private static bool InSight(Vector3D from, IMyCubeGrid grid)
        {
            var volume = grid.WorldVolume;
            var up = Vector3D.Normalize(volume.Center - from);
            var planet = MyGamePruningStructure.GetClosestPlanet(volume.Center);
            if (planet != null)
                up = Vector3D.Normalize(volume.Center - planet.PositionComp.GetPosition());
            return Clear(from, volume.Center) || Clear(from, volume.Center + up * volume.Radius * 0.5);
        }

        private static bool Clear(Vector3D from, Vector3D to)
        {
            var hits = new List<IHitInfo>();
            MyAPIGateway.Physics.CastRay(from, to, hits);
            foreach (var h in hits)
                if (h.HitEntity is IMyVoxelBase)
                    return false;
            return true;
        }

        // Owner, side, class and whether it can pay at all. Null for a grid nobody at war owns.
        public static Target Describe(IMyCubeGrid main)
        {
            if (instance == null || main == null || main.BigOwners.Count == 0)
                return null;
            var owner = main.BigOwners[0];
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
            var t = new Target { Grid = main, Owner = owner, Static = main.IsStatic };
            if (faction != null && (faction.Tag == "GRAY" || faction.Tag == "GREEN"))
            {
                t.Npc = true;
                t.Side = faction.Tag == "GRAY" ? "Gray" : "Green";
                instance.DescribeNpc(t);
            }
            else if (MyAPIGateway.Players.TryGetSteamId(owner) != 0)
            {
                t.Side = SideOf(owner);
                instance.DescribePlayer(t);
            }
            else
                return null;
            return t;
        }

        private void DescribeNpc(Target t)
        {
            Group(t.Grid);
            bool rc = false, mes = false, wheels = false;
            string cls = null, core = null;
            foreach (var g in group)
            {
                if (g.Storage != null && g.Storage.ContainsKey(MesNpcKey))
                    mes = true;
                if (knockedOut != null && knockedOut(g.EntityId))
                {
                    t.NotTarget = true;
                    t.Why = "Photo refused: that enemy is already knocked out.";
                }
                blocks.Clear();
                g.GetBlocks(blocks, b => b.FatBlock != null);
                foreach (var b in blocks)
                {
                    var remote = b.FatBlock as IMyRemoteControl;
                    if (remote != null && remote.IsFunctional)
                    {
                        rc = true;
                        if (cls == null)
                            cls = PointsClass(remote.CustomData);
                    }
                    if (b.FatBlock is IMyMotorSuspension)
                        wheels = true;
                    string c;
                    if (CoreClass.TryGetValue(b.FatBlock.BlockDefinition.SubtypeId, out c) && b.FatBlock.IsFunctional)
                        core = c;
                }
            }
            blocks.Clear();
            if (cls == "UtilityNaval" && wheels)
                cls = "Truck";
            t.Class = cls ?? core ?? (t.Static ? "Installation" : "Vehicle");
            if (!t.NotTarget && (!rc || !(mes || t.Static)))
            {
                t.NotTarget = true;
                t.Why = "Photo refused: that is wreckage, not a working enemy unit.";
            }
            t.Key = "npc:" + t.Grid.EntityId;
        }

        // The type from the MES behavior on the Remote Control ([TriggerGroups:WW2-Points-Group-{Side}-{Type}]).
        private static string PointsClass(string behavior)
        {
            if (string.IsNullOrEmpty(behavior))
                return null;
            const string tag = "WW2-Points-Group-";
            int i = behavior.IndexOf(tag, StringComparison.Ordinal);
            if (i < 0)
                return null;
            i += tag.Length;
            int dash = behavior.IndexOf('-', i);
            if (dash < 0)
                return null;
            int end = dash + 1;
            while (end < behavior.Length && char.IsLetter(behavior[end]))
                end++;
            var type = behavior.Substring(dash + 1, end - dash - 1);
            return Tiers.ContainsKey(type) ? type : null;
        }

        // Plan 3.1: a working core, a real vehicle, the right size, 2 hours old, owner's side online, outside safe zones.
        private void DescribePlayer(Target t)
        {
            Group(t.Grid);
            IMyFunctionalBlock core = null;
            int count = 0;
            bool weapon = false, moves = false, controlled = false;
            double mass = 0;
            var online = OnlineIdentities();
            foreach (var g in group)
            {
                count += ((MyCubeGrid)g).BlocksCount;
                if (g.Physics != null && !g.IsStatic)
                    mass += g.Physics.Mass;
                blocks.Clear();
                g.GetBlocks(blocks, b => b.FatBlock != null);
                foreach (var b in blocks)
                {
                    var f = b.FatBlock;
                    if (CoreClass.ContainsKey(f.BlockDefinition.SubtypeId))
                    {
                        var fb = f as IMyFunctionalBlock;
                        if (fb != null && fb.IsFunctional && fb.Enabled && core == null)
                            core = fb;
                    }
                    if (f.IsWorking && (f is IMyUserControllableGun || (f is IMyConveyorSorter
                        && f.BlockDefinition.SubtypeId.IndexOf("Sorter", StringComparison.OrdinalIgnoreCase) < 0)))
                        weapon = true;
                    if (f.IsWorking && (f is IMyThrust || f is IMyMotorSuspension || f.BlockDefinition.TypeIdString == "MyObjectBuilder_HydrogenEngine"))
                        moves = true;
                    var seat = f as IMyShipController;
                    if (seat != null && seat.IsUnderControl)
                        controlled = true;
                }
            }
            blocks.Clear();
            if (core == null)
            {
                t.NotTarget = true;
                t.Why = "Photo refused: that grid has no working Ship Core.";
                t.Key = "grid:" + t.Grid.EntityId;
                return;
            }
            var sub = core.BlockDefinition.SubtypeId;
            t.Class = CoreClass[sub];
            t.Key = "core:" + core.EntityId;
            bool installation = t.Class == "Base" || t.Class == "Outpost" || t.Class == "Miner";
            t.Static = installation || t.Static;
            double cap;
            if (!installation && CoreMass.TryGetValue(sub, out cap) && cap > 0 && mass < cap / 4)
                t.Small = true;

            if (count < MinBlocks || (!installation && (!weapon || !moves)))
                t.Why = "No pay: that grid is a shell, not a real vehicle (needs " + MinBlocks + " blocks, a working weapon and a working engine).";
            else if (Age(core.EntityId) < MinAgeSeconds)
                t.Why = "No pay: that grid is less than " + Math.Round(MinAgeSeconds / 3600, 1) + " hours old.";
            else if (!controlled && !SideOnline(t.Owner, online))
                t.Why = "No pay: nobody in the owner's faction is online.";
            else if (InSafeZone(t.Grid.WorldVolume.Center))
                t.Why = "No pay: that grid is in a safe zone.";
        }

        private double Age(long coreId)
        {
            ReconCore c;
            if (!cores.TryGetValue(coreId, out c))
            {
                c = new ReconCore { Id = coreId, First = Now() };
                cores[coreId] = c;
            }
            return Now() - c.First;
        }

        private HashSet<long> OnlineIdentities()
        {
            var set = new HashSet<long>();
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players);
            foreach (var p in players)
                set.Add(p.IdentityId);
            players.Clear();
            return set;
        }

        private static bool SideOnline(long owner, HashSet<long> online)
        {
            if (online.Contains(owner))
                return true;
            var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
            if (faction == null)
                return false;
            foreach (var id in faction.Members.Keys)
                if (online.Contains(id))
                    return true;
            return false;
        }

        private static bool InSafeZone(Vector3D at)
        {
            bool inside = false;
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var zone = e as MySafeZone;
                if (inside || zone == null || !zone.Enabled)
                    return false;
                var m = zone.PositionComp.WorldMatrixRef;
                if (zone.Shape == MySafeZoneShape.Sphere)
                    inside = Vector3D.DistanceSquared(m.Translation, at) <= zone.Radius * zone.Radius;
                else
                {
                    var local = Vector3D.TransformNormal(at - m.Translation, MatrixD.Transpose(m));
                    var half = zone.Size * 0.5f;
                    inside = Math.Abs(local.X) <= half.X && Math.Abs(local.Y) <= half.Y && Math.Abs(local.Z) <= half.Z;
                }
                return false;
            });
            return inside;
        }

        // ---------------- pay and mark ----------------

        private string TakePhoto(long identity, string side, Target t, double now)
        {
            var what = Pretty(t.Class);
            if (t.NotTarget)
                return t.Why;
            if (t.HookOnly)
            {
                Log("recon: " + PlayerName(identity) + " (" + side + ") photographed " + Owner(t) + " " + t.Class + " '" + t.Grid.CustomName
                    + "' for another mod, no pay here");
                return "Photo: " + (t.Side == side ? "" : "enemy ") + what + "." + Event(identity, side, t, 0);
            }
            var targetKey = side + ":" + t.Key;
            string reason = t.Why;
            if (reason == "" && Cooling("tgt:" + targetKey, now))
                reason = "No pay: your side photographed that " + what + " in the last " + (t.Static ? "24" : "3") + " hours. Mark refreshed.";
            if (reason == "" && !t.Npc && Cooling("own:" + side + ":" + t.Owner, now))
                reason = "No pay: that enemy player's grids were photographed by your side in the last 3 hours. Mark refreshed.";
            if (reason == "" && !t.Npc && Cooling("pair:" + identity + ":" + t.Owner, now))
                reason = "No pay: you were paid for that enemy player in the last 24 hours. Mark refreshed.";

            Mark(identity, side, t, targetKey, now);
            if (reason != "")
            {
                Log("recon: " + PlayerName(identity) + " photographed " + Owner(t) + " " + t.Class + " '" + t.Grid.CustomName + "', no pay (" + reason + ")");
                return reason + Event(identity, side, t, 0);
            }

            int tier;
            if (!Tiers.TryGetValue(t.Class, out tier))
                tier = 1;
            if (t.Small)
                tier = 1;
            int pay = TierPay[tier];
            cooldowns["tgt:" + targetKey] = now + (t.Static ? StaticCooldown : TargetCooldown);
            if (!t.Npc)
            {
                cooldowns["own:" + side + ":" + t.Owner] = now + OwnerCooldown;
                cooldowns["pair:" + identity + ":" + t.Owner] = now + PairCooldown;
            }
            MyAPIGateway.Players.RequestChangeBalance(identity, pay);
            int awarded = 0;
            if (points != null)
            {
                try
                {
                    awarded = points(identity, pay);
                }
                catch (Exception e)
                {
                    Log("points hook: " + e);
                }
            }
            Log("recon payout: " + PlayerName(identity) + " (" + side + ") photographed " + Owner(t) + " " + t.Class
                + " '" + t.Grid.CustomName + "' for " + pay + " SC, " + awarded + " recon points");
            return "Photo: enemy " + what + ". +" + pay.ToString("N0") + " SC"
                + (awarded > 0 ? ", " + awarded + " recon point" + (awarded == 1 ? "" : "s") : "") + "." + Event(identity, side, t, pay);
        }

        // Tells the Photo hook about an accepted photo; its text is added to the reply.
        private static string Event(long identity, string side, Target t, int pay)
        {
            if (photo == null)
                return "";
            try
            {
                var e = new Dictionary<string, object>
                {
                    { "Identity", identity }, { "Side", side }, { "Grid", t.Grid.EntityId }, { "TargetSide", t.Side }, { "Class", t.Class },
                    { "Npc", t.Npc }, { "Static", t.Static }, { "Pay", pay }, { "Position", t.Grid.WorldVolume.Center },
                };
                var text = photo(e);
                return string.IsNullOrEmpty(text) ? "" : "\n" + text;
            }
            catch (Exception e)
            {
                Log("photo hook: " + e);
                return "";
            }
        }

        private bool Cooling(string key, double now)
        {
            double until;
            return cooldowns.TryGetValue(key, out until) && until > now;
        }

        private static string Owner(Target t)
        {
            return t.Npc ? t.Side + " NPC" : "player " + PlayerName(t.Owner) + " (" + t.Side + ")";
        }

        public static string Pretty(string cls)
        {
            string name;
            return Names.TryGetValue(cls, out name) ? name : cls;
        }

        // New mark, or the side's existing mark on that target refreshed (new time, follows again for 15 minutes).
        private void Mark(long identity, string side, Target t, string key, double now)
        {
            var mark = State.Marks.Find(m => m.Side == side && m.Key == key);
            if (mark != null)
                RemoveGps(mark);
            else
            {
                mark = new ReconMark { Side = side, Key = key };
                State.Marks.Add(mark);
            }
            mark.Target = t.Grid.EntityId;
            mark.What = Pretty(t.Class);
            mark.By = PlayerName(identity);
            mark.Created = now;
            mark.LastSeen = false;
            var pos = t.Grid.WorldVolume.Center;
            mark.X = pos.X;
            mark.Y = pos.Y;
            mark.Z = pos.Z;
            var name = "Recon " + MyAPIGateway.Session.GameDateTime.ToString("HH:mm") + ": enemy " + mark.What;
            if (State.Marks.Exists(m => m != mark && m.Name == name))
                name += " (" + (++State.Number) + ")";
            mark.Name = name;
            SendMark(mark, true);
        }

        private void UpdateMarks()
        {
            var now = Now();
            for (int i = State.Marks.Count - 1; i >= 0; i--)
            {
                var m = State.Marks[i];
                var grid = MyAPIGateway.Entities.GetEntityById(m.Target) as IMyCubeGrid;
                if (now - m.Created > MarkSeconds || grid == null || grid.MarkedForClose)
                {
                    RemoveGps(m);
                    State.Marks.RemoveAt(i);
                    continue;
                }
                bool moved = false;
                if (now - m.Created <= FollowSeconds)
                {
                    var pos = grid.WorldVolume.Center;
                    moved = Vector3D.DistanceSquared(pos, new Vector3D(m.X, m.Y, m.Z)) > 25;
                    m.X = pos.X;
                    m.Y = pos.Y;
                    m.Z = pos.Z;
                }
                else if (!m.LastSeen)
                {
                    m.LastSeen = true;
                    moved = true;
                }
                if (moved)
                    RemoveGps(m);
                SendMark(m, moved);
            }
        }

        // Puts the mark on every online player of the side who doesn't have it yet (all of them when it moved).
        private void SendMark(ReconMark m, bool all)
        {
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players);
            foreach (var p in players)
            {
                if (SideOf(p.IdentityId) != m.Side || (!all && m.SentTo.Contains(p.IdentityId)))
                    continue;
                RemoveGpsFrom(p.IdentityId, m.Name);
                var desc = (m.LastSeen ? "Last seen " : "Following ") + "enemy " + m.What + ", photographed by " + m.By + ".";
                var gps = MyAPIGateway.Session.GPS.Create(m.Name, desc, new Vector3D(m.X, m.Y, m.Z), true, false);
                gps.GPSColor = m.Side == "Gray" ? new Color(125, 150, 185) : new Color(140, 215, 105);
                MyAPIGateway.Session.GPS.AddGps(p.IdentityId, gps);
                if (!m.SentTo.Contains(p.IdentityId))
                    m.SentTo.Add(p.IdentityId);
            }
            players.Clear();
        }

        private void RemoveGps(ReconMark m)
        {
            foreach (var id in m.SentTo)
                RemoveGpsFrom(id, m.Name);
            m.SentTo.Clear();
        }

        private void RemoveGpsFrom(long identity, string name)
        {
            gpsList.Clear();
            MyAPIGateway.Session.GPS.GetGpsList(identity, gpsList);
            foreach (var g in gpsList)
                if (g.Name == name)
                    MyAPIGateway.Session.GPS.RemoveGps(identity, g.Hash);
            gpsList.Clear();
        }

        // ---------------- core ages ----------------

        private void Track(IMyEntity e)
        {
            var grid = e as IMyCubeGrid;
            if (grid == null)
                return;
            var list = new List<IMySlimBlock>();
            grid.GetBlocks(list, b => b.FatBlock != null && CoreClass.ContainsKey(b.FatBlock.BlockDefinition.SubtypeId));
            foreach (var b in list)
                Seen(b.FatBlock.EntityId);
            grid.OnBlockAdded += OnBlockAdded;
        }

        private void OnBlockAdded(IMySlimBlock b)
        {
            if (b.FatBlock != null && CoreClass.ContainsKey(b.FatBlock.BlockDefinition.SubtypeId))
                Seen(b.FatBlock.EntityId);
        }

        private void Seen(long id)
        {
            if (!cores.ContainsKey(id))
                cores[id] = new ReconCore { Id = id, First = Now() };
        }

        // ---------------- admin, save ----------------

        // Server: /witm recon of the MES mod (admins only, checked there) through the API's "Command".
        public static string Command(string[] words)
        {
            if (instance == null)
                return "Recon is not running.";
            var sub = words.Length > 2 ? words[2].ToLowerInvariant() : "";
            if (sub == "age" && words.Length == 4)
            {
                double minutes;
                if (!double.TryParse(words[3], out minutes) || minutes < 0)
                    return "/witm recon age <minutes>";
                MinAgeSeconds = minutes * 60;
                return "Player grids now pay once they are " + minutes + " minutes old (until the next restart; normal is 120).";
            }
            if (sub == "reset")
            {
                foreach (var m in State.Marks)
                    instance.RemoveGps(m);
                State.Marks.Clear();
                instance.cooldowns.Clear();
                instance.cameraUsed.Clear();
                return "Recon marks and cooldowns cleared.";
            }
            var now = Now();
            int active = 0;
            foreach (var kv in instance.cooldowns)
                if (kv.Value > now)
                    active++;
            return "Recon: " + State.Marks.Count + " marks, " + active + " cooldowns, " + instance.cores.Count + " cores tracked, player grids pay from "
                + Math.Round(MinAgeSeconds / 60) + " minutes old.\n/witm recon age <minutes>   /witm recon reset";
        }

        private void Load()
        {
            try
            {
                string text;
                if (MyAPIGateway.Utilities.GetVariable(StateVariable, out text) && !string.IsNullOrEmpty(text))
                    State = MyAPIGateway.Utilities.SerializeFromBinary<ReconState>(Convert.FromBase64String(text)) ?? new ReconState();
            }
            catch (Exception e)
            {
                Log("recon load: " + e);
                State = new ReconState();
            }
            cooldowns.Clear();
            foreach (var c in State.Cooldowns)
                cooldowns[c.Key] = c.Until;
            cores.Clear();
            foreach (var c in State.Cores)
                cores[c.Id] = c;
        }

        private void Save()
        {
            var now = Now();
            State.Cooldowns.Clear();
            foreach (var kv in cooldowns)
                if (kv.Value > now)
                    State.Cooldowns.Add(new ReconTime { Key = kv.Key, Until = kv.Value });
            State.Cores.Clear();
            foreach (var c in cores.Values)
                if (MyAPIGateway.Entities.EntityExists(c.Id))
                    State.Cores.Add(c);
            MyAPIGateway.Utilities.SetVariable(StateVariable, Convert.ToBase64String(MyAPIGateway.Utilities.SerializeToBinary(State)));
        }

        // ---------------- helpers ----------------

        private void Group(IMyCubeGrid grid)
        {
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
            if (group.Count == 0)
                group.Add(grid);
        }

        private IMyCubeGrid MainGrid(IMyCubeGrid grid)
        {
            Group(grid);
            IMyCubeGrid best = grid;
            foreach (var g in group)
                if (((MyCubeGrid)g).BlocksCount > ((MyCubeGrid)best).BlocksCount)
                    best = g;
            return best;
        }

        private IMyPlayer Player(long identity)
        {
            players.Clear();
            MyAPIGateway.Players.GetPlayers(players, p => p.IdentityId == identity);
            var p0 = players.Count > 0 ? players[0] : null;
            players.Clear();
            return p0;
        }

        private static string PlayerName(long identity)
        {
            var list = new List<IMyIdentity>();
            MyAPIGateway.Players.GetAllIdentites(list, i => i.IdentityId == identity);
            return list.Count > 0 ? list[0].DisplayName : "Unknown";
        }
    }

    // Makes the Take Photo toolbar action once the first Recon Camera exists (the game has made the camera's own controls by then).
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_CameraBlock), false, Recon.CameraSubtype)]
    public class ReconCameraLogic : MyGameLogicComponent
    {
        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            try
            {
                Recon.MakeAction();
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Recon: action: " + e);
            }
        }
    }
}
