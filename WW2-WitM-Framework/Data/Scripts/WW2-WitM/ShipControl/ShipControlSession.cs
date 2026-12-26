using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Utils;
using WW2WitM.FlightAssist;

namespace WW2WitM.ShipControl
{
    // Ship throttle and turning (owner 2026-12-22: "move the ship controls into Framework, the way plane controls are").
    // The server runs every ship whose Ship Control script is 2.0 or later (ShipHelm); the player's own PC reads W/S
    // (ShipThrottleHudSession) and shows the text the server sends. Ships with an older script never ask for the two
    // properties below, so they are left alone: their script still does it all.
    // The script talks to the server through two properties of its block:
    //   WitM-ShipYaw  (float)  get: turn rate to put on the gyros, rad/s; NaN = hands off the gyros
    //   WitM-ShipText (string) get: throttle lines for its screens; null = not ours (NPC ship, control failed)
    //                          set: a throttle command (up, stop, dock...), or "note:" + the script's own lines
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class ShipControlSession : MySessionComponentBase
    {
        const ushort NetChannel = 47281;
        const byte PacketTap = 1, PacketPrefs = 2, PacketHud = 3, PacketStep = 4;
        const int PrefsResendTicks = 600, MaxErrors = 5;

        static ShipControlSession instance;
        bool isServer, hasPlayer, registered;
        int tick, errors, prefsTick;
        byte prefsSent = 255;

        readonly Dictionary<long, ShipHelm> ships = new Dictionary<long, ShipHelm>();
        readonly List<ShipHelm> work = new List<ShipHelm>();
        readonly Dictionary<ulong, byte> prefs = new Dictionary<ulong, byte>();

        // Client: the ship the server last sent text for ("" = that ship is not under Framework control).
        long hudGrid;
        string hudText = "";
        // The throttle lever's sound: click, then bell. Quick steps wait their turn, so each one's bell is heard; a new one
        // fades the bell before it.
        const int LeverGapTicks = 13, LeverMaxWaiting = 4;
        const float LeverFade = 0.85f;    // per tick
        readonly MyEntity3DSoundEmitter[] levers = new MyEntity3DSoundEmitter[3];
        MySoundPair leverSound;
        int leverNow, leverWaiting, leverTick = -LeverGapTicks;

        public override void LoadData()
        {
            instance = this;
            isServer = MyAPIGateway.Multiplayer.IsServer;
            hasPlayer = !MyAPIGateway.Utilities.IsDedicated;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
            ships.Clear();
            foreach (var e in levers)
                if (e != null) e.StopSound(true);
            instance = null;
        }

        public override void UpdateBeforeSimulation()
        {
            tick++;
            if (hasPlayer) UpdateLever();
            if (!isServer)
            {
                SendPrefs();
                return;
            }
            if (!registered && tick % 60 == 1) Register();
            if (ships.Count == 0) return;

            work.Clear();
            work.AddRange(ships.Values);
            foreach (var ship in work)
            {
                try
                {
                    if (!ship.Tick(tick, this)) { ships.Remove(ship.Grid.EntityId); continue; }
                    if (ship.Stepped > 0)
                    {
                        if (ship.Pilot != 0) SendSteps(ship);
                        ship.Stepped = 0;
                    }
                    if (ship.HudDue && ship.Pilot != 0 && tick % 10 == 0)
                    {
                        ship.HudDue = false;
                        SendHud(ship);
                    }
                }
                catch (Exception e) { Failed(ship, e); }
            }
            work.Clear();
        }

        // After a few errors the ship is let go: its script then turns it itself, and W/S are the game's own thrust.
        void Failed(ShipHelm ship, Exception e)
        {
            if (++errors <= 10) Log(ship.Grid.DisplayName + ": " + e);
            if (++ship.Errors < MaxErrors) return;
            try { ship.Break(); } catch { }
        }

        // ---- The script's properties. The game makes a block type's own terminal controls with the first such block, and
        // skips that when something was added before, so this waits for a programmable block. ----

        void Register()
        {
            bool found = false;
            MyAPIGateway.Entities.GetEntities(null, e =>
            {
                var grid = found ? null : e as MyCubeGrid;
                if (grid != null)
                    foreach (var b in grid.GetFatBlocks())
                        if (b is IMyProgrammableBlock) { found = true; break; }
                return false;
            });
            if (!found) return;
            registered = true;

            var yaw = MyAPIGateway.TerminalControls.CreateProperty<float, IMyProgrammableBlock>("WitM-ShipYaw");
            yaw.Getter = b => { var s = ShipOf(b); return s == null || !s.Active ? float.NaN : (float)s.Yaw; };
            yaw.Setter = (b, v) => { };
            MyAPIGateway.TerminalControls.AddControl<IMyProgrammableBlock>(yaw);

            var text = MyAPIGateway.TerminalControls.CreateProperty<string, IMyProgrammableBlock>("WitM-ShipText");
            text.Getter = b =>
            {
                var s = ShipOf(b);
                if (s == null || s.Npc || s.Broken) return null;
                return s.OldScript ? ShipHelm.Marker + "\n! An old Ship Control\nscript is on too:\nturn one off" : s.Text;
            };
            text.Setter = SetText;
            MyAPIGateway.TerminalControls.AddControl<IMyProgrammableBlock>(text);
        }

        ShipHelm ShipOf(IMyTerminalBlock block)
        {
            var pb = block as IMyProgrammableBlock;
            if (pb == null || pb.CubeGrid == null) return null;
            ShipHelm ship;
            if (ships.TryGetValue(pb.CubeGrid.EntityId, out ship))
            {
                ship.Seen(pb, tick);
                return ship;
            }
            try
            {
                ship = new ShipHelm(pb.CubeGrid, pb, tick);
                ships[pb.CubeGrid.EntityId] = ship;
                return ship;
            }
            catch (Exception e)
            {
                if (++errors <= 10) Log("new ship: " + e);
                return null;
            }
        }

        void SetText(IMyTerminalBlock block, string value)
        {
            var ship = ShipOf(block);
            if (ship == null || value == null) return;
            try
            {
                if (value.StartsWith("note:", StringComparison.Ordinal))
                {
                    string notes = value.Substring(5);
                    if (notes != ship.Notes) { ship.Notes = notes; ship.HudDue = true; }
                }
                else if (ship.Active) ship.Command(value);
            }
            catch (Exception e) { Failed(ship, e); }
        }

        // ---- Each player's Settings choices, client to server: 1 = W/S throttle, 2 = A/D turning. ----

        void SendPrefs()
        {
            if (MyAPIGateway.Session.Player == null) return;
            byte now = (byte)((PilotPrefsClient.Current.ShipWs ? 1 : 0) | (PilotPrefsClient.Current.ShipAd ? 2 : 0));
            if (now == prefsSent && ++prefsTick < PrefsResendTicks) return;
            prefsSent = now;
            prefsTick = 0;
            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { PacketPrefs, now }, true);
        }

