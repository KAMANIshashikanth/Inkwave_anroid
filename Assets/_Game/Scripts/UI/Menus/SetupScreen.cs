// menus.js _scr_setup (Task 14): the stage select — the stage list with art, the big preview (stage art from
// assets/stages, name, blurb, STAGE n / 7), time of day (DAY / DUSK), bot skill (DIFFICULTY) and match length
// (MATCH.durations), the weapon in hand (tap → loadout) and START. Practice uses the same screen without bots or a clock.
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class SetupScreen : MenuScreen
    {
        public static string mode = "turf";   // "turf" | "practice" | "zones" | "boss" (set by the mode screen)
        static readonly float[] BOSS_DURATIONS = { 180, 240, 300 };
        public override string scrim => "dim";
        public override string parent => "mode";
        int mapIdx;
        string time = "day";
        Image preview, startFill;
        AspectRatioFitter previewFit;
        Text stageNo, stageName, stageBlurb, wName, startSub, headerTitle, headerSub;
        UiIcons.TwoTone wIcon;
        UiKit.SegCtl timeSeg, diffSeg, lenSeg, bossLenSeg;
        RectTransform optsPanel, bossTag; Text diffLabel; UiIcons.Art bossTagArt;
        readonly System.Collections.Generic.List<(Image edge, Image num, Text numT, Image timeIc)> rows = new System.Collections.Generic.List<(Image, Image, Text, Image)>();

        public override void build()
        {
            var h = header("TURF WAR", "Pick a stage and the time of day · 4 v 4 against bots");
            headerTitle = h.Find("title").GetComponent<Text>();
            headerSub = h.Find("sub").GetComponent<Text>();

            // ---- stage list
            var cap = UiKit.text(root, "STAGES", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            cap.rectTransform.place(0, 1, 0, 0.5f, new Vector2(52, -148), new Vector2(200, 22));
            var listHost = UiKit.node("list", root);
            listHost.anchorMin = new Vector2(0, 0); listHost.anchorMax = new Vector2(0, 1);
            listHost.pivot = new Vector2(0, 1);
            listHost.offsetMin = new Vector2(40, 210); listHost.offsetMax = new Vector2(360, -162);
            var content = UiKit.scrollList(listHost, 6, 4);
            for (int i = 0; i < Config.MAPS.Length; i++)
            {
                var md = Config.MAPS[i]; int idx = i;
                var r = UiKit.row(content, 54, "stage:" + md.id);
                var edge = UiKit.roundImage(r, "edge", UiTheme.K, 13, true);
                edge.rectTransform.fill();
                var art = UiKit.roundImage(edge.transform, "art", Color.white, 11);
                art.rectTransform.fill(3, 3, 3, 3);
                var mask = art.gameObject.AddComponent<Mask>(); mask.showMaskGraphic = true;
                var thumb = UiKit.image(art.transform, "thumb", new Color(0.62f, 0.62f, 0.7f, 1), UiIcons.stage(md.id, "day"));
                thumb.rectTransform.fill();
                var fit = thumb.gameObject.AddComponent<AspectRatioFitter>(); fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent; fit.aspectRatio = 16f / 9;
                var shade = UiKit.image(art.transform, "shade", new Color(UiTheme.K.r, UiTheme.K.g, UiTheme.K.b, 0.78f), UiKit.gradient);
                shade.rectTransform.fill();
                var num = UiKit.roundImage(edge.transform, "num", Color.white, 15);
                num.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(10, 0), new Vector2(30, 30));
                var nt = UiKit.title(num.transform, (i + 1).ToString("00"), UiTheme.FS_S, UiTheme.K, TextAnchor.MiddleCenter, 0); nt.rectTransform.fill();
                var name = UiKit.title(edge.transform, md.name, 20, Color.white, TextAnchor.MiddleLeft, 1.8f);
                name.rectTransform.fill(50, 0, 36, 0);
                var ti = UiKit.image(edge.transform, "time", Color.white, UiIcons.glyph("sun"));
                ti.preserveAspect = true; ti.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-10, 0), new Vector2(22, 22));
                UiKit.press(edge.gameObject, () => select(idx, true), "ui_toggle").scaleTarget = r;
                rows.Add((edge, num, nt, ti));
            }

            // ---- options (bot skill, match length)
            var op = UiKit.panel(root, "opts", UiTheme.PANEL, 16);
            optsPanel = (RectTransform)op.transform.parent;
            optsPanel.place(0, 0, 0, 0, new Vector2(40, 30), new Vector2(320, 166));
            var dl = diffLabel = UiKit.text(op.transform, "BOT SKILL", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            dl.rectTransform.place(0, 1, 0, 0.5f, new Vector2(16, -20), new Vector2(200, 20));
            var diffs = new (object, string)[Config.DIFFICULTY_LIST.Length];
            for (int i = 0; i < diffs.Length; i++) diffs[i] = (Config.DIFFICULTY_LIST[i].id, Config.DIFFICULTY_LIST[i].name.ToUpperInvariant());
            diffSeg = UiKit.seg(op.transform, diffs, G.settings.difficulty, v => { G.settings.difficulty = (string)v; G.settings.save(); }, 96, 40);
            diffSeg.rt.place(0, 1, 0, 0.5f, new Vector2(12, -56), new Vector2(296, 40));
            var ll = UiKit.text(op.transform, "MATCH LENGTH", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            ll.rectTransform.place(0, 1, 0, 0.5f, new Vector2(16, -98), new Vector2(200, 20));
            var lens = new (object, string)[MATCH.durations.Length];
            for (int i = 0; i < lens.Length; i++) lens[i] = (MATCH.durations[i], durLabel(MATCH.durations[i]));
            lenSeg = UiKit.seg(op.transform, lens, nearestDuration(G.settings.matchLength), v => { G.settings.matchLength = (float)v; G.settings.save(); }, 144, 40);
            lenSeg.rt.place(0, 1, 0, 0.5f, new Vector2(12, -134), new Vector2(296, 40));
            var blens = new (object, string)[BOSS_DURATIONS.Length];
            for (int i = 0; i < blens.Length; i++) blens[i] = (BOSS_DURATIONS[i], durLabel(BOSS_DURATIONS[i]));
            bossLenSeg = UiKit.seg(op.transform, blens, bossDuration(), v => { G.settings.bossLength = (float)v; G.settings.save(); refresh(); }, 96, 40);
            bossLenSeg.rt.place(0, 1, 0, 0.5f, new Vector2(12, -134), new Vector2(296, 40));

            // ---- preview
            var pv = UiKit.panel(root, "preview", UiTheme.K, 22, true, 4);
            var prt = (RectTransform)pv.transform.parent;
            prt.anchorMin = new Vector2(0, 0); prt.anchorMax = new Vector2(1, 1);
            prt.offsetMin = new Vector2(390, 150); prt.offsetMax = new Vector2(-40, -140);
            pv.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            preview = UiKit.image(pv.transform, "art", Color.white);
            preview.rectTransform.fill();
            previewFit = preview.gameObject.AddComponent<AspectRatioFitter>();
            previewFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent; previewFit.aspectRatio = 16f / 9;
            var low = UiKit.image(pv.transform, "low", new Color(UiTheme.K.r, UiTheme.K.g, UiTheme.K.b, 0.85f), UiKit.vgradient);
            low.rectTransform.fill(); low.rectTransform.anchorMax = new Vector2(1, 0.55f);
            var chip = UiKit.roundImage(pv.transform, "stageNo", UiTheme.K, 12);
            chip.rectTransform.place(0, 1, 0, 1, new Vector2(18, -16), new Vector2(150, 34));
            stageNo = UiKit.text(chip.transform, "", UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, UiTheme.display, FontStyle.Normal);
            stageNo.supportRichText = true; stageNo.rectTransform.fill();
            stageName = UiKit.title(pv.transform, "", 50, Color.white, TextAnchor.LowerLeft, 3f);
            stageName.rectTransform.place(0, 0, 0, 0, new Vector2(26, 74), new Vector2(760, 70));
            stageBlurb = UiKit.text(pv.transform, "", UiTheme.FS_M, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
            stageBlurb.rectTransform.place(0, 0, 0, 1, new Vector2(28, 72), new Vector2(620, 60));
            var tp = UiKit.panel(pv.transform, "time", new Color(0.08f, 0.07f, 0.11f, 0.88f), 14, false, 0);
            ((RectTransform)tp.transform.parent).place(1, 1, 1, 1, new Vector2(-16, -16), new Vector2(232, 82));
            var tl = UiKit.text(tp.transform, "TIME OF DAY", UiTheme.FS_XS, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            tl.rectTransform.place(0, 1, 0, 0.5f, new Vector2(12, -15), new Vector2(200, 18));
            timeSeg = UiKit.seg(tp.transform, new (object, string)[] { ("day", "DAY"), ("dusk", "DUSK") }, "day", v => { time = (string)v; refresh(); }, 106, 42);
            timeSeg.rt.place(0, 1, 0, 0.5f, new Vector2(10, -52), new Vector2(220, 42));
            // Boss Battle: who you are up against, on the preview (menus.js iw-ss__bosstag)
            bossTag = UiKit.node("bosstag", pv.transform); bossTag.place(1, 0, 1, 0, new Vector2(-18, 18), new Vector2(250, 76));
            var btBg = UiKit.roundImage(bossTag, "bg", UiTheme.K, 16); btBg.rectTransform.fill(); btBg.gameObject.AddComponent<Outline>().effectColor = Color.white;
            var btArt = UiKit.node("emb", bossTag); btArt.place(0, 0.5f, 0, 0.5f, new Vector2(4, 4), new Vector2(84, 84));
            bossTagArt = UiIcons.art(btArt, "boss_emblem", UiTheme.B, UiTheme.A); bossTagArt.rt.fill();
            var btS = UiKit.text(bossTag, "BOSS", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display); btS.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(94, 14), new Vector2(150, 20));
            var btN = UiKit.title(bossTag, "HULLBREAKER", 24, Color.white, TextAnchor.MiddleLeft, 2f); btN.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(94, -10), new Vector2(160, 32));
            bossTag.localRotation = Quaternion.Euler(0, 0, 2);

            // ---- weapon + start
            var wc = UiKit.panel(root, "weapon", UiTheme.PANEL, 16);
            ((RectTransform)wc.transform.parent).place(0, 0, 0, 0, new Vector2(390, 30), new Vector2(300, 96));
            UiKit.press(wc.gameObject, () => { LoadoutScreen.returnTo = "setup"; M.show("loadout"); }).scaleTarget = wc.transform.parent;
            var wh = UiKit.node("wicon", wc.transform).place(0, 0.5f, 0, 0.5f, new Vector2(12, 0), new Vector2(70, 70));
            wIcon = UiIcons.weapon(wh, "shooter", UiTheme.A); wIcon.rt.fill();
            var wl = UiKit.text(wc.transform, "WEAPON", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display);
            wl.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(94, 16), new Vector2(180, 18));
            wName = UiKit.title(wc.transform, "", 24, Color.white, TextAnchor.MiddleLeft, 1.8f);
            wName.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(94, -10), new Vector2(190, 32));
            var edit = UiKit.image(wc.transform, "edit", UiTheme.MUTED, UiIcons.glyph("pencil"));
            edit.preserveAspect = true; edit.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-12, 0), new Vector2(24, 24));

            var start = UiKit.button(root, "START!", startMatch, "accent", UiIcons.glyph("play"), "", 50, 18);
            start.rt.anchorMin = new Vector2(0, 0); start.rt.anchorMax = new Vector2(1, 0); start.rt.pivot = new Vector2(1, 0);
            start.rt.offsetMin = new Vector2(712, 30); start.rt.offsetMax = new Vector2(-40, 126);
            startSub = start.sub; startFill = start.fill;
            start.press.sound = "ui_confirm";
        }

        static string durLabel(float s) => s < 120 ? $"{s:0} SEC" : $"{Mathf.RoundToInt(s / 60)} MIN";
        static float bossDuration() { float b = G.settings != null ? G.settings.bossLength : 240; foreach (var d in BOSS_DURATIONS) if (Mathf.Abs(d - b) < 1) return d; return 240; }
        static float nearestDuration(float v)
        {
            float best = MATCH.durations[0];
            foreach (var d in MATCH.durations) if (Mathf.Abs(d - v) < Mathf.Abs(best - v)) best = d;
            return best;
        }

        void select(int i, bool sound)
        {
            mapIdx = Mathf.Clamp(i, 0, Config.MAPS.Length - 1);
            refresh();
        }

        void refresh()
        {
            var md = Config.MAPS[mapIdx];
            for (int i = 0; i < rows.Count; i++)
            {
                bool sel = i == mapIdx;
                rows[i].edge.color = sel ? UiTheme.A : UiTheme.K;
                rows[i].num.color = sel ? UiTheme.A : Color.white;
                rows[i].numT.color = sel ? UiTheme.ink(UiTheme.A) : UiTheme.K;
                rows[i].timeIc.sprite = UiIcons.glyph(sel && time == "dusk" ? "moon" : "sun");
            }
            preview.sprite = UiIcons.stage(md.id, time);
            stageNo.text = $"STAGE <color=#{ColorUtility.ToHtmlStringRGB(UiTheme.A)}>{mapIdx + 1:00}</color> / {Config.MAPS.Length:00}";
            stageName.text = md.name;
            stageBlurb.text = md.blurb;
            bool practice = mode == "practice";
            string modeName = practice ? "Practice" : mode == "zones" ? "Zone Control" : mode == "boss" ? "Boss Battle" : "Turf War";
            string len = practice ? "NO CLOCK" : mode == "zones" ? "5 MIN + OVERTIME" : mode == "boss" ? durLabel(bossDuration()) : durLabel(nearestDuration(G.settings.matchLength));
            startSub.text = $"{modeName} · {md.name} · {time.ToUpperInvariant()} · {len}";
        }

        public override void onShow()
        {
            bool practice = mode == "practice";
            bool boss = mode == "boss";
            headerTitle.text = practice ? "PRACTICE" : mode == "zones" ? "ZONE CONTROL" : boss ? "BOSS BATTLE" : "TURF WAR";
            headerSub.text = practice ? "Pick a stage · solo, no clock, no rivals" : mode == "zones" ? "Hold the live zone to count down from 100 · 4 v 4 against bots" : boss ? "Pick a stage and the time of day · your squad of 8 vs HULLBREAKER" : "Pick a stage and the time of day · 4 v 4 against bots";
            optsPanel.gameObject.SetActive(!practice);
            diffLabel.text = boss ? "DIFFICULTY" : "BOT SKILL";
            lenSeg.rt.gameObject.SetActive(!boss); bossLenSeg.rt.gameObject.SetActive(boss); bossLenSeg.refresh(bossDuration());
            bossTag.gameObject.SetActive(boss); if (boss) bossTagArt.tint(G.teamColors[1], G.teamColors[0]);
            stageBlurb.rectTransform.sizeDelta = new Vector2(boss ? 520 : 620, stageBlurb.rectTransform.sizeDelta.y);   // (clear of the boss tag)
            int i = System.Array.FindIndex(Config.MAPS, m => m.id == G.profile.lastMap);
            time = G.profile.lastTime;
            timeSeg.refresh(time);
            diffSeg.refresh(G.settings.difficulty);
            lenSeg.refresh(nearestDuration(G.settings.matchLength));
            var w = G.profile.weaponDef;
            wIcon.set("weapon", UiIcons.weaponKey(w.id), UiTheme.A);
            wName.text = w.name;
            select(i < 0 ? 0 : i, false);
        }

        void startMatch()
        {
            var md = Config.MAPS[mapIdx];
            G.profile.lastMap = md.id; G.profile.lastTime = time; G.profile.lastMode = mode; G.profile.save();
            GameMain.instance.startMatch(new MatchSetup
            {
                mode = mode, map = md.id, time = time, difficulty = G.settings.difficulty,
                duration = mode == "boss" ? bossDuration() : Mathf.Min(MATCH.maxDuration, nearestDuration(G.settings.matchLength)),
            });
        }
    }
}
