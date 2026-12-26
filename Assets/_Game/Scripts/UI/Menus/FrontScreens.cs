// menus.js _scr_title, _scr_main and _scr_mode (Task 14): the title over the attract orbit ("tap to start"), the main
// menu (play / loadout / settings / how-to / credits, the profile card and the current loadout) and the battle-mode
// pick. Online and Boss Battle are not offered (online is never ported; Zone Control is
// later tasks: Zone Control shows as coming soon).
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class TitleScreen : MenuScreen
    {
        public override string scrim => "none";
        public override string parent => "title";
        Text tap; float t;

        public override void build()
        {
            var catcher = UiKit.image(root, "tap", new Color(0, 0, 0, 0.001f), null, true);
            catcher.rectTransform.fill();
            UiKit.press(catcher.gameObject, () => M.show("main"), "ui_confirm");
            var vig = UiKit.image(root, "vignette", new Color(UiTheme.K.r, UiTheme.K.g, UiTheme.K.b, 0.6f), UiKit.vgradient);
            vig.rectTransform.fill(); vig.rectTransform.anchorMax = new Vector2(1, 0.45f);
            UiLogo.build(root, new Vector2(0, 90), 1.15f);
            tap = UiKit.title(root, "TAP TO START", 34, Color.white, TextAnchor.MiddleCenter, 2.5f);
            tap.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 120), new Vector2(600, 50));
            var credit = UiKit.text(root, "Original game: INKWAVE by Jayden Davis (MIT)", UiTheme.FS_XS, new Color(1, 1, 1, 0.75f), TextAnchor.LowerLeft, null, FontStyle.Bold);
            credit.rectTransform.place(0, 0, 0, 0, new Vector2(26, 18), new Vector2(500, 20));
            var ver = UiKit.text(root, "v" + Config.VERSION, UiTheme.FS_XS, new Color(1, 1, 1, 0.75f), TextAnchor.LowerRight, null, FontStyle.Bold);
            ver.rectTransform.place(1, 0, 1, 0, new Vector2(-26, 18), new Vector2(200, 20));
        }
        public override void tick(float dt)
        {
            t += dt;
            float k = 0.65f + 0.35f * Mathf.Sin(t * 3.4f);
            tap.color = new Color(1, 1, 1, k);
            tap.rectTransform.localScale = Vector3.one * (1 + 0.03f * Mathf.Sin(t * 3.4f));
        }
        public override bool back() { Application.Quit(); return true; }   // Android back on the title leaves the app
    }

    public class MainScreen : MenuScreen
    {
        public override string parent => "title";
        Text desc, profName, profTitle, lvl, xpText, wins, played, wName, wKind, subName, spName;
        Image xpFill;
        UiIcons.TwoTone wIcon, subIcon, spIcon;

        static readonly string[] TITLE_ADJ = { "Fresh", "Inky", "Turf", "Splashy", "Rad", "Sneaky", "Deep-Sea", "Glossy", "Tidal", "Zesty", "Mighty", "Soggy", "Speedy", "Salty", "Bubbly", "Snazzy", "Drippy", "Sunny" };
        static readonly string[] TITLE_NOUN = { "Squidkid", "Inkling", "Turf Boss", "Wave Rider", "Splatter", "Tentacle", "Drip Lord", "Sprayer", "Rookie", "Legend", "Deck Hand", "Sea Pickle", "Kelp Fan", "Ink Slinger", "Plaza Star", "Harbor Kid" };
        // menus.js tagTitle: FNV-1a of the lower-cased name picks the splashtag line
        public static string tagTitle(string name)
        {
            uint x = 2166136261;
            foreach (char c in (name ?? "").ToLowerInvariant()) { x ^= c; x *= 16777619; }
            return TITLE_ADJ[x % TITLE_ADJ.Length] + " " + TITLE_NOUN[(x >> 8) % TITLE_NOUN.Length];
        }

        public override void build()
        {
            var logoHost = UiKit.node("logoHost", root).place(0, 1, 0.5f, 0.5f, new Vector2(170, -70), new Vector2(10, 10));
            UiLogo.build(logoHost, Vector2.zero, 0.42f);
            float y = -138;
            var play = UiKit.button(root, "PLAY", () => M.show("mode"), "light", UiIcons.glyph("play"), "Turf War · Practice", 46, 16);
            play.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(410, 104));
            y -= 124;
            (string label, string icon, string screen, string d)[] items =
            {
                ("LOADOUT", "pencil", "loadout", "Choose your weapon, sub and special"),
                ("LOCKER", "shirt", "locker", "Choose your squidkid — tentacles, headgear, eyes, skin and outfit"),
                ("SETTINGS", "gear", "settings", "Touch controls, camera, video, audio and gameplay options"),
                ("HOW TO PLAY", "question", "howto", "The rules in 30 seconds, plus every control"),
                ("CREDITS", "star", "credits", "The squidkids and code behind Color Splash"),
            };
            foreach (var it in items)
            {
                var scr = it.screen; var d = it.d;
                var b = UiKit.button(root, it.label, () => { LoadoutScreen.returnTo = SettingsScreen.returnTo = HowToScreen.returnTo = LockerScreen.returnTo = "main"; M.show(scr); }, "dark", UiIcons.glyph(it.icon), null, 26, 12);
                b.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(390, 56));
                y -= 66;
            }
            desc = UiKit.text(root, "Turf War 4 v 4 against bots — or practice solo on an empty stage", UiTheme.FS_S, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
            desc.rectTransform.place(0, 1, 0, 1, new Vector2(52, y - 6), new Vector2(390, 44));

            // ---- profile card (top right)
            var card = UiKit.panel(root, "profile", UiTheme.PANEL, 18);
            ((RectTransform)card.transform.parent).place(1, 1, 1, 1, new Vector2(-40, -34), new Vector2(360, 196));
            var av = UiKit.roundImage(card.transform, "avatar", UiTheme.K3, 40);
            av.rectTransform.place(0, 1, 0, 1, new Vector2(18, -16), new Vector2(80, 80));
            var sq = UiKit.image(av.transform, "squid", UiTheme.A, UiIcons.glyph("squid")); sq.preserveAspect = true; sq.rectTransform.fill(8, 8, 8, 8);
            profName = UiKit.title(card.transform, "", 28, Color.white, TextAnchor.MiddleLeft, 2);
            profName.rectTransform.place(0, 1, 0, 0.5f, new Vector2(112, -40), new Vector2(230, 36));
            profTitle = UiKit.text(card.transform, "", UiTheme.FS_XS, UiTheme.HV, TextAnchor.MiddleLeft, UiTheme.display);
            profTitle.rectTransform.place(0, 1, 0, 0.5f, new Vector2(113, -70), new Vector2(230, 20));
            var lvlPill = UiKit.roundImage(card.transform, "lvl", Color.white, 10);
            lvlPill.rectTransform.place(0, 1, 0, 0.5f, new Vector2(18, -116), new Vector2(64, 30));
            lvl = UiKit.title(lvlPill.transform, "", UiTheme.FS_M, UiTheme.K, TextAnchor.MiddleCenter, 0); lvl.rectTransform.fill();
            var xpBar = UiKit.node("xp", card.transform).place(0, 1, 0, 0.5f, new Vector2(92, -116), new Vector2(150, 12));
            xpFill = UiKit.meter(xpBar, 0, UiTheme.A, 12);
            ((RectTransform)xpFill.transform.parent).fill();
            xpText = UiKit.text(card.transform, "", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleRight, null, FontStyle.Bold);
            xpText.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-16, -116), new Vector2(110, 20));
            wins = stat(card.transform, new Vector2(18, 16), "WINS");
            played = stat(card.transform, new Vector2(182, 16), "MATCHES");

            // ---- current loadout (bottom right)
            var lo = UiKit.panel(root, "loadout", UiTheme.PANEL, 18);
            ((RectTransform)lo.transform.parent).place(1, 0, 1, 0, new Vector2(-40, 40), new Vector2(360, 150));
            UiKit.press(lo.gameObject, () => { LoadoutScreen.returnTo = "main"; M.show("loadout"); });
            var cap = UiKit.text(lo.transform, "CURRENT LOADOUT", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display);
            cap.rectTransform.place(0, 1, 0, 0.5f, new Vector2(18, -18), new Vector2(300, 18));
            var wHost = UiKit.node("wicon", lo.transform).place(0, 1, 0, 1, new Vector2(16, -30), new Vector2(72, 72));
            wIcon = UiIcons.weapon(wHost, "shooter", UiTheme.A); wIcon.rt.fill();
            wName = UiKit.title(lo.transform, "", 28, Color.white, TextAnchor.MiddleLeft, 2);
            wName.rectTransform.place(0, 1, 0, 0.5f, new Vector2(100, -56), new Vector2(240, 34));
            wKind = UiKit.text(lo.transform, "", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display);
            wKind.rectTransform.place(0, 1, 0, 0.5f, new Vector2(101, -80), new Vector2(240, 18));
            subIcon = chip(lo.transform, new Vector2(16, 14), "sub", out subName);
            spIcon = chip(lo.transform, new Vector2(184, 14), "special", out spName);
        }

        Text stat(Transform parent, Vector2 pos, string label)
        {
            var box = UiKit.roundImage(parent, "stat", new Color(1, 1, 1, 0.06f), 10);
            box.rectTransform.place(0, 0, 0, 0, pos, new Vector2(158, 46));
            var v = UiKit.title(box.transform, "0", 24, Color.white, TextAnchor.MiddleLeft, 1.5f);
            v.rectTransform.fill(12, 0, 0, 0);
            var l = UiKit.text(box.transform, label, UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleRight, UiTheme.display);
            l.rectTransform.fill(0, 0, 12, 0);
            return v;
        }

        UiIcons.TwoTone chip(Transform parent, Vector2 pos, string set, out Text name)
        {
            var c = UiKit.roundImage(parent, "chip", new Color(1, 1, 1, 0.07f), 14);
            c.rectTransform.place(0, 0, 0, 0, pos, new Vector2(160, 30));
            var ih = UiKit.node("ic", c.transform).place(0, 0.5f, 0, 0.5f, new Vector2(4, 0), new Vector2(26, 26));
            var ic = UiIcons.twoTone(ih, set, set == "sub" ? "bomb" : "slam", UiTheme.A); ic.rt.fill();
            name = UiKit.text(c.transform, "", UiTheme.FS_XS, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
            name.rectTransform.fill(34, 0, 6, 0);
            return ic;
        }

        public override void onShow()
        {
            var p = G.profile;
            profName.text = p.name;
            profTitle.text = tagTitle(p.name).ToUpperInvariant();
            lvl.text = "LV " + p.level;
            UiKit.setMeter(xpFill, p.xp / (float)Mathf.Max(1, p.xpToNext));
            xpText.text = $"{p.xp:N0} / {p.xpToNext:N0} XP";
            wins.text = p.wins.ToString(); played.text = p.played.ToString();
            var w = p.weaponDef;
            wIcon.set("weapon", UiIcons.weaponKey(w.id), UiTheme.A);
            wName.text = w.name; wKind.text = (w.@class ?? w.kind).ToUpperInvariant();
            subIcon.set("sub", UiIcons.subKey(p.subId), UiTheme.A);
            subName.text = Config.SUBS.TryGetValue(p.subId, out var sd) ? sd.name : p.subId;
            spIcon.set("special", UiIcons.specialKey(p.specialId), UiTheme.A);
            spName.text = Config.SPECIALS.TryGetValue(p.specialId, out var spd) ? spd.name : p.specialId;
        }
        public override bool back() { M.show("title"); G.audio?.play("ui_back"); return true; }
    }

    public class ModeScreen : MenuScreen
    {
        public override string scrim => "left";
        public override void build()
        {
            header("PLAY", "Pick how you want to play");
            (string id, string label, string icon, string text, bool open)[] modes =
            {
                ("turf", "TURF WAR", "drop", "4 v 4 against bots. Ink the most ground before the clock runs out.", true),
                ("practice", "PRACTICE", "target", "Solo on an empty stage — no clock, no rivals. Try any loadout.", true),
                ("zones", "ZONE CONTROL", "flag", "Hold the live zone to count down from 100 — first to 0 wins.", false),
            };
            float x = 48;
            foreach (var m in modes)
            {
                var id = m.id;
                var card = UiKit.panel(root, "mode:" + id, m.open ? UiTheme.PANEL : new Color(0.08f, 0.07f, 0.1f, 0.85f), 22);
                var crt = (RectTransform)card.transform.parent;
                crt.place(0, 1, 0, 1, new Vector2(x, -170), new Vector2(370, 400));
                var disc = UiKit.roundImage(card.transform, "disc", m.open ? UiTheme.A : UiTheme.K3, 70);
                disc.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -34), new Vector2(140, 140));
                var ic = UiKit.image(disc.transform, "icon", m.open ? UiTheme.ink(UiTheme.A) : UiTheme.MUTED, UiIcons.glyph(m.icon));
                ic.preserveAspect = true; ic.rectTransform.fill(30, 30, 30, 30);
                var t = UiKit.title(card.transform, m.label, 36, m.open ? Color.white : UiTheme.MUTED, TextAnchor.MiddleCenter, 2.5f);
                t.rectTransform.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -214), new Vector2(340, 50));
                var d = UiKit.text(card.transform, m.text, UiTheme.FS_M, m.open ? Color.white : UiTheme.MUTED, TextAnchor.UpperCenter, null, FontStyle.Bold);
                d.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -250), new Vector2(310, 90));
                if (m.open) UiKit.press(card.gameObject, () => { SetupScreen.mode = id; M.show("setup"); }, "ui_confirm").scaleTarget = crt;
                else
                {
                    var soon = UiKit.roundImage(card.transform, "soon", UiTheme.HV, 12);
                    soon.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 26), new Vector2(170, 34));
                    var st = UiKit.title(soon.transform, "COMING SOON", UiTheme.FS_M, UiTheme.K, TextAnchor.MiddleCenter, 0); st.rectTransform.fill();
                    UiKit.press(card.gameObject, () => M.toast("Zone Control is coming in a later update"), "ui_error").scaleTarget = crt;
                }
                x += 396;
            }
        }
    }
}
