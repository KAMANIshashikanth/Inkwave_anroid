// menus.js _scr_settings (Task 14): tabs of rows (slider / switch / segmented), the help card for the last row you
// touched, "Changes save automatically" and RESET TO DEFAULTS (press twice). Every change is written to G.settings,
// saved (PlayerPrefs 'colorsplash.settings') and applied at once through GameMain.applySettings.
// The phone build leads with a CONTROLS tab for the hand-held controls and the camera: touch look sensitivity and
// invert (settings.touchSensitivity / touchInvertY), field of view, camera shake, vibration, the on-screen buttons'
// size / opacity / left-handed layout (Color Splash additions) and whether the touch controls show. The mouse and
// gamepad rows of the JS tab appear only off the phone.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class SettingsScreen : MenuScreen
    {
        public static string returnTo = "main";
        public override string parent => returnTo;
        public override string scrim => "left";

        class Row { public string key, label, type, help; public float min, max, step; public Func<float, string> fmt; public (object v, string label)[] options; public bool desktopOnly; }
        class Tab { public string id, label, icon, blurb; public Row[] rows; }

        static string pct(float v) => Mathf.RoundToInt(v * 100) + "%";
        static string mul(float v) => v.ToString("0.00") + "×";

        static Tab[] TABS => new[]
        {
            new Tab { id = "controls", label = "Controls", icon = "gamepad", blurb = "Touch controls and the camera: look speed, invert, field of view, shake, vibration and the button layout.", rows = new[]
            {
                new Row { key = "touchSensitivity", label = "Look sensitivity", type = "slider", min = 0.2f, max = 3, step = 0.05f, fmt = mul, help = "How far the camera turns for each bit of finger drag." },
                new Row { key = "touchInvertY", label = "Invert vertical look", type = "toggle", help = "Drag up to look down. Kept separate from the mouse setting: the natural touch direction is usually the opposite." },
                new Row { key = "fov", label = "Field of view", type = "slider", min = 65, max = 100, step = 1, fmt = v => Mathf.RoundToInt(v) + "°", help = "Wider shows more of the turf around you." },
                new Row { key = "cameraShake", label = "Camera shake", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Screen shake from explosions, slams and hits." },
                new Row { key = "rumble", label = "Vibration", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Phone vibration when you are splatted or take a heavy hit (and controller rumble)." },
                new Row { key = "touchScale", label = "Button size", type = "slider", min = 0.8f, max = 1.3f, step = 0.05f, fmt = pct, help = "Size of the on-screen buttons and the movement stick." },
                new Row { key = "touchOpacity", label = "Button opacity", type = "slider", min = 0.3f, max = 1, step = 0.05f, fmt = pct, help = "How see-through the on-screen controls are." },
                new Row { key = "leftHanded", label = "Left-handed layout", type = "toggle", help = "Mirror the controls: buttons on the left, the movement stick on the right." },
                new Row { key = "touchControls", label = "On-screen controls", type = "seg", options = new (object, string)[] { ("auto", "Auto"), ("on", "On"), ("off", "Off") }, help = "Auto shows them on touch screens. Off for a connected controller." },
                new Row { key = "sensitivity", label = "Mouse sensitivity", type = "slider", min = 0.2f, max = 3, step = 0.05f, fmt = mul, desktopOnly = true, help = "How far the camera turns for each bit of mouse movement." },
                new Row { key = "padSensitivity", label = "Controller sensitivity", type = "slider", min = 0.2f, max = 3, step = 0.05f, fmt = mul, help = "Camera turn speed with the right stick." },
                new Row { key = "invertY", label = "Invert look (mouse / pad)", type = "toggle", help = "Push up to look down, like a flight stick." },
                new Row { key = "aimAssist", label = "Aim assist (touch / pad)", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Gently slows and steers your aim onto nearby rivals." },
            } },
            new Tab { id = "video", label = "Video", icon = "monitor", blurb = "Quality tier, shadows, glow and the frame rate.", rows = new[]
            {
                new Row { key = "quality", label = "Graphics quality", type = "seg", options = new (object, string)[] { ("low", "Low"), ("medium", "Med"), ("high", "High"), ("ultra", "Ultra") }, help = "Resolution scale, shadow detail, anti-aliasing and particle counts. Phones start on Low. Applies from the next stage load." },
                new Row { key = "shadows", label = "Shadows", type = "toggle", help = "Soft sun shadows. Turn off for extra speed and battery." },
                new Row { key = "bloom", label = "Bloom glow", type = "toggle", help = "A soft glow around bright ink and lamps (Medium quality and up). Applies from the next stage load." },
                new Row { key = "showFps", label = "Show FPS counter", type = "toggle", help = "Displays frames per second in the corner during matches." },
                new Row { key = "fpsCap", label = "Frame rate limit", type = "seg", options = new (object, string)[] { (-1, "Auto"), (0, "Max"), (60, "60"), (30, "30") }, help = "Auto plays at 60 and settles on a steady 30 when the phone gets warm or cannot keep up — cooler, longer battery. Max follows your display." },
            } },
            new Tab { id = "audio", label = "Audio", icon = "speaker", blurb = "Master, music and sound-effect levels.", rows = new[]
            {
                new Row { key = "master", label = "Master volume", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Overall loudness of everything." },
                new Row { key = "music", label = "Music", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Menu and battle soundtrack." },
                new Row { key = "sfx", label = "Sound effects", type = "slider", min = 0, max = 1, step = 0.05f, fmt = pct, help = "Weapons, splats, voices and menu sounds." },
            } },
            new Tab { id = "gameplay", label = "Gameplay", icon = "swords", blurb = "Colour-safe inks, minimap and match defaults.", rows = new[]
            {
                new Row { key = "colorblind", label = "Colorblind-safe inks", type = "toggle", help = "Always use high-contrast yellow vs. blue team inks." },
                new Row { key = "minimap", label = "Minimap", type = "toggle", help = "Show the turf minimap in the corner during matches." },
                new Row { key = "difficulty", label = "Default bot skill", type = "seg", options = null, help = "Starting difficulty for new matches." },
                new Row { key = "matchLength", label = "Default match length", type = "seg", options = null, help = "How long each Turf War lasts." },
            } },
        };

        Tab[] tabs;
        int tabIdx;
        RectTransform rowsContent;
        readonly List<(Image bg, Text t, Image ic)> tabBtns = new List<(Image, Text, Image)>();
        Text helpLabel, helpVal, helpText, savedText, resetLabel;
        float resetArmed, savedT;
        readonly Dictionary<string, Action> refreshers = new Dictionary<string, Action>();
        string helpKey;
        bool touchUi;

        public override void build()
        {
            touchUi = Application.isMobilePlatform || (G.input?.touch.active ?? false);
            tabs = TABS;
            header("SETTINGS", "Changes apply instantly");
            var p = UiKit.panel(root, "panel", UiTheme.PANEL, 20);
            var prt = (RectTransform)p.transform.parent;
            prt.anchorMin = new Vector2(0, 0); prt.anchorMax = new Vector2(0, 1); prt.pivot = new Vector2(0, 1);
            prt.offsetMin = new Vector2(44, 24); prt.offsetMax = new Vector2(44 + 740, -140);
            // tabs
            var tb = UiKit.roundImage(p.transform, "tabs", new Color(0, 0, 0, 0.35f), 14);
            tb.rectTransform.anchorMin = new Vector2(0, 1); tb.rectTransform.anchorMax = new Vector2(1, 1); tb.rectTransform.pivot = new Vector2(0.5f, 1);
            tb.rectTransform.offsetMin = new Vector2(14, -70); tb.rectTransform.offsetMax = new Vector2(-14, -14);
            float tw = (740 - 28 - 12) / (float)tabs.Length;
            for (int i = 0; i < tabs.Length; i++)
            {
                int idx = i;
                var bg = UiKit.roundImage(tb.transform, "tab:" + tabs[i].id, UiTheme.A, 12, true);
                bg.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(6 + i * tw, 0), new Vector2(tw - 4, 46));
                var ic = UiKit.image(bg.transform, "ic", Color.white, UiIcons.glyph(tabs[i].icon)); ic.preserveAspect = true;
                ic.rectTransform.place(0.5f, 0.5f, 1, 0.5f, new Vector2(-28, 0), new Vector2(22, 22));
                var t = UiKit.title(bg.transform, tabs[i].label, UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, 0);
                t.rectTransform.place(0.5f, 0.5f, 0, 0.5f, new Vector2(-22, 0), new Vector2(tw - 40, 30));
                UiKit.press(bg.gameObject, () => selectTab(idx), "ui_toggle");
                tabBtns.Add((bg, t, ic));
            }
            // rows
            var rowsHost = UiKit.node("rows", p.transform).fill(10, 66, 10, 80);
            rowsContent = UiKit.scrollList(rowsHost, 6, 4);
            // footer
            var ok = UiKit.image(p.transform, "ok", UiTheme.A, UiIcons.glyph("check")); ok.preserveAspect = true;
            ok.rectTransform.place(0, 0, 0, 0.5f, new Vector2(20, 33), new Vector2(18, 18));
            savedText = UiKit.text(p.transform, "Changes save automatically", UiTheme.FS_S, UiTheme.MUTED, TextAnchor.MiddleLeft, null, FontStyle.Bold);
            savedText.rectTransform.place(0, 0, 0, 0.5f, new Vector2(46, 33), new Vector2(320, 24));
            var reset = UiKit.panel(p.transform, "reset", new Color(1, 1, 1, 0.06f), 14, false, 2);
            ((RectTransform)reset.transform.parent).place(1, 0, 1, 0, new Vector2(-18, 12), new Vector2(270, 44));
            resetLabel = UiKit.title(reset.transform, "RESET TO DEFAULTS", UiTheme.FS_M, Color.white, TextAnchor.MiddleCenter, 0);
            resetLabel.rectTransform.fill();
            UiKit.press(reset.gameObject, onReset, null).scaleTarget = reset.transform.parent;
            // help card
            var hc = UiKit.panel(root, "help", UiTheme.PANEL, 18);
            var hrt = (RectTransform)hc.transform.parent;
            hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1); hrt.pivot = new Vector2(0, 1);
            hrt.offsetMin = new Vector2(44 + 740 + 26, -140 - 250); hrt.offsetMax = new Vector2(-40, -140);
            helpLabel = UiKit.title(hc.transform, "", 24, Color.white, TextAnchor.MiddleLeft, 1.8f);
            helpLabel.rectTransform.place(0, 1, 0, 0.5f, new Vector2(18, -30), new Vector2(300, 34));
            var vp = UiKit.roundImage(hc.transform, "val", UiTheme.A, 12);
            vp.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-16, -30), new Vector2(90, 28));
            helpVal = UiKit.title(vp.transform, "", UiTheme.FS_S, UiTheme.ink(UiTheme.A), TextAnchor.MiddleCenter, 0); helpVal.rectTransform.fill();
            helpText = UiKit.text(hc.transform, "", UiTheme.FS_M, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
            helpText.rectTransform.fill(18, 16, 18, 62);
            selectTab(0);
        }

        public void selectTab(int i)
        {
            tabIdx = Mathf.Clamp(i, 0, tabs.Length - 1);
            for (int k = 0; k < tabBtns.Count; k++)
            {
                bool sel = k == tabIdx;
                tabBtns[k].bg.color = sel ? UiTheme.A : new Color(1, 1, 1, 0.001f);
                var ink = sel ? UiTheme.ink(UiTheme.A) : UiTheme.MUTED;
                tabBtns[k].t.color = ink; tabBtns[k].ic.color = ink;
            }
            foreach (Transform c in rowsContent) Destroy(c.gameObject);
            refreshers.Clear();
            var tab = tabs[tabIdx];
            foreach (var r in tab.rows)
            {
                if (r.desktopOnly && touchUi) continue;
                if (touchUi && (r.key == "padSensitivity" || r.key == "invertY") && UnityEngine.InputSystem.Gamepad.current == null) continue;
                buildRow(r);
            }
            showHelp(null, tab.label, tab.blurb, "");
            rowsContent.anchoredPosition = Vector2.zero;
        }

        static void Destroy(UnityEngine.Object o) => UnityEngine.Object.Destroy(o);

        void buildRow(Row r)
        {
            var row = UiKit.row(rowsContent, 58, "row:" + r.key);
            var bg = UiKit.roundImage(row, "bg", UiTheme.ROW, 12, true);
            bg.rectTransform.fill();
            var pip = UiKit.roundImage(bg.transform, "pip", UiTheme.MUTED, 4);
            pip.rectTransform.place(0, 0.5f, 0.5f, 0.5f, new Vector2(18, 0), new Vector2(8, 8));
            var lbl = UiKit.text(bg.transform, r.label, UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
            lbl.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(32, 0), new Vector2(300, 40));
            var ctlHost = UiKit.node("ctl", bg.transform).place(1, 0.5f, 1, 0.5f, new Vector2(-16, 0), new Vector2(340, 44));
            var s = G.settings;
            UiKit.press(bg.gameObject, () => showHelp(r), null).squash = 1;
            switch (r.type)
            {
                case "slider":
                    {
                        var c = UiKit.slider(ctlHost, r.min, r.max, r.step, getF(r.key), r.fmt, v => { setF(r.key, v); changed(r); });
                        c.rt().fill();
                        refreshers[r.key] = () => c.refresh(getF(r.key));
                        break;
                    }
                case "toggle":
                    {
                        var c = UiKit.toggle(ctlHost, getB(r.key), v => { setB(r.key, v); changed(r); });
                        c.rt.fill();
                        refreshers[r.key] = () => c.refresh(getB(r.key));
                        break;
                    }
                default:
                    {
                        var opts = r.options;
                        if (r.key == "difficulty") { opts = new (object, string)[Config.DIFFICULTY_LIST.Length]; for (int i = 0; i < opts.Length; i++) opts[i] = (Config.DIFFICULTY_LIST[i].id, Config.DIFFICULTY_LIST[i].name); }
                        if (r.key == "matchLength") { opts = new (object, string)[MATCH.durations.Length]; for (int i = 0; i < opts.Length; i++) opts[i] = (MATCH.durations[i], MATCH.durations[i] < 120 ? $"{MATCH.durations[i]:0} SEC" : $"{MATCH.durations[i] / 60:0} MIN"); }
                        float w = Mathf.Min(84, 336f / opts.Length);
                        var c = UiKit.seg(ctlHost, opts, getO(r.key), v => { setO(r.key, v); changed(r); }, w, 40);
                        c.rt.fill();
                        refreshers[r.key] = () => c.refresh(getO(r.key));
                        break;
                    }
            }
        }

        // ---- reflection-free accessors over the Settings fields the rows use
        float getF(string k) { var s = G.settings; switch (k) { case "touchSensitivity": return s.touchSensitivity; case "fov": return s.fov; case "cameraShake": return s.cameraShake; case "rumble": return s.rumble; case "touchScale": return s.touchScale; case "touchOpacity": return s.touchOpacity; case "sensitivity": return s.sensitivity; case "padSensitivity": return s.padSensitivity; case "aimAssist": return s.aimAssist; case "master": return s.master; case "music": return s.music; case "sfx": return s.sfx; } return 0; }
        void setF(string k, float v) { var s = G.settings; switch (k) { case "touchSensitivity": s.touchSensitivity = v; break; case "fov": s.fov = v; break; case "cameraShake": s.cameraShake = v; break; case "rumble": s.rumble = v; break; case "touchScale": s.touchScale = v; break; case "touchOpacity": s.touchOpacity = v; break; case "sensitivity": s.sensitivity = v; break; case "padSensitivity": s.padSensitivity = v; break; case "aimAssist": s.aimAssist = v; break; case "master": s.master = v; break; case "music": s.music = v; break; case "sfx": s.sfx = v; break; } }
        bool getB(string k) { var s = G.settings; switch (k) { case "touchInvertY": return s.touchInvertY; case "leftHanded": return s.leftHanded; case "invertY": return s.invertY; case "shadows": return s.shadows; case "bloom": return s.bloom; case "showFps": return s.showFps; case "colorblind": return s.colorblind; case "minimap": return s.minimap; } return false; }
        void setB(string k, bool v) { var s = G.settings; switch (k) { case "touchInvertY": s.touchInvertY = v; break; case "leftHanded": s.leftHanded = v; break; case "invertY": s.invertY = v; break; case "shadows": s.shadows = v; s.shadowsChosen = true; break; case "bloom": s.bloom = v; break; case "showFps": s.showFps = v; break; case "colorblind": s.colorblind = v; break; case "minimap": s.minimap = v; break; } }
        object getO(string k) { var s = G.settings; switch (k) { case "touchControls": return s.touchControls; case "quality": return s.quality; case "fpsCap": return s.fpsCap; case "difficulty": return s.difficulty; case "matchLength": return s.matchLength; } return null; }
        void setO(string k, object v) { var s = G.settings; switch (k) { case "touchControls": s.touchControls = (string)v; break; case "quality": s.quality = (string)v; s.qualityChosen = true; break; case "fpsCap": s.fpsCap = (int)v; s.fpsCapChosen = true; break; case "difficulty": s.difficulty = (string)v; break; case "matchLength": s.matchLength = (float)v; break; } }

        void changed(Row r)
        {
            G.settings.save();
            GameMain.instance?.applySettings(r.key);
            savedText.text = "Saved!"; savedT = 1.4f;
            showHelp(r);
        }

        string valueText(Row r)
        {
            switch (r.type)
            {
                case "slider": return r.fmt(getF(r.key));
                case "toggle": return getB(r.key) ? "ON" : "OFF";
                default:
                    var v = getO(r.key);
                    if (r.key == "difficulty") return Config.DIFFICULTY.TryGetValue((string)v, out var d) ? d.name.ToUpperInvariant() : "";
                    if (r.key == "matchLength") { float f = (float)v; return f < 120 ? $"{f:0} SEC" : $"{f / 60:0} MIN"; }
                    if (r.options != null) foreach (var o in r.options) if (Equals(o.v, v)) return o.label.ToUpperInvariant();
                    return v?.ToString() ?? "";
            }
        }

        void showHelp(Row r, string label = null, string help = null, string val = null)
        {
            helpKey = r?.key;
            helpLabel.text = label ?? r.label;
            helpText.text = help ?? r.help;
            string v = val ?? valueText(r);
            helpVal.text = v;
            helpVal.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(v));
        }

        void onReset()
        {
            if (resetArmed <= 0)
            {
                resetArmed = 2.6f; resetLabel.text = "PRESS AGAIN TO CONFIRM"; resetLabel.color = UiTheme.DANGER;
                G.audio?.play("ui_click");
                return;
            }
            resetArmed = 0; resetLabel.text = "RESET TO DEFAULTS"; resetLabel.color = Color.white;
            G.settings = new Settings();
            G.settings.save();
            GameMain.instance?.applySettings(null);
            foreach (var f in refreshers.Values) f();
            G.audio?.play("ui_confirm");
            savedText.text = "Saved!"; savedT = 1.4f;
        }

        public override void onShow()
        {
            foreach (var f in refreshers.Values) f();
        }

        public override void tick(float dt)
        {
            if (resetArmed > 0) { resetArmed -= dt; if (resetArmed <= 0) { resetLabel.text = "RESET TO DEFAULTS"; resetLabel.color = Color.white; } }
            if (savedT > 0) { savedT -= dt; if (savedT <= 0) savedText.text = "Changes save automatically"; }
        }
    }

    static class SliderExt { public static RectTransform rt(this UiKit.SliderCtl c) => (RectTransform)c.slider.transform; }
}
