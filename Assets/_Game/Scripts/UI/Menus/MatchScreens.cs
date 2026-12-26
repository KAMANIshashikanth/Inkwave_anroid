// menus.js _scr_pause and _scr_results (Task 14). Pause: RESUME / SETTINGS / HOW TO PLAY / QUIT MATCH (press twice)
// beside the match card (mode, bots, stage, time left, your turf / splats / splatted / special, both squads).
// Results: VICTORY / DEFEAT, the turf split (+ the PHOTO FINISH / LANDSLIDE tag), both squads' turf points and splats with
// each player's award badges, YOUR MEDALS (menu-art.js computeAwards — stamped in one by one), the XP earned with the level bar,
// then PLAY AGAIN (same stage and rules), CHANGE STAGE or MAIN MENU.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class MatchSetup
    {
        public string mode = "turf", map = "tidewater", time = "day", difficulty = "normal";
        public float duration = 180;
        public bool practice => mode == "practice";
    }

    public class MatchSummary
    {
        public bool won, practice;
        public Vector2 coverage;
        public string mode = "turf", reason; public int[] counts; public float[] penalty;   // Zone Control: the final counts
        public Boss.BossResult boss;                                                       // Boss Battle: the fight's numbers
        public string map, time;
        public Profile.XpGain xp;
        public readonly System.Collections.Generic.List<PlayerLine> players = new System.Collections.Generic.List<PlayerLine>();
        public class PlayerLine { public string name, weapon; public int team, splats, deaths, weakHits; public float turf, damage; public bool local, bot; public CharacterStyle.Style style; }
    }

    public class PauseScreen : MenuScreen
    {
        public override string scrim => "dim";
        public override string parent => null;
        Text quitLabel, modeText, mapText, timeText, turf, splats, deaths, special;
        RectTransform squadA, squadB;
        float quitArmed, refreshT;

        public override void build()
        {
            var splat = UiKit.image(root, "splat", UiTheme.A, UiIcons.glyph("splat"));
            splat.rectTransform.place(0, 1, 0.5f, 0.5f, new Vector2(110, -140), new Vector2(150, 150));
            var t = UiKit.title(root, "PAUSED", 76, Color.white, TextAnchor.MiddleLeft, 3.5f);
            t.rectTransform.place(0, 1, 0, 0.5f, new Vector2(54, -150), new Vector2(500, 100));
            float y = -230;
            var resume = UiKit.button(root, "RESUME", () => GameMain.instance.resumeMatch(), "light", UiIcons.glyph("play"), null, 34, 14);
            resume.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(400, 74)); y -= 92;
            var set = UiKit.button(root, "SETTINGS", () => { SettingsScreen.returnTo = "pause"; M.show("settings"); }, "dark", UiIcons.glyph("gear"), null, 28, 12);
            set.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(380, 60)); y -= 74;
            var how = UiKit.button(root, "HOW TO PLAY", () => { HowToScreen.returnTo = "pause"; M.show("howto"); }, "dark", UiIcons.glyph("question"), null, 28, 12);
            how.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(380, 60)); y -= 74;
            var quit = UiKit.button(root, "QUIT MATCH", onQuit, "dark", UiIcons.glyph("close"), null, 28, 12);
            quit.rt.place(0, 1, 0, 1, new Vector2(48, y), new Vector2(380, 60));
            quitLabel = quit.label;

            var card = UiKit.panel(root, "match", UiTheme.PANEL, 20);
            var crt = (RectTransform)card.transform.parent;
            crt.anchorMin = new Vector2(1, 0.5f); crt.anchorMax = new Vector2(1, 0.5f); crt.pivot = new Vector2(1, 0.5f);
            crt.anchoredPosition = new Vector2(-44, 0); crt.sizeDelta = new Vector2(600, 480);
            var chip = UiKit.roundImage(card.transform, "mode", UiTheme.A, 10);
            chip.rectTransform.place(0, 1, 0, 1, new Vector2(20, -20), new Vector2(130, 30));
            modeText = UiKit.title(chip.transform, "TURF WAR", UiTheme.FS_S, UiTheme.ink(UiTheme.A), TextAnchor.MiddleCenter, 0); modeText.rectTransform.fill();
            mapText = UiKit.title(card.transform, "", 28, Color.white, TextAnchor.MiddleLeft, 2);
            mapText.rectTransform.place(0, 1, 0, 0.5f, new Vector2(20, -76), new Vector2(400, 36));
            timeText = UiKit.title(card.transform, "", 40, Color.white, TextAnchor.MiddleRight, 2.5f);
            timeText.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-24, -52), new Vector2(160, 50));
            var you = UiKit.roundImage(card.transform, "you", new Color(1, 1, 1, 0.06f), 14);
            you.rectTransform.place(0, 1, 0, 1, new Vector2(20, -108), new Vector2(560, 80));
            turf = stat(you.transform, 0, "TURF"); splats = stat(you.transform, 1, "SPLATS"); deaths = stat(you.transform, 2, "SPLATTED"); special = stat(you.transform, 3, "SPECIAL");
            squadA = UiKit.node("A", card.transform).place(0, 1, 0, 1, new Vector2(20, -204), new Vector2(272, 260));
            squadB = UiKit.node("B", card.transform).place(0, 1, 0, 1, new Vector2(308, -204), new Vector2(272, 260));
        }

        Text stat(Transform parent, int i, string label)
        {
            var box = UiKit.node("s" + i, parent).place(0, 0.5f, 0, 0.5f, new Vector2(8 + i * 138, 0), new Vector2(132, 70));
            var v = UiKit.title(box, "0", 28, Color.white, TextAnchor.MiddleCenter, 2); v.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 8), new Vector2(130, 36));
            var l = UiKit.text(box, label, 11, UiTheme.MUTED, TextAnchor.MiddleCenter, UiTheme.display); l.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -20), new Vector2(130, 16));
            return v;
        }

        void squad(RectTransform host, int team, Match m)
        {
            foreach (Transform c in host) Object.Destroy(c.gameObject);
            var col = G.teamColors[team];
            var head = UiKit.title(host, (GameMain.instance?.palette?.names[team] ?? Config.TEAM_NAMES[team]).ToUpperInvariant(), UiTheme.FS_M, col, TextAnchor.MiddleLeft, 1.4f);
            head.rectTransform.place(0, 1, 0, 0.5f, new Vector2(4, -12), new Vector2(260, 24));
            int i = 0;
            foreach (var a in m.actors)
            {
                if (a.team != team) continue;
                var row = UiKit.roundImage(host, "p", a.isLocal ? new Color(col.r, col.g, col.b, 0.28f) : new Color(1, 1, 1, 0.05f), 10);
                row.rectTransform.place(0, 1, 0, 1, new Vector2(0, -30 - i * 46), new Vector2(272, 40));
                var ih = UiKit.node("ic", row.transform).place(0, 0.5f, 0, 0.5f, new Vector2(6, 0), new Vector2(34, 34));
                var ic = UiIcons.weapon(ih, a.weapon.id, col); ic.rt.fill();
                var n = UiKit.text(row.transform, a.name + (a.isLocal ? "  (YOU)" : ""), UiTheme.FS_S, a.alive ? Color.white : UiTheme.MUTED, TextAnchor.MiddleLeft, null, FontStyle.Bold);
                n.rectTransform.fill(48, 0, 50, 0);
                var st = UiKit.text(row.transform, a.alive ? (a.specialReady() ? "READY" : "") : $"{Mathf.CeilToInt(a.respawnTimer)}s", UiTheme.FS_XS, a.alive ? UiTheme.HV : UiTheme.MUTED, TextAnchor.MiddleRight, UiTheme.display);
                st.rectTransform.fill(0, 0, 10, 0);
                i++;
            }
        }

        public override void onShow()
        {
            quitArmed = 0; quitLabel.text = "QUIT MATCH";
            refresh();
        }

        void refresh()
        {
            var m = G.match;
            if (m == null) return;
            modeText.text = m.practice ? "PRACTICE" : "TURF WAR";
            mapText.text = Config.mapById(G.level?.layout?.id)?.name ?? "";
            float t = Mathf.Max(0, m.time);
            timeText.text = m.practice ? "FREE" : $"{Mathf.FloorToInt(t / 60)}:{Mathf.FloorToInt(t % 60):00}";
            var loc = m.local;
            if (loc != null)
            {
                turf.text = $"{loc.stats.turf:0}p"; splats.text = loc.stats.splats.ToString(); deaths.text = loc.stats.deaths.ToString();
                special.text = Mathf.RoundToInt(loc.specialFrac() * 100) + "%";
            }
            squad(squadA, 0, m);
            squadB.gameObject.SetActive(!m.practice);
            if (!m.practice) squad(squadB, 1, m);
        }

        void onQuit()
        {
            if (quitArmed <= 0) { quitArmed = 2.6f; quitLabel.text = "TAP AGAIN TO QUIT"; quitLabel.color = UiTheme.DANGER; G.audio?.play("ui_click"); return; }
            GameMain.instance.quitMatch();
        }

        public override void tick(float dt)
        {
            if (quitArmed > 0) { quitArmed -= dt; if (quitArmed <= 0) { quitLabel.text = "QUIT MATCH"; quitLabel.color = Color.white; } }
        }
        public override bool back() { GameMain.instance.resumeMatch(); return true; }
    }

    public class ResultsScreen : MenuScreen
    {
        public static MatchSummary data;
        public override string scrim => "dim";
        public override string parent => "main";
        Text banner, pctA, pctB, xpGain, lvl, lvlUp;
        Image barA, xpFill;
        RectTransform squadA, squadB, medalsRt, tagRt;
        float t, xpFrom, xpTo; bool levelled;
        List<Awards.Award>[] awards;
        readonly List<(RectTransform rt, float at, bool done, bool mvp)> medalFx = new List<(RectTransform, float, bool, bool)>();

        public override void build()
        {
            banner = UiKit.title(root, "VICTORY!", 84, Color.white, TextAnchor.MiddleLeft, 4f);
            banner.rectTransform.place(0, 1, 0, 0.5f, new Vector2(48, -70), new Vector2(600, 110));
            var bar = UiKit.panel(root, "turf", UiTheme.B, 16, true, 3);
            ((RectTransform)bar.transform.parent).place(0.5f, 1, 0.5f, 1, new Vector2(0, -302), new Vector2(820, 40));
            bar.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            barA = UiKit.image(bar.transform, "a", UiTheme.A);
            barA.rectTransform.anchorMin = Vector2.zero; barA.rectTransform.anchorMax = new Vector2(0.5f, 1); barA.rectTransform.offsetMin = barA.rectTransform.offsetMax = Vector2.zero;
            pctA = UiKit.title(bar.transform, "", 26, Color.white, TextAnchor.MiddleLeft, 2); pctA.rectTransform.fill(16, 0, 0, 0);
            pctB = UiKit.title(bar.transform, "", 26, Color.white, TextAnchor.MiddleRight, 2); pctB.rectTransform.fill(0, 0, 16, 0);
            squadA = UiKit.node("A", root).place(0.5f, 1, 1, 1, new Vector2(-10, -352), new Vector2(400, 220));
            squadB = UiKit.node("B", root).place(0.5f, 1, 0, 1, new Vector2(10, -352), new Vector2(400, 220));
            medalsRt = UiKit.node("medals", root).place(0, 1, 0, 1, new Vector2(40, -126), new Vector2(240, 300));
            tagRt = UiKit.node("tag", root).place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -334), new Vector2(260, 24));
            var xp = UiKit.panel(root, "xp", UiTheme.PANEL, 16);
            ((RectTransform)xp.transform.parent).place(0.5f, 0, 0.5f, 0, new Vector2(-230, 34), new Vector2(500, 96));
            var lp = UiKit.roundImage(xp.transform, "lvl", Color.white, 10);
            lp.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(16, 0), new Vector2(80, 36));
            lvl = UiKit.title(lp.transform, "", UiTheme.FS_L, UiTheme.K, TextAnchor.MiddleCenter, 0); lvl.rectTransform.fill();
            var mh = UiKit.node("bar", xp.transform).place(0, 0.5f, 0, 0.5f, new Vector2(110, -12), new Vector2(370, 16));
            xpFill = UiKit.meter(mh, 0, UiTheme.A, 16); ((RectTransform)xpFill.transform.parent).fill();
            xpGain = UiKit.title(xp.transform, "", UiTheme.FS_L, Color.white, TextAnchor.MiddleLeft, 1.5f);
            xpGain.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(110, 16), new Vector2(240, 28));
            lvlUp = UiKit.title(xp.transform, "LEVEL UP!", UiTheme.FS_L, UiTheme.HV, TextAnchor.MiddleRight, 1.5f);
            lvlUp.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-18, 16), new Vector2(180, 28));
            var again = UiKit.button(root, "PLAY AGAIN", () => GameMain.instance.playAgain(), "accent", UiIcons.glyph("rotate"), null, 30, 14);
            again.rt.place(0.5f, 0, 0, 0, new Vector2(290, 70), new Vector2(330, 64)); again.press.sound = "ui_confirm";
            var stage = UiKit.button(root, "CHANGE STAGE", () => { GameMain.instance.toMenu("setup"); }, "dark", UiIcons.glyph("map"), null, 17, 12);
            stage.rt.place(0.5f, 0, 0, 0, new Vector2(290, 18), new Vector2(206, 44));
            var menu = UiKit.button(root, "MENU", () => GameMain.instance.toMenu("main"), "dark", UiIcons.glyph("back"), null, 17, 12);
            menu.rt.place(0.5f, 0, 0, 0, new Vector2(506, 18), new Vector2(114, 44));
        }

        void squad(RectTransform host, int team)
        {
            foreach (Transform c in host) Object.Destroy(c.gameObject);
            var col = G.teamColors[team];
            var head = UiKit.title(host, (GameMain.instance?.palette?.names[team] ?? Config.TEAM_NAMES[team]).ToUpperInvariant(), UiTheme.FS_L, col, TextAnchor.MiddleLeft, 1.6f);
            head.rectTransform.place(0, 1, 0, 0.5f, new Vector2(6, -14), new Vector2(380, 28));
            var cols = UiKit.text(host, "TURF   SPLATS / SPLATTED", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleRight, UiTheme.display);
            cols.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-12, -14), new Vector2(240, 20));
            int i = 0;
            foreach (var p in data.players)
            {
                if (p.team != team) continue;
                var row = UiKit.roundImage(host, "p", p.local ? new Color(col.r, col.g, col.b, 0.3f) : new Color(0.08f, 0.07f, 0.11f, 0.82f), 10);
                row.rectTransform.place(0, 1, 0, 1, new Vector2(0, -32 - i * 46), new Vector2(400, 42));
                var ih = UiKit.node("ic", row.transform).place(0, 0.5f, 0, 0.5f, new Vector2(6, 0), new Vector2(38, 38));
                var ic = UiIcons.weapon(ih, p.weapon, col); ic.rt.fill();
                var n = UiKit.text(row.transform, p.name + (p.local ? "  (YOU)" : ""), UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
                n.rectTransform.fill(52, 0, 150, 0);
                // award badges (menu-art.js awardBadge): a metal disc with the award's icon, after the name
                int pi = data.players.IndexOf(p);
                if (awards != null && pi >= 0)
                {
                    float bx = 52 + Mathf.Min(n.preferredWidth, 190) + 8;
                    foreach (var aw in awards[pi]) { badge(row.transform, aw, new Vector2(bx, 0), 24); bx += 26; }
                }
                var s = UiKit.text(row.transform, $"{p.turf:0}p   {p.splats} / {p.deaths}", UiTheme.FS_S, Color.white, TextAnchor.MiddleRight, UiTheme.display);
                s.rectTransform.fill(0, 0, 12, 0);
                i++;
            }
        }

        // Boss Battle: the squad ranked by damage, split over two columns (4 + 4) — menus.js bossTable
        void squadBoss(RectTransform host, List<MatchSummary.PlayerLine> ranked, int start)
        {
            foreach (Transform c in host) Object.Destroy(c.gameObject);
            var col = G.teamColors[0];
            var head = UiKit.title(host, start > 0 ? "SQUAD · 5–8" : data.won ? "SQUAD · SUNK IT" : "SQUAD · TOP 4", UiTheme.FS_L, col, TextAnchor.MiddleLeft, 1.6f);
            head.rectTransform.place(0, 1, 0, 0.5f, new Vector2(6, -14), new Vector2(380, 28));
            var cols = UiKit.text(host, "DAMAGE   WEAK   SPLATS / SPLATTED", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleRight, UiTheme.display);
            cols.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-12, -14), new Vector2(280, 20));
            for (int i = 0; i < 4 && start + i < ranked.Count; i++)
            {
                var p = ranked[start + i];
                var row = UiKit.roundImage(host, "p", p.local ? new Color(col.r, col.g, col.b, 0.3f) : new Color(0.08f, 0.07f, 0.11f, 0.82f), 10);
                row.rectTransform.place(0, 1, 0, 1, new Vector2(0, -32 - i * 46), new Vector2(400, 42));
                var rk = UiKit.title(row.transform, (start + i + 1).ToString(), UiTheme.FS_S, UiTheme.MUTED, TextAnchor.MiddleCenter, 0); rk.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(2, 0), new Vector2(16, 30));
                var ih = UiKit.node("ic", row.transform).place(0, 0.5f, 0, 0.5f, new Vector2(18, 0), new Vector2(34, 34));
                var ic = UiIcons.weapon(ih, p.weapon, col); ic.rt.fill();
                var n = UiKit.text(row.transform, p.name + (p.local ? "  (YOU)" : ""), UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
                n.rectTransform.fill(58, 0, 170, 0);
                int pi = data.players.IndexOf(p);
                if (awards != null && pi >= 0)
                {
                    float bx = 58 + Mathf.Min(n.preferredWidth, 150) + 8;
                    foreach (var aw in awards[pi]) { if (bx > 230) break; badge(row.transform, aw, new Vector2(bx, 0), 22); bx += 24; }
                }
                var s = UiKit.text(row.transform, $"{p.damage:#,0}   {p.weakHits}   {p.splats} / {p.deaths}", UiTheme.FS_S, Color.white, TextAnchor.MiddleRight, UiTheme.display);
                s.rectTransform.fill(0, 0, 12, 0);
            }
        }
        static string clock(float t) { t = Mathf.Max(0, t); int m = Mathf.FloorToInt(t / 60), ss = Mathf.FloorToInt(t % 60); return $"{m}:{ss:00}"; }
        float bossHpLeft = 1, bossTime; bool bossRes;

        static void badge(Transform host, Awards.Award aw, Vector2 pos, float size)
        {
            var d = UiKit.image(host, "aw:" + aw.def.id, Awards.metal(aw.def.metal, 1), UiSprites.disc);
            d.rectTransform.place(0, 0.5f, 0, 0.5f, pos, new Vector2(size, size));
            var e = UiKit.image(d.transform, "edge", UiTheme.K, UiSprites.ring); e.rectTransform.fill(-1, -1, -1, -1);
            var ic = UiKit.node("i", d.transform); ic.anchorMin = new Vector2(0.16f, 0.16f); ic.anchorMax = new Vector2(0.84f, 0.84f); ic.offsetMin = ic.offsetMax = Vector2.zero;
            UiIcons.twoTone(ic, "award", aw.def.icon, Awards.metal(aw.def.metal, 2)).rt.fill();
        }
        // menu-art.js medalMarkup: the big stamped medal (burst, ribbon, metal disc with the icon, label + value)
        RectTransform medal(Transform host, Awards.Award aw, int i)
        {
            var rt = UiKit.node("medal:" + aw.def.id, host);
            var burst = UiKit.image(rt, "burst", UiTheme.A, UiIcons.load("Icons/splat_kc" + (i % 4))); burst.preserveAspect = true; burst.rectTransform.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -38), new Vector2(92, 92));
            var rib = UiKit.image(rt, "ribbon", UiTheme.B); rib.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, 0), new Vector2(26, 30));
            var disc = UiKit.image(rt, "disc", Awards.metal(aw.def.metal, 1), UiSprites.disc); disc.rectTransform.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -40), new Vector2(64, 64));
            var rim = UiKit.image(disc.transform, "rim", Awards.metal(aw.def.metal, 0), UiSprites.ring); rim.rectTransform.fill(3, 3, 3, 3);
            var edge = UiKit.image(disc.transform, "edge", UiTheme.K, UiSprites.ring); edge.rectTransform.fill(-2, -2, -2, -2);
            var ic = UiKit.node("i", disc.transform); ic.anchorMin = new Vector2(0.2f, 0.2f); ic.anchorMax = new Vector2(0.8f, 0.8f); ic.offsetMin = ic.offsetMax = Vector2.zero;
            UiIcons.twoTone(ic, "award", aw.def.icon, Awards.metal(aw.def.metal, 2)).rt.fill();
            var lab = UiKit.title(rt, aw.def.label, 15, Color.white, TextAnchor.MiddleCenter, 2); lab.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -76), new Vector2(150, 20));
            var val = UiKit.text(rt, aw.value ?? "", 11, UiTheme.MUTED, TextAnchor.MiddleCenter); val.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -96), new Vector2(150, 16));
            return rt;
        }

        public override void onShow()
        {
            if (data == null) return;
            t = 0;
            // awards from the final stats (practice: none)
            foreach (Transform c in medalsRt) Object.Destroy(c.gameObject);
            foreach (Transform c in tagRt) Object.Destroy(c.gameObject);
            medalFx.Clear();
            awards = null;
            bossRes = false;
            if (!data.practice)
            {
                var kids = new List<(string, CharacterStyle.Style, string)>();
                var me = data.players.Find(q => q.local);
                int myTeam = me != null ? me.team : 0;
                if (me != null) kids.Add((me.weapon, G.profile.style, me.name));
                foreach (var q in data.players) if (q.team == myTeam && !q.local && kids.Count < 4) kids.Add((q.weapon, q.style, q.name));
                bossRes = data.mode == "boss";
                if (bossRes)
                {
                    // the squad's top four (by damage) on the podium
                    kids.Clear();
                    var top = new List<MatchSummary.PlayerLine>(data.players); top.Sort((x1, x2) => x2.damage.CompareTo(x1.damage));
                    for (int i = 0; i < Mathf.Min(4, top.Count); i++) kids.Add((top[i].weapon, top[i].local ? G.profile.style : top[i].style, top[i].name));
                }
                var sc = Showcase.ensure();
                sc.focus = new Vector2(0.6f, 0.73f);
                sc.showResults(data.won, G.teamColors[myTeam], kids);
                var res = Awards.compute(data.players, data.won, data.coverage);
                awards = bossRes ? Awards.computeBoss(data.players) : res.byPlayer;
                if (bossRes) res.match.Clear();
                int self = data.players.FindIndex(q => q.local);
                if (self >= 0 && awards[self].Count > 0)
                {
                    var cap = UiKit.roundImage(medalsRt, "cap", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.82f), 12);
                    cap.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(130, 24));
                    var ct = UiKit.text(cap.transform, "YOUR MEDALS", UiTheme.FS_XS, Color.white, TextAnchor.MiddleCenter, null, FontStyle.Bold); ct.rectTransform.fill();
                    var list = awards[self];
                    for (int i = 0; i < Mathf.Min(4, list.Count); i++)
                    {
                        var m = medal(medalsRt, list[i], i);
                        m.place(0, 1, 0.5f, 1, new Vector2(56 + i * 100, -28), new Vector2(110, 116));
                        m.localScale = Vector3.one * 0.82f;
                        m.localScale = Vector3.zero;
                        medalFx.Add((m, 1.0f + i * 0.5f, false, list[i].def.id == "mvp"));
                    }
                }
                foreach (var tg in res.match)
                {
                    var pill = UiKit.roundImage(tagRt, "tag", UiTheme.HV, 12); pill.rectTransform.fill();
                    var tt = UiKit.text(pill.transform, $"<b>{tg.label}</b>  {tg.value}", UiTheme.FS_S, UiTheme.K, TextAnchor.MiddleCenter); tt.rectTransform.fill();
                }
            }
            var A = G.teamColors[0];
            banner.text = data.practice ? "PRACTICE OVER" : data.won ? "VICTORY!" : "DEFEAT";
            banner.color = data.won ? Color.white : UiTheme.MUTED;
            float a = data.coverage.x, b = data.coverage.y, sum = Mathf.Max(1e-4f, a + b);
            barA.color = A; barA.transform.parent.GetComponent<Image>().color = G.teamColors[1];
            barA.rectTransform.anchorMax = new Vector2(a / sum, 1);
            pctA.text = $"{a * 100:0.0}%"; pctB.text = $"{b * 100:0.0}%";
            if (data.mode == "zones" && data.counts != null)
            {
                // Zone Control: the count each team had left (the lower count won); the bar shares the progress to 0
                float pa = 100 - data.counts[0], pb = 100 - data.counts[1], ps = Mathf.Max(1, pa + pb);
                barA.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(pa / ps), 1);
                pctA.text = $"COUNT {data.counts[0]}"; pctB.text = $"COUNT {data.counts[1]}";
            }
            pctA.color = UiTheme.ink(A); pctB.color = UiTheme.ink(G.teamColors[1]);
            // dark text on a light team colour: a light outline (a dark one turned the number into a blob)
            foreach (var tx in new[] { pctA, pctB }) foreach (var sh in tx.GetComponents<Shadow>()) sh.effectColor = tx.color == UiTheme.K ? new Color(1, 1, 1, 0.55f) : UiTheme.K;
            barA.transform.parent.parent.gameObject.SetActive(!data.practice);
            if (bossRes && data.boss != null)
            {
                // HULLBREAKER's HP drains to what was left, the clock counts up (tick); the tag stamps SUNK / IT GOT AWAY
                var B = data.boss;
                bossHpLeft = B.maxHp > 0 ? Mathf.Clamp01(B.hp / B.maxHp) : (B.win ? 0 : 1); bossTime = B.time;
                barA.color = G.teamColors[1]; barA.transform.parent.GetComponent<Image>().color = new Color(0.08f, 0.07f, 0.11f, 1);
                barA.rectTransform.anchorMax = new Vector2(1, 1);
                pctA.color = UiTheme.ink(G.teamColors[1]); pctB.color = Color.white;
                pctA.text = $"HULLBREAKER  ·  PHASE {B.phase}  ·  HP 100%"; pctB.text = (B.win ? "CLEAR TIME " : "TIME UP ") + "0:00";
                foreach (Transform c in tagRt) Object.Destroy(c.gameObject);
                var pill = UiKit.roundImage(tagRt, "tag", B.win ? UiTheme.HV : UiTheme.MUTED, 12); pill.rectTransform.fill();
                var tt = UiKit.text(pill.transform, B.win ? $"<b>HULLBREAKER SUNK</b>  in {clock(B.time)}" : $"<b>IT GOT AWAY</b>  {Mathf.Max(1, Mathf.RoundToInt(bossHpLeft * 100))}% HP left", UiTheme.FS_S, UiTheme.K, TextAnchor.MiddleCenter); tt.rectTransform.fill();
                var ranked = new List<MatchSummary.PlayerLine>(data.players); ranked.Sort((x1, x2) => x2.damage != x1.damage ? x2.damage.CompareTo(x1.damage) : x2.turf.CompareTo(x1.turf));
                squadBoss(squadA, ranked, 0);
                squadB.gameObject.SetActive(ranked.Count > 4);
                if (ranked.Count > 4) squadBoss(squadB, ranked, 4);
            }
            else
            {
                squad(squadA, 0);
                squadB.gameObject.SetActive(!data.practice);
                if (!data.practice) squad(squadB, 1);
            }
            var x = data.xp;
            if (x != null)
            {
                xpGain.text = $"+{x.gained:N0} XP";
                levelled = x.levelAfter > x.levelBefore;
                xpFrom = x.before / (float)PROGRESSION.xpForLevel(x.levelBefore);
                xpTo = G.profile.xp / (float)G.profile.xpToNext;
                lvl.text = "LV " + x.levelBefore;
            }
            else { xpGain.text = ""; levelled = false; xpFrom = xpTo = G.profile.xp / (float)G.profile.xpToNext; lvl.text = "LV " + G.profile.level; }
            lvlUp.enabled = false;
            UiKit.setMeter(xpFill, xpFrom);
        }

        public override void tick(float dt)
        {
            if (data == null) return;
            t += dt;
            float k = Mathf.Clamp01((t - 0.6f) / 1.4f);
            if (bossRes && data.boss != null)
            {
                float bk = Mathf.Clamp01((t - 0.4f) / 1.6f), e = 1 - (1 - bk) * (1 - bk) * (1 - bk), hp = 1 + (bossHpLeft - 1) * e;
                barA.rectTransform.anchorMax = new Vector2(hp, 1);
                pctA.text = $"HULLBREAKER  ·  PHASE {data.boss.phase}  ·  HP {Mathf.RoundToInt(hp * 100)}%";
                pctB.text = (data.boss.win ? "CLEAR TIME " : "TIME UP ") + clock(bossTime * e);
            }
            if (levelled)
            {
                // fill to the top, roll over, then fill to the new value
                if (k < 0.5f) UiKit.setMeter(xpFill, Mathf.Lerp(xpFrom, 1, k * 2));
                else { UiKit.setMeter(xpFill, Mathf.Lerp(0, xpTo, (k - 0.5f) * 2)); if (!lvlUp.enabled) { lvlUp.enabled = true; lvl.text = "LV " + G.profile.level; G.audio?.play("level_up"); } }
            }
            else UiKit.setMeter(xpFill, Mathf.Lerp(xpFrom, xpTo, k));
            banner.rectTransform.localScale = Vector3.one * (1 + 0.25f * Mathf.Exp(-t * 6) * Mathf.Cos(t * 18));
            // medals stamp in one by one (a squash pop + the sound; the MVP gets the fanfare sting)
            for (int i = 0; i < medalFx.Count; i++)
            {
                var f = medalFx[i];
                if (t < f.at) continue;
                float mk = Mathf.Clamp01((t - f.at) / 0.45f);
                float e = 1 + 2.70158f * Mathf.Pow(mk - 1, 3) + 1.70158f * Mathf.Pow(mk - 1, 2);
                f.rt.localScale = Vector3.one * 0.82f * Mathf.LerpUnclamped(1.8f, 1, e) * Mathf.Min(1, mk * 4);
                f.rt.localRotation = Quaternion.Euler(0, 0, (1 - e) * 14);
                if (!f.done) { G.audio?.play(f.mvp ? "special_ready" : "ui_confirm", new AudioOpts { volume = 0.6f }); medalFx[i] = (f.rt, f.at, true, f.mvp); }
            }
        }
        public override bool back() { GameMain.instance.toMenu("main"); return true; }
    }
}
