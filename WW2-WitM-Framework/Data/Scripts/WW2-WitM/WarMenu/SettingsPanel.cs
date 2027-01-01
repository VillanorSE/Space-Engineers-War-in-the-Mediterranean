using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // The Settings tab (owner 2026-12-20): each player's own plane and ship controls. Flight Assist keeps and saves the settings on
    // the player's PC; this tab shows them and sends changes, through mod messages on this PC (PilotPrefsClient: "get" or
    // "set|key|value" out, the state back). Messages because an Encounters mod from before 2026-12-24 has its own copy of this tab.
    public class SettingsPanel
    {
        public static readonly SettingsPanel Shared = new SettingsPanel();

        private const long ToAssist = 4726802, FromAssist = 4726803;
        private const float MinSens = 0.25f, MaxSens = 2f;
        private const string Font = "White";
        private static readonly MyStringId BoxTexture = MyStringId.GetOrCompute("SquareFullColor");
        // Brand guide v1, as the Contracts tab: Gunmetal, Hull Ink, Field Gray, Salt White, Sun Gold, Pine, Forest Drab.
        private static readonly Color Navy = new Color(38, 45, 43), Ink = new Color(20, 24, 26),
            Steel = new Color(176, 178, 170), Edge = new Color(94, 102, 96), Salt = new Color(244, 241, 234), Amber = new Color(242, 177, 56),
            Pine = new Color(47, 93, 58), Forest = new Color(46, 58, 47), Hot = new Color(66, 120, 80);

        // The settings as Flight Assist last sent them; known false until it answers.
        private bool known, assist = true, wheel = true, shipWs = true, shipAd = true, invert, freeMouse;
        private bool showHints = true;
        private int ws, ad, mouse;
        private float sens = 1f;
        private bool hooked, dragging;

        // A clickable choice: the setting it sets and the value.
        private class Choice
        {
            public RectangleF Rect;
            public string Key, Value;
        }

        private readonly List<Choice> choices = new List<Choice>();
        private RectangleF closeRect, barRect, minusRect, plusRect;
        private float textScale;

        public void Hook()
        {
            if (hooked)
                return;
            MyAPIGateway.Utilities.RegisterMessageHandler(FromAssist, OnMessage);
            hooked = true;
        }

        public void Unhook()
        {
            if (hooked)
                MyAPIGateway.Utilities.UnregisterMessageHandler(FromAssist, OnMessage);
            hooked = false;
            known = false;
        }

        public void Request()
        {
            MyAPIGateway.Utilities.SendModMessage(ToAssist, "get");
        }

        private void OnMessage(object message)
        {
            var text = message as string;
            if (text == null)
                return;
            foreach (var part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                string key = part.Substring(0, eq), value = part.Substring(eq + 1);
                int n;
                float f;
                if (key == "assist") assist = value == "1";
                else if (key == "ws" && int.TryParse(value, out n)) ws = n;
                else if (key == "ad" && int.TryParse(value, out n)) ad = n;
                else if (key == "mouse" && int.TryParse(value, out n)) mouse = n;
                else if (key == "wheel") wheel = value == "1";
                else if (key == "shipws") shipWs = value == "1";
                else if (key == "shipad") shipAd = value == "1";
                else if (key == "invert") invert = value == "1";
                else if (key == "freemouse") freeMouse = value == "1";
                else if (key == "sens" && !dragging && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) sens = f;
            }
            known = true;
        }

        private static void Send(string key, string value)
        {
            MyAPIGateway.Utilities.SendModMessage(ToAssist, "set|" + key + "|" + value);
        }

        private static string SensText(float v)
        {
            return v.ToString("0.00", CultureInfo.InvariantCulture);
        }

        // Mouse use while the tab is shown; true when the Close button was clicked.
        public bool HandleInput()
        {
            var input = MyAPIGateway.Input;
            var mouse = input.GetMousePosition();
            if (dragging)
            {
                if (input.IsLeftMousePressed())
                    sens = SensAt(mouse.X);
                else
                {
                    dragging = false;
                    Send("sens", SensText(sens));
                }
                return false;
            }
            if (!input.IsNewLeftMousePressed())
                return false;
            if (Inside(closeRect, mouse))
                return true;
            if (!known)
                return false;
            foreach (var c in choices)
                if (Inside(c.Rect, mouse))
                {
                    if (c.Key == "dock") ShipHandling.ShipHandlingSession.AskDocking(c.Value == "1" ? 1 : 0); // the ship's, not saved
                    else Send(c.Key, c.Value);
                    return false;
                }
            if (!assist || freeMouse)
                return false;
            if (Inside(minusRect, mouse) || Inside(plusRect, mouse))
            {
                sens = MathHelper.Clamp((float)Math.Round(sens * 20f) / 20f + (Inside(plusRect, mouse) ? 0.05f : -0.05f), MinSens, MaxSens);
                Send("sens", SensText(sens));
            }
            else if (Inside(barRect, mouse))
            {
                dragging = true;
                sens = SensAt(mouse.X);
            }
            return false;
        }

        private float SensAt(float x)
        {
            float t = barRect.Width > 0 ? MathHelper.Clamp((x - barRect.X) / barRect.Width, 0f, 1f) : 0.5f;
            return (float)Math.Round((MinSens + t * (MaxSens - MinSens)) * 20f) / 20f;
        }

        private static bool Inside(RectangleF r, Vector2 p)
        {
            return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
        }

        public void Draw(RectangleF area, float scale, float alpha)
        {
            textScale = scale;
            choices.Clear();
            barRect = minusRect = plusRect = new RectangleF();
            float lineH = Math.Max(8f, MyScreenSpaceText.MeasurePixels(Font, new StringBuilder("Ag"), textScale).Y);
            float rowH = (float)Math.Round(lineH * 1.7f);
            float edge = (float)Math.Round(rowH * 0.35f), line = Math.Max(2f, (float)Math.Round(rowH * 0.07f));
            float pad = rowH * 0.4f, innerW = area.Width - 2 * edge;
            var left = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            var mousePos = MyAPIGateway.Input.GetMousePosition();
            Box(new Vector2(area.X, area.Y), new Vector2(area.Width, area.Height), Navy * alpha);

            float x = area.X + edge, y = area.Y + edge;
            Box(new Vector2(x, y), new Vector2(innerW, rowH), Edge * alpha);
            Text("PLANE CONTROLS", new Vector2(x + pad, y + rowH * 0.5f), textScale * 1.1f, Salt * alpha, left, false);
            y += rowH + edge;

            if (!known)
            {
                Text("Asking for the settings...",
                    new Vector2(x + pad, y + rowH * 0.5f), textScale, Steel * alpha, left);
                Footer(area, x, innerW, rowH, edge, line, pad, mousePos, alpha, false);
                return;
            }

            float labelW = innerW * 0.24f, buttonH = rowH * 1.15f, gap = rowH * 0.3f;
            float bx = x + labelW, bw = (innerW - labelW - 2 * gap - pad) / 3f;
            float rowStep = buttonH + lineH * 1.6f + edge;
            // Nine rows, the Ship Controls heading and the closing line must fit above the footer: else the rows close up and at last the hints go.
            float footerH = rowH * 1.7f, avail = area.Y + area.Height - footerH - y - (rowH + edge) - (edge + lineH * 1.5f);
            rowStep = Math.Max(buttonH + line * 3, Math.Min(rowStep, avail / 9f));
            showHints = rowStep >= buttonH + lineH * 1.45f;
            // The W/S and Mouse rows carry a checkbox under their label, so they never close up further than that.
            float checkH = lineH * 1.3f, checkRowStep = Math.Max(rowStep, buttonH + checkH + line * 2);

            // 1. Flight assist on/off.
            Row(x, y, "Flight assist", buttonH, pad, alpha, true);
            Option(bx, y, bw, buttonH, "On", "assist", "1", assist, true, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Off", "assist", "0", !assist, true, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, assist ? "On: the plane flies by the settings below." : "Off: the mouse turns the plane directly, no faster than with it on. The settings below wait until it is on again.", true, alpha);
            y += rowStep;

            bool on = assist;
            // 2. W/S.
            // Keyboard-only flight needs W/S for pitch: the other two choices wait until the mouse steers again.
            int wsShown = freeMouse ? 0 : ws;
            bool wsOn = on && !freeMouse;
            Row(x, y, "W / S keys", buttonH, pad, alpha, on);
            Option(bx, y, bw, buttonH, "Nose up / down", "ws", "0", wsShown == 0, wsOn, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Throttle", "ws", "1", wsShown == 1, wsOn, line, mousePos, alpha);
            Option(bx + 2 * (bw + gap), y, bw, buttonH, "Game default", "ws", "2", wsShown == 2, wsOn, line, mousePos, alpha);
            Check(x + pad, y + buttonH, labelW - pad - gap, checkH, "Invert W / S", "invert", invert, on && wsShown == 0, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, wsShown == 0 ? (invert ? "Inverted: W and S tip the nose the other way round." : "W and S tip the nose down and up.")
                : wsShown == 1 ? "W raises the throttle, S lowers it." : "W and S fire the engines forward and back, as in any ship.", on, alpha);
            y += checkRowStep;

            // 3. A/D.
            Row(x, y, "A / D keys", buttonH, pad, alpha, on);
            Option(bx, y, bw, buttonH, "Turn (yaw)", "ad", "0", ad == 0, on, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Roll", "ad", "1", ad == 1, on, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, ad == 0 ? "A and D turn the nose left and right. Q and E roll."
                : "A and D roll. Q and E turn the nose left and right.", on, alpha);
            y += rowStep;

            // 4. Mouse.
            Row(x, y, "Mouse", buttonH, pad, alpha, on);
            bool steer = on && !freeMouse;
            Option(bx, y, bw, buttonH, "Mouse aim", "mouse", "0", mouse == 0 && !freeMouse, steer, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Virtual stick", "mouse", "1", mouse == 1 && !freeMouse, steer, line, mousePos, alpha);
            Check(x + pad, y + buttonH, labelW - pad - gap, checkH, "Free look only", "freemouse", freeMouse, on, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, freeMouse ? "The mouse never steers, it only looks around. Keys fly; let go and the wings level."
                : mouse == 0 ? "Move the mouse to place a dot. The plane turns to the dot and holds there. X puts the dot back on the nose."
                : "The mouse moves a stick that stays where you leave it. Move it back, or press X, to stop turning.", on, alpha);
            y += checkRowStep;

            // 5. Sensitivity (of the dot or stick; free look uses the game's own mouse sensitivity).
            on = steer;
            Row(x, y, "Mouse sensitivity", buttonH, pad, alpha, on);
            float small = buttonH;
            minusRect = new RectangleF(bx, y, small, buttonH);
            Button(minusRect, "-", on, on && Inside(minusRect, mousePos), line, alpha);
            float barW = bw * 2 + gap - 2 * small - 2 * gap;
            barRect = new RectangleF(bx + small + gap, y, barW, buttonH);
            plusRect = new RectangleF(barRect.X + barW + gap, y, small, buttonH);
            Button(plusRect, "+", on, on && Inside(plusRect, mousePos), line, alpha);
            float track = Math.Max(line * 2, buttonH * 0.18f), mid = y + buttonH * 0.5f;
            Box(new Vector2(barRect.X, mid - track * 0.5f), new Vector2(barW, track), Ink * alpha);
            float t = MathHelper.Clamp((sens - MinSens) / (MaxSens - MinSens), 0f, 1f);
            Box(new Vector2(barRect.X, mid - track * 0.5f), new Vector2(barW * t, track), (on ? Pine : Edge) * alpha);
            float normal = (1f - MinSens) / (MaxSens - MinSens);
            Box(new Vector2(barRect.X + barW * normal - 1, mid - buttonH * 0.3f), new Vector2(2, buttonH * 0.6f), Edge * alpha);
            float knob = buttonH * 0.5f;
            Box(new Vector2(barRect.X + barW * t - knob * 0.5f, mid - knob * 0.5f), new Vector2(knob, knob), (on ? Salt : Edge) * alpha);
            Text((sens * 100f).ToString("0") + "%", new Vector2(plusRect.X + small + gap, mid), textScale * 1.1f, (on ? Salt : Edge) * alpha, left);
            Hint(bx, y + buttonH, lineH, "How far the dot or stick moves for each move of the mouse. 100% is normal.", on, alpha);
            y += rowStep;

            // 6. Scroll wheel thrust (owner 2026-12-22); works with flight assist off too.
            Row(x, y, "Scroll wheel thrust", buttonH, pad, alpha, true);
            Option(bx, y, bw, buttonH, "On", "wheel", "1", wheel, true, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Off", "wheel", "0", !wheel, true, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, wheel ? "The scroll wheel sets the plane's throttle." : "The scroll wheel does nothing to the throttle. Shift and Ctrl still do.", true, alpha);
            y += rowStep;

            // Ship controls.
            Box(new Vector2(x, y), new Vector2(innerW, rowH), Edge * alpha);
            Text("SHIP CONTROLS", new Vector2(x + pad, y + rowH * 0.5f), textScale * 1.1f, Salt * alpha, left, false);
            y += rowH + edge;

            Row(x, y, "W / S throttle", buttonH, pad, alpha, true);
            Option(bx, y, bw, buttonH, "On", "shipws", "1", shipWs, true, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Off", "shipws", "0", !shipWs, true, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, shipWs ? "W and S step the ship's throttle (ships with the Ship Control script)." : "W and S work as the game does: thrust forward and back.", true, alpha);
            y += rowStep;

            Row(x, y, "A / D turning", buttonH, pad, alpha, true);
            Option(bx, y, bw, buttonH, "On", "shipad", "1", shipAd, true, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Off", "shipad", "0", !shipAd, true, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, shipAd ? "A and D turn the ship (ships with the Ship Control script)." : "The mouse turns the ship. A and D work as the game does: side thrust.", true, alpha);
            y += rowStep;

            // Docking mode belongs to the ship at hand: it is not saved, and it ends by itself.
            int docking = ShipHandling.ShipHandlingSession.MyDocking();
            Row(x, y, "Docking mode", buttonH, pad, alpha, docking >= 0);
            Option(bx, y, bw, buttonH, "On", "dock", "1", docking == 1, docking >= 0, line, mousePos, alpha);
            Option(bx + bw + gap, y, bw, buttonH, "Off", "dock", "0", docking != 1, docking >= 0, line, mousePos, alpha);
            Hint(bx, y + buttonH, lineH, docking < 0 ? "For the ship you steer: take the helm first. Or type /dock at the helm."
                : "Turn on the spot (Q/E or mouse) and slide with side propellers. Only below 4 m/s. Also: /dock, or dock on the script's toolbar.", docking >= 0, alpha);
            y += rowStep;

            // Always on.
            Box(new Vector2(x, y), new Vector2(innerW, line), Edge * alpha);
            y += edge;
            Text("Always in a plane: holding Shift (up) and Ctrl (down) sets the throttle.",
                new Vector2(x + pad, y + lineH * 0.5f), textScale, Steel * alpha, left);

            Footer(area, x, innerW, rowH, edge, line, pad, mousePos, alpha, true);
        }

        private void Footer(RectangleF area, float x, float innerW, float rowH, float edge, float line, float pad, Vector2 mousePos, float alpha, bool saved)
        {
            float bh = rowH * 1.7f - edge, bw = rowH * 5f;
            closeRect = new RectangleF(x, area.Y + area.Height - edge - bh, bw, bh);
            Button(closeRect, "Close (" + WarMap.KeyName() + " or Esc)", true, false, line, alpha);
            if (saved)
                Text("Saved on this PC, for every world.", new Vector2(closeRect.X + bw + pad, closeRect.Y + bh * 0.5f),
                    textScale, Steel * (0.7f * alpha), MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        private void Row(float x, float y, string label, float h, float pad, float alpha, bool on)
        {
            Text(label, new Vector2(x + pad, y + h * 0.5f), textScale * 1.1f, (on ? Salt : Edge) * alpha, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        private void Hint(float x, float y, float lineH, string text, bool on, float alpha)
        {
            if (!showHints)
                return;
            Text(text, new Vector2(x, y + lineH * 0.75f), textScale * 0.9f, (on ? Steel : Edge) * (0.85f * alpha), MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        // A checkbox with its label; a click anywhere on either flips the setting.
        private void Check(float x, float y, float w, float h, string label, string key, bool ticked, bool enabled, float line, Vector2 mousePos, float alpha)
        {
            var r = new RectangleF(x, y, w, h);
            if (enabled)
                choices.Add(new Choice { Rect = r, Key = key, Value = ticked ? "0" : "1" });
            float size = (float)Math.Round(h * 0.8f);
            var at = new Vector2(x, y + (h - size) * 0.5f);
            Box(at - new Vector2(line), new Vector2(size + line * 2), (enabled ? (ticked ? Amber : Salt) : Edge) * alpha);
            Box(at, new Vector2(size), (enabled && Inside(r, mousePos) ? Hot : Ink) * alpha);
            if (ticked)
                Box(at + new Vector2(size * 0.22f), new Vector2(size * 0.56f), (enabled ? Amber : Edge) * alpha);
            Text(label, new Vector2(x + size + line * 4, y + h * 0.5f), textScale, (enabled ? Salt : Edge) * alpha, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        }

        // One choice button: lit (Pine, gold edge) when chosen; clickable only while enabled.
        private void Option(float x, float y, float w, float h, string label, string key, string value, bool chosen, bool enabled, float line, Vector2 mousePos, float alpha)
        {
            var r = new RectangleF(x, y, w, h);
            if (enabled)
                choices.Add(new Choice { Rect = r, Key = key, Value = value });
            bool hot = enabled && !chosen && Inside(r, mousePos);
            var at = new Vector2(x, y);
            var size = new Vector2(w, h);
            Box(at - new Vector2(line), size + new Vector2(line * 2), (chosen ? (enabled ? Amber : Edge) : Edge) * alpha);
            Box(at, size, (chosen ? (enabled ? Pine : Forest) : hot ? Hot : Ink) * alpha);
            Text(label, at + size * 0.5f, textScale, (enabled ? (chosen ? Salt : Steel) : Edge) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }

        private void Button(RectangleF r, string label, bool enabled, bool hot, float line, float alpha)
        {
            var at = new Vector2(r.X, r.Y);
            var size = new Vector2(r.Width, r.Height);
            Box(at - new Vector2(line), size + new Vector2(line * 2), (enabled ? Salt : Edge) * alpha);
            Box(at, size, (hot ? Hot : Ink) * alpha);
            Text(label, at + size * 0.5f, textScale, (enabled ? Salt : Edge) * alpha, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }

        private static void Box(Vector2 topLeft, Vector2 size, Color color)
        {
            MyScreenSpaceSprite.DrawPixels(BoxTexture, new Rectangle((int)topLeft.X, (int)topLeft.Y, (int)Math.Round(size.X), (int)Math.Round(size.Y)), null, color, 0);
        }

        private static void Text(string text, Vector2 at, float scale, Color color, MyGuiDrawAlignEnum align, bool shadow = true)
        {
            if (shadow)
            {
                var black = new Color(0, 0, 0, color.A);
                MyScreenSpaceText.DrawPixels(Font, text, at + new Vector2(1, 1), scale, black, align);
            }
            MyScreenSpaceText.DrawPixels(Font, text, at, scale, color, align);
        }
    }
}
