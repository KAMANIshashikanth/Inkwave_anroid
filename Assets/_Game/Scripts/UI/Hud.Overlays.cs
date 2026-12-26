// hud.js transient layers and the bus: the feed (kill / death / ally / info pills), banners (READY? letter drop, GO!
// splat, 1 minute ribbon, TIME'S UP! double splat, special name), the final countdown, kill + assist cards, streak
// call-outs (FIRST SPLAT! … WIPEOUT!, REVENGE!, SHUTDOWN!, SPLAT STREAK ×n), the intro team line-up, the splatted card
// (what did it: splatCause, the respawn ring, the planned Super Jump), the judge reveal, contextual prompts (main.js
// _updateHud's light tutorial, worded for touch on a phone), the status badges, the poison tint and the fps chip.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        RectTransform feedRt, bannerLayer, countLayer, kcards, callouts, promptRt, jnoteRt;
        Text promptTxt, jnoteTxt;
        Image promptBg;
        readonly List<Action> unsubs = new List<Action>();

        void buildOverlays()
        {
            feedRt = UiKit.node("feed", el);
            kcards = UiKit.node("kcards", el);
            callouts = UiKit.node("callouts", el);
            promptRt = UiKit.node("prompt", el);
            var pk = UiKit.roundImage(promptRt, "edge", K, 20); pk.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
            promptBg = UiKit.roundImage(promptRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.86f), 18); promptBg.rectTransform.fill();
            promptTxt = txt(promptRt, "", 16, Color.white); promptTxt.rectTransform.fill(); promptTxt.supportRichText = true;
            promptRt.gameObject.SetActive(false);
            fpsRt = UiKit.node("fps", el);
            var fb = UiKit.roundImage(fpsRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.7f), 6); fb.rectTransform.fill();
            fpsTxt = txt(fpsRt, "", 11, hex("#8dffb5")); fpsTxt.rectTransform.fill();
            statusRt = UiKit.node("status", el);
            var sbg = UiKit.roundImage(statusRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.85f), 12); sbg.rectTransform.fill();
            statusTxt = txt(statusRt, "", 12, Color.white); statusTxt.rectTransform.fill(); statusTxt.supportRichText = true;
            statusRt.gameObject.SetActive(false);
            var pv = UiKit.node("poison", el); pv.fill(); pv.SetAsFirstSibling();
            poisonVig = pv.gameObject.AddComponent<Image>(); poisonVig.sprite = vignette(); poisonVig.color = new Color(70 / 255f, 36 / 255f, 104 / 255f, 0.5f); poisonVig.raycastTarget = false; poisonVig.enabled = false;
            countLayer = UiKit.node("counts", el);
            bannerLayer = UiKit.node("banners", el);
            jnoteRt = UiKit.node("jnote", el);
            var jb = UiKit.roundImage(jnoteRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.88f), 18); jb.rectTransform.fill();
            var ji = UiKit.node("i", jnoteRt); ji.place(0, 0.5f, 0, 0.5f, new Vector2(6, 0), new Vector2(26, 26));
            UiIcons.twoTone(ji, "hud", "sj", Color.white).rt.fill();
            jnoteTxt = txt(jnoteRt, "", 14, Color.white, TextAnchor.MiddleLeft); jnoteTxt.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(38, 0), new Vector2(400, 24));
            jnoteRt.gameObject.SetActive(false);
        }

        static Sprite _vig;
        static Sprite vignette()
        {
            if (_vig != null) return _vig;
            int n = 64; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1, d = Mathf.Sqrt(dx * dx + dy * dy) / Mathf.Sqrt(2);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01((d - 0.5f) / 0.5f)));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            return _vig = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100);
        }

        void layoutOverlays()
        {
            kcards.place(0.5f, 0, 0.5f, 0, new Vector2(0, 2.2f * u), Vector2.zero);
            callouts.place(0.5f, 0.73f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            // (left-handed touch: the top buttons sit top-left, so the chip goes under them)
            fpsRt.place(0, 1, 0, 1, new Vector2(1.2f * u, mapOnRight ? -rightTop(1f * u) : -1f * u), new Vector2(64, 18));
            statusRt.place(0.5f, 1, 0.5f, 1, new Vector2(0, -118), new Vector2(220, 24));
            countLayer.place(0.5f, 0.7f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            bannerLayer.fill();
            jnoteRt.place(0.5f, 0, 0.5f, 0, new Vector2(0, 7.6f * u), new Vector2(360, 34));
            layoutPrompt();
        }
        void layoutPrompt() => promptRt.place(0.5f, 0, 0.5f, 0, new Vector2(0, 2.6f * u + (kcards.childCount > 0 ? 5.2f * u : 0)), new Vector2(promptTxt.preferredWidth + 2.2f * u, 2.6f * u));

        // ---------------------------------------------------------------------------------------------- bus
        void bindBus()
        {
            unsubs.Add(on("turf", e => { if (e.actor is Actor a && a == local && live() && e.area > 0) { turfAcc += e.area * MATCH.pointsPerM2; turfTotal += e.area * MATCH.pointsPerM2; } }));
            unsubs.Add(on("hit", e =>
            {
                if (!live() || !(e.attacker is Actor at) || at != local) return;
                lastHitDmg = e.damage;
                if (e.victim is Actor v) dealt[v] = fxTime;
                hitMarker(e.killed ? "kill" : "hit");
            }));
            unsubs.Add(on("damage", e => { if (live() && e.victim is Actor v && v == local && e.attacker is Actor at && at != v) addDamageDir(at); }));
            unsubs.Add(on("splatted", onSplatted));
            unsubs.Add(on("respawn", e => { if (e.actor is Actor a && a == local) { clearDamageDirs(); shieldA = 0.3f; } }));
            unsubs.Add(on("recoil", e => { if (live()) { bloom = Mathf.Min(1, bloom + 0.18f + e.amount * 6); wobble = Mathf.Min(1, wobble + 0.25f); } }));
            unsubs.Add(on("weapon:fire", e => { if (e.actor is Actor a && a == local && live()) { kick = 1; wobble = Mathf.Min(1, wobble + 0.06f); } }));
            unsubs.Add(on("lowink", e => { if (e.actor is Actor a && a == local && live()) { empty = 0.45f; lowInkFlash = 1.2f; } }));
            unsubs.Add(on("special:ready", e => { if (e.actor is Actor a && a == local && live()) flare(); }));
            unsubs.Add(on("superjump", e => { if (e.actor is Actor a && a == local && e.phase == "charge" && live()) G.audio?.play("ui_confirm", new AudioOpts { volume = 0.6f }); }));
            unsubs.Add(on("sub:cantuse", e => { if (e.actor is Actor a && a == local && live()) cantUse(e.kind); }));
            unsubs.Add(on("match:state", e =>
            {
                if (!(e.match is Match m) || m.attract) return;
                if (e.state == "intro") startMatchHud(m);
                if (e.state == "finish" || e.state == "judge") clearDamageDirs();
            }));
            bindZones();
            bindBoss();
        }
        void OnDestroy() { foreach (var u2 in unsubs) u2(); unsubs.Clear(); }

        // kill bookkeeping (hud.js _kills)
        readonly List<float> killTimes = new List<float>();
        int streak; bool firstKill; Actor lastKiller;
        readonly Dictionary<Actor, float> dealt = new Dictionary<Actor, float>();
        readonly Dictionary<Actor, int> perActor = new Dictionary<Actor, int>();

        void startMatchHud(Match m)
        {
            turfAcc = turfTotal = turfShown = turfT = 0; L_turfTxt = null; turfNum.text = "0";
            killTimes.Clear(); streak = 0; firstKill = false; lastKiller = null; dealt.Clear(); perActor.Clear();
            clearDamageDirs();
            foreach (Transform c in kcards) Destroy(c.gameObject);
            foreach (Transform c in callouts) Destroy(c.gameObject);
            foreach (var p in tpopList) Destroy(p.t0.gameObject); tpopList.Clear();
            clearDeathMarks();
            jnoteRt.gameObject.SetActive(false);
            L_retKey = long.MinValue; L_weapon = null; L_special = -1; L_ready = false; L_sbKind = null;
            startZonesHud(m);
            bossSetMode(m.mode == "boss", m.boss);
            if (bossOn) { foreach (Transform c in over) if (c.name == "lineup") Destroy(c.gameObject); bossLineup(m); }
            else lineup(m);
        }

        void onSplatted(Ev e)
        {
            if (!live() || !(e.victim is Actor victim)) return;
            addDeathMark(victim);
            var me = local;
            var attacker = e.attacker as Actor;
            float now = fxTime;
            int vStreak = perActor.TryGetValue(victim, out var vs) ? vs : 0;
            perActor[victim] = 0;
            if (attacker != null && attacker != victim) perActor[attacker] = (perActor.TryGetValue(attacker, out var aS) ? aS : 0) + 1;
            if (victim == me) { lastKiller = attacker; streak = 0; clearDamageDirs(); return; }
            if (attacker != null && attacker == me)
            {
                killTimes.RemoveAll(x => now - x >= 4.2f);
                killTimes.Add(now);
                streak++;
                int multi = killTimes.Count;
                killCard(victim, "kill");
                string call = null, sub = null;
                int enemies = 0; bool allDown = true;
                foreach (var o in M.actors) if (o.team != me.team) { enemies++; if (o.alive) allDown = false; }
                if (enemies >= 4 && allDown) { call = "WIPEOUT!"; sub = "The whole team is splatted"; }
                else if (multi >= 2) call = multi >= 4 ? "QUAD SPLAT!" : multi == 3 ? "TRIPLE SPLAT!" : "DOUBLE SPLAT!";
                else if (!firstKill) call = "FIRST SPLAT!";
                else if (lastKiller != null && victim == lastKiller) { call = "REVENGE!"; lastKiller = null; }
                else if (vStreak >= 3) { call = "SHUTDOWN!"; sub = $"Ended {victim.name}'s streak"; }
                else if (streak >= 3 && streak % 2 == 1) call = $"SPLAT STREAK ×{streak}";
                firstKill = true;
                if (call != null) callout(call, sub, multi >= 3 || call == "WIPEOUT!");
                return;
            }
            if (me != null && attacker != null && attacker.team == me.team && dealt.TryGetValue(victim, out var dt0) && now - dt0 < 4)
            {
                killCard(victim, "assist");
                dealt.Remove(victim);
            }
        }

        // ---------------------------------------------------------------------------------------------- feed
        class FeedItem { public RectTransform rt; public float life, outT = -1; public bool fast; }
        readonly List<FeedItem> feedItems = new List<FeedItem>();
        float feedTop;
        void layoutFeed(float top) { feedTop = top; feedRt.place(1, 1, 1, 1, new Vector2(-2.2f * u, -top), new Vector2(420, 200)); }

        /** kind: 'kill' | 'death' | 'ally' | 'info' */
        public void feed(string text, Color color, string kind = "info")
        {
            if (kind == "kill" && live()) return;   // your own splats get the big kill card
            var rt = UiKit.node("item", feedRt);
            var bg = UiKit.roundImage(rt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.82f), 13); bg.rectTransform.fill();
            var edge = UiKit.roundImage(rt, "edge", alpha(color, 0.9f), 13, false, true); edge.rectTransform.fill(-1, -1, -1, -1);
            var ic = UiKit.node("i", rt); ic.place(0, 0.5f, 0, 0.5f, new Vector2(4, 0), new Vector2(20, 20));
            var icImg = img(ic, "g", UiIcons.glyph(kind == "kill" ? "splat" : kind == "death" ? "death" : kind == "ally" ? "squid" : "drop"), color); icImg.rectTransform.fill();
            var tx = txt(rt, text, 14, Color.white, TextAnchor.MiddleLeft); tx.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(30, 0), new Vector2(380, 22));
            float w = 30 + tx.preferredWidth + 14;
            rt.place(1, 1, 1, 1, new Vector2(0, 0), new Vector2(w, 26));
            feedItems.Insert(0, new FeedItem { rt = rt, life = 4.2f });
            int max = maxFeedItems();
            for (int i = max; i < feedItems.Count; i++) if (feedItems[i].outT < 0) { feedItems[i].outT = 0; feedItems[i].fast = true; }
            pop(rt, 0.6f, 0.3f);
        }
        // on a touch screen the feed stops above the touch cluster
        int maxFeedItems()
        {
            if (G.input == null || !G.input.touch.active || GameMain.instance?.touch == null) return 5;
            float clusterTop = GameMain.instance.touch.clusterTop() * H / Mathf.Max(1, Screen.height);   // canvas units from the top
            int n = Mathf.FloorToInt((clusterTop - feedTop - 0.5f * u) / (26 + 0.5f * u));
            return Mathf.Clamp(n, 2, 5);
        }
        void updFeed(float dt)
        {
            float y = 0;
            for (int i = feedItems.Count - 1; i >= 0; i--)
            {
                var f = feedItems[i];
                f.life -= dt;
                if (f.life <= 0 && f.outT < 0) f.outT = 0;
                if (f.outT >= 0)
                {
                    f.outT += dt;
                    float dur = f.fast ? 0.22f : 0.42f, k = f.outT / dur;
                    if (k >= 1) { Destroy(f.rt.gameObject); feedItems.RemoveAt(i); continue; }
                    setAlpha(f.rt, 1 - Mathf.Clamp01(k / 0.55f));
                }
            }
            for (int i = 0; i < feedItems.Count; i++)
            {
                var f = feedItems[i];
                float k = f.outT >= 0 ? Mathf.Clamp01(f.outT / (f.fast ? 0.22f : 0.42f)) : 0;
                f.rt.anchoredPosition = new Vector2(k * f.rt.sizeDelta.x * 0.6f, -y);
                y += (26 + 0.5f * u) * (1 - Mathf.Clamp01((k - 0.55f) / 0.45f));
            }
        }

        // ---------------------------------------------------------------------------------------------- banners + countdown
        /** kind: 'ready' | 'go' | 'one_minute' | 'timesup' | 'special' | 'custom' (text optional) */
        public void banner(string kind, string text = null)
        {
            string[] kinds = { "ready", "go", "one_minute", "timesup", "special", "custom" };
            string k = Array.IndexOf(kinds, kind) >= 0 ? kind : "custom";
            if (k == "timesup" && bossTimesUp()) return;   // boss mode: SUNK! / TIME'S UP endings (Hud.Boss.cs)
            string label = !string.IsNullOrEmpty(text) ? text : k == "ready" ? "READY?" : k == "go" ? "GO!" : k == "one_minute" ? "1 minute left!" : k == "timesup" ? "TIME'S UP!" : k == "special" ? "SPECIAL!" : "";
            if (k == "timesup" && zonesKO >= 0 && fxTime - zonesKO < 4 && string.IsNullOrEmpty(text)) label = "KNOCKOUT!";
            string group = k == "one_minute" ? "side" : k == "special" ? "low" : "center";
            foreach (Transform c in bannerLayer) if (c.name == "bn:" + group) Destroy(c.gameObject);
            var rt = UiKit.node("bn:" + group, bannerLayer);
            rt.place(0.5f, k == "one_minute" ? 0.78f : k == "special" ? 0.75f : k == "custom" ? 0.7f : 0.6f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            float dur;
            if (k == "go")
            {
                var sp = img(rt, "splat", icon("splat_go"), ca); sp.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(34 * u, 34 * u));
                var tx = txt(rt, label, 13 * u, Color.white, TextAnchor.MiddleCenter, true, 4); tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 16 * u));
                tx.rectTransform.localRotation = Quaternion.Euler(0, 0, 6);
                dur = 1.25f;
                tween(dur, q => { if (rt == null) return; rt.localScale = Vector3.one * goScale(q); setAlpha(rt, goAlpha(q)); sp.rectTransform.localRotation = Quaternion.Euler(0, 0, q < 0.18f ? Mathf.Lerp(40, 0, q / 0.18f) : Mathf.Lerp(0, -8, (q - 0.18f) / 0.82f)); }, () => { if (rt) Destroy(rt.gameObject); });
            }
            else if (k == "timesup")
            {
                var b = img(rt, "splatB", icon("splat_tu_b"), cb); b.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(4.2f * u, 1.2f * u), new Vector2(30 * u, 30 * u)); b.rectTransform.localRotation = Quaternion.Euler(0, 0, -20);
                var a = img(rt, "splatA", icon("splat_tu_a"), ca); a.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-3.6f * u, 0), new Vector2(30 * u, 30 * u));
                var tx = txt(rt, label, 9 * u, Color.white, TextAnchor.MiddleCenter, true, 4); tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 12 * u));
                tx.rectTransform.localRotation = Quaternion.Euler(0, 0, 4);
                dur = 2.3f;
                tween(dur, q => { if (rt == null) return; rt.localScale = Vector3.one * goScale(q); setAlpha(rt, goAlpha(q)); }, () => { if (rt) Destroy(rt.gameObject); });
            }
            else if (k == "one_minute")
            {
                var pill = UiKit.roundImage(rt, "edge", K, 26); pill.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(24 * u, 4.6f * u));
                var rim = UiKit.roundImage(pill.transform, "rim", Color.white, 24); rim.rectTransform.fill(3, 3, 3, 3);
                var bg = UiKit.roundImage(pill.transform, "bg", K, 22); bg.rectTransform.fill(6, 6, 6, 6);
                var ic = img(pill.transform, "clock", UiIcons.glyph("clock"), hex("#ffd54a")); ic.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(0.9f * u, 0), new Vector2(3.1f * u, 3.1f * u));
                var tx = txt(pill.transform, label, 2.6f * u, Color.white, TextAnchor.MiddleCenter, true, 0); tx.rectTransform.fill(4 * u, 0, 1 * u, 0);
                pill.rectTransform.sizeDelta = new Vector2(tx.preferredWidth + 6.5f * u, 4.6f * u);
                dur = 2.8f;
                tween(dur, q =>
                {
                    if (rt == null) return;
                    float x = q < 0.18f ? Mathf.LerpUnclamped(0.6f * W, 0, easeOutBack(q / 0.18f)) : q < 0.82f ? 0 : Mathf.Lerp(0, -0.6f * W, (q - 0.82f) / 0.18f);
                    float r = q < 0.18f ? Mathf.Lerp(-6, 2, q / 0.18f) : 2;
                    rt.anchoredPosition = new Vector2(x, 0); rt.localRotation = Quaternion.Euler(0, 0, r);
                    setAlpha(rt, q < 0.82f ? 1 : 1 - (q - 0.82f) / 0.18f);
                }, () => { if (rt) Destroy(rt.gameObject); });
            }
            else if (k == "special" || k == "custom")
            {
                Text tx;
                if (k == "special")
                {
                    var ic = UiKit.node("sicon", rt); ic.place(0.5f, 0.5f, 1, 0.5f, new Vector2(-0.4f * u, 0), new Vector2(4.4f * u, 4.4f * u));
                    UiIcons.special(ic, local?.specialId ?? "slam", caL).rt.fill();
                    tx = txt(rt, label, 3.1f * u, caL, TextAnchor.MiddleLeft, true, 3); tx.rectTransform.place(0.5f, 0.5f, 0, 0.5f, new Vector2(0.4f * u, 0), new Vector2(40 * u, 5 * u));
                    float off = (tx.preferredWidth - 4.4f * u) / 2;
                    ic.anchoredPosition -= new Vector2(off, 0); tx.rectTransform.anchoredPosition -= new Vector2(off, 0);
                }
                else { tx = txt(rt, label, 4 * u, Color.white, TextAnchor.MiddleCenter, true, 3); tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 6 * u)); }
                tx.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
                dur = k == "special" ? 1.15f : 2f;
                tween(dur, q =>
                {
                    if (rt == null) return;
                    float s = q < 0.15f ? Mathf.Lerp(0.3f, 1.15f, q / 0.15f) : q < 0.25f ? Mathf.Lerp(1.15f, 1, (q - 0.15f) / 0.1f) : 1;
                    float y = q < 0.15f ? Mathf.Lerp(-30, 0, q / 0.15f) : q < 0.75f ? 0 : Mathf.Lerp(0, 30, (q - 0.75f) / 0.25f);
                    rt.localScale = Vector3.one * s; rt.anchoredPosition = new Vector2(0, y);
                    setAlpha(rt, q < 0.15f ? q / 0.15f : q < 0.75f ? 1 : 1 - (q - 0.75f) / 0.25f);
                }, () => { if (rt) Destroy(rt.gameObject); });
            }
            else   // ready: letters drop in
            {
                var row = UiKit.node("row", rt);
                float x = 0; var letters = new List<Text>();
                foreach (char ch in label)
                {
                    var l = txt(row, ch.ToString(), 7 * u, Color.white, TextAnchor.MiddleCenter, true, 4);
                    float w = ch == ' ' ? 2 * u : l.preferredWidth;
                    l.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(x, 0), new Vector2(w, 9 * u));
                    x += w; letters.Add(l);
                }
                row.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(x, 9 * u));
                dur = 1.5f;
                tween(dur, q =>
                {
                    if (rt == null) return;
                    float T = q * dur;
                    for (int i = 0; i < letters.Count; i++)
                    {
                        float lk = Mathf.Clamp01((T - i * 0.045f) / 0.55f), e = easeOutBack(lk, 2.4f);
                        letters[i].rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(0.5f, 1, e);
                        letters[i].rectTransform.anchoredPosition = new Vector2(letters[i].rectTransform.anchoredPosition.x, Mathf.LerpUnclamped(0.6f * 7 * u, 0, e));
                        letters[i].color = alpha(Color.white, lk);
                    }
                    if (q > 0.78f) { float o = 1 - (q - 0.78f) / 0.22f; setAlpha(rt, o); rt.localScale = Vector3.one * Mathf.Lerp(1.1f, 1, o); }
                }, () => { if (rt) Destroy(rt.gameObject); });
            }
        }
        static float goScale(float q) => q < 0.12f ? Mathf.Lerp(2.4f, 0.9f, q / 0.12f) : q < 0.2f ? Mathf.Lerp(0.9f, 1.05f, (q - 0.12f) / 0.08f) : q < 0.28f ? Mathf.Lerp(1.05f, 1, (q - 0.2f) / 0.08f) : q < 0.72f ? 1 : Mathf.Lerp(1, 1.6f, (q - 0.72f) / 0.28f);
        static float goAlpha(float q) => q < 0.12f ? q / 0.12f : q < 0.72f ? 1 : 1 - (q - 0.72f) / 0.28f;
        static void setAlpha(RectTransform rt, float a)
        {
            if (rt == null) return;
            var cg = rt.GetComponent<CanvasGroup>() ?? rt.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = Mathf.Clamp01(a); cg.blocksRaycasts = false;
        }

        public void countdown(int n)
        {
            if (n < 0) return;
            foreach (Transform c in countLayer) { var old = (RectTransform)c; tween(0.2f, q => { if (old) { old.localScale = Vector3.one * Mathf.Lerp(1, 0.6f, q); setAlpha(old, 1 - q); } }, () => { if (old) Destroy(old.gameObject); }); old.name = "old"; }
            var rt = UiKit.node("count", countLayer);
            bool hot = n <= 3;
            var tx = txt(rt, n.ToString(), (hot ? 12 : 9) * u, hot ? caL : Color.white, TextAnchor.MiddleCenter, true, 4);
            tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(20 * u, 14 * u));
            tween(1f, q =>
            {
                if (!rt) return;
                float s = q < 0.14f ? Mathf.Lerp(2.2f, 0.88f, q / 0.14f) : q < 0.24f ? Mathf.Lerp(0.88f, 1.06f, (q - 0.14f) / 0.1f) : q < 0.34f ? Mathf.Lerp(1.06f, 1, (q - 0.24f) / 0.1f) : q < 0.78f ? 1 : Mathf.Lerp(1, 0.8f, (q - 0.78f) / 0.22f);
                rt.localScale = Vector3.one * s;
                rt.anchoredPosition = new Vector2(0, q < 0.78f ? 0 : -Mathf.Lerp(0, 0.2f * 14 * u, (q - 0.78f) / 0.22f));
                setAlpha(rt, q < 0.14f ? q / 0.14f : q < 0.78f ? 1 : 1 - (q - 0.78f) / 0.22f);
            }, () => { if (rt) Destroy(rt.gameObject); });
        }

        // ---------------------------------------------------------------------------------------------- kill cards + call-outs
        class Card { public RectTransform rt; public float t, life; public bool assist, outGo; }
        readonly List<Card> cards = new List<Card>();
        void killCard(Actor victim, string kind)
        {
            bool assist = kind == "assist";
            Color col = assist ? Color.white : G.teamColors[victim.team];
            var rt = UiKit.node("kcard", kcards);
            var spl = img(rt, "splat", icon("splat_kc" + UnityEngine.Random.Range(0, 4)), alpha(ca, assist ? 0.55f : 1));
            spl.rectTransform.place(0, 0.5f, 0.5f, 0.5f, new Vector2(-1.6f * u + 3.5f * u, 0), new Vector2(7 * u, 7 * u)); spl.rectTransform.localRotation = Quaternion.Euler(0, 0, 12);
            var bk = UiKit.roundImage(rt, "edge", K, 26); bk.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
            var bg = UiKit.roundImage(rt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.9f), 24); bg.rectTransform.fill();
            var wc = img(rt, "wbg", UiSprites.disc, col); wc.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(0.5f * u, 0), new Vector2(3.6f * u, 3.6f * u));
            var wr = UiKit.node("w", wc.transform); wr.anchorMin = new Vector2(0.12f, 0.12f); wr.anchorMax = new Vector2(0.88f, 0.88f); wr.offsetMin = wr.offsetMax = Vector2.zero;
            UiIcons.weapon(wr, victim.weaponId, Color.white).rt.fill();
            var sm = txt(rt, assist ? "ASSIST" : "SPLATTED", 0.78f * u + 1, assist ? hex("#cfc8e2") : caL, TextAnchor.LowerLeft); sm.rectTransform.place(0, 0.5f, 0, 0, new Vector2(5 * u, 0.2f * u), new Vector2(200, 1.2f * u));
            var nm = txt(rt, victim.name ?? "Squidkid", 1.7f * u, Color.white, TextAnchor.UpperLeft, true, 0); nm.rectTransform.place(0, 0.5f, 0, 1, new Vector2(5 * u, 0), new Vector2(300, 2.1f * u));
            float w = 5 * u + Mathf.Max(nm.preferredWidth, sm.preferredWidth) + 1.4f * u;
            rt.place(0.5f, 0, 0.5f, 0, Vector2.zero, new Vector2(w, 4.5f * u));
            rt.localScale = Vector3.one * (assist ? 0.82f : 1);
            cards.Insert(0, new Card { rt = rt, life = assist ? 1.7f : 2.2f, assist = assist });
            int live2 = 0;
            foreach (var c in cards) if (!c.outGo) { live2++; if (live2 > 2) { c.outGo = true; c.t = 0; } }
            pop(rt, 0.4f, 0.4f);
            if (assist) G.audio?.play("hit_marker", new AudioOpts { volume = 0.4f, pitch = 1.3f });
            layoutPrompt();
        }
        void updCards(float dt)
        {
            float y = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i];
                c.life -= dt;
                if (!c.outGo && c.life <= 0) { c.outGo = true; c.t = 0; }
                if (c.outGo)
                {
                    c.t += dt;
                    float k = c.t / 0.4f;
                    if (k >= 1) { Destroy(c.rt.gameObject); cards.RemoveAt(i); i--; layoutPrompt(); continue; }
                    setAlpha(c.rt, 1 - k);
                    c.rt.anchoredPosition = new Vector2(0, y - 12 * k);
                }
                else c.rt.anchoredPosition = new Vector2(0, y);
                float s = (i == 0 ? 1 : 0.8f) * (c.assist ? 0.82f : 1);
                if (i > 0) { c.rt.localScale = Vector3.one * s; setAlpha(c.rt, c.outGo ? Mathf.Min(0.8f, 1 - c.t / 0.4f) : 0.8f); }
                y += 4.5f * u * s + 0.45f * u - (i > 0 ? 0.4f * u : 0);
            }
        }

        void callout(string text, string sub, bool big)
        {
            foreach (Transform c in callouts) Destroy(c.gameObject);
            var rt = UiKit.node("call", callouts);
            rt.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            var tx = txt(rt, text, 3.3f * u * (big ? 1.25f : 1), Color.white, TextAnchor.MiddleCenter, true, 3);
            float w = tx.preferredWidth * 1.28f;
            var rib = UiKit.roundImage(rt, "ribbon", ca, 6); rib.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 0), new Vector2(w, 3.6f * u * (big ? 1.25f : 1)));
            rib.rectTransform.localRotation = Quaternion.Euler(0, 0, 3); rib.transform.SetAsFirstSibling();
            tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(w, 4 * u)); tx.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
            if (sub != null) { var st = txt(rt, sub, UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, false, 1.2f); st.rectTransform.place(0.5f, 0.5f, 0.5f, 1, new Vector2(0, -2.6f * u), new Vector2(w * 1.2f, 2 * u)); }
            tween(2.4f, q =>
            {
                if (!rt) return;
                float s = q < 0.1f ? Mathf.LerpUnclamped(0.4f, 1, easeOutBack(q / 0.1f, 2.4f)) : 1;
                rt.localScale = Vector3.one * s;
                setAlpha(rt, q < 0.08f ? q / 0.08f : q < 0.8f ? 1 : 1 - (q - 0.8f) / 0.2f);
                rt.anchoredPosition = new Vector2(0, q < 0.8f ? 0 : 20 * (q - 0.8f) / 0.2f);
            }, () => { if (rt) Destroy(rt.gameObject); });
            G.audio?.play(big ? "special_ready" : "ui_confirm", new AudioOpts { volume = big ? 0.7f : 0.55f });
        }

        // ---------------------------------------------------------------------------------------------- intro line-up
        void lineup(Match m)
        {
            foreach (Transform c in over) if (c.name == "lineup") Destroy(c.gameObject);
            if (m.actors.Count == 0 || m.practice) return;
            var rt = UiKit.node("lineup", over);
            rt.place(0.5f, 0.09f, 0.5f, 0, Vector2.zero, new Vector2(52 * u, 20 * u));
            int me = myTeam();
            var cardsList = new List<RectTransform>();
            for (int s = 0; s < 2; s++)
            {
                int team = s == 0 ? me : 1 - me;
                Color col = G.teamColors[team];
                var side = UiKit.node("team", rt);
                side.place(s == 0 ? 0 : 1, 0, s == 0 ? 0 : 1, 0, Vector2.zero, new Vector2(24 * u, 20 * u));
                var nm = txt(side, teamName(team).ToUpperInvariant(), 2.4f * u, col, s == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight, true, 3);
                nm.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(24 * u, 3 * u));
                int i = 0;
                foreach (var a in m.actors)
                {
                    if (a.team != team) continue;
                    var card = UiKit.node("card", side);
                    card.place(s == 0 ? 0 : 1, 1, s == 0 ? 0 : 1, 1, new Vector2(0, -3.5f * u - i * (3.6f * u + 0.55f * u)), new Vector2(21 * u, 3.6f * u));
                    var ck = UiKit.roundImage(card, "edge", a.isLocal ? Color.white : K, 20); ck.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
                    var cbg = UiKit.roundImage(card, "bg", col, 18); cbg.rectTransform.fill();
                    var wr = UiKit.node("w", card); wr.place(0, 0.5f, 0, 0.5f, new Vector2(0.45f * u, 0), new Vector2(3 * u, 3 * u));
                    UiIcons.weapon(wr, a.weaponId, Color.white).rt.fill();
                    var an = txt(card, a.name, 1.25f * u, UiTheme.ink(col), TextAnchor.LowerLeft, false); an.rectTransform.place(0, 0.5f, 0, 0, new Vector2(4.2f * u, 0), new Vector2(14 * u, 1.7f * u));
                    var wn = txt(card, Config.WEAPONS.TryGetValue(a.weaponId, out var wd) ? wd.name : "", 0.9f * u, alpha(UiTheme.ink(col), 0.8f), TextAnchor.UpperLeft, false); wn.rectTransform.place(0, 0.5f, 0, 1, new Vector2(4.2f * u, 0), new Vector2(14 * u, 1.4f * u));
                    if (a.isLocal) { var you = txt(card, "YOU", 1.1f * u, UiTheme.ink(col), TextAnchor.MiddleRight, true, 0); you.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-0.8f * u, 0), new Vector2(5 * u, 2 * u)); }
                    cardsList.Add(card);
                    int idx = i;
                    float delay = 0.25f + idx * 0.09f;
                    setAlpha(card, 0);
                    float sideSgn = s == 0 ? -1 : 1;
                    tween(delay + 0.5f, q => { if (!card) return; float T = q * (delay + 0.5f) - delay; float k = Mathf.Clamp01(T / 0.5f); setAlpha(card, k); card.anchoredPosition = new Vector2(sideSgn * (1 - easeOutBack(k)) * 6 * u, card.anchoredPosition.y); });
                    if (s == 0 && idx < 4) { float d2 = 0.25f + idx * 0.09f; int ii = idx; tween(d2, q => { }, () => { if (rt) G.audio?.play("ui_hover", new AudioOpts { volume = 0.5f, pitch = 0.9f + ii * 0.08f }); }); }
                    i++;
                }
            }
            var vs = UiKit.node("vs", rt); vs.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -1.5f * u), new Vector2(6 * u, 6 * u));
            img(vs, "splat", icon("splat_vs"), Color.white).rectTransform.fill();
            txt(vs, "VS", 2.4f * u, K, TextAnchor.MiddleCenter, true, 0).rectTransform.fill();
            pop(vs, 0.3f, 0.5f);
            tween(3.5f, q => { if (!rt) return; float T = q * 3.5f; if (T > 2.9f) setAlpha(rt, 1 - (T - 2.9f) / 0.6f); }, () => { if (rt) Destroy(rt.gameObject); });
        }
        static string teamName(int t) { var p = GameMain.instance?.palette; return p?.names != null && p.names.Length > t && !string.IsNullOrEmpty(p.names[t]) ? p.names[t] : Config.TEAM_NAMES[t]; }

        // ---------------------------------------------------------------------------------------------- splatted card
        class Spl { public RectTransform rt, tint; public Text num, hint; public RectTransform hintRt; public UiShape ring; public float end, dur; public int last = -1; public string qkey = ""; }
        Spl spl;
        /** cause: the 'splatted' event's cause (the finishing hit's weaponId, or 'water'); attacker: who did it (or null) */
        public void showSplatted(string by, Color byColor, float respawn, Actor attacker, string cause)
        {
            hideSplatted(true);
            var st = new Spl { end = fxTime + Mathf.Max(0, respawn), dur = Mathf.Max(0.1f, respawn) };
            st.tint = UiKit.node("spl-tint", el); st.tint.fill(); st.tint.SetAsFirstSibling();
            var ti = st.tint.gameObject.AddComponent<Image>(); ti.sprite = vignette(); ti.color = new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.6f); ti.raycastTarget = false;
            st.rt = UiKit.node("spl", over); st.rt.fill();
            var card = UiKit.node("card", st.rt);
            card.place(0.5f, 0.17f, 0.5f, 0, Vector2.zero, new Vector2(40 * u, 9 * u));
            var sp = img(card, "splat", icon("splat_splatted"), byColor); sp.rectTransform.place(0.4f, 0.52f, 0.5f, 0.5f, Vector2.zero, new Vector2(30 * u * 1.25f, 30 * u * 0.62f)); sp.rectTransform.localRotation = Quaternion.Euler(0, 0, 6); sp.preserveAspect = false;
            var killer = attacker ?? lastKiller;
            var why = splatCause(cause, killer);
            float x = 0;
            if (why != null)
            {
                var wr = UiKit.node("why", card); wr.place(0, 0.5f, 0, 0.5f, new Vector2(0, 0), new Vector2(6 * u, 6 * u));
                var wbg = img(wr, "bg", UiSprites.disc, alpha(K, 0.85f)); wbg.rectTransform.fill(-0.4f * u, -0.4f * u, -0.4f * u, -0.4f * u);
                UiIcons.twoTone(wr, why.set, why.key, why.kind == "env" ? hex("#6fd0ff") : byColor).rt.fill();
                x = 7 * u;
            }
            var by1 = UiKit.roundImage(card, "byBg", K, 8);
            var byTx = txt(by1.transform, by != null ? "SPLATTED BY" : "SPLATTED!", UiTheme.FS_M, Color.white); byTx.rectTransform.fill();
            by1.rectTransform.place(0, 0.5f, 0, 0, new Vector2(x, by != null ? 1.6f * u : -1.2f * u), new Vector2(byTx.preferredWidth + 1.4f * u, 2.2f * u)); by1.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
            float textW = by1.rectTransform.sizeDelta.x;
            if (by != null)
            {
                var nm = txt(card, by, 4.4f * u, Color.white, TextAnchor.MiddleLeft, true, 3); nm.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(x, -1.1f * u), new Vector2(30 * u, 4.6f * u));
                textW = Mathf.Max(textW, nm.preferredWidth);
            }
            if (why != null && !string.IsNullOrEmpty(why.name))
            {
                var wn = txt(card, (why.tag != "" ? $"<color=#{ColorUtility.ToHtmlStringRGB(caL)}>{why.tag}</color>  " : "") + why.name, UiTheme.FS_S, MUTE, TextAnchor.MiddleLeft, false, 1);
                wn.rectTransform.place(0, 0.5f, 0, 1, new Vector2(x, -3.6f * u), new Vector2(30 * u, 2 * u));
                textW = Mathf.Max(textW, wn.preferredWidth);
            }
            var ringRt = UiKit.node("ring", card); ringRt.place(0, 0.5f, 0, 0.5f, new Vector2(x + textW + 2.4f * u, 0), new Vector2(7.6f * u, 7.6f * u));
            st.ring = UiShape.make(ringRt, "shape", true); st.ring.rectTransform.fill();
            st.num = txt(ringRt, Mathf.CeilToInt(respawn).ToString(), 3 * u, Color.white, TextAnchor.MiddleCenter, true, 0); st.num.rectTransform.fill();
            var rs = txt(ringRt, "RESPAWN", UiTheme.FS_XS, Color.white, TextAnchor.MiddleCenter, false, 1); rs.rectTransform.place(0.5f, 0, 0.5f, 1, new Vector2(0, -0.4f * u), new Vector2(8 * u, 1.4f * u));
            card.sizeDelta = new Vector2(x + textW + 2.4f * u + 7.6f * u, 9 * u);
            st.hintRt = UiKit.node("hint", st.rt); st.hintRt.place(0.5f, 0.17f, 0.5f, 1, new Vector2(0, -1.2f * u), new Vector2(60 * u, 2.4f * u));
            st.hint = txt(st.hintRt, planHint(), UiTheme.FS_M, Color.white, TextAnchor.MiddleCenter, false, 1.2f); st.hint.rectTransform.fill();
            spl = st;
            var cardRt = card;
            tween(0.75f, q => { if (!cardRt) return; float T = q * 0.75f - 0.15f; float k = Mathf.Clamp01(T / 0.6f); cardRt.localScale = Vector3.one * Mathf.LerpUnclamped(0.4f, 1, easeOutBack(k, 2.4f)); cardRt.localRotation = Quaternion.Euler(0, 0, 8 * (1 - k)); setAlpha(cardRt, k); });
            addFx("splatted", (dt, _) =>
            {
                if (spl != st) return false;
                float left = st.end - fxTime;
                int n = Mathf.Max(0, Mathf.CeilToInt(left));
                if (n != st.last)
                {
                    st.last = n;
                    st.num.text = n > 0 ? n.ToString() : "GO";
                    pop(st.num.rectTransform, 1.5f);
                    if (n > 0 && n <= 3) G.audio?.play("countdown_tick", new AudioOpts { volume = 0.5f });
                }
                float R = st.ring.rectTransform.rect.width * 0.44f, w = st.ring.rectTransform.rect.width * 0.09f;
                st.ring.begin();
                st.ring.disc(0, 0, R + w / 2, new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.88f));
                st.ring.ring(0, 0, R, w, new Color(1, 1, 1, 0.18f));
                st.ring.progress(0, 0, R, w, 1 - Mathf.Clamp01(left / st.dur), Color.white);
                st.ring.end();
                return left > -0.5f;
            });
        }
        string planHint() => G.input != null && G.input.touch.active ? "Tap MAP to plan a Super Jump" : keycaps("Hold [TAB] to plan a Super Jump");

        public void hideSplatted(bool instant = false)
        {
            var st = spl;
            if (st == null) return;
            spl = null;
            if (instant) { Destroy(st.rt.gameObject); Destroy(st.tint.gameObject); return; }
            tween(0.35f, q => { setAlpha(st.rt, 1 - q); setAlpha(st.tint, 1 - q); }, () => { if (st.rt) Destroy(st.rt.gameObject); if (st.tint) Destroy(st.tint.gameObject); });
        }

        // the splat screen's line under the card: the plan hint until a target is picked on the map, then the plan
        void updSplatJump(JumpPlan q)
        {
            var st = spl;
            if (st == null || st.hint == null) return;
            string key = q != null ? $"{q.kind}|{q.name}" : "";
            if (key == st.qkey) return;
            bool had = st.qkey != "";
            st.qkey = key;
            st.hint.text = q == null ? planHint() : $"<b>SUPER JUMP</b>  →  <color=#{ColorUtility.ToHtmlStringRGB(caL)}><size={Mathf.RoundToInt(2 * u)}>{q.name}</size></color>  <i>— on respawn</i>";
            if (q != null) pop(st.hintRt, had ? 1.08f : 1.2f);
        }

        /** A short note over the lower screen — e.g. a Super Jump planned while splatted that had to be called off. */
        public void jumpNote(string text)
        {
            jnoteTxt.text = text ?? "";
            jnoteRt.sizeDelta = new Vector2(jnoteTxt.preferredWidth + 52, 34);
            jnoteRt.gameObject.SetActive(true);
            pop(jnoteRt, 0.6f, 0.35f);
            jnoteT = 2.8f;
        }
        float jnoteT;

        // hud.js splatCause: what splatted you → the icon set + key, its name, a tag
        class Why { public string kind, set, key, name, tag = ""; }
        static Why splatCause(string cause, Actor attacker)
        {
            if (cause == "water" || cause == "sea" || cause == "fall" || cause == "oob" || cause == "bounds")
                return new Why { kind = "env", set = "hud", key = "sea", name = attacker != null ? "Knocked into the sea" : cause == "fall" ? "Fell off the stage" : cause == "oob" || cause == "bounds" ? "Out of bounds" : "Fell in the sea" };
            if (cause != null && Config.SUBS.TryGetValue(cause, out var sd)) return new Why { kind = "sub", set = "sub", key = UiIcons.subKey(sd.kind), name = sd.name ?? cause, tag = "SUB" };
            if (cause != null && Config.SPECIALS.TryGetValue(cause, out var spd)) return new Why { kind = "special", set = "special", key = UiIcons.specialKey(cause), name = spd.name ?? cause, tag = "SPECIAL" };
            string w = attacker != null ? attacker.weaponId : cause != null && Config.WEAPONS.ContainsKey(cause) ? cause : null;
            if (w != null) return new Why { kind = "main", set = "weapon", key = UiIcons.weaponKey(w), name = Config.WEAPONS.TryGetValue(w, out var wd) ? wd.name : "" };
            return null;
        }

        // ---------------------------------------------------------------------------------------------- judge
        /** the turf judge: drum roll race, then the reveal of the real split (done(winner) after ≈ 5.1 s) */
        public void judge(float pa, float pb, Action<int> done = null)
        {
            if (pa <= 1.0001f && pb <= 1.0001f) { pa *= 100; pb *= 100; }
            Color ja = G.teamColors[0], jb = G.teamColors[1];
            float share = pa + pb > 0 ? pa / (pa + pb) : 0.5f;
            int winner = Mathf.Abs(pa - pb) < 0.05f ? -1 : pa > pb ? 0 : 1;
            var rt = UiKit.node("judge", over); rt.fill();
            var bg = UiKit.image(rt, "bg", new Color(14 / 255f, 10 / 255f, 26 / 255f, 0.94f)); bg.rectTransform.fill();
            var title = txt(rt, "JUDGING…", 4.6f * u, Color.white, TextAnchor.MiddleCenter, true, 4); title.rectTransform.place(0.5f, 0.8f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 6 * u));
            var arena = UiKit.node("arena", rt); arena.place(0.5f, 0.48f, 0.5f, 0.5f, Vector2.zero, new Vector2(W - 14 * W / 100, 16 * u));
            string nA = teamName(0).ToUpperInvariant(), nB = teamName(1).ToUpperInvariant();
            var labA = UiKit.roundImage(arena, "nameA", ja, 8); var la = txt(labA.transform, nA, UiTheme.FS_L, UiTheme.ink(ja)); la.rectTransform.fill();
            labA.rectTransform.place(0, 1, 0, 0, new Vector2(0, 1.8f * u), new Vector2(la.preferredWidth + 1.4f * u, 2.6f * u));
            var labB = UiKit.roundImage(arena, "nameB", jb, 8); var lb = txt(labB.transform, nB, UiTheme.FS_L, UiTheme.ink(jb)); lb.rectTransform.fill();
            labB.rectTransform.place(1, 1, 1, 0, new Vector2(0, 1.8f * u), new Vector2(lb.preferredWidth + 1.4f * u, 2.6f * u));
            var numA = txt(arena, "0.0%", 5.6f * u, Color.white, TextAnchor.MiddleLeft, true, 4); numA.rectTransform.place(0, 1, 0, 0, new Vector2(labA.rectTransform.sizeDelta.x + 1.2f * u, 0.8f * u), new Vector2(18 * u, 6 * u));
            var numB = txt(arena, "0.0%", 5.6f * u, Color.white, TextAnchor.MiddleRight, true, 4); numB.rectTransform.place(1, 1, 1, 0, new Vector2(-labB.rectTransform.sizeDelta.x - 1.2f * u, 0.8f * u), new Vector2(18 * u, 6 * u));
            var track = UiKit.node("track", arena); track.place(0.5f, 0, 0.5f, 0, Vector2.zero, new Vector2(arena.sizeDelta.x, 7 * u));
            var tk = UiKit.roundImage(track, "edge", K, 3.5f * u + 7); tk.rectTransform.fill(-7, -7, -7, -7);
            var tw2 = UiKit.roundImage(track, "rim", Color.white, 3.5f * u + 3); tw2.rectTransform.fill(-3, -3, -3, -3);
            var clip = UiKit.roundImage(track, "clip", new Color(0.25f, 0.22f, 0.32f, 1), 3.5f * u); clip.rectTransform.fill();
            clip.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            var barA = UiKit.image(clip.transform, "barA", ja); barA.rectTransform.place(0, 0, 0, 0, Vector2.zero, new Vector2(0, 7 * u));
            var barB = UiKit.image(clip.transform, "barB", jb); barB.rectTransform.place(1, 0, 1, 0, Vector2.zero, new Vector2(0, 7 * u));
            var gl = UiKit.roundImage(clip.transform, "gloss", new Color(1, 1, 1, 0.28f), 1 * u); gl.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -0.84f * u), new Vector2(track.sizeDelta.x * 0.96f, 1.4f * u));
            var clash = img(track, "clash", icon("splat_clash"), alpha(Color.white, 0)); clash.rectTransform.place(0, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(11 * u, 11 * u));
            var win = UiKit.node("win", rt); win.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(40 * u, 14 * u));
            var wsp = img(win, "splat", icon("splat_win"), winner == 1 ? jb : ja); wsp.rectTransform.fill(-4 * u, -8 * u, -4 * u, -8 * u);
            var wtx = txt(win, winner < 0 ? "IT'S A TIE!" : $"{(winner == 0 ? nA : nB)} WINS!", 5.6f * u, Color.white, TextAnchor.MiddleCenter, true, 4); wtx.rectTransform.fill();
            win.gameObject.SetActive(false);
            float trackW = track.sizeDelta.x;
            void setBars(float a, float b) { barA.rectTransform.sizeDelta = new Vector2(Mathf.Max(0, a) * trackW, 7 * u); barB.rectTransform.sizeDelta = new Vector2(Mathf.Max(0, b) * trackW, 7 * u); }
            setBars(0, 0);
            bool drum = false, reveal = false, punched = false, finished = false;
            float rollT = 0, ra = 0, rb = 0, fa = 0, fb = 0;
            float t0 = fxTime;
            setAlpha(arena, 0);
            addFx("judge", (dt, _) =>
            {
                if (!rt) return false;
                float T = fxTime - t0;
                setAlpha(arena, Mathf.Clamp01((T - 0.45f) / 0.4f));
                title.rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(0.3f, 1, easeOutBack(Mathf.Clamp01((T - 0.25f) / 0.6f), 2.4f));
                if (T < 0.8f) return true;
                if (!drum) { drum = true; G.audio?.play("judge_drumroll"); }
                if (T < 3.45f)
                {
                    float k = easeOutCubic(Mathf.Clamp01((T - 0.8f) / 1.5f));
                    float jit = T > 2.3f ? Mathf.Sin(T * 38) * 0.006f + Mathf.Sin(T * 23) * 0.004f : 0;
                    ra = 0.43f * k + jit; rb = 0.43f * k - jit;
                    setBars(ra, rb);
                    rollT += dt;
                    if (rollT > 0.05f)
                    {
                        rollT = 0;
                        if (T > 2.3f) { numA.text = "??.?%"; numB.text = "??.?%"; numA.rectTransform.anchoredPosition += new Vector2(UnityEngine.Random.Range(-2f, 2f), 0); }
                        else { numA.text = $"{10 + UnityEngine.Random.value * 60:0.0}%"; numB.text = $"{10 + UnityEngine.Random.value * 60:0.0}%"; }
                    }
                    return true;
                }
                if (!reveal)
                {
                    reveal = true; G.audio?.play("judge_reveal");
                    fa = ra; fb = rb;
                    clash.rectTransform.anchoredPosition = new Vector2(share * trackW, 0);
                }
                float rk = Mathf.Clamp01((T - 3.45f) / 0.55f), e = easeOutBack(rk, 2.2f);
                setBars(Mathf.LerpUnclamped(fa, share, e), Mathf.LerpUnclamped(fb, 1 - share, e));
                clash.color = alpha(Color.white, Mathf.Clamp01(rk * 3) * (1 - Mathf.Clamp01((T - 4.4f) / 0.4f)));
                clash.rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(0.3f, 1, easeOutBack(rk, 2.4f));
                float nk = easeOutCubic(Mathf.Clamp01((T - 3.45f) / 0.45f));
                numA.text = $"{pa * nk:0.0}%"; numB.text = $"{pb * nk:0.0}%";
                if (!punched && T > 3.75f) { punched = true; title.enabled = false; win.gameObject.SetActive(true); pop(win, 0.3f, 0.6f, 2.9f); }
                if (!finished && T > 5.1f)
                {
                    finished = true;
                    done?.Invoke(winner);
                    var r2 = rt;
                    tween(0.65f, q => setAlpha(r2, 1 - q), () => { if (r2) Destroy(r2.gameObject); });
                    return false;
                }
                return true;
            });
        }
        public void clearOver() { foreach (Transform c in over) Destroy(c.gameObject); spl = null; }

        // ---------------------------------------------------------------------------------------------- prompts
        string L_prompt; float hintT, specialHintT; bool hintShot;
        void updPrompt(Match m, Actor a, float dt)
        {
            hintT += dt;
            string prompt = null;
            bool touch = G.input != null && G.input.touch.active;
            if (a != null && m.state == "playing" && a.alive)
            {
                float inkF = a.ink / PLAYER.inkMax;
                if (lowInkFlash > 0) lowInkFlash -= dt;
                if (m.controller != null && m.controller.mapHeld) prompt = null;
                else if (a.superJumpState != null) prompt = null;
                else if (lowInkFlash > 0) prompt = touch ? "Low ink! Hold SQUID in your ink to refill" : "Low ink! Hold [SHIFT] in your ink to refill";
                else if (a.specialReady() && (specialHintT += dt) > 2) prompt = touch ? "Special ready! Tap SP" : "Special ready! Press [F]";
                else if (inkF < 0.25f && a.form != "squid") prompt = touch ? "Hold SQUID to swim in your ink and refill" : "Hold [SHIFT] to swim in your ink and refill";
                else if (m.duration - m.time < 8 && !hintShot) prompt = m.mode == "zones" ? "Ink the zone and hold it to count down!" : "Paint the ground — most turf wins!";
                if (!a.specialReady()) specialHintT = 0;
                if (a.intent.fire) hintShot = true;
            }
            if (m.practice && m.state == "playing" && a != null && a.alive && hintT < 7) prompt = touch ? "Practice · II for the practice menu" : "Practice · ESC for the practice menu";
            if (a != null && a.specialActive != null && m.state == "playing" && a.alive) prompt = specialPrompt(a, touch) ?? prompt;
            else if (a != null && m.state == "playing" && a.alive)
                foreach (var o in m.actors)
                    if (o != a && o.team == a.team && o.specialActive != null && o.specialActive.id == "booyah" && o.specialActive.data is Booyah.State bs && !bs.thrown) { prompt = touch ? "A teammate is charging a Cheer Orb — tap YEAH to cheer it on!" : "A teammate is charging a Cheer Orb — press [C] to cheer it on!"; break; }
            if (bossOn) prompt = bossPrompt(prompt);
            if (prompt == L_prompt) { if (jnoteT > 0 && (jnoteT -= dt) <= 0) jnoteRt.gameObject.SetActive(false); updFeed(dt); updCards(dt); return; }
            L_prompt = prompt;
            if (prompt == null) promptRt.gameObject.SetActive(false);
            else
            {
                promptTxt.text = keycaps(prompt);
                promptTxt.fontSize = Mathf.RoundToInt(1.25f * u);
                promptRt.gameObject.SetActive(true);
                layoutPrompt();
                var pr = promptRt;
                tween(0.38f, q => { if (!pr) return; float e = easeOutBack(q, 1.56f); pr.localScale = Vector3.one * Mathf.LerpUnclamped(0.85f, 1, e); setAlpha(pr, q); });
            }
            updFeed(dt); updCards(dt);
        }
        // the special's own prompt (specials.js prompt), keyboard or touch wording
        static string specialPrompt(Actor a, bool touch)
        {
            var s = a.specialActive;
            if (s == null) return null;
            string FIRE = touch ? "FIRE" : "[LMB]", SUB = touch ? "SUB" : "[RMB] / [E]", JUMP = touch ? "JUMP" : "[SPACE]", SQUID = touch ? "SQUID" : "[SHIFT]";
            switch (s.kind)
            {
                case "barrage": return $"{s.def.name}! Throw {s.bomb?.name ?? "bomb"}s with {SUB} — no ink needed";
                case "strike": return s.data is Strike.State st && st.aiming ? (touch ? "Drag to pick a spot · tap FIRE to launch" : "Move the mouse to pick a spot · click to launch") : null;
                case "zooka": return $"Fire twisters with {FIRE}";
                case "wail": return touch ? "Aim the speaker · tap FIRE to set it down and blast" : "Aim the speaker · click to set it down and blast";
                case "kraken": return $"Kraken! {FIRE} to jump-attack";
                case "blower": return s.data is Blower.State b ? $"Hold {FIRE} to blow a bubble ({s.def.max - b.count} left) · shoot bubbles to blast them" : null;
                case "jetpack": return $"Ink Jet! Fire with {FIRE}";
                case "stamp": return $"{FIRE} to stamp · {JUMP} + {FIRE} to slam · {SUB} to throw";
                case "booyah": return s.data is Booyah.State o && o.charge >= 1 ? $"Charged! {FIRE} to throw" : (touch ? "Charging… teammates tap YEAH to cheer!" : "Charging… teammates press [C] to cheer!");
                case "zipcaster": return s.hang > 0 ? $"Clinging — {JUMP} to jump off" : $"{SUB} to zip to a wall";
                case "crab": return s.data is Crab.State c && c.roll ? $"Rolling (release {SQUID} to stop)" : $"{FIRE} gatling · {SUB} cannon · hold {SQUID} to roll";
            }
            return null;
        }
        // [KEY] → a key cap (bold on a light chip colour)
        static string keycaps(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]+)\]", "<b><color=#ffd54a>$1</color></b>");
    }
}