        public void Prefs(ulong steamId, out bool ws, out bool ad)
        {
            var local = hasPlayer ? MyAPIGateway.Session.Player : null;
            if (local != null && local.SteamUserId == steamId)
            {
                ws = PilotPrefsClient.Current.ShipWs;
                ad = PilotPrefsClient.Current.ShipAd;
                return;
            }
            byte p;
            if (!prefs.TryGetValue(steamId, out p)) p = 3;
            ws = (p & 1) != 0;
            ad = (p & 2) != 0;
        }

        // ---- The player's PC: throttle taps out, the HUD text in. ----

        // The throttle text for the helm on this grid, or null when the Framework does not control that ship.
        public static string HudFor(IMyCubeGrid grid)
        {
            var s = instance;
            return s != null && grid != null && s.hudText.Length > 0 && s.hudGrid == grid.EntityId ? s.hudText : null;
        }

        public static void LeftSeat()
        {
            if (instance != null) instance.hudText = "";
        }

        public static void Tap(int step)
        {
            var s = instance;
            if (s == null) return;
            if (s.isServer)
            {
                var local = MyAPIGateway.Session.Player;
                if (local != null) s.TapFrom(local.SteamUserId, step);
            }
            else MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new[] { PacketTap, (byte)(step > 0 ? 1 : 0) }, true);
        }

        void TapFrom(ulong steamId, int step)
        {
            if (steamId == 0) return;
            foreach (var ship in ships.Values)
                if (ship.Pilot == steamId) { ship.Tap(step); return; }
        }

        void SendHud(ShipHelm ship)
        {
            string text = ship.HudText();
            var local = hasPlayer ? MyAPIGateway.Session.Player : null;
            if (local != null && local.SteamUserId == ship.Pilot)
            {
                hudGrid = ship.Grid.EntityId;
                hudText = text;
                return;
            }
            var body = Encoding.UTF8.GetBytes(text);
            var packet = new byte[body.Length + 9];
            packet[0] = PacketHud;
            Array.Copy(BitConverter.GetBytes(ship.Grid.EntityId), 0, packet, 1, 8);
            Array.Copy(body, 0, packet, 9, body.Length);
            MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, packet, ship.Pilot, true);
        }

        // ---- The throttle lever's sound, for the player at the helm only. ----

        void SendSteps(ShipHelm ship)
        {
            var local = hasPlayer ? MyAPIGateway.Session.Player : null;
            if (local != null && local.SteamUserId == ship.Pilot) HearSteps(ship.Stepped);
            else MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, new[] { PacketStep, (byte)Math.Min(ship.Stepped, 255) }, ship.Pilot, true);
        }

        // The first step sounds at once, up to LeverMaxWaiting more after it.
        void HearSteps(int steps)
        {
            leverWaiting = Math.Min(leverWaiting + steps, tick - leverTick >= LeverGapTicks ? LeverMaxWaiting + 1 : LeverMaxWaiting);
        }

        // 2D and on this PC only.
        void UpdateLever()
        {
            for (int i = 0; i < levers.Length; i++)
                if (i != leverNow && levers[i] != null && levers[i].IsPlaying) levers[i].VolumeMultiplier *= LeverFade;
            if (leverWaiting == 0) return;
            var seat = MyAPIGateway.Session.ControlledObject as IMyShipController;
            if (seat == null) { leverWaiting = 0; return; }
            if (tick - leverTick < LeverGapTicks) return;
            leverWaiting--;
            leverTick = tick;
            leverNow = (leverNow + 1) % levers.Length;
            if (leverSound == null) leverSound = new MySoundPair("WitM_ThrottleLever");
            var e = levers[leverNow];
            if (e == null || e.Entity != seat) levers[leverNow] = e = new MyEntity3DSoundEmitter((MyEntity)seat);
            e.VolumeMultiplier = 1;
            e.PlaySound(leverSound, true, false, true);
        }
        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length < 2) return;
                if (isServer)
                {
                    if (fromServer || sender == 0 || data.Length != 2) return;
                    if (data[0] == PacketTap) TapFrom(sender, data[1] != 0 ? 1 : -1);
                    else if (data[0] == PacketPrefs) prefs[sender] = data[1];
                }
                else if (fromServer && data[0] == PacketStep) HearSteps(data[1]);
                else if (fromServer && data[0] == PacketHud && data.Length >= 9)
                {
                    hudGrid = BitConverter.ToInt64(data, 1);
                    hudText = Encoding.UTF8.GetString(data, 9, data.Length - 9);
                }
            }
            catch (Exception e)
            {
                if (++errors <= 10) Log("message: " + e);
            }
        }

        static void Log(string msg)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Ship Control: " + msg);
        }
    }
}
