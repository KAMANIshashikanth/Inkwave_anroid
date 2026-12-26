// menus.js _scr_howto and _scr_credits (Task 14): the Turf War rules in four cards plus the touch controls, and the
// credits — Color Splash, "Original game: INKWAVE by Jayden Davis" with the MIT licence text (LICENSE-INKWAVE.txt,
// copied to Resources/UI/license-inkwave.txt), the fonts' OFL credit and the squidkid cast.
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class HowToScreen : MenuScreen
    {
        public static string returnTo = "main";
        public override string parent => returnTo;
        public override string scrim => "dim";

        public override void build()
        {
            // menus.js _scr_howto: the rules of the two battle modes (a switch picks Turf War / Zone Control) as illustrated
            // cards (RULE_ART / ZONE_RULE_ART, baked by Tools/bake/pages/menu-art.js), Zone Control's notes, and the controls
            var head = header("HOW TO PLAY", "Turf War in 30 seconds");
            headSub = head.Find("sub")?.GetComponent<Text>();
            var m = G.match;
            rulesMode = m != null && !m.attract && !m.practice && m.zones != null ? "zones" : SetupScreen.mode == "zones" ? "zones" : "turf";
            var segHost = UiKit.node("modes", root).place(0, 1, 0, 1, new Vector2(44, -140), new Vector2(460, 44));
            UiKit.seg(segHost, new (object, string)[] { ("turf", "TURF WAR"), ("zones", "ZONE CONTROL") }, rulesMode, v => { rulesMode = (string)v; renderRules(); }, 220, 44);
            rulesEl = UiKit.node("rules", root).place(0, 1, 0, 1, new Vector2(44, -196), new Vector2(1240, 300));
            renderRules();
            var cp = UiKit.panel(root, "controls", UiTheme.PANEL, 18);
            var crt = (RectTransform)cp.transform.parent;
            crt.anchorMin = new Vector2(0, 0); crt.anchorMax = new Vector2(1, 0); crt.pivot = new Vector2(0, 0);
            crt.offsetMin = new Vector2(44, 24); crt.offsetMax = new Vector2(-40, 300);
            var ct = UiKit.text(cp.transform, "TOUCH CONTROLS", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            ct.rectTransform.place(0, 1, 0, 0.5f, new Vector2(20, -22), new Vector2(300, 22));
            (string k, string v)[] list =
            {
                ("Left thumb", "Move — the stick appears where you touch"),
                ("Right side drag", "Look around and aim"),
                ("FIRE (big button)", "Shoot — drag on it to aim while firing"),
                ("SQUID", "Hold to dive into your ink and swim"),
                ("JUMP", "Jump (squid: leap out of the ink)"),
                ("SUB", "Hold to aim the sub weapon, release to throw"),
                ("SP", "Use your special when the gauge is full"),
                ("MAP", "Open the big map to spot turf and teammates"),
                ("II", "Pause the match (or press Back)"),
                ("YEAH", "Cheer for your team"),
            };
            for (int i = 0; i < list.Length; i++)
            {
                int col = i % 2, row = i / 2;
                var key = UiKit.roundImage(cp.transform, "key", Color.white, 8);
                key.rectTransform.place(col * 0.5f, 1, 0, 0.5f, new Vector2(20, -60 - row * 42), new Vector2(170, 32));
                var kt = UiKit.text(key.transform, list[i].k, UiTheme.FS_XS, UiTheme.K, TextAnchor.MiddleCenter, UiTheme.display); kt.rectTransform.fill(4, 0, 4, 0);
                var vt = UiKit.text(cp.transform, list[i].v, UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
                vt.rectTransform.place(col * 0.5f, 1, 0, 0.5f, new Vector2(204, -60 - row * 42), new Vector2(380, 32));
            }
        }

        string rulesMode = "turf";
        RectTransform rulesEl; Text headSub;
        static readonly (string art, string title, string text)[] RULES =
        {
            ("rule_turf", "Ink the turf", "Paint the ground in your team’s color. When time runs out, the team with the most turf wins."),
            ("rule_swim", "Swim to refill", "Dive into your own ink as a squid to move fast, hide and refill your ink tank."),
            ("rule_enemy", "Avoid enemy ink", "Enemy ink slows you down and hurts. Paint over it to take the ground back."),
            ("rule_climb", "Climb inked walls", "Ink a wall, then swim straight up it as a squid to reach high ground."),
        };
        static readonly (string art, string title, string text)[] ZONE_RULES =
        {
            ("zrule_take", "Take the zone", "Ink 80% of the live zone to take it. Ink 40% of a zone they hold to knock it back to neutral."),
            ("zrule_count", "Count down from 100", "Hold the zone and your count ticks down — 1 a second at the centre. First to 0, or lowest count at time up, wins."),
            ("zrule_rotate", "Zones rotate", "Every 30–60 s the live zone swaps between the centre and a side zone: 1 point per 2 s on your half, per ½ s on theirs."),
            ("zrule_penalty", "Don’t lose it", "If they take the zone from you, ¾ of what you counted since you took it becomes a penalty: your count won’t move until you count it off."),
        };
        static readonly float[] TILT = { -1.2f, 1, 0.8f, -1 };

        void renderRules()
        {
            for (int i = rulesEl.childCount - 1; i >= 0; i--) Object.Destroy(rulesEl.GetChild(i).gameObject);
            bool zones = rulesMode == "zones";
            if (headSub != null) headSub.text = (zones ? "Zone Control" : "Turf War") + " in 30 seconds";
            var R = zones ? ZONE_RULES : RULES;
            for (int i = 0; i < R.Length; i++)
            {
                var c = UiKit.panel(rulesEl, "rule", UiTheme.PANEL, 18);
                var prt = (RectTransform)c.transform.parent;
                prt.place(0, 1, 0, 1, new Vector2(i * 300, 0), new Vector2(284, zones ? 236 : 290));
                prt.localRotation = Quaternion.Euler(0, 0, -TILT[i]);
                var art = UiIcons.art(c.transform, R[i].art, UiTheme.A, UiTheme.B);
                art.rt.place(0.5f, 1, 0.5f, 1, new Vector2(0, -8), new Vector2(zones ? 150 : 210, zones ? 100 : 140));
                var n = UiKit.title(c.transform, (i + 1).ToString(), 40, new Color(1, 1, 1, 0.12f), TextAnchor.UpperRight, 0);
                n.rectTransform.place(1, 1, 1, 1, new Vector2(-14, -8), new Vector2(60, 50));
                float y0 = zones ? -112 : -152;
                var t = UiKit.title(c.transform, R[i].title, 24, Color.white, TextAnchor.MiddleLeft, 2);
                t.rectTransform.place(0, 1, 0, 0.5f, new Vector2(16, y0), new Vector2(262, 32));
                var d = UiKit.text(c.transform, R[i].text, UiTheme.FS_XS, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
                d.rectTransform.place(0, 1, 0, 1, new Vector2(16, y0 - 20), new Vector2(256, 110));
            }
            if (zones)
            {
                // menus.js zoneNotes
                (string g, string b, string s)[] notes =
                {
                    ("bolt", "Specials charge fast", " while the other team holds the zone — use them to break in."),
                    ("clock", "Overtime:", " at time up, the team behind plays on while it holds the zone."),
                };
                for (int i = 0; i < notes.Length; i++)
                {
                    var nb = UiKit.roundImage(rulesEl, "note", new Color(0, 0, 0, 0.45f), 14);
                    nb.rectTransform.place(0, 1, 0, 1, new Vector2(i * 600, -248), new Vector2(584, 46));
                    var ic = UiKit.image(nb.transform, "ic", UiTheme.A, UiIcons.glyph(notes[i].g)); ic.preserveAspect = true;
                    ic.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(12, 0), new Vector2(26, 26));
                    var tx = UiKit.text(nb.transform, $"<b>{notes[i].b}</b>{notes[i].s}", UiTheme.FS_XS, Color.white, TextAnchor.MiddleLeft);
                    tx.supportRichText = true;
                    tx.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(48, 0), new Vector2(526, 42));
                }
            }
        }
    }

    public class CreditsScreen : MenuScreen
    {
        public override string scrim => "dim";
        public override void build()
        {
            header("CREDITS", "The squidkids and code behind Color Splash");
            var p = UiKit.panel(root, "panel", UiTheme.PANEL, 20);
            var prt = (RectTransform)p.transform.parent;
            prt.anchorMin = new Vector2(0, 0); prt.anchorMax = new Vector2(1, 1);
            prt.offsetMin = new Vector2(44, 24); prt.offsetMax = new Vector2(-40, -140);
            var content = UiKit.scrollList(UiKit.node("scroll", p.transform).fill(20, 14, 20, 14), 4, 6);
            void head(string s) { var r = UiKit.row(content, 40); var t = UiKit.title(r, s, 26, UiTheme.A, TextAnchor.LowerLeft, 1.8f); t.rectTransform.fill(); }
            void line(string s, bool dim = false, int size = UiTheme.FS_M)
            {
                var r = UiKit.node("line", content);
                var t = r.gameObject.AddComponent<Text>();
                t.font = UiTheme.body; t.fontSize = size; t.fontStyle = FontStyle.Bold; t.color = dim ? UiTheme.MUTED : Color.white;
                t.text = s; t.raycastTarget = false; t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            }
            head(Config.GAME_TITLE);
            line("An offline Android port for phones and tablets.", true);
            head("Original game");
            line("INKWAVE by Jayden Davis");
            line("MIT License · github.com/jaydendavisnc/inkwave", true);
            line("Every squidkid, weapon, stage, ink effect, song and sound in Color Splash is generated from the INKWAVE code.", true);
            head("Typography");
            line("Titan One — Font Diner");
            line("Rubik — Hubert & Fischer");
            line("SIL Open Font License", true);
            head("Starring the squidkids");
            line(string.Join(" · ", Config.BOT_NAMES), true);
            head("Special thanks");
            line("Everyone who ever painted a wall");
            line("Every bot that got splatted in testing");
            line("And you, for playing");
            head("INKWAVE licence");
            var lic = Resources.Load<TextAsset>("UI/license-inkwave");
            line(lic != null ? lic.text.Trim() : "MIT License — Copyright (c) 2026 Jayden Davis", true, UiTheme.FS_S);
        }
    }
}
