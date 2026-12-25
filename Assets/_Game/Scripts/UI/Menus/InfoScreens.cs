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
            header("HOW TO PLAY", "The rules in 30 seconds");
            (string icon, string title, string text)[] rules =
            {
                ("drop", "Ink the turf", "Paint the ground in your team’s color. When time runs out, the team with the most turf wins."),
                ("squid", "Swim to refill", "Dive into your own ink as a squid to move fast, hide and refill your ink tank."),
                ("death", "Avoid enemy ink", "Enemy ink slows you down and hurts. Paint over it to take the ground back."),
                ("rotate", "Climb inked walls", "Ink a wall, then swim straight up it as a squid to reach high ground."),
            };
            for (int i = 0; i < rules.Length; i++)
            {
                var c = UiKit.panel(root, "rule", UiTheme.PANEL, 18);
                ((RectTransform)c.transform.parent).place(0, 1, 0, 1, new Vector2(44 + i * 300, -150), new Vector2(284, 230));
                var disc = UiKit.roundImage(c.transform, "disc", UiTheme.A, 36);
                disc.rectTransform.place(0, 1, 0, 1, new Vector2(18, -18), new Vector2(72, 72));
                var ic = UiKit.image(disc.transform, "ic", UiTheme.ink(UiTheme.A), UiIcons.glyph(rules[i].icon)); ic.preserveAspect = true; ic.rectTransform.fill(14, 14, 14, 14);
                var n = UiKit.title(c.transform, (i + 1).ToString(), 40, new Color(1, 1, 1, 0.12f), TextAnchor.UpperRight, 0);
                n.rectTransform.place(1, 1, 1, 1, new Vector2(-16, -10), new Vector2(60, 50));
                var t = UiKit.title(c.transform, rules[i].title, 26, Color.white, TextAnchor.MiddleLeft, 2);
                t.rectTransform.place(0, 1, 0, 0.5f, new Vector2(18, -116), new Vector2(260, 34));
                var d = UiKit.text(c.transform, rules[i].text, UiTheme.FS_S, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
                d.rectTransform.place(0, 1, 0, 1, new Vector2(18, -138), new Vector2(250, 84));
            }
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
