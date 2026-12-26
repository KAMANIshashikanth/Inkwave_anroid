// menus.js _scr_title, _scr_main and _scr_mode (Task 14): the title over the attract orbit ("tap to start"), the main
// menu (play / loadout / settings / how-to / credits, the profile card and the current loadout) and the battle-mode
// pick (Turf War, Zone Control and — once its mode is in — Boss Battle; online is never ported).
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

        // menus.js _scr_mode: one card per battle mode — the stage art with a tint in the card's colour, a slowly turning
        // ink splat, the hero (two squids with VS / the zone glyph / the boss), the kicker, the name on a tape, the blurb
        // and the chips. (Practice lives on the Loadout screen, as in the web build.)
        class Card { public string id; public RectTransform rt, splat, squidA, squidB, tape; public float pick; }
        readonly System.Collections.Generic.List<Card> cards = new System.Collections.Generic.List<Card>();
        float t; bool picking;

        public static (string id, string name, string kicker, string stage, string time, string blurb, (string glyph, string text)[] chips, bool boss)[] modes()
        {
            float len = G.settings != null ? G.settings.matchLength : MATCH.defaultDuration;
            string dur = len < 120 ? $"{len:0} SEC" : $"{Mathf.RoundToInt(len / 60)} MIN";
            var list = new System.Collections.Generic.List<(string, string, string, string, string, string, (string, string)[], bool)>
            {
                ("turf", "TURF WAR", "CLASSIC", "tidewater", "day", "Two teams of four, one harbour. Ink the most ground before the whistle.",
                    new[] { ("users", "4 V 4"), ("clock", dur), ("bot", "VS BOTS") }, false),
                ("zones", "ZONE CONTROL", "RANKED RULES", "crossmarket", "day", "Take the live zone and hold it: your count ticks down from 100. The zone moves, so keep up!",
                    new[] { ("users", "4 V 4"), ("clock", $"{Mathf.RoundToInt(ZONES.duration / 60)}:00 + OT"), ("zone", "ROTATING ZONES") }, false),
            };
            if (BossOffer.available) list.Add(("boss", "BOSS BATTLE", "CO-OP", "kelpline", "dusk", BossOffer.blurb, BossOffer.chips(), true));
            return list.ToArray();
        }

        public override void build()
        {
            header("PLAY", "Pick how you want to play");
            cards.Clear();
            var M3 = modes();
            float w = M3.Length > 2 ? 400 : 460, hgt = M3.Length > 2 ? 560 : 600, gap = M3.Length > 2 ? 28 : 46;
            float x = 48;
            for (int i = 0; i < M3.Length; i++)
            {
                var m = M3[i];
                Color mc = m.boss ? UiTheme.B : UiTheme.A;
                var c = new Card { id = m.id };
                var card = UiKit.panel(root, "mode:" + m.id, UiTheme.PANEL, 22);
                var crt = (RectTransform)card.transform.parent;
                crt.place(0, 1, 0, 1, new Vector2(x, -160), new Vector2(w, hgt));
                crt.localRotation = Quaternion.Euler(0, 0, -(new[] { -1.4f, 0.6f, 1.4f })[Mathf.Min(i, 2)]);
                c.rt = crt;
                // ---- art (61 % of the card): stage image, tint, splat, hero, glare
                var art = UiKit.node("art", card.transform);
                art.anchorMin = new Vector2(0, 0.39f); art.anchorMax = new Vector2(1, 1); art.offsetMin = new Vector2(6, 0); art.offsetMax = new Vector2(-6, -6);
                art.gameObject.AddComponent<RectMask2D>();
                var bg = UiKit.image(art, "bg", Color.Lerp(mc, Color.black, 0.55f)); bg.rectTransform.fill();
                var img = UiKit.image(art, "img", m.boss ? new Color(0.5f, 0.48f, 0.52f) : new Color(0.82f, 0.82f, 0.82f), UiIcons.stage(m.stage, m.time));
                img.rectTransform.fill(-20, -20, -20, -20);
                var tint = UiKit.image(art, "tint", new Color(mc.r, mc.g, mc.b, 0.55f), UiKit.vgradient); tint.rectTransform.fill();
                var dark = UiKit.image(art, "dark", new Color(0.047f, 0.035f, 0.086f, 0.75f), UiKit.vgradient); dark.rectTransform.place(0, 0, 1, 0, Vector2.zero, Vector2.zero); dark.rectTransform.anchorMax = new Vector2(1, 0.42f); dark.rectTransform.offsetMax = Vector2.zero;
                var splat = UiKit.image(art, "splat", mc, UiIcons.load($"Icons/modesplat_{Mathf.Min(i, 2)}"));
                splat.rectTransform.place(0.5f, 0.4f, 0.5f, 0.5f, Vector2.zero, new Vector2(w * 0.72f, w * 0.72f));
                c.splat = splat.rectTransform;
                var hero = UiKit.node("hero", art).place(0.5f, 0, 0.5f, 0, new Vector2(0, 16), new Vector2(w * 0.8f, w * 0.3f));
                if (m.boss)
                {
                    var bs = UiKit.image(hero, "boss", Color.white, UiIcons.load("Icons/boss_silhouette")); bs.preserveAspect = true; bs.rectTransform.fill(-20, -10, -20, -30);
                }
                else
                {
                    float sq = w * 0.26f;
                    var a = UiKit.image(hero, "squidA", UiTheme.A, UiIcons.glyph("squid")); a.preserveAspect = true;
                    a.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-sq * 0.75f, 0), new Vector2(sq, sq)); a.rectTransform.localRotation = Quaternion.Euler(0, 0, 10);
                    a.gameObject.AddComponent<Shadow>().effectColor = UiTheme.K;
                    var b = UiKit.image(hero, "squidB", UiTheme.B, UiIcons.glyph("squid")); b.preserveAspect = true;
                    b.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(sq * 0.75f, 0), new Vector2(sq, sq)); b.rectTransform.localRotation = Quaternion.Euler(0, 0, -10); b.rectTransform.localScale = new Vector3(-1, 1, 1);
                    b.gameObject.AddComponent<Shadow>().effectColor = UiTheme.K;
                    c.squidA = a.rectTransform; c.squidB = b.rectTransform;
                    if (m.id == "zones")
                    {
                        var zg = UiKit.image(hero, "zone", Color.white, UiIcons.glyph("zone")); zg.preserveAspect = true;
                        zg.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(sq * 0.62f, sq * 0.62f));
                    }
                    else
                    {
                        var vs = UiKit.title(hero, "VS", 44, Color.white, TextAnchor.MiddleCenter, 3f);
                        vs.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(100, 60)); vs.rectTransform.localRotation = Quaternion.Euler(0, 0, 8);
                    }
                }
                // ---- kicker, tape, blurb, chips
                var kick = UiKit.roundImage(card.transform, "kicker", UiTheme.K, 8);
                kick.rectTransform.place(0, 1, 0, 1, new Vector2(18, -18), new Vector2(m.kicker.Length * 12 + 30, 30));
                var kt = UiKit.text(kick.transform, m.kicker, UiTheme.FS_XS, Color.white, TextAnchor.MiddleCenter, UiTheme.body, FontStyle.Bold); kt.rectTransform.fill(); kt.lineSpacing = 1;
                var tape = UiKit.image(card.transform, "tape", mc);
                tape.rectTransform.place(0, 0.39f, 0, 0.5f, new Vector2(12, 4), new Vector2(Mathf.Min(w - 30, m.name.Length * 26 + 50), 50));
                tape.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
                tape.gameObject.AddComponent<Shadow>().effectColor = UiTheme.K;
                var tt = UiKit.title(tape.transform, m.name, 34, Color.white, TextAnchor.MiddleLeft, 2.5f); tt.rectTransform.fill(16, 0, 8, 0);
                c.tape = tape.rectTransform;
                var blurb = UiKit.text(card.transform, m.blurb, UiTheme.FS_S, new Color(1, 1, 1, 0.86f), TextAnchor.UpperLeft, null, FontStyle.Bold);
                blurb.rectTransform.place(0, 0.39f, 0, 1, new Vector2(20, -38), new Vector2(w - 40, 80));
                float cx = 18;
                foreach (var ch in m.chips)
                {
                    float cw = ch.text.Length * 10 + 50;
                    var chip = UiKit.roundImage(card.transform, "chip", new Color(1, 1, 1, 0.1f), 14);
                    chip.rectTransform.place(0, 0, 0, 0, new Vector2(cx, 18), new Vector2(cw, 32));
                    var gi = UiKit.image(chip.transform, "g", Color.Lerp(mc, Color.white, 0.35f), UiIcons.glyph(ch.glyph)); gi.preserveAspect = true;
                    gi.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(8, 0), new Vector2(20, 20));
                    var gt = UiKit.text(chip.transform, ch.text, UiTheme.FS_XS, Color.white, TextAnchor.MiddleLeft, UiTheme.body, FontStyle.Bold);
                    gt.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(34, 0), new Vector2(cw - 38, 28));
                    cx += cw + 6;
                }
                var id = m.id;
                UiKit.press(card.gameObject, () => pick(c), "ui_confirm").scaleTarget = crt;
                cards.Add(c);
                x += w + gap;
            }
        }

        void pick(Card c)
        {
            if (picking) return;
            picking = true;
            c.pick = 0.0001f;
            G.audio?.play("splat_small", new AudioOpts { volume = 0.06f / 0.5f });
            SetupScreen.mode = c.id;
        }

        public override void onShow() { picking = false; foreach (var c in cards) { c.pick = 0; if (c.rt != null) c.rt.localScale = Vector3.one; } }

        public override void tick(float dt)
        {
            t += dt;
            foreach (var c in cards)
            {
                if (c.splat != null) c.splat.localRotation = Quaternion.Euler(0, 0, -t * 6);   // (iw-spin 60 s)
                float bob = Mathf.Sin(t * Mathf.PI * 2) * 6;
                if (c.squidA != null) c.squidA.anchoredPosition = new Vector2(c.squidA.anchoredPosition.x, Mathf.Max(0, bob));
                if (c.squidB != null) c.squidB.anchoredPosition = new Vector2(c.squidB.anchoredPosition.x, Mathf.Max(0, -bob));
                if (c.pick > 0)
                {
                    // iw-mode-pick: .94 → 1.09 → 1 over 0.5 s, then on to the setup
                    c.pick += dt;
                    float k = Mathf.Clamp01(c.pick / 0.5f);
                    float s = k < 0.45f ? Mathf.Lerp(0.94f, 1.09f, k / 0.45f) : Mathf.Lerp(1.09f, 1, (k - 0.45f) / 0.55f);
                    c.rt.localScale = new Vector3(s, s, 1);
                    if (c.pick >= 0.26f && picking) { picking = false; M.show("setup"); }
                }
            }
        }
    }

    // whether Boss Battle is offered on the mode screen (set up by the Boss mode: Boss/BossMode.cs)
    public static class BossOffer
    {
        public static bool available;
        public static string blurb = "Everyone's one squad against a giant crab in a rusted container. Sink it before time runs out!";
        public static System.Func<(string, string)[]> chipsFn;
        public static (string, string)[] chips() => chipsFn != null ? chipsFn() : new[] { ("users", "SQUAD OF 8"), ("clock", "4 MIN"), ("boss", "1 BOSS") };
    }
}
