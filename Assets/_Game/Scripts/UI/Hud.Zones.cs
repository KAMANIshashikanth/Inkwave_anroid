// hud.js Zone Control parts (frame.zones + the zones:* events): a count badge per team either side of the timer (the
// count, a "+N" penalty pill, a bar that fills as the count closes on 0 with the hatched penalty block ahead of it, the
// zone icon while holding), the objective chip hanging under the timer (each live zone coloured by holder with its ink
// shares, CENTRE / YOUR SIDE / ENEMY SIDE, the "ZONE SHIFT IN n" hint for the last 5 s, the OVERTIME badge with the
// grace bar), the zone call-outs (four control cues, penalties, shifts, overtime, the final-30 lock), the minimap's zone
// outlines, and the final-count judge reveal (_judgeZones).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        static readonly Color ZONE_NEUTRAL = hex("#dcd7e6");
        class ZCounter { public RectTransform rt; public Image plate, edge, fill, pen, hold; public Text num, pb; public RectTransform pbRt; public int cnt = -1, penN = -1; public bool held; }
        readonly ZCounter[] zc = new ZCounter[2];
        RectTransform zoRt, zoIcons; Text zoLabel, zoShift, zoOt; Image zoOtBar, zoBg; UiShape zoShares;
        RectTransform zcalls;
        bool L_zOn;
        ZoneObjective zObj;

        void buildZoneCounters()
        {
            for (int t = 0; t < 2; t++)
            {
                var c = new ZCounter { rt = UiKit.node(t == 0 ? "zcA" : "zcB", el) };
                c.edge = UiKit.roundImage(c.rt, "edge", K, 30); c.edge.rectTransform.fill(-5, -5, -5, -5);
                var rim = UiKit.roundImage(c.rt, "rim", Color.white, 28); rim.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
                c.plate = UiKit.roundImage(c.rt, "plate", Color.white, 26); c.plate.rectTransform.fill();
                c.num = txt(c.rt, "100", 30, Color.white, TextAnchor.UpperCenter, true, 2.5f);
                var bar = UiKit.roundImage(c.rt, "bar", K, 5);
                bar.gameObject.AddComponent<Mask>().showMaskGraphic = true;
                c.fill = UiKit.image(bar.transform, "fill", Color.white);
                c.pen = UiKit.image(bar.transform, "pen", hex("#ff4d6a"));
                c.pbRt = UiKit.node("pb", c.rt);
                var pbg = UiKit.roundImage(c.pbRt, "bg", K, 10); pbg.rectTransform.fill();
                c.pb = txt(c.pbRt, "+0", 12, hex("#ff8d9c")); c.pb.rectTransform.fill();
                c.hold = img(c.rt, "hold", icon("hud_zone_ink"), Color.white);
                var hb = img(c.hold.transform, "base", icon("hud_zone"), Color.white); hb.rectTransform.fill(); hb.transform.SetAsFirstSibling();
                c.rt.gameObject.SetActive(false);
                zc[t] = c;
            }
            zoRt = UiKit.node("zo", el);
            zoBg = UiKit.roundImage(zoRt, "chip", K, 16);
            zoIcons = UiKit.node("icons", zoBg.transform);
            zoShares = UiShape.make(zoBg.transform, "shares");
            zoLabel = txt(zoBg.transform, "CENTRE", 15, Color.white, TextAnchor.MiddleLeft, true, 0);
            zoShift = txt(zoRt, "", 13, Color.white, TextAnchor.MiddleCenter, false, 1.2f);
            zoOt = txt(zoRt, "OVERTIME", 16, hex("#ffd54a"), TextAnchor.MiddleCenter, true, 2);
            var otb = UiKit.roundImage(zoRt, "otbar", K, 4); otb.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -60), new Vector2(110, 7));
            zoOtBar = UiKit.roundImage(otb.transform, "f", Color.white, 4); zoOtBar.rectTransform.fill();
            zoRt.gameObject.SetActive(false);
            zcalls = UiKit.node("zcalls", el);
        }

        void layoutZoneCounters(float tw, float th, float yTop)
        {
            float w = 8.4f * u, g2 = 1.3f * u;
            for (int t = 0; t < 2; t++)
            {
                var c = zc[t];
                float x = (t == 0 ? -1 : 1) * (tw / 2 + g2 + w / 2);
                c.rt.place(0.5f, 1, 0.5f, 0.5f, new Vector2(x, -yTop - th / 2), new Vector2(w, th));
                c.num.fontSize = Mathf.RoundToInt(2.75f * u); c.num.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -0.11f * th), new Vector2(w, 3 * u));
                var bar = (RectTransform)c.fill.transform.parent;
                bar.place(0.5f, 0, 0.5f, 0, new Vector2(0, 0.15f * th), new Vector2(w * 0.7f, 0.62f * u));
                c.pbRt.place(0, 1, 0.5f, 0.5f, new Vector2(-0.4f * u, 0.4f * u), new Vector2(3 * u, 1.6f * u));
                c.hold.rectTransform.place(0.5f, 0, 0.5f, 0.5f, new Vector2(0, -0.45f * u), new Vector2(2.2f * u, 2.2f * u));
            }
            zoRt.place(0.5f, 1, 0.5f, 1, new Vector2(0, -yTop - th - 0.55f * u), new Vector2(300, 80));
            zcalls.place(0.5f, 0.67f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            // zones: the squads move out past the counters (the top bar is one centred row in hud.css)
            if (L_zOn) foreach (var sq in squads) sq.root.anchoredPosition += new Vector2((sq.side == 0 ? -1 : 1) * (w + g2), 0);
        }

        void bindZones()
        {
            bindMapFx();
            unsubs.Add(on("zones:control", e => zControl(e.owner, e.prev, e.id)));
            unsubs.Add(on("zones:penalty", e => zPenalty(e.team, e.amount)));
            unsubs.Add(on("zones:active", e => zActive(e.id, e.final, e.moved)));
            unsubs.Add(on("zones:overtime", e => { if (!zLive()) return; zBanner("OVERTIME!"); G.audio?.play("zone_overtime"); }));
            unsubs.Add(on("zones:end", e => { if (e.reason == "knockout" && zLive()) zonesKO = fxTime; }));
            unsubs.Add(on("zones:zone", e => { if (!zLive() || M?.zones == null) return; if (M.zones.active.zones.Length > 1) G.audio?.play("ui_toggle", new AudioOpts { volume = 0.35f, pitch = e.owner == zMe() ? 1.25f : e.owner < 0 ? 1 : 0.8f }); }));
        }
        void startZonesHud(Match m)
        {
            zonesKO = -1; zObj = null;
            foreach (Transform c in zcalls) Destroy(c.gameObject);
            foreach (var c in zc) { c.cnt = -1; c.penN = -1; c.held = false; }
        }
        float zonesKO = -1;

        int zMe() => local != null && (local.team == 0 || local.team == 1) ? local.team : 0;
        bool zLive() => live() && M?.zones != null;
        Color zHex(int t) => t == 0 || t == 1 ? G.teamColors[t] : Color.white;
        string zLabel(string id, int me) => id == "center" ? "CENTRE" : (id == "sideA" ? 0 : 1) == me ? "YOUR SIDE" : "ENEMY SIDE";

        // per frame (called from updMap)
        void updZones(Match m)
        {
            var Z = m.zones;
            bool on = Z != null;
            if (on != L_zOn)
            {
                L_zOn = on;
                foreach (var c in zc) c.rt.gameObject.SetActive(on);
                zoRt.gameObject.SetActive(on);
                layoutTop();
            }
            if (!on) return;
            int me = zMe();
            zObj = Z.active;
            for (int t = 0; t < 2; t++)
            {
                var c = zc[t];
                int team = t == 0 ? me : 1 - me;   // (left = your team)
                int cnt = Mathf.Max(0, Mathf.CeilToInt(Z.count[team] - 1e-6f)), pen = Mathf.Max(0, Mathf.CeilToInt(Z.penalty[team] - 1e-6f));
                bool held = Z.owner == team;
                Color col = G.teamColors[team];
                c.plate.color = col; c.fill.color = Color.Lerp(Color.white, light(col), 0.4f);
                if (cnt != c.cnt || pen != c.penN || held != c.held)
                {
                    bool fewer = c.cnt >= 0 && cnt + pen < c.cnt + Mathf.Max(0, c.penN);
                    if (c.penN >= 0 && pen > c.penN) pop(c.rt, 1.15f, 0.4f);
                    else if (fewer)
                    {
                        pop(c.num.rectTransform, 1.14f, 0.26f);
                        if (cnt + pen <= 10 && cnt + pen > 0) G.audio?.play("zone_tick", new AudioOpts { volume = team == me ? 0.55f : 0.4f, pitch = team == me ? 1.12f : 0.9f });
                    }
                    if (held && !c.held && c.cnt >= 0) pop(c.rt, 1.2f, 0.45f);
                    c.cnt = cnt; c.penN = pen; c.held = held;
                    c.num.text = cnt.ToString();
                    c.pb.text = $"+{pen}"; c.pbRt.gameObject.SetActive(pen > 0);
                    float p = Mathf.Clamp01((100 - cnt) / 100f), q = Mathf.Clamp01(pen / 100f);
                    var bw = ((RectTransform)c.fill.transform.parent).rect.width;
                    c.fill.rectTransform.place(0, 0.5f, 0, 0.5f, Vector2.zero, new Vector2(bw * p, 100));
                    c.pen.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(bw * p, 0), new Vector2(bw * Mathf.Min(q, 1 - p), 100));
                    c.hold.enabled = held; c.hold.transform.GetChild(0).GetComponent<Image>().enabled = held; c.hold.color = col;
                    c.edge.color = cnt + pen <= 10 ? Color.Lerp(K, hex("#ff3250"), 0.6f) : K;
                }
            }
            // objective chip: each live zone (icon in its holder's colour + the two ink shares), the label
            var zs = Z.active.zones;
            while (zoIcons.childCount < zs.Length) { var ic = img(zoIcons, "z", icon("hud_zone_ink"), Color.white); var b = img(ic.transform, "base", icon("hud_zone"), Color.white); b.rectTransform.fill(); b.transform.SetAsFirstSibling(); }
            for (int i = 0; i < zoIcons.childCount; i++) zoIcons.GetChild(i).gameObject.SetActive(i < zs.Length);
            zoLabel.text = zLabel(Z.active.id, me);
            float lw = zoLabel.preferredWidth, iw = zs.Length * 34;
            float cw = 10 + iw + 6 + lw + 12;
            zoBg.rectTransform.place(0.5f, 1, 0.5f, 1, Vector2.zero, new Vector2(cw, 34));
            zoBg.color = Z.owner >= 0 ? Color.Lerp(K, zHex(Z.owner), 0.35f) : K;
            zoIcons.place(0, 0.5f, 0, 0.5f, new Vector2(8, 0), new Vector2(iw, 30));
            zoShares.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(8, -12), new Vector2(iw, 6));
            zoShares.begin();
            for (int i = 0; i < zs.Length; i++)
            {
                var ic = (RectTransform)zoIcons.GetChild(i);
                ic.place(0, 0.5f, 0, 0.5f, new Vector2(i * 34, 3), new Vector2(26, 26));
                ic.GetComponent<Image>().color = zs[i].owner == 0 || zs[i].owner == 1 ? zHex(zs[i].owner) : ZONE_NEUTRAL;
                // share bars: ours from the left, theirs from the right, the 80 % tick
                float x0 = i * 34, w = 28;
                zoShares.rect(x0, 0, w, 4, new Color(1, 1, 1, 0.15f));
                zoShares.rect(x0, 0, w * Mathf.Clamp01(zs[i].share[me]), 4, G.teamColors[me]);
                float sb = Mathf.Clamp01(zs[i].share[1 - me]);
                zoShares.rect(x0 + w * (1 - sb), 0, w * sb, 4, G.teamColors[1 - me]);
                zoShares.rect(x0 + w * ZONES.control - 0.5f, -1, 1, 6, Color.white);
            }
            zoShares.end();
            zoLabel.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(10 + iw + 6, 0), new Vector2(lw + 4, 30));
            // rotation hint (last 5 s) / overtime badge + its grace bar
            bool sh = !Z.overtime && Z.winner == null && !Z.final && Z.nextSwap > 0 && Z.nextSwap <= 5;
            zoShift.gameObject.SetActive(sh);
            if (sh) { zoShift.text = $"ZONE SHIFT IN <b>{Mathf.CeilToInt(Z.nextSwap)}</b>"; zoShift.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -40), new Vector2(260, 18)); }
            zoOt.gameObject.SetActive(Z.overtime); zoOtBar.transform.parent.gameObject.SetActive(Z.overtime);
            if (Z.overtime)
            {
                zoOt.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -38), new Vector2(200, 20));
                int lose = Z.count[0] == Z.count[1] ? -1 : Z.count[0] > Z.count[1] ? 0 : 1;
                bool off = lose >= 0 && Z.owner != lose;
                float g = off ? Mathf.Clamp01(1 - Z.neutralT / ZONES.overtimeGrace) : 1;
                zoOtBar.rectTransform.anchorMax = new Vector2(g, 1);
                zoOtBar.color = lose >= 0 ? zHex(lose) : Color.white;
            }
        }

        // ---- call-outs (stacked under the kill call-outs; newest on top, at most two)
        void zCall(string text, int team = -1, string sub = null, bool bad = false, bool small = false)
        {
            if (zcalls.childCount >= 2) Destroy(zcalls.GetChild(zcalls.childCount - 1).gameObject);
            var rt = UiKit.node("zcall", zcalls); rt.SetAsFirstSibling();
            var tx = txt(rt, text, (small ? 2.0f : 2.6f) * u, Color.white, TextAnchor.MiddleCenter, true, 3);
            float w = tx.preferredWidth + 6 * u;
            var rib = UiKit.roundImage(rt, "ribbon", team >= 0 ? zHex(team) : ZONE_NEUTRAL, 6); rib.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(w, (small ? 2.6f : 3.3f) * u)); rib.transform.SetAsFirstSibling();
            rib.rectTransform.localRotation = Quaternion.Euler(0, 0, bad ? -2 : 2);
            var ic = img(rt, "i", icon("hud_zone_ink"), Color.white); ic.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-w / 2 + 1.8f * u, 0), new Vector2(2.2f * u, 2.2f * u));
            tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(1.2f * u, 0), new Vector2(w, 3 * u));
            if (sub != null) { var st = txt(rt, sub, UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, false, 1.2f); st.rectTransform.place(0.5f, 0.5f, 0.5f, 1, new Vector2(0, -2 * u), new Vector2(w * 1.3f, 2 * u)); }
            float y0 = 0; for (int i = 0; i < zcalls.childCount; i++) { var c = (RectTransform)zcalls.GetChild(i); c.anchoredPosition = new Vector2(0, -y0); y0 += 4.4f * u; }
            tween(2.6f, q =>
            {
                if (!rt) return;
                rt.localScale = Vector3.one * (q < 0.1f ? Mathf.LerpUnclamped(0.4f, 1, easeOutBack(q / 0.1f, 2.4f)) : 1);
                setAlpha(rt, q < 0.08f ? q / 0.08f : q < 0.82f ? 1 : 1 - (q - 0.82f) / 0.18f);
            }, () => { if (rt) Destroy(rt.gameObject); });
        }
        void zBanner(string text) => banner("timesup", text);

        void zControl(int owner, int prev, string objective)
        {
            if (!zLive()) return;
            if (zObj != null && objective != null && objective != zObj.id) return;   // a rotation resets control: ZONE SHIFTED says it
            int me = zMe(), them = 1 - me;
            if (owner == me) { zCall("WE'VE GOT CONTROL!", me); G.audio?.play("zone_ours"); }
            else if (owner == them) { zCall("THEY'VE GOT CONTROL!", them, null, true); G.audio?.play("zone_theirs"); }
            else if (prev == me) { zCall("WE LOST CONTROL!", them, null, true); G.audio?.play("zone_lost"); }
            else if (prev == them) { zCall("THEY LOST CONTROL!", me, null, false, true); G.audio?.play("zone_broken"); }
        }
        void zPenalty(int team, float penalty)
        {
            if (!zLive() || !(penalty > 0) || (team != 0 && team != 1)) return;
            int me = zMe();
            zCall($"PENALTY +{Mathf.RoundToInt(penalty)}", team, team == me ? "WE COUNT IT OFF FIRST" : "THEY COUNT IT OFF FIRST", false, true);
            G.audio?.play("zone_penalty", new AudioOpts { volume = team == me ? 0.9f : 0.65f, pitch = team == me ? 0.94f : 1.06f });
        }
        void zActive(string objective, bool final, bool moved)
        {
            if (!zLive()) return;
            if (final) { banner("one_minute", "FINAL 30 — CENTRE ONLY"); G.audio?.play("zone_final"); }
            if (!moved) return;
            zCall($"ZONE SHIFTED → {zLabel(objective, zMe())}");
            if (!final) G.audio?.play("zone_shift");
            pop(zoRt, 1.2f, 0.4f);
        }

        // the minimap's zone outlines: the live objective filled in its holder's ink (white while neutral), the others faint
        void drawMapZones(UiShape L, float bw, float bh, float t)
        {
            var Z = M?.zones;
            if (Z == null) return;
            float s = minimap.s * bw / minimap.w;
            float pulse = 0.5f + 0.5f * Mathf.Sin(t * 4);
            foreach (var z in Z.zones)
            {
                bool act = System.Array.IndexOf(Z.active.zones, z) >= 0;
                bool held = z.owner == 0 || z.owner == 1;
                Color col = act && held ? zHex(z.owner) : Color.white;
                foreach (var poly in z.def.polys)
                {
                    var pts = new List<Vector2>(poly.Length + 1);
                    foreach (var q in poly) pts.Add(mp(q.x, q.y, bw, bh));
                    if (act)
                    {
                        // a fan fill (the outlines are convex enough at map scale) + the outline
                        L.poly(pts, alpha(col, (held ? 0.36f : 0.3f) + 0.1f * pulse));
                        pts.Add(pts[0]);
                        L.polyline(pts, 1.15f * s, K, false); L.polyline(pts, 0.6f * s, col, false);
                    }
                    else { pts.Add(pts[0]); L.polyline(pts, 0.45f * s, alpha(Color.white, 0.6f), false); }
                }
            }
        }

        // Zone Control result reveal: both counts roll down from 100 to where they finished, then the winner (a KNOCKOUT!
        // stamp when a team counted all the way down). done(winner) after ≈ 3.8 s.
        public void judgeZones(int[] counts, float[] penalty, int winner, string reason, bool overtimeOn, System.Action<int> done = null)
        {
            var rt = UiKit.node("judgeZ", over); rt.fill();
            var bg = UiKit.image(rt, "bg", new Color(14 / 255f, 10 / 255f, 26 / 255f, 0.94f)); bg.rectTransform.fill();
            var title = txt(rt, "FINAL COUNT", 4.6f * u, Color.white, TextAnchor.MiddleCenter, true, 4); title.rectTransform.place(0.5f, 0.8f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 6 * u));
            bool ko = reason == "knockout";
            string sub = ko ? "" : reason == "comeback" ? "OVERTIME COMEBACK!" : reason == "retake" ? "RETAKEN IN OVERTIME" : reason == "neutralised" ? "HELD ON THROUGH OVERTIME" : reason == "overtime-cap" ? "OVERTIME LIMIT" : overtimeOn ? "OVERTIME" : "";
            if (sub != "") { var st = txt(rt, sub, 1.6f * u, hex("#ffd54a"), TextAnchor.MiddleCenter, true, 2); st.rectTransform.place(0.5f, 0.72f, 0.5f, 0.5f, Vector2.zero, new Vector2(60 * u, 3 * u)); }
            int[] cnt = { Mathf.Max(0, counts[0]), Mathf.Max(0, counts[1]) };
            int[] pen = { Mathf.Max(0, Mathf.CeilToInt(penalty[0] - 1e-6f)), Mathf.Max(0, Mathf.CeilToInt(penalty[1] - 1e-6f)) };
            int win = winner == 0 || winner == 1 ? winner : cnt[0] == cnt[1] ? -1 : cnt[0] < cnt[1] ? 0 : 1;
            var nums = new Text[2]; var fills = new Image[2];
            for (int t = 0; t < 2; t++)
            {
                var side = UiKit.node("team", rt); side.place(0.5f, 0.48f, 0.5f, 0.5f, new Vector2((t == 0 ? -1 : 1) * 16 * u, 0), new Vector2(24 * u, 16 * u));
                var nm = UiKit.roundImage(side, "name", G.teamColors[t], 8); var nt = txt(nm.transform, teamName(t).ToUpperInvariant(), UiTheme.FS_L, UiTheme.ink(G.teamColors[t])); nt.rectTransform.fill();
                nm.rectTransform.place(0.5f, 1, 0.5f, 1, Vector2.zero, new Vector2(nt.preferredWidth + 1.4f * u, 2.6f * u));
                nums[t] = txt(side, "100", 7 * u, Color.white, TextAnchor.MiddleCenter, true, 4); nums[t].rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 0.5f * u), new Vector2(20 * u, 8 * u));
                if (pen[t] > 0) { var pb = txt(side, $"+{pen[t]}", 2 * u, hex("#ff8d9c"), TextAnchor.MiddleLeft, true, 2); pb.rectTransform.place(0.5f, 0.5f, 0, 0.5f, new Vector2(6 * u, 2 * u), new Vector2(8 * u, 3 * u)); }
                var bar = UiKit.roundImage(side, "bar", new Color(1, 1, 1, 0.12f), 8); bar.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 2.6f * u), new Vector2(20 * u, 1.4f * u));
                bar.gameObject.AddComponent<Mask>().showMaskGraphic = true;
                fills[t] = UiKit.image(bar.transform, "f", G.teamColors[t]); fills[t].rectTransform.place(0, 0.5f, 0, 0.5f, Vector2.zero, new Vector2(0, 100));
                var cap = txt(side, pen[t] > 0 ? $"COUNT LEFT · +{pen[t]} PENALTY" : "COUNT LEFT", UiTheme.FS_XS, MUTE, TextAnchor.MiddleCenter, false, 0); cap.rectTransform.place(0.5f, 0, 0.5f, 1, new Vector2(0, 2.2f * u), new Vector2(24 * u, 1.6f * u));
            }
            var vs = UiKit.node("vs", rt); vs.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(5 * u, 5 * u));
            UiIcons.twoTone(vs, "hud", "zone", Color.white).rt.fill();
            var winRt = UiKit.node("win", rt); winRt.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -16 * u), new Vector2(40 * u, 10 * u));
            var wsp = img(winRt, "splat", icon(ko ? "splat_ko" : "splat_win"), win == 1 ? G.teamColors[1] : G.teamColors[0]); wsp.rectTransform.fill(-4 * u, -6 * u, -4 * u, -6 * u);
            var wtx = txt(winRt, ko ? "KNOCKOUT!" : win < 0 ? "IT'S A TIE!" : $"{teamName(win).ToUpperInvariant()} WINS!", 5 * u, Color.white, TextAnchor.MiddleCenter, true, 4); wtx.rectTransform.fill();
            winRt.gameObject.SetActive(false);
            float t0 = fxTime, tickT = 0; bool revealed = false, finished = false; int[] shown = { 100, 100 };
            addFx("judgez", (dt, _) =>
            {
                if (!rt) return false;
                float T = fxTime - t0, k = easeOutCubic(Mathf.Clamp01((T - 0.75f) / 1.2f));
                for (int t = 0; t < 2; t++)
                {
                    int c = Mathf.RoundToInt(Mathf.Lerp(100, cnt[t], k));
                    if (c != shown[t]) { shown[t] = c; nums[t].text = c.ToString(); }
                    float p = Mathf.Clamp01((100 - Mathf.Lerp(100, cnt[t], k)) / 100);
                    fills[t].rectTransform.sizeDelta = new Vector2(20 * u * p, 100);
                }
                if (k > 0 && k < 0.995f && (tickT -= dt) <= 0) { tickT = 0.07f; G.audio?.play("xp_tick", new AudioOpts { volume = 0.3f, pitch = 0.8f + k * 0.5f }); }
                if (!revealed && T > 2.05f) { revealed = true; G.audio?.play("judge_reveal"); title.enabled = false; winRt.gameObject.SetActive(true); pop(winRt, 0.3f, 0.6f, 2.9f); }
                if (!finished && T > 3.8f)
                {
                    finished = true; done?.Invoke(win);
                    var r2 = rt; tween(0.65f, q => setAlpha(r2, 1 - q), () => { if (r2) Destroy(r2.gameObject); });
                    return false;
                }
                return true;
            });
        }
    }
}
