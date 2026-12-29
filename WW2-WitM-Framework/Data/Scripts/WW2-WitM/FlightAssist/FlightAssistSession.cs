using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.FlightAssist
{
    // Flight Assist for player planes: runs on the server (and in single player); see audits/mes-2026-10-11-flight-assist-mod-applied.md.
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class FlightAssistSession : MySessionComponentBase
    {
        const ushort NetChannel = 47263;
        const byte PacketCommand = 1;
        const byte PacketReply = 2;
        // The assist's turn and slide limits also hold for a pilot who turned it off; false = then the plane flies like any ship.
        const bool LimitsWithAssistOff = true;
        const byte PacketStickState = 4;   // 3 is the virtual stick, 8 the mouse aim point
        const byte PacketThrottle = 5;   // 6 was the throttle notification, now the HUD readout
        // The pilot's own settings (PilotPrefs), client to server, on load, on change and every PrefsResendTicks.
        const byte PacketPrefs = 7;
        const int PrefsResendTicks = 600;
        const byte CmdStatus = 0, CmdOn = 1, CmdOff = 2, CmdToggle = 3, CmdLog = 4, CmdServerOn = 5, CmdServerOff = 6;
        // Sandbox variables, saved with the world: pilots who turned it off (Steam IDs, comma-separated), and the admin switch.
        const string OffVariable = "WitM-FlightAssistOff";
        const string ServerOffVariable = "WitM-FlightAssistServerOff";
        const int ScanTicks = 10;
        const int CheckTicks = 120;
        const string AirCorePrefix = "WW2-Core-Air-";
        const string GroundCorePrefix = "WW2-Core-Ground-";
        const string NavalCorePrefix = "WW2-Core-Naval-";
        static readonly Guid MesNpcDataKey = new Guid("29FFD684-13D7-4045-BF76-CD48BF80E36A");
        static readonly Guid MesBehaviorKey = new Guid("FF814A67-AEC3-4DF0-ADC4-A9B239FA954F");

        bool isServer;
        bool chatHooked;
        bool loadCleanupDone;
        bool serverOff;
        int tick;
        int errors;
        MouseAimClient stickClient;
        VirtualStickClient vstickClient;
        KeysOnlyClient keysClient;
        // Client: what the server last said (stick in use, keys fly the plane, this plane takes the throttle keys).
        bool stickOn, stickKeys, planeThrottle, gripOn;
        int readoutTick;
        // Client: ticks since the server said the assist engaged (the side grip fades in as on the server).
        int gripTicks;
        int prefsTick;

        readonly List<Plane> planes = new List<Plane>();
        readonly Dictionary<long, Plane> planeByGrid = new Dictionary<long, Plane>();
        readonly HashSet<ulong> assistOff = new HashSet<ulong>();
        readonly HashSet<ulong> logOn = new HashSet<ulong>();
        readonly Dictionary<ulong, PilotPrefs> prefsBySteam = new Dictionary<ulong, PilotPrefs>();
        readonly List<IMyPlayer> players = new List<IMyPlayer>();
        readonly List<IMyCubeGrid> groupGrids = new List<IMyCubeGrid>();
        readonly List<IMySlimBlock> blockScratch = new List<IMySlimBlock>();
        readonly Queue<IMyCubeGrid> addedGrids = new Queue<IMyCubeGrid>();
        readonly MyIni ini = new MyIni();
        readonly Dictionary<long, AssistSettings> settingsCache = new Dictionary<long, AssistSettings>();
        readonly Dictionary<long, string> settingsText = new Dictionary<long, string>();
        readonly Dictionary<long, ControlSettings> controlsCache = new Dictionary<long, ControlSettings>();
        readonly Dictionary<long, string> controlsText = new Dictionary<long, string>();

        public override void LoadData()
        {
            isServer = MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NetChannel, OnMessage);
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
                chatHooked = true;
                stickClient = new MouseAimClient();
                vstickClient = new VirtualStickClient();
                keysClient = new KeysOnlyClient();
                PilotPrefsClient.Load();
                PilotPrefsClient.Changed += ApplyStickChoice;
            }
            if (isServer)
                MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
        }

        protected override void UnloadData()
        {
            try
            {
                MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NetChannel, OnMessage);
                if (chatHooked)
                {
                    MyAPIGateway.Utilities.MessageEnteredSender -= OnChat;
                    PilotPrefsClient.Unload();
                }
                if (isServer)
                {
                    MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
                    foreach (var p in planes)
                        p.ReleaseAll();
                }
            }
            catch (Exception e)
            {
                Log("unload: " + e);
            }
            planes.Clear();
            planeByGrid.Clear();
        }

        public override void UpdateBeforeSimulation()
        {
            if (stickClient != null)
            {
                try
                {
                    SendPrefs();
                    var packet = PilotPrefsClient.Current.FreeMouse ? keysClient.Update(isServer)
                        : PilotPrefsClient.Current.Mouse == PilotPrefs.VirtualStickMode ? vstickClient.Update(isServer) : stickClient.Update(isServer);
                    if (packet != null)
                    {
                        if (isServer)
                            SetStick(MyAPIGateway.Session.Player != null ? MyAPIGateway.Session.Player.SteamUserId : 0, packet);
                        else
                            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, packet, false);
                    }
                }
                catch (Exception e)
                {
                    if (++errors <= 5)
                        Log("stick: " + e);
                    stickClient.Active = false;
                    vstickClient.Active = false;
                    keysClient.Active = false;
                }
                try
                {
                    // The plane's thrust for the throttle HUD (ShipThrottleHudSession), twice a second.
                    if (++readoutTick % 10 == 0)
                        PlaneThrottleReadout.Percent = planeThrottle ? MouseAimClient.ThrustPercent() : -1;
                    int notches = stickClient.ReadWheel() + stickClient.ReadThrottleKeys(planeThrottle, PilotPrefsClient.Current.AssistOn);
                    if (notches != 0)
                    {
                        if (isServer)
                            SetThrottle(MyAPIGateway.Session.Player != null ? MyAPIGateway.Session.Player.SteamUserId : 0, notches);
                        else
                            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { PacketThrottle, (byte)(sbyte)notches }, true);
                    }
                }
                catch (Exception e)
                {
                    if (++errors <= 5)
                        Log("wheel: " + e);
                }
            }
            if (!isServer)
            {
                ClientSideGrip();
                return;
            }
            try
            {
                tick++;
                if (!loadCleanupDone)
                {
                    loadCleanupDone = true;
                    LoadChoices();
                    var all = new HashSet<IMyEntity>();
                    MyAPIGateway.Entities.GetEntities(all, e => e is IMyCubeGrid);
                    foreach (var e in all)
                        addedGrids.Enqueue((IMyCubeGrid)e);
                }
                if (addedGrids.Count > 0)
                    CleanupAddedGrids();

                if (tick % ScanTicks == 0)
                    ScanPilots();

                for (int i = planes.Count - 1; i >= 0; i--)
                {
                    var p = planes[i];
                    p.Prefs = PrefsFor(p.PilotSteamId);
                    bool allowed = !serverOff && !OffFor(p.PilotSteamId);
                    if (!p.Tick(allowed, allowed && p.Prefs.AssistOn, allowed && LimitsWithAssistOff, logOn.Contains(p.PilotSteamId)))
                        DropAt(i);
                    else
                        SyncStickShown(p, p.Engaged && (p.Settings.MouseAim || p.Prefs.FreeMouse) && p.Prefs.AssistOn, true, p.Eligible && allowed && p.Controls.ScrollThrottle, p.Engaged && p.Flying);
                }
            }
            catch (Exception e)
            {
                if (++errors <= 5)
                    Log("update: " + e);
                foreach (var p in planes)
                {
                    try { p.ReleaseAll(); } catch { }
                }
                planes.Clear();
                planeByGrid.Clear();
            }
        }

        // The pilot's client, for planes it simulates itself: the same side grip as the server gives (Plane.SideGrip).
        void ClientSideGrip()
        {
            var c = gripOn ? MyAPIGateway.Session.ControlledObject as IMyShipController : null;
            if (c == null || c.CubeGrid == null || c.CubeGrid.Physics == null || c.CubeGrid.Physics.IsStatic)
            {
                gripTicks = 0;
                return;
            }
            double share = AssistFeel.Share(gripTicks * Plane.Dt);
            gripTicks++;
            if (c.GetNaturalGravity().LengthSquared() > 0.01)
                Plane.SideGrip(c.CubeGrid, c.WorldMatrix, c.GetShipVelocities().LinearVelocity, share);
        }

        void DropAt(int i)
        {
            var p = planes[i];
            p.ReleaseAll();
            SyncStickShown(p, false, false, false, false);
            planeByGrid.Remove(p.Grid.EntityId);
            if (p.Controller != null)
            {
                settingsCache.Remove(p.Controller.EntityId);
                settingsText.Remove(p.Controller.EntityId);
                controlsCache.Remove(p.Controller.EntityId);
                controlsText.Remove(p.Controller.EntityId);
            }
            if (p.Core != null)
            {
                controlsCache.Remove(p.Core.EntityId);
                controlsText.Remove(p.Core.EntityId);
            }
            planes.RemoveAtFast(i);
        }

        void ScanPilots()
        {
            foreach (var p in planes)
                p.SeenThisScan = false;

            players.Clear();
            MyAPIGateway.Players.GetPlayers(players);
            foreach (var player in players)
            {
                if (player == null || player.IsBot || player.SteamUserId == 0 || player.Controller == null)
                    continue;
                var controller = player.Controller.ControlledEntity as IMyShipController;
                if (controller == null || controller.CubeGrid == null || !controller.IsUnderControl || !controller.CanControlShip)
                    continue;
                var grid = controller.CubeGrid;
                // Only the seat the engine lets fly the grid group; a gunner or co-pilot seat never becomes the pilot.
                var flying = grid.ControlSystem != null && grid.ControlSystem.CurrentShipController != null
                    ? grid.ControlSystem.CurrentShipController.Entity as IMyShipController : null;
                if (flying != null && flying.EntityId != controller.EntityId)
                    continue;
                Plane plane;
                if (!planeByGrid.TryGetValue(grid.EntityId, out plane))
                {
                    plane = new Plane { Grid = grid, Controller = controller, PilotSteamId = player.SteamUserId };
                    planeByGrid[grid.EntityId] = plane;
                    planes.Add(plane);
                    Check(plane);
                }
                else if (plane.SeenThisScan)
                {
                    continue;
                }
                else if (plane.Controller != controller || plane.PilotSteamId != player.SteamUserId)
                {
                    plane.ReleaseAll();
                    SyncStickShown(plane, false, false, false, false);
                    plane.Controller = controller;
                    plane.PilotSteamId = player.SteamUserId;
                    Check(plane);
                }
                else if (tick >= plane.NextCheckTick)
                {
                    Check(plane);
                }
                plane.SeenThisScan = true;
            }
            players.Clear();

            for (int i = planes.Count - 1; i >= 0; i--)
                if (!planes[i].SeenThisScan)
                    DropAt(i);
        }

        // Opt-in: an air core on the grid group, or a [Flight Assist] section in the cockpit; never ground/naval cores or NPC grids.
        void Check(Plane plane)
        {
            plane.NextCheckTick = tick + CheckTicks;
            var grid = plane.Grid;
            // MES's NpcData tag travels in blueprints and Player prefabs, so ownership and an active MES behavior decide, not that tag.
            bool air = false, surface = false, mes = false;

            groupGrids.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, groupGrids);
            if (groupGrids.Count == 0)
                groupGrids.Add(grid);
            if (!plane.Engaged)
                plane.Gyros.Clear();
            plane.Core = null;
            MatrixD cockpit = plane.Controller.WorldMatrix;
            plane.Throttle.BeginCollect();
            foreach (var g in groupGrids)
            {
                blockScratch.Clear();
                g.GetBlocks(blockScratch, b => b.FatBlock != null);
                foreach (var slim in blockScratch)
                {
                    var block = slim.FatBlock;
                    string subtype = block.BlockDefinition.SubtypeId;
                    if (subtype.StartsWith(AirCorePrefix, StringComparison.Ordinal))
                    {
                        air = true;
                        var core = block as IMyTerminalBlock;
                        if (core != null && (plane.Core == null || g == grid))
                            plane.Core = core;
                    }
                    else if (subtype.StartsWith(GroundCorePrefix, StringComparison.Ordinal) || subtype.StartsWith(NavalCorePrefix, StringComparison.Ordinal))
                        surface = true;
                    var rc = block as IMyRemoteControl;
                    string behavior;
                    if (rc != null && rc.Storage != null && rc.Storage.TryGetValue(MesBehaviorKey, out behavior) && !string.IsNullOrEmpty(behavior))
                        mes = true;
                    var gyro = block as IMyGyro;
                    if (gyro != null && g == grid && !plane.Engaged)
                        plane.Gyros.Add(gyro);
                    var thrust = block as IMyThrust;
                    if (thrust != null)
                        plane.Throttle.Collect(thrust, cockpit);
                }
            }
            blockScratch.Clear();
            groupGrids.Clear();

            plane.Throttle.EndCollect();
            bool section = ReadSettings(plane);
            ReadControls(plane);
            bool npcOwned = false;
            foreach (var owner in grid.BigOwners)
                if (owner != 0 && MyAPIGateway.Players.TryGetSteamId(owner) == 0)
                    npcOwned = true;

            if (surface) { plane.Eligible = false; plane.Reason = "not a plane (ground or naval core)"; }
            else if (mes || npcOwned) { plane.Eligible = false; plane.Reason = "NPC grid (MES autopilot)"; }
            else if (!air && !section) { plane.Eligible = false; plane.Reason = "no air core and no [Flight Assist] section in the cockpit"; }
            else if (plane.Gyros.Count == 0) { plane.Eligible = false; plane.Reason = "no gyro on the plane's main grid"; }
            else { plane.Eligible = true; plane.Reason = air ? "air core" : "[Flight Assist] section"; }
            if (!plane.Eligible && plane.Engaged)
                plane.Release();
        }

        public override void Draw()
        {
            if (stickClient == null)
                return;
            try
            {
                stickClient.Draw();
                vstickClient.Draw();
            }
            catch (Exception e)
            {
                if (++errors <= 5)
                    Log("stick draw: " + e);
                stickClient.Active = false;
                vstickClient.Active = false;
            }
        }

        PilotPrefs PrefsFor(ulong steamId)
        {
            PilotPrefs prefs;
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == steamId && stickClient != null)
                return PilotPrefsClient.Current;
            return prefsBySteam.TryGetValue(steamId, out prefs) ? prefs : PilotPrefs.Default;
        }

        // Client: the pilot's settings to the server when they change, and now and then (a restarted server forgets them).
        void SendPrefs()
        {
            if (isServer || MyAPIGateway.Session.Player == null)
                return;
            if (!PilotPrefsClient.Dirty && ++prefsTick < PrefsResendTicks)
                return;
            PilotPrefsClient.Dirty = false;
            prefsTick = 0;
            MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, PilotPrefsClient.Current.Packet(PacketPrefs), true);
        }

        // Client: the server's stick state to whichever stick the pilot chose (again when the choice changes).
        void SetStickState(bool shown, bool keys, bool throttle, bool grip)
        {
            gripOn = grip;
            stickOn = shown;
            stickKeys = keys;
            planeThrottle = throttle;
            ApplyStickChoice();
        }

        void ApplyStickChoice()
        {
            if (stickClient == null)
                return;
            bool free = PilotPrefsClient.Current.FreeMouse;
            bool v = PilotPrefsClient.Current.Mouse == PilotPrefs.VirtualStickMode;
            stickClient.SetActive(stickOn && !free && !v, stickKeys);
            vstickClient.SetActive(stickOn && !free && v, stickKeys);
            keysClient.Active = stickOn && free;
        }

        // Aim packet (MouseAimClient) or virtual stick packet (VirtualStickClient) from the pilot's client.
        void SetStick(ulong steamId, byte[] data)
        {
            bool aim = data[0] == MouseAimClient.PacketAim;
            if (steamId == 0 || data.Length != (aim ? MouseAimClient.PacketLength : VirtualStickClient.PacketLength))
                return;
            int at = aim ? 3 : 2;
            float x = BitConverter.ToSingle(data, at), y = BitConverter.ToSingle(data, at + 4), z = BitConverter.ToSingle(data, at + 8);
            float len = x * x + y * y + z * z;
            if (float.IsNaN(len) || float.IsInfinity(len) || (aim && len < 0.5f))
                return;
            int frame = MyAPIGateway.Session.GameplayFrameCounter;
            foreach (var p in planes)
            {
                if (p.PilotSteamId != steamId || !p.Order.Take(data[1], frame))
                    continue;
                if (aim)
                {
                    p.Aim = Vector3D.Normalize(new Vector3D(x, y, z));
                    p.RidePitch = (data[2] & 1) != 0;
                    p.RideYaw = (data[2] & 2) != 0;
                    p.AimFrame = frame;
                    p.StickRoll = Math.Max(-1.0, Math.Min(1.0, (sbyte)data[15] / 100.0));
                }
                else
                {
                    p.StickPitch = Math.Max(-1f, Math.Min(1f, x));
                    p.StickYaw = Math.Max(-1f, Math.Min(1f, y));
                    p.StickRoll = Math.Max(-1f, Math.Min(1f, z));
                }
                p.StickFrame = frame;
            }
        }

        // Throttle packet: [PacketThrottle][wheel notches, signed byte] from the pilot's client. The pilot sees the new
        // throttle on the HUD; nothing happens (and nothing is shown) when the plane's core has the scroll throttle off.
        void SetThrottle(ulong steamId, int notches)
        {
            if (steamId == 0 || notches == 0)
                return;
            foreach (var p in planes)
            {
                if (p.PilotSteamId != steamId)
                    continue;
                // Also with the pilot's own assist off (owner 2026-12-20: the wheel and Shift/Ctrl throttle always work in planes).
                if (!p.Eligible || !p.Controls.ScrollThrottle || serverOff || OffFor(steamId))
                    return;
                p.Throttle.Nudge(notches, p.Controls.ThrottleStep);
                return;
            }
        }

        // Tells the pilot's client when the stick is in use, so it reads the mouse and draws the marker only then, whether
        // the keys fly the plane (the client then keeps the aim point on the nose in a keyed axis), and whether this plane
        // takes the throttle keys (Shift/Ctrl, W/S throttle); grip: the server gives it side grip (ClientSideGrip).
        void SyncStickShown(Plane p, bool shown, bool keys, bool throttle, bool grip)
        {
            keys = shown && keys;
            if (p.StickShown == shown && p.StickKeys == keys && p.ThrottleShown == throttle && p.GripShown == grip)
                return;
            p.StickShown = shown;
            p.StickKeys = keys;
            p.ThrottleShown = throttle;
            p.GripShown = grip;
            var local = MyAPIGateway.Session.Player;
            if (local != null && local.SteamUserId == p.PilotSteamId)
            {
                if (stickClient != null)
                    SetStickState(shown, keys, throttle, grip);
                return;
            }
            if (p.PilotSteamId != 0)
                MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, new byte[] { PacketStickState, (byte)((shown ? 1 : 0) | (keys ? 2 : 0) | (throttle ? 4 : 0) | (grip ? 8 : 0)) }, p.PilotSteamId);
        }

        bool ReadSettings(Plane plane)
        {
            var c = plane.Controller;
            string text = c.CustomData ?? "";
            AssistSettings cached;
            string old;
            if (settingsCache.TryGetValue(c.EntityId, out cached) && settingsText.TryGetValue(c.EntityId, out old) && string.Equals(old, text))
            {
                plane.Settings = cached ?? AssistSettings.Default;
                return cached != null;
            }
            AssistSettings parsed = null;
            if (text.IndexOf("[" + AssistSettings.Section + "]", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ini.Clear();
                if (ini.TryParse(text) && ini.ContainsSection(AssistSettings.Section))
                    parsed = AssistSettings.Build(ini);
                ini.Clear();
            }
            settingsCache[c.EntityId] = parsed;
            settingsText[c.EntityId] = text;
            plane.Settings = parsed ?? AssistSettings.Default;
            return parsed != null;
        }

        // Keys and throttle settings: the air core's [Flight Assist] section, which gets any missing line written with its
        // default; a plane without a core reads the cockpit's section. Re-read every check (2 s), so edits apply live.
        void ReadControls(Plane plane)
        {
            var block = plane.Core ?? (IMyTerminalBlock)plane.Controller;
            string text = block.CustomData ?? "";
            ControlSettings cached;
            string old;
            if (controlsCache.TryGetValue(block.EntityId, out cached) && controlsText.TryGetValue(block.EntityId, out old) && string.Equals(old, text))
            {
                plane.Controls = cached;
                return;
            }
            ControlSettings parsed = ControlSettings.Default;
            ini.Clear();
            if (ini.TryParse(text))
            {
                if (plane.Core != null && ControlSettings.AddMissing(ini))
                {
                    text = ini.ToString();
                    block.CustomData = text;
                }
                parsed = ControlSettings.Build(ini);
            }
            else if (plane.Core != null)
            {
                Log("the core's Custom Data on " + plane.Grid.DisplayName + " is not INI; plane controls use their defaults");
            }
            ini.Clear();
            controlsCache[block.EntityId] = parsed;
            controlsText[block.EntityId] = text;
            plane.Controls = parsed;
        }

        // Clears gyro override left in a saved or pasted player plane (the save happens with the assist engaged).
        void OnEntityAdd(IMyEntity entity)
        {
            var grid = entity as IMyCubeGrid;
            if (grid != null)
                addedGrids.Enqueue(grid);
        }

        void CleanupAddedGrids()
        {
            int budget = 20;
            while (addedGrids.Count > 0 && budget-- > 0)
            {
                var grid = addedGrids.Dequeue();
                if (grid == null || grid.Closed || grid.MarkedForClose || grid.Physics == null || planeByGrid.ContainsKey(grid.EntityId))
                    continue;
                if (grid.Storage != null && grid.Storage.ContainsKey(MesNpcDataKey))
                    continue;
                bool npc = false;
                foreach (var owner in grid.BigOwners)
                    if (owner != 0 && MyAPIGateway.Players.TryGetSteamId(owner) == 0)
                        npc = true;
                if (npc)
                    continue;
                bool air = false, overridden = false, held = false;
                blockScratch.Clear();
                grid.GetBlocks(blockScratch, b => b.FatBlock != null);
                foreach (var slim in blockScratch)
                {
                    var block = slim.FatBlock;
                    if (block.BlockDefinition.SubtypeId.StartsWith(AirCorePrefix, StringComparison.Ordinal))
                        air = true;
                    var gyro = block as IMyGyro;
                    if (gyro != null && gyro.GyroOverride)
                        overridden = true;
                    var thrust = block as IMyThrust;
                    if (thrust != null && PlaneThrottle.IsHold(thrust.ThrustOverridePercentage))
                        held = true;
                }
                if (air && overridden)
                {
                    foreach (var slim in blockScratch)
                        Plane.ReleaseGyro(slim.FatBlock as IMyGyro);
                    Log("cleared leftover gyro override on " + grid.DisplayName);
                }
                if (held)
                {
                    foreach (var slim in blockScratch)
                    {
                        var thrust = slim.FatBlock as IMyThrust;
                        if (thrust != null && PlaneThrottle.IsHold(thrust.ThrustOverridePercentage))
                            thrust.ThrustOverridePercentage = 0f;
                    }
                }
                blockScratch.Clear();
            }
        }

        // ---- /assist command. Only an admin can turn it off (owner 2026-12-04): for themselves (/assist off, saved with
        // the world) or for everyone (/assist server off). A saved "off" from a non-admin is ignored. ----

        static bool IsAdmin(ulong steamId)
        {
            return MyAPIGateway.Session.GetUserPromoteLevel(steamId) >= MyPromoteLevel.Admin;
        }

        bool OffFor(ulong steamId)
        {
            return assistOff.Contains(steamId) && IsAdmin(steamId);
        }

        void OnChat(ulong sender, string text, ref bool sendToOthers)
        {
            try
            {
                if (text == null)
                    return;
                var words = text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0)
                    return;
                string head = words[0].ToLowerInvariant();
                if (head != "/assist" && head != "/flightassist")
                    return;
                sendToOthers = false;
                string arg = words.Length > 1 ? words[1].ToLowerInvariant() : "";
                byte cmd;
                if (arg == "") cmd = CmdStatus;
                else if (arg == "on") cmd = CmdOn;
                else if (arg == "off") cmd = CmdOff;
                else if (arg == "status") cmd = CmdStatus;
                else if (arg == "log") cmd = CmdLog;
                else if (arg == "server" && words.Length > 2 && words[2].ToLowerInvariant() == "on") cmd = CmdServerOn;
                else if (arg == "server" && words.Length > 2 && words[2].ToLowerInvariant() == "off") cmd = CmdServerOff;
                else
                {
                    Show("/assist status shows Flight Assist for your plane. /assist log writes a flight log above 100 m/s to the game log. Turn it on or off for yourself in the War Map's Settings tab. Admins: /assist server off or on (for everyone).");
                    return;
                }
                if (isServer)
                {
                    var local = MyAPIGateway.Session.Player;
                    Show(Command(local != null ? local.SteamUserId : sender, cmd));
                    return;
                }
                MyAPIGateway.Multiplayer.SendMessageToServer(NetChannel, new byte[] { PacketCommand, cmd });
            }
            catch (Exception e)
            {
                Log("chat: " + e);
            }
        }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length < 1)
                    return;
                if (data[0] == PacketCommand && isServer && !fromServer && data.Length == 2 && data[1] <= CmdServerOff)
                {
                    string reply = Command(sender, data[1]);
                    var bytes = Encoding.UTF8.GetBytes(reply);
                    var packet = new byte[bytes.Length + 1];
                    packet[0] = PacketReply;
                    Array.Copy(bytes, 0, packet, 1, bytes.Length);
                    MyAPIGateway.Multiplayer.SendMessageTo(NetChannel, packet, sender);
                }
                else if (data[0] == PacketReply && fromServer && !isServer)
                {
                    Show(Encoding.UTF8.GetString(data, 1, data.Length - 1));
                }
                else if ((data[0] == MouseAimClient.PacketAim || data[0] == VirtualStickClient.PacketStick) && isServer && !fromServer)
                {
                    SetStick(sender, data);
                }
                else if (data[0] == PacketStickState && fromServer && !isServer && data.Length == 2 && stickClient != null)
                {
                    SetStickState((data[1] & 1) != 0, (data[1] & 2) != 0, (data[1] & 4) != 0, (data[1] & 8) != 0);
                }
                else if (data[0] == PacketPrefs && isServer && !fromServer)
                {
                    var prefs = PilotPrefs.FromPacket(data);
                    if (prefs != null && sender != 0)
                        prefsBySteam[sender] = prefs;
                }
                else if (data[0] == PacketThrottle && isServer && !fromServer && data.Length == 2)
                {
                    SetThrottle(sender, Math.Max(-10, Math.Min(10, (int)(sbyte)data[1])));
                }
            }
            catch (Exception e)
            {
                Log("message: " + e);
            }
        }

        string Command(ulong steamId, byte cmd)
        {
            if (steamId == 0)
                return "Flight Assist: no player.";
            if (cmd == CmdServerOn || cmd == CmdServerOff)
            {
                if (!IsAdmin(steamId))
                    return "Only an admin can turn Flight Assist on or off for everyone.";
                serverOff = cmd == CmdServerOff;
                MyAPIGateway.Utilities.SetVariable(ServerOffVariable, serverOff);
                Log("admin " + steamId + " turned it " + (serverOff ? "off" : "on") + " for everyone");
                return "Flight Assist is " + (serverOff ? "OFF for everyone (each pilot's own choice is kept for when it is back on)." : "ON again (each pilot's own choice applies).");
            }
            if ((cmd == CmdOff || cmd == CmdToggle) && !IsAdmin(steamId))
                return "Turn Flight Assist off for yourself in the War Map's Settings tab.";
            bool wasOff = assistOff.Contains(steamId);
            if (cmd == CmdOn) assistOff.Remove(steamId);
            else if (cmd == CmdOff) assistOff.Add(steamId);
            else if (cmd == CmdToggle)
            {
                if (!assistOff.Remove(steamId))
                    assistOff.Add(steamId);
            }
            if (cmd == CmdLog)
            {
                bool on = logOn.Add(steamId);
                if (!on)
                    logOn.Remove(steamId);
                WW2WitM.Aerodynamics.Wing.TrackLift = logOn.Count > 0;
                if (logOn.Count == 0)
                    WW2WitM.Aerodynamics.Wing.GridLift.Clear();
                Log("player " + steamId + " turned the flight log " + (on ? "on" : "off"));
                return "Flight log " + (on ? "ON: every 0.1 s above 100 m/s to the game log (SpaceEngineers_*.log). /assist log again to stop." : "OFF.");
            }
            if (cmd != CmdStatus)
                Log("player " + steamId + " turned it " + (assistOff.Contains(steamId) ? "off" : "on"));
            if (wasOff != assistOff.Contains(steamId))
                SaveChoices();

            var sb = new StringBuilder();
            sb.Append("Flight Assist is ").Append(OffFor(steamId) || !PrefsFor(steamId).AssistOn ? "OFF" : "ON").Append(" for you.");
            if (serverOff)
                sb.Append(" An admin has turned it off for everyone.");
            foreach (var p in planes)
            {
                if (p.PilotSteamId != steamId)
                    continue;
                sb.Append(" This plane: ");
                if (!p.Eligible) sb.Append("not assisted, ").Append(p.Reason).Append('.');
                else if (p.Engaged) sb.Append("assisting (").Append(p.Reason).Append(").");
                else sb.Append("ready, engages above ").Append(p.Settings.MinSpeed.ToString("0")).Append(" m/s (").Append(p.Reason).Append(").");
                if (p.Eligible)
                {
                    var ctl = p.Controls;
                    var pr = PrefsFor(steamId);
                    sb.Append(" Throttle (wheel, Shift/Ctrl) ").Append(ctl.ScrollThrottle ? "on (" + (p.Throttle.Level * 100).ToString("0") + "%)" : "off")
                        .Append(p.Core != null ? " (the core's Custom Data)." : " (the cockpit's Custom Data).")
                        .Append(" Your settings: assist ").Append(pr.AssistOn ? "on" : "off")
                        .Append(", W/S ").Append(pr.PitchKeys == PilotPrefs.WsPitch ? (ctl.WNoseDown != pr.InvertPitch ? "pitch (W nose down)" : "pitch (W nose up)") : pr.PitchKeys == PilotPrefs.WsThrottle ? "throttle" : "game thrust")
                        .Append(", A/D ").Append(pr.Ad == PilotPrefs.AdRoll ? "roll (Q/E yaw)" : "yaw")
                        .Append(", ").Append(pr.FreeMouse ? "mouse only looks around" : pr.Mouse == PilotPrefs.VirtualStickMode ? "virtual stick" : "mouse aim")
                        .Append(" (War Map, Settings tab).");
                }
                if (cmd == CmdStatus)
                {
                    sb.Append(p.Stats.Report());
                    var o = p.Order;
                    if (o.Got > 0)
                        sb.Append(" Your line: ").Append((100.0 * o.Lost / (o.Got + o.Lost)).ToString("0.0")).Append("% of ")
                            .Append(o.Got + o.Lost).Append(" stick packets lost, longest gap ")
                            .Append((o.LongestGapTicks * Plane.Dt).ToString("0.0")).Append(" s.");
                    o.ClearCounts();
                }
                break;
            }
            return sb.ToString();
        }

        void LoadChoices()
        {
            MyAPIGateway.Utilities.GetVariable(ServerOffVariable, out serverOff);
            string text;
            if (!MyAPIGateway.Utilities.GetVariable(OffVariable, out text) || string.IsNullOrEmpty(text))
                return;
            foreach (var part in text.Split(','))
            {
                ulong id;
                if (ulong.TryParse(part, out id) && id != 0)
                    assistOff.Add(id);
            }
        }

        void SaveChoices()
        {
            MyAPIGateway.Utilities.SetVariable(OffVariable, string.Join(",", assistOff));
        }

        static void Show(string text)
        {
            MyAPIGateway.Utilities.ShowMessage("Flight Assist", text);
        }

        static void Log(string msg)
        {
            MyLog.Default.WriteLineAndConsole("WW2-WitM Flight Assist: " + msg);
        }
    }
}
