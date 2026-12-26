// Port of src/ui/hud.js (Task 13; replaces the M1 HudLite). The in-match HUD as one uGUI canvas, every system event or
// frame driven and dirty-checked like the JS:
//   roster top bar (weapon badges, splatted X + respawn ring + countdown, special-ready glow, you-caret) · timer
//   (last-minute / final-10 states) · special gauge (liquid orb, gain pulse, ready flare + rays, spin while active) · sub
//   badge on the orb · turf total pill + "+Np" ticker · per-weapon reticles (Hud.Reticle.cs) · sloshing ink tank ·
//   damage direction arcs · kill / assist cards · streak call-outs · death markers · ally tags + off-screen arrows ·
//   "Yeah!" cheers · minimap frame + Vortex Strike map (Hud.Map.cs) · intro line-up · banners · final countdown ·
//   splatted card with the cause + the planned Super Jump · judge reveal · feed · prompts · fps (Hud.Overlays.cs).
// Layout: hud.css in units of --u (1/100 of a 16:9 viewport's width = 12.8 canvas units on the 720-high canvas). On a
// touch screen the right-hand column (orb, sub badge, turf pill, feed) starts under the top touch buttons (MAP / II) so
// nothing overlaps them, and the minimap moves to the right when the touch cluster is mirrored (left-handed).
// The lens-ink damage smears + low-HP vignette are ScreenFx's (hud.attachScreenFX): the HUD draws direction arcs only.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public static partial class G
    {
        public static Hud hud;
    }

    public partial class Hud : MonoBehaviour
    {
        const float TAU = Mathf.PI * 2;
        static readonly Color K = UiTheme.K;
        Canvas canvas; RectTransform root, el, over;   // el = the hideable HUD; over = judge / splatted / line-up (survive setVisible)
        CanvasGroup elGroup;
        float u = 12.8f, W = 1280, H = 720;
        Vector2Int lastScreen;
        public bool menuOpen;          // (kept for GameMain: the HUD has no menu of its own)
        bool visible;
        float t, fxTime;               // HUD clock (frame driven) and the self-driven effects clock (runs while paused)
        Color ca = hex("#ff8a14"), cb = hex("#2f5bff");   // self / enemy ink
        Color caL, caD, cbL;
        bool practice;

        public static Hud create()
        {
            var go = new GameObject("HUD");
            var h = go.AddComponent<Hud>();
            h.build();
            G.hud = h;
            BossAudio.install();   // boss-mode sfx + music director (idle outside boss matches)
            return h;
        }

        // ---- small helpers
        static Color light(Color c, float k = 0.42f) => Color.Lerp(c, Color.white, k);
        static Color darkc(Color c, float k = 0.3f) => new Color(c.r * (1 - k), c.g * (1 - k), c.b * (1 - k), c.a);
        static Color alpha(Color c, float a) { c.a = a; return c; }
        static float easeOutBack(float x, float s = 1.70158f) { x = Mathf.Clamp01(x) - 1; return 1 + (s + 1) * x * x * x + s * x * x; }
        static float easeOutCubic(float x) { x = 1 - Mathf.Clamp01(x); return 1 - x * x * x; }
        static string fmtTime(float s) { int t = Mathf.Max(0, Mathf.CeilToInt(s - 1e-6f)); return $"{t / 60}:{t % 60:00}"; }
        static string fmtInt(float v) => ((long)v).ToString("#,0");

        Text txt(Transform p, string s, float size, Color c, TextAnchor a = TextAnchor.MiddleCenter, bool display = false, float stroke = 0, string name = "t")
        {
            var t = display ? UiKit.title(p, s, Mathf.RoundToInt(size), c, a, stroke) : UiKit.text(p, s, Mathf.RoundToInt(size), c, a, UiTheme.body, FontStyle.Bold, name);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (!display && stroke > 0)
            {
                var o = t.gameObject.AddComponent<Outline>(); o.effectColor = K; o.effectDistance = new Vector2(stroke, -stroke);
            }
            return t;
        }
        Image img(Transform p, string name, Sprite s, Color c) { var i = UiKit.image(p, name, c, s); i.preserveAspect = true; return i; }
        static Sprite icon(string path) => UiIcons.load("Icons/" + path);
        UiIcons.TwoTone two(Transform p, string set, string key, Color ink) => UiIcons.twoTone(p, set, key, ink);

        // ---- self-driven effects (hud.js _addFx: they run while the match is paused and after it ends)
        class Fx { public float t, dur; public Func<float, float, bool> fn; }
        readonly Dictionary<string, Fx> fxMap = new Dictionary<string, Fx>();
        readonly List<KeyValuePair<string, Fx>> fxRun = new List<KeyValuePair<string, Fx>>();
        readonly List<string> fxDone = new List<string>();
        void addFx(string name, Func<float, float, bool> fn) => fxMap[name] = new Fx { fn = fn };   // fn(dt, t) → keep (safe to call from inside an effect)
        // a one-shot tween on a transform (the CSS / Web Animations pops): k = 0..1 over dur, then done
        int tweenN;
        bool fxRunHas(string k, Fx f) { foreach (var kv in fxRun) if (kv.Key == k) return kv.Value == f; return false; }
        void tween(float dur, Action<float> fn, Action done = null)
        {
            float T = 0;
            addFx("tw" + (tweenN++), (dt, _) => { T += dt; float k = Mathf.Clamp01(T / dur); fn(k); if (k >= 1) { done?.Invoke(); return false; } return true; });
        }
        void pop(Transform tr, float from = 1.4f, float dur = 0.32f, float s = 2.4f)
        {
            if (tr == null) return;
            tween(dur, k => { if (tr != null) tr.localScale = Vector3.one * Mathf.LerpUnclamped(from, 1, easeOutBack(k, s)); });
        }

        // =============================================================================================== build
        void build()
        {
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;   // under the touch layer (15)
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 1;
            gameObject.AddComponent<GraphicRaycaster>();
            root = (RectTransform)transform;
            el = UiKit.node("hud", root);
            elGroup = el.gameObject.AddComponent<CanvasGroup>(); elGroup.blocksRaycasts = true; elGroup.interactable = true;
            over = UiKit.node("over", root);
            buildWorld();      // death markers, ally markers, cheers, damage arcs (under everything else)
            buildTop();
            buildSpecial();
            buildCrosshair();
            buildMap();
            buildOverlays();   // kill cards, call-outs, prompt, fps, banners, counts, status, jump note
            buildBoss();       // Boss Battle: boss bar, move callouts, damage numbers, title card / banners / endings
            // nested canvases: a change inside one only rebuilds that one's batches (uGUI rebuilds a whole canvas otherwise)
            foreach (var rt in new[] { mapRt, xh, dmLayer, mkLayer, cheerLayer, ddLayer, spRt, dio, timerRt, squads[0].root, squads[1].root, tankRt }) { rt.gameObject.AddComponent<Canvas>(); }
            // (the optimisation pass, phone: UGUI.Rendering.UpdateBatches spiked to 20 ms when a banner / kill card / feed line
            // animated inside the big HUD canvas — every layer that moves on its own gets its own canvas too)
            foreach (var rt in new[] { feedRt, kcards, callouts, promptRt, fpsRt, statusRt, countLayer, bannerLayer, jnoteRt, bbRt, bmvRt, bnumLayer, zc[0].rt, zc[1].rt, zoRt, zcalls, over, bossOver })
                if (rt != null && rt.GetComponent<Canvas>() == null) rt.gameObject.AddComponent<Canvas>();
            mapRt.gameObject.AddComponent<GraphicRaycaster>(); dio.gameObject.AddComponent<GraphicRaycaster>();
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            }
            bindBus();
            layout();
            el.gameObject.SetActive(false);
        }

        // =============================================================================================== layout
        void layout()
        {
            lastScreen = new Vector2Int(Screen.width, Screen.height);
            H = 720; W = 720f * Screen.width / Mathf.Max(1, Screen.height);
            u = Mathf.Min(W / 100f, 12.8f);
            layoutTop();
            layoutSpecial();
            layoutCrosshair();
            layoutMapFrame();
            layoutOverlays();
            layoutBoss();
        }

        /** the top of the right-hand column: under the top touch buttons on a touch screen (canvas units from the top) */
        float rightTop(float css)
        {
            float y = css;
            var tc = GameMain.instance != null ? GameMain.instance.touch : null;
            if (tc != null && G.input != null && G.input.touch.active)
            {
                var band = tc.topBand();   // (bottom edge px from the top, left edge px from the right) of MAP / II
                if (band.x > 0)
                {
                    float k = H / Mathf.Max(1, Screen.height);
                    y = Mathf.Max(y, band.x * k + 0.5f * u);
                }
            }
            return y;
        }
        bool mapOnRight => G.input != null && G.input.touch.active && (G.settings?.leftHanded ?? false);

        // =============================================================================================== public API
        public void setVisible(bool v)
        {
            if (visible == v) return;
            visible = v;
            el.gameObject.SetActive(v);
            if (v) { warmGlyphs(); pop(el, 1.04f, 0.4f); }
        }
        public void hideResults() { }   // (the judge removes itself; the results are the menu's results screen)

        /** Practice sessions: no clock (the timer reads PRACTICE) and no team rosters. */
        public void setPractice(bool on)
        {
            if (practice == on) return;
            practice = on;
            foreach (var s in squads) s.root.gameObject.SetActive(!on);
            L_timer = null; L_fin = L_last = false;
            timerTxt.text = on ? "PRACTICE" : "3:00";
            timerTxt.fontSize = Mathf.RoundToInt(u * (on ? 1.9f : 2.75f));
            timerBlob.rectTransform.sizeDelta = new Vector2(u * (on ? 15f : 9.6f), u * 4.7f);
        }

        // The dynamic font rasterises a glyph the first time it is drawn at a size; when its texture has to grow, every text
        // on screen is rebuilt (a 10+ ms frame mid-match, e.g. the first banner). The first time the HUD shows, put every
        // character it uses into the font texture at each label's real size (canvas scale included).
        const string WARM = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz!?.,:;'\"-+%/()[]#&_·×→—…’";
        bool warmed;
        void warmGlyphs()
        {
            if (warmed || canvas == null) return;
            warmed = true;
            float k = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1;
            var gen = new TextGenerator(WARM.Length);
            var done = new HashSet<(Font, int, FontStyle)>();
            foreach (var t in GetComponentsInChildren<Text>(true))
            {
                if (t.font == null || !done.Add((t.font, t.fontSize, t.fontStyle))) continue;
                var st = t.GetGenerationSettings(new Vector2(8192, 1024));
                st.scaleFactor = k; st.resizeTextForBestFit = false; st.richText = false;
                gen.Populate(WARM, st);
            }
        }

        // =============================================================================================== per frame
        Match M => G.match;
        Actor local => G.match?.local;
        bool live() { var m = G.match; return m != null && !m.attract && G.mode == "match"; }
        int myTeam() => local != null && local.team == 1 ? 1 : 0;

        public void update(float dt, Match m, float fps)
        {
            if (Screen.width != lastScreen.x || Screen.height != lastScreen.y) layout();
            // the self-driven effects run every frame (also while hidden / paused)
            float raw = Mathf.Min(0.25f, Time.unscaledDeltaTime);
            fxTime += raw;
            using (Perf.HudFx.Auto())
            {
                fxDone.Clear(); fxRun.Clear();
                foreach (var kv in fxMap) fxRun.Add(kv);   // (an effect may add others: they run from the next frame)
                foreach (var kv in fxRun) { var f = kv.Value; f.t += raw; bool keep; try { keep = f.fn(raw, f.t); } catch (Exception e) { Debug.LogException(e); keep = false; } if (!keep) fxDone.Add(kv.Key); }
                foreach (var k in fxDone) if (fxMap.TryGetValue(k, out var f2) && fxRunHas(k, f2)) fxMap.Remove(k);
            }
            if (m == null || m.attract) return;
            t += dt;
            var a = m.local;
            // team colours: [your team, theirs] (online you can be Bravo; here always Alpha, kept for parity)
            Color c0 = G.teamColors[myTeam()], c1 = G.teamColors[1 - myTeam()];
            if (c0 != ca || c1 != cb || caL == default)
            {
                ca = c0; cb = c1; caL = light(ca); caD = darkc(ca); cbL = light(cb);
                recolor();
            }
            setPractice(m.practice);
            ageDeathMarks(dt);
            using (Perf.HudTop.Auto())
            {
                updTimer(m.practice ? (float?)null : m.time);
                if (!m.practice) updSquads(m);
                if (a != null) { updSpecial(a, dt); updSubBadge(a); updStatus(a); }
                updTurf(dt);
                updBoss(dt);
            }
            using (Perf.HudCross.Auto()) if (a != null) { updCrosshair(a, m, dt); updTank(a, dt); }
            using (Perf.HudMap.Auto()) updMap(m, a, dt);
            using (Perf.HudWorld.Auto())
            {
                updMarkers(m, a);
                updCheers();
                updDamageDirs(dt);
                updDeaths(m, a);
            }
            updSplatJump(a != null && !a.alive ? m.controller?.jumpQueue : null);
            updPrompt(m, a, dt);
            updFps(fps, dt);
        }

        void recolor()
        {
            foreach (var s in squads) s.recolor(s.side == 0 || bossOn ? ca : cb);
            if (bossOn) bossColors();
            spMat.SetColor("_ColMid", ca); spMat.SetColor("_ColLight", caL);
            spGlow.color = alpha(ca, spGlow.color.a);
            spRing.color = caL;
            foreach (var r in spRays) r.color = caL;
            spReadyBg.color = ca; spReadyTxt.color = UiTheme.ink(ca);
            sbIcon.tint(ca);
            turfIcon.tint(ca);
            L_tankCol = false;
            minimapRecolor();
        }

        // ---------------------------------------------------------------------------------------------- timer
        RectTransform timerRt; Image timerBlob, timerDrip; Text timerTxt;
        string L_timer; bool L_fin, L_last;
        void updTimer(float? time)
        {
            if (time == null) { timerDrip.rectTransform.localScale = new Vector3(1, 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(t * 0.75f)), 1); return; }
            float tm = time.Value;
            string s = fmtTime(tm);
            if (s != L_timer)
            {
                L_timer = s; timerTxt.text = s;
                if (tm <= 10.001f && tm > 0) tween(0.32f, k => timerRt.localRotation = Quaternion.Euler(0, 0, 4 * (1 - easeOutBack(k, 2.4f))), null);
                if (tm <= 10.001f && tm > 0) pop(timerRt, 1.3f);
            }
            bool fin = tm <= 10.001f, last = tm <= 60.001f && !fin;
            if (fin != L_fin || last != L_last)
            {
                L_fin = fin; L_last = last;
                var bg = fin ? hex("#c8173a") : last ? hex("#3a1a4f") : K;
                timerBlob.color = bg; timerDrip.color = bg;
                timerTxt.color = last ? hex("#ffe27a") : Color.white;
            }
            // the drip (iw-tdrip 4.2 s) and the final-10 glow
            float d = (t % 4.2f) / 4.2f; float dk = d < 0.6f ? d / 0.6f : 1 - (d - 0.6f) / 0.4f;
            timerDrip.rectTransform.localScale = new Vector3(1, 0.45f + 0.55f * Mathf.SmoothStep(0, 1, dk), 1);
            timerGlow.color = alpha(hex("#ff3250"), fin ? 0.75f * (0.5f - 0.5f * Mathf.Cos(t * TAU)) : 0);
        }
        Image timerGlow;

        // ---------------------------------------------------------------------------------------------- roster
        class Slot
        {
            public RectTransform rt, badgeRt; public UiIcons.TwoTone badge, w; public Image x, nBg, you, glow; public Text n; public UiShape ring;
            public long key = long.MinValue; public bool pAlive = true, pReady; public string wId; public float deadT, dur = 5; public bool dying;   // key: MinValue = never drawn, −1 = empty
        }
        class Squad
        {
            public int side; public RectTransform root; public Slot[] slots = new Slot[4];
            public void recolor(Color c) { foreach (var s in slots) if (s.pAlive) s.badge.tint(c); }
        }
        readonly Squad[] squads = new Squad[2];

        void buildTop()
        {
            for (int side = 0; side < 2; side++)
            {
                var sq = new Squad { side = side, root = UiKit.node(side == 0 ? "squadA" : "squadB", el) };
                for (int i = 0; i < 4; i++)
                {
                    var s = new Slot();
                    s.rt = UiKit.node("sq" + i, sq.root);
                    s.glow = img(s.rt, "glow", UiSprites.disc, alpha(Color.white, 0));
                    s.ring = UiShape.make(s.rt, "ring", true); s.ring.rectTransform.fill();
                    s.badgeRt = UiKit.node("badge", s.rt);
                    var shadow = img(s.badgeRt, "shadow", icon("hud_badge"), new Color(0, 0, 0, 0.45f));
                    s.badge = two(s.badgeRt, "hud", "badge", side == 0 ? ca : cb);
                    s.badge.rt.fill();
                    shadow.rectTransform.fill(); shadow.rectTransform.anchoredPosition = new Vector2(0, -2.3f);
                    var wr = UiKit.node("w", s.badgeRt); wr.anchorMin = new Vector2(0.19f, 0.13f); wr.anchorMax = new Vector2(0.81f, 0.64f); wr.offsetMin = wr.offsetMax = Vector2.zero;
                    s.w = UiIcons.weapon(wr, "shooter", Color.white); s.w.rt.fill();
                    if (side == 1) s.w.rt.localScale = new Vector3(-1, 1, 1);
                    s.x = img(s.rt, "x", UiIcons.glyph("close"), Color.white);
                    var xo = s.x.gameObject.AddComponent<Outline>(); xo.effectColor = K; xo.effectDistance = new Vector2(1.5f, -1.5f);
                    s.nBg = UiKit.roundImage(s.rt, "n", Color.white, 10);
                    s.n = txt(s.nBg.transform, "", 12, K); s.n.rectTransform.fill();
                    s.you = img(s.rt, "you", UiIcons.glyph("next"), Color.white);
                    s.you.rectTransform.localRotation = Quaternion.Euler(0, 0, -90);
                    s.x.enabled = false; s.nBg.gameObject.SetActive(false); s.you.enabled = false;
                    sq.slots[i] = s;
                }
                squads[side] = sq;
            }
            timerRt = UiKit.node("timer", el);
            timerGlow = img(timerRt, "glow", UiSprites.disc, alpha(Color.red, 0));
            var edge = UiKit.roundImage(timerRt, "edge", K, 30); edge.rectTransform.fill(-6, -6, -6, -6);
            var rim = UiKit.roundImage(timerRt, "rim", Color.white, 27); rim.rectTransform.fill(-3, -3, -3, -3);
            timerDrip = UiKit.roundImage(timerRt, "drip", K, 8);
            timerBlob = UiKit.roundImage(timerRt, "blob", K, 24); timerBlob.rectTransform.fill();
            timerTxt = txt(timerRt, "3:00", 34, Color.white, TextAnchor.MiddleCenter, true, 0);
            timerTxt.rectTransform.fill();
            buildZoneCounters();
        }

        void layoutTop()
        {
            float bs = 3.6f * u, gap = 0.45f * u, sqW = 4 * bs + 3 * gap, tw = 9.6f * u, th = 4.7f * u, g2 = 1.3f * u;
            float yTop = 1.1f * u;
            timerRt.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -yTop - th / 2), new Vector2(tw, th));
            timerGlow.rectTransform.fill(-2.4f * u, -2.4f * u, -2.4f * u, -2.4f * u);
            timerDrip.rectTransform.place(0.58f, 0.18f, 0.5f, 1, Vector2.zero, new Vector2(0.9f * u, 1.3f * u));
            timerTxt.fontSize = Mathf.RoundToInt(u * (practice ? 1.9f : 2.75f));
            for (int side = 0; side < 2; side++)
            {
                var sq = squads[side];
                float cx = (side == 0 ? -1 : 1) * (tw / 2 + g2 + sqW / 2);
                sq.root.place(0.5f, 1, 0.5f, 0.5f, new Vector2(cx, -yTop - th / 2), new Vector2(sqW, bs));
                for (int i = 0; i < 4; i++)
                {
                    var s = sq.slots[i];
                    // squad b is row-reversed: its first player sits next to the timer
                    float x = side == 0 ? -sqW / 2 + bs / 2 + i * (bs + gap) : sqW / 2 - bs / 2 - i * (bs + gap);
                    s.rt.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(x, 0), new Vector2(bs, bs));
                    s.badgeRt.fill();
                    s.ring.rectTransform.fill(-0.14f * bs, -0.14f * bs, -0.14f * bs, -0.14f * bs);
                    s.glow.rectTransform.fill(-0.3f * bs, -0.3f * bs, -0.3f * bs, -0.3f * bs);
                    s.x.rectTransform.fill(0.16f * bs, 0.06f * bs, 0.16f * bs, 0.18f * bs);
                    s.nBg.rectTransform.place(1, 0, 0.5f, 0.5f, new Vector2(0, 0), new Vector2(Mathf.Max(18, bs * 0.46f), 16));
                    s.you.rectTransform.place(0.5f, 0, 0.5f, 0.5f, new Vector2(0, -0.8f * u), new Vector2(12, 12));
                }
            }
            layoutZoneCounters(tw, th, yTop);
        }

        void updSquads(Match m)
        {
            int me = myTeam();
            if (bossOn)
            {
                // the 4v4 roster slots re-used for the squad: up to 8 kids, 4 either side of the timer, all in squad ink
                int n = 0;
                foreach (var a in m.actors) { if (a.team != 0 || n >= 8) continue; updSlot(squads[n / 4].slots[n % 4], a, n / 4); n++; }
                for (; n < 8; n++) { var s = squads[n / 4].slots[n % 4]; if (s.key != -1) { s.key = -1; s.rt.gameObject.SetActive(false); } }
                return;
            }
            for (int side = 0; side < 2; side++)
            {
                int team = side ^ me;
                int i = 0;
                var sq = squads[side];
                foreach (var a in m.actors)
                {
                    if (a.team != team || i >= 4) continue;
                    updSlot(sq.slots[i++], a, side);
                }
                for (; i < 4; i++) { var s = sq.slots[i]; if (s.key != -1) { s.key = -1; s.rt.gameObject.SetActive(false); } }
            }
        }

        void updSlot(Slot s, Actor p, int side)
        {
            bool ready = p.alive && p.specialReady();
            int resp = p.alive ? 0 : Mathf.Max(0, Mathf.CeilToInt(p.respawnTimer));
            long key = ((long)(p.weaponId ?? "").GetHashCode() << 20) | ((long)resp << 3) | (p.alive ? 1L : 0) | (ready ? 2L : 0) | (p.isLocal ? 4L : 0);
            // the ring + glow animate every frame; the rest only on change
            if (!p.alive && s.dying)
            {
                s.deadT += Time.deltaTime;
                s.ring.begin(); s.ring.progress(0, 0, s.ring.rectTransform.rect.width * 0.453f, 4.5f * s.ring.rectTransform.rect.width / 64 * 0.9f, s.deadT / Mathf.Max(0.2f, s.dur), Color.white); s.ring.end();
            }
            if (ready)
            {
                float k = 0.5f - 0.5f * Mathf.Cos(t * TAU / 1.1f);
                s.glow.color = alpha(side == 0 || bossOn ? caL : cbL, 0.35f + 0.35f * k);
                s.badgeRt.anchoredPosition = new Vector2(0, 0.15f * u * k);
            }
            if (s.key == key) return;
            bool fresh = s.key == long.MinValue || s.key == -1;
            s.key = key;
            if (!s.rt.gameObject.activeSelf) s.rt.gameObject.SetActive(true);
            if (s.wId != p.weaponId) { s.wId = p.weaponId; s.w.set("weapon", UiIcons.weaponKey(p.weaponId), Color.white); }
            bool wasAlive = fresh || s.pAlive, wasReady = !fresh && s.pReady;
            s.pAlive = p.alive; s.pReady = ready;
            s.badge.tint(p.alive ? (side == 0 || bossOn ? ca : cb) : hex("#4a4458"));
            s.w.rt.GetComponentInChildren<Image>().color = new Color(1, 1, 1, p.alive ? 1 : 0.35f);
            s.x.enabled = !p.alive;
            s.n.text = p.alive || resp == 0 ? "" : resp.ToString();
            s.nBg.gameObject.SetActive(!p.alive && resp > 0);
            s.you.enabled = p.isLocal;
            if (!ready) { s.glow.color = alpha(Color.white, 0); s.badgeRt.anchoredPosition = Vector2.zero; }
            if (wasAlive && !p.alive)
            {
                s.dying = true; s.deadT = 0; s.dur = Mathf.Max(0.2f, p.respawnTimer > 0 ? p.respawnTimer : PLAYER.respawnTime);
                var tr = s.rt;
                tween(0.42f, k => { float r = k < 0.5f ? Mathf.Lerp(-14, 4, k / 0.5f) : Mathf.Lerp(4, 0, (k - 0.5f) / 0.5f); float sc = k < 0.5f ? Mathf.Lerp(1.4f, 0.92f, k / 0.5f) : Mathf.Lerp(0.92f, 1, (k - 0.5f) / 0.5f); tr.localScale = Vector3.one * sc; tr.localRotation = Quaternion.Euler(0, 0, -r); });
            }
            else if (!wasAlive && p.alive)
            {
                s.dying = false; s.ring.clear();
                var tr = s.rt;
                tween(0.32f, k => { float e = easeOutBack(k, 2.4f); tr.localScale = Vector3.one * Mathf.LerpUnclamped(1.25f, 1, e); tr.anchoredPosition3D = new Vector3(tr.anchoredPosition.x, Mathf.LerpUnclamped(10, 0, e), 0); });
            }
            if (p.alive) { s.dying = false; s.ring.clear(); }
            if (!wasReady && ready) pop(s.badgeRt, 1.5f, 0.6f);
        }

        // ---------------------------------------------------------------------------------------------- special gauge
        RectTransform spRt; Image spOrb, spShadow, spGlow, spRing, spReadyBg; Material spMat; Text spPct, spReadyTxt; UiIcons.TwoTone spIcon;
        readonly List<Image> spRays = new List<Image>();
        RectTransform spReady, turfRt; Text turfNum; UiIcons.TwoTone turfIcon;
        RectTransform sbRt; UiShape sbRing; UiIcons.TwoTone sbIcon; Image sbX, sbDisc;
        float L_special = -1, gainT = 9, flareT = 9, readyT; string L_spTxt, L_specialId; bool L_ready, L_active;

        void buildSpecial()
        {
            spRt = UiKit.node("special", el);
            var rays = UiKit.node("rays", spRt);
            for (int i = 0; i < 12; i++)
            {
                var r = UiKit.roundImage(rays, "ray", Color.white, 3);
                r.rectTransform.place(0.5f, 0.5f, 0.5f, 0, Vector2.zero, new Vector2(6, 28));
                r.rectTransform.localRotation = Quaternion.Euler(0, 0, -i * 30);
                r.enabled = false;
                spRays.Add(r);
            }
            spGlow = img(spRt, "glow", UiSprites.disc, alpha(ca, 0));
            spShadow = img(spRt, "shadow", icon("hud_blob"), new Color(0, 0, 0, 0.35f));
            spOrb = img(spRt, "orb", icon("hud_blob"), Color.white);
            spMat = new Material(Shader.Find("Inkwave/UI/HudLiquid")) { name = "hud-orb" };
            spMat.SetFloat("_Mode", 1); spMat.SetVector("_Size", new Vector4(100, 100, 0, 0));
            spOrb.material = spMat;
            spRing = img(spRt, "ring", UiSprites.ring, alpha(caL, 0));
            spIcon = UiIcons.special(spRt, "slam", Color.white);
            spPct = txt(spRt, "", 10, Color.white, TextAnchor.MiddleCenter, false, 1.2f);
            spReady = UiKit.node("ready", spRt);
            var rk = UiKit.roundImage(spReady, "edge", K, 16); rk.rectTransform.fill(-2.5f, -5.5f, -2.5f, -2.5f);
            spReadyBg = UiKit.roundImage(spReady, "bg", ca, 14); spReadyBg.rectTransform.fill();
            spReadyTxt = txt(spReady, "READY!", 16, K, TextAnchor.MiddleCenter, true, 0); spReadyTxt.rectTransform.fill();
            spReady.gameObject.SetActive(false);
            // sub badge: a disc on the orb's lower-left edge — the sub's icon in your ink, its rim filling toward the cost
            sbRt = UiKit.node("subBadge", el);
            var sbs = img(sbRt, "shadow", UiSprites.disc, new Color(0, 0, 0, 0.35f)); sbs.rectTransform.fill(); sbs.rectTransform.anchoredPosition = new Vector2(0, -3);
            sbDisc = img(sbRt, "disc", UiSprites.disc, hex("#1f1a2c")); sbDisc.rectTransform.fill(3, 3, 3, 3);
            sbRing = UiShape.make(sbRt, "ring", true); sbRing.rectTransform.fill();
            var sbi = UiKit.node("icon", sbRt); sbi.anchorMin = new Vector2(0.2f, 0.2f); sbi.anchorMax = new Vector2(0.8f, 0.8f); sbi.offsetMin = sbi.offsetMax = Vector2.zero;
            sbIcon = UiIcons.sub(sbi, "bomb", ca); sbIcon.rt.fill();
            sbX = img(sbRt, "x", UiIcons.glyph("close"), hex("#ff4d5e")); sbX.enabled = false;
            // turf total
            turfRt = UiKit.node("turf", el);
            var tk = UiKit.roundImage(turfRt, "edge", K, 20); tk.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
            var tb = UiKit.roundImage(turfRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.86f), 18); tb.rectTransform.fill();
            var ti = UiKit.node("i", turfRt); ti.place(0, 0.5f, 0, 0.5f, new Vector2(4, 0), new Vector2(26, 26));
            turfIcon = UiIcons.twoTone(ti, "hud", "drop", ca); turfIcon.rt.fill();
            turfNum = txt(turfRt, "0", 22, Color.white, TextAnchor.MiddleRight, true, 0);
            var tp = txt(turfRt, "p", 13, MUTE, TextAnchor.MiddleLeft, false, 0); tp.name = "p";
        }
        static readonly Color MUTE = hex("#c3bdd6");

        void layoutSpecial()
        {
            float s = 7.8f * u;
            float top = rightTop(1.3f * u);
            spRt.place(1, 1, 0.5f, 0.5f, new Vector2(-2.2f * u - s / 2, -top - s / 2), new Vector2(s, s));
            spOrb.rectTransform.fill();
            spShadow.rectTransform.fill(); spShadow.rectTransform.anchoredPosition = new Vector2(0, -0.35f * u);
            spGlow.rectTransform.fill(-1.3f * u, -1.3f * u, -1.3f * u, -1.3f * u);
            spRing.rectTransform.fill();
            var ic = spIcon.rt; ic.place(0.5f, 0.53f, 0.5f, 0.5f, Vector2.zero, new Vector2(s * 0.52f, s * 0.52f));
            spPct.rectTransform.place(0.5f, 0.07f, 0.5f, 0, Vector2.zero, new Vector2(s, 0.9f * u)); spPct.fontSize = Mathf.RoundToInt(0.78f * u + 1);
            spReady.place(0.5f, 0, 0.5f, 1, new Vector2(0, -0.3f * u), new Vector2(7.4f * u, 2.1f * u)); spReadyTxt.fontSize = Mathf.RoundToInt(1.25f * u);
            foreach (var r in spRays) r.rectTransform.sizeDelta = new Vector2(6, 2.2f * u);
            float b = 3.5f * u;
            sbRt.place(1, 1, 0.5f, 0.5f, new Vector2(-7.16f * u - b / 2, -top + 1.3f * u - 5.42f * u - b / 2), new Vector2(b, b));
            sbX.rectTransform.fill(b * 0.2f, b * 0.2f, b * 0.2f, b * 0.2f);
            layoutTurf();
        }
        void layoutTurf()
        {
            float top = rightTop(1.3f * u) - 1.3f * u + 10.3f * u + (L_ready ? 2.9f * u : 0);
            turfRt.place(1, 1, 1, 1, new Vector2(-2.1f * u, -top), new Vector2(Mathf.Max(5.5f * u, 40 + turfNum.preferredWidth + 18), 2.6f * u));
            turfNum.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(34, 0), new Vector2(turfNum.preferredWidth + 2, 2.6f * u));
            turfNum.alignment = TextAnchor.MiddleLeft; turfNum.fontSize = Mathf.RoundToInt(1.55f * u);
            var p = turfRt.Find("p") as RectTransform;
            if (p != null) p.place(0, 0.5f, 0, 0.5f, new Vector2(36 + turfNum.preferredWidth, -2), new Vector2(14, 2.6f * u));
            layoutFeed(top + 2.6f * u + 2.3f * u);
        }

        void updSpecial(Actor a, float dt)
        {
            float s = Mathf.Clamp01(a.specialActive != null && G.specials != null ? G.specials.remaining(a) : a.specialFrac());
            string sid = a.specialId ?? "slam";
            if (sid != L_specialId) { L_specialId = sid; spIcon.set("special", UiIcons.specialKey(sid), Color.white); }
            if (L_special < 0 || Mathf.Abs(s - L_special) > 0.002f)
            {
                if (L_special >= 0 && s > L_special + 0.035f && s < 0.999f) { pop(spRt, 1.08f, 0.26f); gainT = 0; }
                L_special = s;
                string pt = s >= 0.999f ? "" : $"{Mathf.FloorToInt(s * 100)}%";
                if (pt != L_spTxt) { L_spTxt = pt; spPct.text = pt; }
            }
            // the liquid eases toward the level (transform .35 s spring)
            spLevel = damp(spLevel, s, 12, dt);
            spMat.SetFloat("_Level", spLevel);
            spMat.SetFloat("_T", t);
            gainT += dt; spMat.SetFloat("_Gain", Mathf.Clamp01(1 - gainT / 0.35f));
            bool ready = a.specialReady();
            if (ready != L_ready)
            {
                L_ready = ready;
                spReady.gameObject.SetActive(ready);
                layoutTurf();
                if (ready)
                {
                    var tr = spRt;
                    tween(0.56f, k => { float e = easeOutBack(k, 2.9f); tr.localScale = Vector3.one * Mathf.LerpUnclamped(1.35f, 1, e); tr.localRotation = Quaternion.Euler(0, 0, Mathf.LerpUnclamped(10, 0, e)); });
                    flare();
                    pop(spReady, 0.3f, 0.45f, 2.9f);
                }
            }
            if (ready)
            {
                readyT += dt;
                float k = 0.5f - 0.5f * Mathf.Cos(readyT * TAU);
                spGlow.color = alpha(ca, 0.55f * k);
                spIcon.rt.localScale = Vector3.one * (1 + 0.12f * k);
                spIcon.rt.localRotation = Quaternion.Euler(0, 0, 6 * k);
                spReady.localScale = Vector3.one * (1 + 0.08f * (0.5f - 0.5f * Mathf.Cos(readyT * TAU / 0.8f)));
            }
            else if (spGlow.color.a > 0) { spGlow.color = alpha(ca, 0); spIcon.rt.localScale = Vector3.one; spIcon.rt.localRotation = Quaternion.identity; readyT = 0; }
            bool act = a.specialActive != null;
            if (act != L_active) { L_active = act; spMat.SetFloat("_Active", act ? 1 : 0); }
            // ready flare: ring shockwave + ray burst
            flareT += dt;
            if (flareT < 0.75f)
            {
                float k = Mathf.Clamp01(flareT / 0.7f), e = easeOutCubic(k);
                spRing.color = alpha(caL, 1 - k);
                spRing.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.7f, 2.1f, e);
                for (int i = 0; i < spRays.Count; i++)
                {
                    float kd = Mathf.Clamp01((flareT - (i % 3) * 0.04f) / 0.6f), ed = easeOutCubic(kd);
                    var r = spRays[i]; r.enabled = kd > 0 && kd < 1;
                    r.color = alpha(caL, kd < 0.6f ? 1 : 1 - (kd - 0.6f) / 0.4f);
                    float rad = 6.6f * u - Mathf.Lerp(-2 * u, 1.6f * u, ed);
                    var dir = new Vector2(Mathf.Sin(i * 30 * Mathf.Deg2Rad), Mathf.Cos(i * 30 * Mathf.Deg2Rad));
                    r.rectTransform.anchoredPosition = dir * (rad - 2.2f * u);
                    r.rectTransform.localScale = new Vector3(1, Mathf.Lerp(0.2f, 1, ed), 1);
                }
            }
            else if (spRing.color.a > 0) { spRing.color = alpha(caL, 0); foreach (var r in spRays) r.enabled = false; }
        }
        float spLevel;
        void flare() { flareT = 0; }

        // ---------------------------------------------------------------------------------------------- sub badge + "Can't use"
        string L_sbKind; float L_sbFr = -1; bool? L_sbOk; bool L_sbFree, L_sbAim; float sbSpin;
        static float subCostOf(Actor a) => a.specialActive != null && a.specialActive.kind == "barrage" ? 0 : (a.sub ?? Config.SUBS["bomb"]).inkCost / PLAYER.inkMax;
        static string subKindOf(Actor a)
        {
            if (a.specialActive != null && a.specialActive.kind == "barrage" && a.specialActive.bomb != null) return a.specialActive.bomb.kind;
            return (a.sub ?? Config.SUBS["bomb"]).kind;
        }
        void updSubBadge(Actor a)
        {
            string kind = subKindOf(a);
            if (kind != L_sbKind)
            {
                bool first = L_sbKind == null;
                L_sbKind = kind;
                sbIcon.set("sub", UiIcons.subKey(kind), ca);
                if (!first) pop(sbRt, 1.3f, 0.4f);
            }
            float cost = subCostOf(a);
            bool free = cost <= 0;
            float ink = Mathf.Clamp01(a.ink / PLAYER.inkMax);
            float fr = free ? 1 : Mathf.Clamp01(ink / cost);
            bool ok = free || ink >= cost - 1e-3f;
            bool aim = L_aim;
            sbSpin += Time.deltaTime;
            if (L_sbFr < 0 || Mathf.Abs(fr - L_sbFr) > 0.004f || free || ok != L_sbOk)
            {
                L_sbFr = fr;
                float R = sbRt.rect.width * 0.44f, w = Mathf.Max(2.5f, sbRt.rect.width * 0.09f);
                sbRing.begin();
                sbRing.ring(0, 0, R, w + 2, K);
                sbRing.ring(0, 0, R, w, new Color(1, 1, 1, 0.18f));
                if (free) sbRing.dashedRing(0, 0, R, w, 5, 4, sbSpin * 30, caL);
                else sbRing.progress(0, 0, R, w, fr, ok ? Color.white : ca);
                sbRing.end();
            }
            if (ok != L_sbOk)
            {
                bool? had = L_sbOk;
                L_sbOk = ok;
                sbIcon.baseImg.color = new Color(1, 1, 1, ok ? 1 : 0.45f); sbIcon.inkImg.color = alpha(ca, ok ? 1 : 0.45f);
                if (ok && had == false) pop(sbRt, 1.25f, 0.3f);
            }
            if (free != L_sbFree) L_sbFree = free;
            if (aim != L_sbAim) { L_sbAim = aim; sbRt.localScale = Vector3.one * (aim ? 1.12f : 1); }
        }

        // ---------------------------------------------------------------------------------------------- turf ticker
        float turfAcc, turfT, turfTotal, turfShown; string L_turfTxt;
        void updTurf(float dt)
        {
            turfT += dt;
            if (turfAcc > 0 && (turfT > 0.4f || turfAcc > 40))
            {
                int n = Mathf.RoundToInt(turfAcc);
                if (n >= 1) turfPop(n);
                turfAcc -= n; if (turfAcc < 0) turfAcc = 0;
                turfT = 0;
            }
            if (turfShown < turfTotal) turfShown = Mathf.Min(turfTotal, turfShown + Mathf.Max(6, (turfTotal - turfShown) * 7) * dt);
            string s = fmtInt(Mathf.Floor(turfShown));
            if (s != L_turfTxt) { L_turfTxt = s; turfNum.text = s; layoutTurf(); }
        }

        // ---------------------------------------------------------------------------------------------- status badges
        RectTransform statusRt; Text statusTxt; Image poisonVig; bool L_tr, L_po;
        void updStatus(Actor a)
        {
            bool tr = a.alive && a.status.track > 0, po = a.alive && a.status.poison > 0;
            if (tr == L_tr && po == L_po) return;
            L_tr = tr; L_po = po;
            string hx(Color c) => ColorUtility.ToHtmlStringRGB(c);
            statusTxt.text = (tr ? $"<color=#{hx(cb)}>TRACKED</color>" : "") + (tr && po ? "   " : "") + (po ? "<color=#c58aff>POISONED</color>" : "");
            statusRt.gameObject.SetActive(tr || po);
            poisonVig.enabled = po;
        }

        // ---------------------------------------------------------------------------------------------- fps
        Text fpsTxt; RectTransform fpsRt; float fpsT; string L_fpsTxt;
        void updFps(float fps, float dt)
        {
            bool has = (G.settings.showFps || GameMain.autopilot || Debug.isDebugBuild) && fps > 0;
            if (has != fpsRt.gameObject.activeSelf) fpsRt.gameObject.SetActive(has);
            if (!has) return;
            fpsT += dt;
            if (fpsT < 0.25f && L_fpsTxt != null) return;
            fpsT = 0;
            string s = $"{Mathf.RoundToInt(fps)} FPS";
            if (s != L_fpsTxt) { L_fpsTxt = s; fpsTxt.text = s; fpsTxt.color = fps < 45 ? hex("#ff8a8a") : hex("#8dffb5"); }
        }
    }
}
