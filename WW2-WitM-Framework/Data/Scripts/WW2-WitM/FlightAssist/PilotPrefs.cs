using System;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRage.Utils;

namespace WW2WitM.FlightAssist
{
    // Each pilot's own plane settings (owner 2026-12-20): the Settings tab of the menu (WarMenu) edits them through mod
    // messages; saved on the player's PC (this mod's local storage), so they follow the player across worlds. The server
    // gets them in a small packet; it keeps them in memory only.
    public class PilotPrefs
    {
        public const byte WsPitch = 0, WsThrottle = 1, WsGame = 2;
        public const byte AdYaw = 0, AdRoll = 1;
        public const byte MouseAimMode = 0, VirtualStickMode = 1;
        public const float MinSensitivity = 0.25f, MaxSensitivity = 2f;

        public bool AssistOn = true;
        public byte Ws = WsPitch;
        public byte Ad = AdYaw;
        public byte Mouse = MouseAimMode;
        public float Sensitivity = 1f;
        // Owner 2026-12-22: plane scroll wheel throttle, and the ship helm's W/S throttle and A/D turning (all on = as before).
        // Read on the player's own PC only; the server needs none of them.
        public bool Wheel = true;
        public bool ShipWs = true;
        public bool ShipAd = true;
        // Owner 2026-12-29: W/S pitch the other way round; and keyboard-only flight, the mouse only looks around.
        public bool InvertPitch;
        public bool FreeMouse;

        // What W/S do: with the mouse free they always pitch, or nothing would.
        public byte PitchKeys
        {
            get { return FreeMouse ? WsPitch : Ws; }
        }

        public static readonly PilotPrefs Default = new PilotPrefs();

        public byte[] Packet(byte id)
        {
            return new[] { id, (byte)(AssistOn ? 1 : 0), Ws, Ad, Mouse, (byte)((InvertPitch ? 1 : 0) | (FreeMouse ? 2 : 0)) };
        }

        public static PilotPrefs FromPacket(byte[] data)
        {
            if (data == null || data.Length != 6)
                return null;
            return new PilotPrefs { AssistOn = data[1] != 0, Ws = Math.Min(data[2], WsGame), Ad = Math.Min(data[3], AdRoll), Mouse = Math.Min(data[4], VirtualStickMode), InvertPitch = (data[5] & 1) != 0, FreeMouse = (data[5] & 2) != 0 };
        }

        public string Text()
        {
            return "assist=" + (AssistOn ? 1 : 0) + ";ws=" + Ws + ";ad=" + Ad + ";mouse=" + Mouse
                + ";sens=" + Sensitivity.ToString("0.00", CultureInfo.InvariantCulture)
                + ";wheel=" + (Wheel ? 1 : 0) + ";shipws=" + (ShipWs ? 1 : 0) + ";shipad=" + (ShipAd ? 1 : 0)
                + ";invert=" + (InvertPitch ? 1 : 0) + ";freemouse=" + (FreeMouse ? 1 : 0);
        }

        // Sets one value from "key=value"; false when nothing changed.
        public bool Set(string key, string value)
        {
            int n;
            float f;
            switch (key)
            {
                case "assist":
                    bool on = value == "1";
                    if (on == AssistOn) return false;
                    AssistOn = on;
                    return true;
                case "ws":
                    if (!int.TryParse(value, out n) || n < 0 || n > WsGame || n == Ws) return false;
                    Ws = (byte)n;
                    return true;
                case "ad":
                    if (!int.TryParse(value, out n) || n < 0 || n > AdRoll || n == Ad) return false;
                    Ad = (byte)n;
                    return true;
                case "mouse":
                    if (!int.TryParse(value, out n) || n < 0 || n > VirtualStickMode || n == Mouse) return false;
                    Mouse = (byte)n;
                    return true;
                case "wheel":
                    bool w = value == "1";
                    if (w == Wheel) return false;
                    Wheel = w;
                    return true;
                case "shipws":
                    bool sw = value == "1";
                    if (sw == ShipWs) return false;
                    ShipWs = sw;
                    return true;
                case "shipad":
                    bool sa = value == "1";
                    if (sa == ShipAd) return false;
                    ShipAd = sa;
                    return true;
                case "invert":
                    bool inv = value == "1";
                    if (inv == InvertPitch) return false;
                    InvertPitch = inv;
                    return true;
                case "freemouse":
                    bool fm = value == "1";
                    if (fm == FreeMouse) return false;
                    FreeMouse = fm;
                    return true;
                case "sens":
                    if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out f) || float.IsNaN(f)) return false;
                    f = (float)Math.Round(Math.Max(MinSensitivity, Math.Min(MaxSensitivity, f)) * 20f) / 20f;
                    if (Math.Abs(f - Sensitivity) < 0.001f) return false;
                    Sensitivity = f;
                    return true;
            }
            return false;
        }

        public void Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            foreach (var part in text.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq > 0)
                    Set(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim());
            }
        }
    }

    // The pilot's own copy: loads and saves the file, and talks to the War Map's Settings tab.
    public static class PilotPrefsClient
    {
        // Mod messages on this PC: the Settings tab sends "get" or "set|key|value" to ToAssist; the state goes back on
        // FromAssist as PilotPrefs.Text() (also after every change).
        public const long ToAssist = 4726802, FromAssist = 4726803;
        const string FileName = "flight-settings.txt";

        public static readonly PilotPrefs Current = new PilotPrefs();
        // Set when a setting changes; the session sends the new ones to the server.
        public static bool Dirty = true;
        public static event Action Changed;
        static bool hooked;

        public static void Load()
        {
            try
            {
                if (MyAPIGateway.Utilities.FileExistsInLocalStorage(FileName, typeof(PilotPrefs)))
                    using (var reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(FileName, typeof(PilotPrefs)))
                        Current.Parse(reader.ReadToEnd());
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Flight Assist: settings file: " + e.Message);
            }
            MyAPIGateway.Utilities.RegisterMessageHandler(ToAssist, OnMessage);
            hooked = true;
            Dirty = true;
            Broadcast();
        }

        public static void Unload()
        {
            if (hooked)
                MyAPIGateway.Utilities.UnregisterMessageHandler(ToAssist, OnMessage);
            hooked = false;
            Changed = null;
        }

        static void Save()
        {
            try
            {
                using (var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName, typeof(PilotPrefs)))
                    writer.Write(Current.Text().Replace(";", "\n"));
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Flight Assist: settings save: " + e.Message);
            }
        }

        static void Broadcast()
        {
            MyAPIGateway.Utilities.SendModMessage(FromAssist, Current.Text());
        }

        static void OnMessage(object message)
        {
            try
            {
                var text = message as string;
                if (text == null)
                    return;
                if (text.StartsWith("set|", StringComparison.Ordinal))
                {
                    var parts = text.Split('|');
                    if (parts.Length == 3 && Current.Set(parts[1], parts[2]))
                    {
                        Save();
                        Dirty = true;
                        if (Changed != null)
                            Changed();
                    }
                }
                Broadcast();
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("WW2-WitM Flight Assist: settings message: " + e);
            }
        }
    }
}
