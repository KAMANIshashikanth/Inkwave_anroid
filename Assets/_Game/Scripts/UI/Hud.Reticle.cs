// hud.js crosshair cluster: the per-weapon reticles (_buildReticle / _updCrosshair: shooter ticks on the live cone,
// blaster dashes, roller brackets, charger charge ring + closing lines, the dualies twin rings + lock diamond (twins),
// the slosher arch (bucket), the splatling spin-up meter (spinner), the bow's two draw rings + fan pips, the mitts' glove
// brackets + leap meter, the brolly's canopy dome + launch arc, the cutlass crescents + cut meter), hit ticks (combo
// warming, heavy hits), the kill X + ring + splat, the spawn shield, the sloshing ink tank (HudLiquid mode 0), the bomb
// aim chip, "Can't use" and the turf "+Np" pops. Geometry in the JS's CSS px (= canvas units at the 720 reference).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        static readonly Dictionary<string, string> RETICLE_OF = new Dictionary<string, string> { ["bucket"] = "slosher", ["spinner"] = "splatling", ["twins"] = "dualies", ["brush"] = "roller" };
        RectTransform xh, retRt, tankRt, lowRt, subChip, denyRt, tpops;
        UiShape ret, hitFx, shield, shk;
        Image tank, subChipBar; Material tankMat; Text subChipTxt, lowTxt;
        UiIcons.TwoTone subChipIcon, denyIcon;
        Image killSplat;
        string L_weapon, L_kind; long L_retKey = long.MinValue;
        float bloom, kick, L_spread, L_charge;
        bool L_tgt, L_far, L_full, L_aim, L_inv;
        float retFlashT = 9, retScaleK = 9, retKillT = 9, shieldA;
        int retFlash;   // 0 none · 1 hit · 2 kill · 3 charge flash

        void buildCrosshair()
        {
            xh = UiKit.node("xh", el);
            shield = UiShape.make(xh, "shield", true);
            retRt = UiKit.node("ret", xh);
            ret = UiShape.make(retRt, "shape", true); ret.rectTransform.fill();
            hitFx = UiShape.make(xh, "hits", true);
            shk = UiShape.make(xh, "shakerPips", true);
            killSplat = img(xh, "killSplat", icon("glyph_splat"), alpha(ca, 0));
            // ink tank
            tankRt = UiKit.node("tank", xh);
            tank = UiKit.image(tankRt, "cv", Color.white); tank.rectTransform.fill();
            tankMat = new Material(Shader.Find("Inkwave/UI/HudLiquid")) { name = "hud-tank" };
            tankMat.SetFloat("_Mode", 0); tankMat.SetVector("_Size", new Vector4(18, 76, 0, 0));
            tank.material = tankMat;
            lowRt = UiKit.node("low", tankRt);
            var lk = UiKit.roundImage(lowRt, "edge", K, 10); lk.rectTransform.fill(-2, -2, -2, -2);
            var lb = UiKit.roundImage(lowRt, "bg", hex("#ff3d5e"), 9); lb.rectTransform.fill();
            lowTxt = txt(lowRt, "LOW INK", 11, Color.white); lowTxt.rectTransform.fill();
            lowRt.gameObject.SetActive(false);
            // bomb aim chip + "Can't use" (left of / under the crosshair)
            subChip = UiKit.node("subaim", xh);
            var sb = UiKit.roundImage(subChip, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.82f), 14); sb.rectTransform.fill();
            var si = UiKit.node("i", subChip); si.place(0, 0.5f, 0, 0.5f, new Vector2(4, 0), new Vector2(22, 22));
            subChipIcon = UiIcons.sub(si, "bomb", ca); subChipIcon.rt.fill();
            var bar = UiKit.roundImage(subChip, "bar", new Color(1, 1, 1, 0.15f), 4); bar.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(32, 0), new Vector2(46, 7));
            subChipBar = UiKit.roundImage(bar.transform, "f", ca, 4); subChipBar.rectTransform.fill();
            subChipTxt = txt(subChip, "70%", 11, Color.white, TextAnchor.MiddleLeft); subChipTxt.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(84, 0), new Vector2(40, 20));
            subChip.gameObject.SetActive(false);
            denyRt = UiKit.node("deny", xh);
            var db = UiKit.roundImage(denyRt, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.9f), 15); db.rectTransform.fill();
            var dr = UiKit.roundImage(denyRt, "edge", hex("#ff3d5e"), 15, false, true); dr.rectTransform.fill(-2, -2, -2, -2);
            var di = UiKit.node("i", denyRt); di.place(0, 0.5f, 0, 0.5f, new Vector2(6, 0), new Vector2(20, 20));
            denyIcon = UiIcons.sub(di, "bomb", ca); denyIcon.rt.fill();
            var no = img(denyRt, "no", UiIcons.glyph("close"), hex("#ff3d5e")); no.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(3, 0), new Vector2(26, 26));
            var dt = txt(denyRt, "CAN’T USE", 12, hex("#ff8d9c"), TextAnchor.MiddleLeft); dt.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(36, 0), new Vector2(90, 20));
            denyRt.gameObject.SetActive(false);
            tpops = UiKit.node("tpops", xh);
        }

        void layoutCrosshair()
        {
            xh.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            retRt.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(160, 160));
            hitFx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(160, 160));
            shield.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(100, 100));
            killSplat.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 68), new Vector2(48, 48));
            shk.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(12, -58.5f), new Vector2(60, 12));
            placeTank();
            lowRt.place(0.5f, 0, 0.5f, 1, new Vector2(0, -7), new Vector2(58, 17));
            subChip.place(0.5f, 0.5f, 1, 1, new Vector2(-22, -44), new Vector2(128, 28));
            denyRt.place(0.5f, 0.5f, 1, 1, new Vector2(-22, -44), new Vector2(128, 30));
            tpops.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(30, -30), Vector2.zero);
        }
        void placeTank()
        {
            float left = L_kind == "roller" ? 82 : L_kind == "charger" ? 66 : 50;
            tankRt.place(0.5f, 0.5f, 0, 0.5f, new Vector2(left + (tankIdle ? -6 : 0), 0), new Vector2(18, 76));
        }

        // ---------------------------------------------------------------------------------------------- per frame
        void updCrosshair(Actor a, Match m, float dt)
        {
            var w = a.weapon;
            string wid = a.weaponId ?? "shooter";
            if (wid != L_weapon)
            {
                L_weapon = wid;
                string kind = w?.kind ?? "shooter";
                L_kind = RETICLE_OF.TryGetValue(kind, out var rk) ? rk : kind;
                L_retKey = long.MinValue; placeTank();
            }
            bool showX = a.alive && m.state == "playing" && (G.rig?.mapK ?? 0) < 0.3f;
            if (xh.gameObject.activeSelf != showX) xh.gameObject.SetActive(showX);
            if (!showX) return;
            bloom = Mathf.Max(0, bloom - dt * 5);
            kick = Mathf.Max(0, kick - dt * 16);
            var c = m.controller;
            // crosshair spread = the weapon's live cone in screen px (main.js _updateHud)
            float vHalf = (G.rig?.camera?.fov ?? 70) * Mathf.PI / 360;
            float coneDeg = a.weaponRunner.spread > 0 ? a.weaponRunner.spread : (w.kind == "shooter" ? 5.5f : w.kind == "blaster" ? 1.2f : 0);
            float spread = w.kind == "roller" ? 28 : w.kind == "brush" ? 22 : Mathf.Min(90, Mathf.Tan(coneDeg * Mathf.Deg2Rad) / Mathf.Tan(vHalf) * (H / 2));
            float kk = L_kind == "blaster" ? 0 : kick * kick * (L_kind == "splatling" ? 4 : 7);
            float sp = Mathf.Clamp(spread + bloom * (L_kind == "blaster" ? 5 : 2.5f) + kk, 0, 90);
            bool tgt = c != null && (c.onTarget != null || c.onBoss);
            bool far = c != null && !c.inRange && !tgt;
            float charge = Mathf.Clamp01(a.weaponRunner.charge);
            var wr = a.weaponRunner;
            // kind-specific live state (each folded into the redraw key)
            int ex = 0;   // kind-specific state flags (see drawKind)
            float ch = charge;
            if (L_kind == "splatling")
            {
                bool spin = w.kind == "spinner", streaming = spin && wr.burstT > 0;
                ch = spin && streaming ? Mathf.Clamp01(wr.burstT / Mathf.Max(0.01f, wr.burstDur > 0 ? wr.burstDur : 1)) : charge;
                if (streaming) ex |= 1;
            }
            else if (L_kind == "dualies") ex = (wr.turret ? 2 : 0) | (wr.dodgeT > 0 ? 4 : 0);
            else if (L_kind == "bow") ex = a.alive && !a.grounded ? 8 : 0;
            else if (L_kind == "mitts" && wr.kit is KitState mk) { ch = mk.charging ? Mathf.Clamp01(mk.charge) : 0; ex = (mk.charging ? 16 : 0) | (mk.cling ? 32 : 0) | (mk.leaping ? 64 : 0); }
            else if (L_kind == "brolly" && wr.kit is BrollyState bk)
            {
                bool up = bk.state == "ready", open = up && bk.open > 0.5f;
                float v = up ? bk.hp / bk.hpMax : bk.regrowK;
                ex = (up ? 128 : 0) | (open ? 256 : 0) | (Mathf.RoundToInt(Mathf.Clamp01(v) * 100) << 9) | (Mathf.RoundToInt(Mathf.Clamp01(open ? bk.launchK : 0) * 100) << 16);
            }
            bool full = (L_kind == "charger" || L_kind == "blade" || L_kind == "splatling" || L_kind == "mitts") && ch >= 0.999f && (ex & 1) == 0;
            if (L_kind == "bow")
            {
                float r1 = Config.WEAPONS.TryGetValue("bow", out var bw) ? bw.ring1 : 0.45f;
                int ring = charge >= 0.999f ? 2 : charge >= r1 ? 1 : 0;
                if (ring > retBowRing) flashRet(3);
                retBowRing = ring;
                full = ring == 2;
            }
            if (full && !L_full) flashRet(3);
            L_full = full;
            if (tgt != L_tgt) { L_tgt = tgt; }
            L_far = far;
            float slosh = L_kind == "slosher" ? kick : 0;
            // (an integer key: this runs every frame, a string would be garbage every frame)
            long key = L_kind.GetHashCode();
            key = key * 1000003L + Mathf.RoundToInt(sp * 4); key = key * 1000003L + Mathf.RoundToInt(ch * 200);
            key = key * 31 + (tgt ? 1 : 0) + (far ? 2 : 0) + (full ? 4 : 0); key = key * 1000003L + ex;
            key = key * 131 + Mathf.RoundToInt(slosh * 20); key = key * 131 + Mathf.RoundToInt(bloom * 20); key = key * 7 + retFlash;
            if (key != L_retKey) { L_retKey = key; drawReticle(sp, ch, tgt, far, full, ex, slosh, a); }
            // reticle scale: bloom pulse, target scale, the hit / kill / charge flashes
            retFlashT += dt;
            float sc = 1 + bloom * 0.14f;
            if (tgt) sc *= 1.14f;
            float rot = 0;
            if (retFlash == 1 && retFlashT < 0.18f) sc *= Mathf.Lerp(1.12f, 1, retFlashT / 0.18f);
            else if (retFlash == 2 && retFlashT < 0.45f) { float e = easeOutBack(retFlashT / 0.45f, 2.4f); sc *= Mathf.LerpUnclamped(1.45f, 1, e); rot = Mathf.LerpUnclamped(45, 0, e); }
            else if (retFlash == 3 && retFlashT < 0.35f) sc *= Mathf.LerpUnclamped(1.35f, 1, easeOutBack(retFlashT / 0.35f, 2.4f));
            else if (retFlash != 0 && retFlashT > 0.5f) { retFlash = 0; L_retKey = long.MinValue; }
            retRt.localScale = Vector3.one * sc;
            retRt.localRotation = Quaternion.Euler(0, 0, -rot);
            updHitFx(dt);
            shakerPips(a);
            // spawn shield
            bool inv = a.alive && a.invuln > 0.05f;
            shieldA = damp(shieldA, inv ? 0.9f : 0, 10, dt);
            if (shieldA > 0.01f)
            {
                shield.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.7f, 1, shieldA / 0.9f);
                shield.begin();
                shield.dashedRing(0, 0, 36, 4.5f, 11.3f, 7.5f, -fxTime * 56.5f, alpha(K, shieldA * 0.8f));
                shield.dashedRing(0, 0, 36, 2.5f, 11.3f, 7.5f, -fxTime * 56.5f, alpha(caL, shieldA));
                shield.end();
            }
            else if (L_inv) shield.clear();
            L_inv = shieldA > 0.01f;
            // bomb aim chip
            bool aim = a.alive && a.weaponRunner.aimingSub;
            float cost = subCostOf(a), ink = Mathf.Clamp01(a.ink / PLAYER.inkMax);
            string sk = subKindOf(a);
            if (aim != L_aim)
            {
                L_aim = aim; subChip.gameObject.SetActive(aim);
                if (aim) { G.audio?.play("ui_toggle", new AudioOpts { volume = 0.35f }); pop(subChip, 0.5f, 0.3f); subChipIcon.set("sub", UiIcons.subKey(sk), ca); }
            }
            if (aim)
            {
                bool ok = ink >= cost - 1e-3f;
                float fr = Mathf.Clamp01(ink / Mathf.Max(0.01f, cost));
                subChipTxt.text = cost == 0 ? "FREE" : $"{Mathf.RoundToInt(cost * 100)}%";
                subChipTxt.color = ok ? Color.white : hex("#ff7a8c");
                subChipBar.rectTransform.anchorMax = new Vector2(cost == 0 ? 1 : fr, 1);
                subChipBar.color = ok ? ca : hex("#ff3d5e");
            }
            // turf pops drift up
            for (int i = tpopList.Count - 1; i >= 0; i--)
            {
                var p = tpopList[i]; p.t += dt;
                float k = p.t / 1f;
                if (k >= 1) { Destroy(p.t0.gameObject); tpopList.RemoveAt(i); continue; }
                float y = k < 0.18f ? Mathf.Lerp(-8, 0, k / 0.18f) : k < 0.3f ? Mathf.Lerp(0, 2, (k - 0.18f) / 0.12f) : Mathf.Lerp(2, 26, (k - 0.3f) / 0.7f);
                float s = k < 0.18f ? Mathf.Lerp(0.5f, 1.15f, k / 0.18f) : k < 0.3f ? Mathf.Lerp(1.15f, 1, (k - 0.18f) / 0.12f) : Mathf.Lerp(1, 0.95f, (k - 0.3f) / 0.7f);
                float o = k < 0.18f ? k / 0.18f : k < 0.75f ? 1 : 1 - (k - 0.75f) / 0.25f;
                p.t0.rectTransform.anchoredPosition = new Vector2(p.x, y);
                p.t0.rectTransform.localScale = Vector3.one * s;
                p.t0.color = alpha(p.t0.color, o);
            }
            // "Can't use"
            if (denyT < 1.2f)
            {
                denyT += dt;
                float k = denyT / 1.2f;
                float sc2 = k < 0.12f ? Mathf.Lerp(0.45f, 1.1f, k / 0.12f) : k < 0.2f ? Mathf.Lerp(1.1f, 1, (k - 0.12f) / 0.08f) : 1;
                float dx = k < 0.2f ? 0 : k < 0.27f ? -5 : k < 0.34f ? 5 : k < 0.41f ? -3 : 0;
                float o = k < 0.12f ? k / 0.12f : k < 0.8f ? 1 : 1 - (k - 0.8f) / 0.2f;
                denyRt.localScale = Vector3.one * sc2;
                denyRt.anchoredPosition = new Vector2(-22 + dx, -44 - (k > 0.8f ? 5 * (k - 0.8f) / 0.2f : 0));
                setAlpha(denyRt, o);
                if (denyT >= 1.2f) denyRt.gameObject.SetActive(false);
            }
        }
        int retBowRing;
        // shaker.js pips: three charge pills by the sub chip while a Shaker Bomb is shaken up (the third pulses at max)
        bool shkOn; int shkLv; float shkMaxT = 9;
        void shakerPips(Actor a)
        {
            var st = Shaker.charging(a);
            if (st == null) { if (shkOn) { shkOn = false; shk.clear(); } return; }
            shkOn = true;
            if (st.level != shkLv) { shkLv = st.level; if (st.level >= 3) shkMaxT = 0; }
            shkMaxT += Time.deltaTime;
            float pulse = shkMaxT < 0.45f ? 1 + 0.7f * (1 - shkMaxT / 0.45f) : 1;
            shk.begin();
            for (int i = 0; i < 3; i++)
            {
                float p = i == 0 ? 1 : Mathf.Clamp01(st.meter * 2 - (i - 1));
                float x0 = -24 + i * 18, w = 14 * pulse;
                shk.line(x0 - w / 2 + 3.5f, 0, x0 + w / 2 - 3.5f, 0, 10, p >= 1 ? Color.white : new Color(1, 1, 1, 0.5f), true);
                shk.line(x0 - w / 2 + 3.5f, 0, x0 + w / 2 - 3.5f, 0, 7, new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.78f), true);
                if (p > 0.02f) shk.line(x0 - w / 2 + 3.5f, 0, x0 - w / 2 + 3.5f + (w - 7) * p, 0, 7, ca, true);
            }
            shk.end();
        }
        void flashRet(int kind) { retFlash = kind; retFlashT = 0; }

        // the reticle, redrawn when its state key changes (two passes: a dark halo for the drop shadow, then the colour)
        void drawReticle(float sp, float ch, bool tgt, bool far, bool full, int ex, float slosh, Actor a)
        {
            Color col = tgt ? cb : Color.white;
            if (full || (L_kind == "splatling" && (ex & 1) != 0) || (L_kind == "dualies" && (ex & 2) != 0) || (L_kind == "mitts" && ((ex & 32) != 0 || full))) col = caL;
            if (retFlash == 1 && retFlashT < 0.18f) col = Color.white;
            if (retFlash == 2 && retFlashT < 0.45f) col = caL;
            float op = far ? 0.42f : (L_kind == "dualies" && (ex & 4) != 0) || (L_kind == "mitts" && (ex & 64) != 0) ? 0.45f : 1;
            Color halo = alpha(tgt ? Color.white : Color.black, (tgt ? 0.9f : 0.6f) * op);
            col.a *= op;
            ret.begin();
            for (int pass = 0; pass < 2; pass++)
            {
                Color c = pass == 0 ? halo : col;
                float hw = pass == 0 ? 2.2f : 0;   // halo widening
                drawKind(c, hw, sp, ch, full, ex, slosh, far, pass == 1);
            }
            ret.end();
        }

        void tick(float ang, float dist, float w, float len, Color c, float hw)
        {
            float s = Mathf.Sin(ang * Mathf.Deg2Rad), co = -Mathf.Cos(ang * Mathf.Deg2Rad);
            ret.line(s * (dist - len / 2), co * (dist - len / 2), s * (dist + len / 2), co * (dist + len / 2), w + hw, c, true);
        }
        void ringR(float r, float w, Color c, float hw, bool far) { if (far) ret.dashedRing(0, 0, r, w + hw, 3, 4, 0, c); else ret.ring(0, 0, r, w + hw, c); }

        void drawKind(Color c, float hw, float sp, float ch, bool full, int ex, float slosh, bool far, bool top)
        {
            Color thin = alpha(c, c.a * 0.75f);
            float dotR = (far ? 2.5f * 0.55f : 2.5f) + hw / 2;
            ret.disc(0, 0, dotR, c, 12);
            switch (L_kind)
            {
                case "charger":
                {
                    float off = ch > 0.001f ? ch * 10 : 0;
                    ret.line(-52 + off, 0, -36 + off, 0, 2.5f + hw, c, true);
                    ret.line(36 - off, 0, 52 - off, 0, 2.5f + hw, c, true);
                    ret.line(0, 34, 0, 46, 2.5f + hw, c, true);
                    ringR(25, 2, alpha(c, c.a * 0.45f), hw, far);
                    if (top) ret.progress(0, 0, 25, 4.5f, ch, full ? Color.white : caL, false);
                    else if (ch > 0) ret.progress(0, 0, 25, 4.5f + hw, ch, c, false);
                    Color nc = full && top ? Color.white : alpha(c, c.a * (full ? 1 : 0.55f));
                    for (int i = 0; i < 4; i++) tick(i * 90, 33.5f, 2.2f, 5, nc, hw);
                    break;
                }
                case "blaster":
                {
                    float s = 1 + sp * 0.012f, r = 23 * s, C = TAU * r;
                    if (!far) ret.dashedRing(0, 0, r, 2.6f + hw, C * 0.19f, C * 0.06f, -C * 0.095f + C * 0.25f, c); else ret.dashedRing(0, 0, r, 2.6f + hw, 3, 4, 0, c);
                    ringR(9 * s, 1.8f, thin, hw, far);
                    break;
                }
                case "roller":
                {
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        var pts = new List<Vector2> { new Vector2(46 * sgn, -15), new Vector2(56 * sgn, -15), new Vector2(60 * sgn, -11), new Vector2(60 * sgn, 11), new Vector2(56 * sgn, 15), new Vector2(46 * sgn, 15) };
                        ret.polyline(pts, 2.6f + hw, c);
                    }
                    ret.quadCurve(new Vector2(-30, 22), new Vector2(0, 30), new Vector2(30, 22), 1.8f + hw, thin);
                    break;
                }
                case "dualies":
                {
                    bool lk = (ex & 2) != 0;
                    float jx = lk ? 4 : 0;
                    ringR(6.2f, 1.8f, thin, hw, far);   // (centre ring drawn at each pistol below)
                    ret.ring(-10.5f + jx, 0, 6.2f, 1.8f + hw, thin); ret.ring(10.5f - jx, 0, 6.2f, 1.8f + hw, thin);
                    if (lk) { var d = new List<Vector2> { new Vector2(0, -19), new Vector2(19, 0), new Vector2(0, 19), new Vector2(-19, 0), new Vector2(0, -19) }; ret.polyline(d, 2.4f + hw, top ? caL : c, false); }
                    for (int i = 0; i < 4; i++) tick(i * 90, 17 + sp, 3, 11, c, hw);
                    break;
                }
                case "slosher":
                {
                    float lift = slosh * 4, sy = 1 + slosh * 0.35f;
                    ret.quadCurve(new Vector2(-24, 6 - lift), new Vector2(0, (-26 - 6) * sy + 6 - lift), new Vector2(24, 6 - lift), 2.6f + hw, c);
                    ret.polyline(new List<Vector2> { new Vector2(-10, 13), new Vector2(-6, 18), new Vector2(6, 18), new Vector2(10, 13) }, 1.8f + hw, thin);
                    ret.line(-24, 6, -27, 1, 1.8f + hw, thin, true); ret.line(24, 6, 27, 1, 1.8f + hw, thin, true);
                    break;
                }
                case "splatling":
                {
                    ret.ring(0, 0, 21, 4.5f + hw, alpha(c, c.a * 0.28f));
                    Color fc = top ? (full || (ex & 1) != 0 ? caL : Color.white) : c;
                    ret.progress(0, 0, 21, 4.5f + hw, ch, fc, false);
                    if (top) for (int i = 0; i < 8; i++) { float an = i * 45 * Mathf.Deg2Rad; ret.line(Mathf.Sin(an) * 17, -Mathf.Cos(an) * 17, Mathf.Sin(an) * 25, -Mathf.Cos(an) * 25, 1.6f, new Color(0, 0, 0, 0.55f)); }
                    tick(90, 17 + sp, 3, 11, c, hw); tick(270, 17 + sp, 3, 11, c, hw);
                    break;
                }
                case "bow":
                {
                    float r1 = Config.WEAPONS.TryGetValue("bow", out var bw) ? bw.ring1 : 0.45f;
                    ret.ring(0, 0, 14.5f, 3.4f + hw, alpha(c, c.a * 0.3f));
                    ret.ring(0, 0, 22.5f, 4.2f + hw, alpha(c, c.a * 0.3f));
                    float k1 = Mathf.Clamp01(ch / r1), k2 = Mathf.Clamp01((ch - r1) / (1 - r1));
                    ret.progress(0, 0, 14.5f, 3.4f + hw, k1, top ? (ch >= r1 ? caL : Color.white) : c, false);
                    ret.progress(0, 0, 22.5f, 4.2f + hw, k2, top ? (ch >= 0.999f ? caL : Color.white) : c, false);
                    float fan = 9 - 3 * ch;
                    bool air = (ex & 8) != 0;
                    if (air) { ret.disc(0, -fan, 2.5f + hw / 2, c, 10); ret.disc(0, fan, 2.5f + hw / 2, c, 10); }
                    else { ret.disc(-fan, 0, 2.5f + hw / 2, c, 10); ret.disc(fan, 0, 2.5f + hw / 2, c, 10); }
                    break;
                }
                case "mitts":
                {
                    bool cling = (ex & 32) != 0, charging = (ex & 16) != 0;
                    Color lc = cling ? alpha(c, c.a * 0.35f) : c;
                    ret.polyline(arcPts(9, -10, 19.5f, 0, 9, 10), 2.6f + hw, c); ret.line(19.5f, -3, 22.5f, -3, 2.6f + hw, c, true); ret.line(19.5f, 3, 22.5f, 3, 2.6f + hw, c, true);
                    ret.polyline(arcPts(-9, -10, -19.5f, 0, -9, 10), 2.6f + hw, lc); ret.line(-19.5f, -3, -22.5f, -3, 2.6f + hw, lc, true); ret.line(-19.5f, 3, -22.5f, 3, 2.6f + hw, lc, true);
                    if (charging)
                    {
                        // the leap meter: from the bottom up both sides (a half ring as the track)
                        ret.arc(0, 0, 27, 4 + hw, 0, Mathf.PI, alpha(c, c.a * 0.3f));
                        float span = ch * Mathf.PI / 2;
                        Color mc = top ? (full ? caL : Color.white) : c;
                        ret.arc(0, 0, 27, 4 + hw, Mathf.PI / 2 - span, Mathf.PI / 2, mc);
                        ret.arc(0, 0, 27, 4 + hw, Mathf.PI / 2, Mathf.PI / 2 + span, mc);
                    }
                    break;
                }
                case "brolly":
                {
                    ret.dashedRing(0, 0, 7.5f, 1.8f + hw, 2.4f, 3.5f, 0, thin);
                    var dA = new Vector2(-19, 33); var dQ = new Vector2(0, 15); var dB = new Vector2(19, 33);
                    ret.quadCurve(dA, dQ, dB, 4.2f + hw, alpha(c, c.a * 0.28f));
                    {
                        bool up = (ex & 128) != 0, open = (ex & 256) != 0;
                        float v = ((ex >> 9) & 127) / 100f, lk = ((ex >> 16) & 127) / 100f;
                        Color hc = !up ? alpha(c, c.a * 0.4f) : open && top ? caL : v < 0.34f && top ? hex("#ff5a4a") : c;
                        if (v > 0.001f) ret.quadCurve(dA, dQ, dB, 4.2f + hw, hc, 0, v);
                        if (lk > 0.001f) ret.quadCurve(new Vector2(-15, 25.5f), new Vector2(0, 11), new Vector2(15, 25.5f), 2.4f + hw, top ? caL : c, 0, lk);
                    }
                    ret.line(0, 33, 0, 37.5f, 2.2f + hw, alpha(c, c.a * 0.8f), true);
                    for (int i = 0; i < 4; i++) tick(i * 90, 17 + sp * (i % 2 == 1 ? 0.9f : 0.66f), 3, 11, c, hw);
                    break;
                }
                case "blade":
                {
                    float off = ch > 0.001f ? ch * 8 : 0;
                    ret.quadCurve(new Vector2(-26 + off, -17), new Vector2(-39 + off, 0), new Vector2(-26 + off, 17), 2.6f + hw, c);
                    ret.quadCurve(new Vector2(26 - off, -17), new Vector2(39 - off, 0), new Vector2(26 - off, 17), 2.6f + hw, c);
                    ret.polyline(new List<Vector2> { new Vector2(-38, -4), new Vector2(-44, 0), new Vector2(-38, 4) }, 1.8f + hw, thin);
                    ret.polyline(new List<Vector2> { new Vector2(38, -4), new Vector2(44, 0), new Vector2(38, 4) }, 1.8f + hw, thin);
                    if (ch > 0.001f)
                    {
                        ret.quadCurve(new Vector2(-22, -27), new Vector2(0, -35), new Vector2(22, -27), 4 + hw, alpha(c, c.a * 0.35f));
                        ret.quadCurve(new Vector2(-22, -27), new Vector2(0, -35), new Vector2(22, -27), 4 + hw, top ? (full ? Color.white : caL) : c, 0, ch);
                    }
                    break;
                }
                default:   // shooter (+ brush via roller, kit weapons without a reticle of their own)
                {
                    ringR(15, 1.8f, thin, hw, far);
                    for (int i = 0; i < 4; i++) tick(i * 90, 17 + sp, 3, 11, c, hw);
                    break;
                }
            }
        }
        static List<Vector2> arcPts(float x0, float y0, float xm, float ym, float x1, float y1)
        {
            // the mitt bracket: Q curves through (xm, y0)…(xm, ym)…(xm, y1)
            var l = new List<Vector2>();
            for (int i = 0; i <= 8; i++) l.Add(UiShape.qAt(new Vector2(x0, y0), new Vector2(xm, y0), new Vector2(xm, ym), i / 8f));
            for (int i = 1; i <= 8; i++) l.Add(UiShape.qAt(new Vector2(xm, ym), new Vector2(xm, y1), new Vector2(x1, y1), i / 8f));
            return l;
        }

        // ---------------------------------------------------------------------------------------------- hit / kill markers
        float hitT = 9, killT = 9, lastHitDmg, hitScale = 1; int hitN; float hitAt = -9; bool hitHeavy;
        public void hitMarker(string kind)
        {
            float dmg = lastHitDmg > 0 ? lastHitDmg : 36;
            lastHitDmg = 0;
            hitN = fxTime - hitAt < 0.55f ? Mathf.Min(hitN + 1, 6) : 0;
            hitAt = fxTime;
            hitScale = Mathf.Clamp(0.8f + dmg / 90, 0.8f, 1.6f) * (1 + hitN * 0.06f);
            hitHeavy = dmg >= 60;
            hitT = 0;
            if (kind == "kill") { killT = 0; flashRet(2); }
            else flashRet(1);
        }
        void updHitFx(float dt)
        {
            hitT += dt; killT += dt;
            bool any = hitT < 0.24f || killT < 0.8f;
            if (!any) { if (hitFxOn) { hitFx.clear(); killSplat.color = alpha(ca, 0); hitFxOn = false; } return; }
            hitFxOn = true;
            hitFx.begin();
            if (hitT < 0.24f)
            {
                float k = hitT / 0.24f, ek = 1 - (1 - k) * (1 - k);
                float d = Mathf.Lerp(10 + hitN, 18 + hitN * 2, ek) * hitScale, s = Mathf.Lerp(1.3f, 1, ek) * hitScale;
                Color c = alpha(Color.Lerp(Color.white, caL, hitN * 0.11f), 1 - k);
                float w = hitHeavy ? 5 : 3.5f, len = (hitHeavy ? 15 : 12) * s;
                for (int i = 0; i < 4; i++)
                {
                    float an = (45 + i * 90) * Mathf.Deg2Rad, sx = Mathf.Sin(an), sy = -Mathf.Cos(an);
                    hitFx.line(sx * (d - len / 2), sy * (d - len / 2), sx * (d + len / 2), sy * (d + len / 2), w + 2, alpha(Color.black, 0.6f * (1 - k)), true);
                    hitFx.line(sx * (d - len / 2), sy * (d - len / 2), sx * (d + len / 2), sy * (d + len / 2), w, c, true);
                }
                if (hitHeavy && hitT < 0.22f) { float rk = hitT / 0.22f; hitFx.ring(0, 0, 15 * Mathf.Lerp(0.55f, 1.45f, rk), Mathf.Lerp(2.5f, 1, rk), alpha(Color.white, 0.95f * (1 - rk))); }
            }
            if (killT < 0.55f)
            {
                float k = killT / 0.55f, ek = easeOutCubic(k);
                float d = Mathf.Lerp(12, 28, ek), s = Mathf.Lerp(1.6f, 1, ek), o = k < 0.6f ? 1 : 1 - (k - 0.6f) / 0.4f;
                for (int i = 0; i < 4; i++)
                {
                    float an = (45 + i * 90) * Mathf.Deg2Rad, sx = Mathf.Sin(an), sy = -Mathf.Cos(an), len = 20 * s;
                    hitFx.line(sx * (d - len / 2), sy * (d - len / 2), sx * (d + len / 2), sy * (d + len / 2), 8, alpha(K, o), true);
                    hitFx.line(sx * (d - len / 2), sy * (d - len / 2), sx * (d + len / 2), sy * (d + len / 2), 5, alpha(caL, o), true);
                }
            }
            if (killT < 0.5f)
            {
                float k = killT / 0.5f, ek = easeOutCubic(k);
                float r = 30 * Mathf.Lerp(0.3f, 1.9f, ek), w = Mathf.Lerp(4, 1, ek);
                hitFx.ring(0, 0, r, w + 4, alpha(K, 1 - k)); hitFx.ring(0, 0, r, w, alpha(caL, 1 - k));
            }
            hitFx.end();
            if (killT < 0.8f)
            {
                float k = killT / 0.8f;
                float o = k < 0.2f ? k / 0.2f : k < 0.75f ? 1 : 1 - (k - 0.75f) / 0.25f;
                float s = k < 0.2f ? Mathf.Lerp(0.2f, 1.25f, k / 0.2f) : k < 0.35f ? Mathf.Lerp(1.25f, 1, (k - 0.2f) / 0.15f) : 1;
                float r = k < 0.35f ? Mathf.Lerp(-40, 0, k / 0.35f) : 0;
                killSplat.color = alpha(ca, o);
                killSplat.rectTransform.localScale = Vector3.one * s;
                killSplat.rectTransform.localRotation = Quaternion.Euler(0, 0, -r);
                killSplat.rectTransform.anchoredPosition = new Vector2(0, 68 + (k > 0.75f ? 10 * (k - 0.75f) / 0.25f : 0));
            }
            else killSplat.color = alpha(ca, 0);
        }
        bool hitFxOn;

        // ---------------------------------------------------------------------------------------------- ink tank
        class Bubble { public float x, y, r, v; }
        readonly List<Bubble> bubbles = new List<Bubble>();
        readonly Vector4[] bubArr = new Vector4[14];
        float tLevel = 1, slosh, sloshV, wobble, empty, prevInk = 1, prevVx, prevVz, fullT; float? prevYaw;
        bool tankIdle, L_low, L_tankCol;
        void updTank(Actor a, float dt)
        {
            float ink = Mathf.Clamp01(a.ink / PLAYER.inkMax);
            float sub = Mathf.Clamp01(subCostOf(a));
            bool low = a.ink < 18 || lowInkFlash > 0;
            bool nosub = sub > 0 && ink < sub;
            if (low != L_low) { L_low = low; lowRt.gameObject.SetActive(low); }
            if (low) lowRt.localScale = Vector3.one * (1 + 0.12f * (0.5f - 0.5f * Mathf.Cos(t * TAU / 0.9f)));
            fullT = ink >= 0.995f && !low && !L_aim ? fullT + dt : 0;
            bool idle = fullT > 1.4f;
            if (idle != tankIdle) { tankIdle = idle; placeTank(); }
            tank.color = new Color(1, 1, 1, damp(tank.color.a, idle ? 0 : 1, 6, dt));
            // slosh drive: camera turn rate + lateral acceleration of the local player
            float drive = 0;
            float yaw = G.rig != null ? G.rig.yaw : 0;
            if (prevYaw != null && dt > 0) { float dy = yaw - prevYaw.Value; dy = Mathf.Atan2(Mathf.Sin(dy), Mathf.Cos(dy)); drive += Mathf.Clamp(dy / dt, -8, 8) * 0.55f; }
            prevYaw = yaw;
            if (dt > 0)
            {
                float ax = (a.vel.x - prevVx) / dt, az = (a.vel.z - prevVz) / dt;
                prevVx = a.vel.x; prevVz = a.vel.z;
                // the camera's right vector in three space (yaw: forward = (sin, 0, cos), right = (-cos, 0, sin))
                float rx = -Mathf.Cos(yaw), rz = Mathf.Sin(yaw);
                drive += Mathf.Clamp((ax * rx + az * rz) * 0.05f, -3, 3);
            }
            const float kS = 90, cS = 7.5f;
            sloshV += (-kS * slosh - cS * sloshV - drive * 6) * dt;
            slosh = Mathf.Clamp(slosh + sloshV * dt, -0.6f, 0.6f);
            wobble = Mathf.Max(0, wobble - dt * 1.8f);
            empty = Mathf.Max(0, empty - dt);
            bool rising = ink > prevInk + 1e-4f;
            if (rising && bubbles.Count < 14 && Random.value < dt * (ink - prevInk > dt * 0.2f ? 40 : 12))
                bubbles.Add(new Bubble { x = 0.2f + Random.value * 0.6f, y = 0, r = 0.6f + Random.value * 1.4f, v = 0.5f + Random.value * 0.7f });
            prevInk = ink;
            tLevel += (ink - tLevel) * (1 - Mathf.Exp(-dt * 14));
            if (!L_tankCol)
            {
                L_tankCol = true;
                tankMat.SetColor("_ColLight", Color.Lerp(ca, Color.white, 0.42f)); tankMat.SetColor("_ColMid", ca);
                tankMat.SetColor("_ColDark", darkc(ca, 0.3f)); tankMat.SetColor("_ColDeep", darkc(ca, 0.55f));
            }
            float bh = 76 - 6, lvl = 3 + bh * (1 - tLevel);
            for (int i = bubbles.Count - 1; i >= 0; i--)
            {
                var b = bubbles[i]; b.y += b.v * dt;
                float by = 76 - 3 - b.y * bh;
                if (by < lvl + 2) bubbles.RemoveAt(i);
            }
            for (int i = 0; i < 14; i++) bubArr[i] = i < bubbles.Count ? new Vector4(bubbles[i].x, bubbles[i].y, bubbles[i].r, 1) : Vector4.zero;
            tankMat.SetVectorArray("_Bub", bubArr);
            tankMat.SetFloat("_Level", tLevel);
            tankMat.SetFloat("_Slosh", slosh);
            tankMat.SetFloat("_Amp", 1.2f + wobble * 3 + Mathf.Abs(sloshV) * 2.2f);
            tankMat.SetFloat("_T", t);
            tankMat.SetFloat("_Sub", sub); tankMat.SetFloat("_NoSub", nosub ? 1 : 0); tankMat.SetFloat("_Low", low ? 1 : 0);
            // shake on empty (iw-shake .35 s)
            tankRt.localPosition = new Vector3(tankRt.localPosition.x, empty > 0.1f ? Mathf.Sin(empty * 80) * 3 : 0, 0);
        }
        float lowInkFlash;

        // ---------------------------------------------------------------------------------------------- turf pops + can't use
        class TPop { public Text t0; public float t, x; }
        readonly List<TPop> tpopList = new List<TPop>();
        void turfPop(int n)
        {
            if (tpopList.Count >= 4) { Destroy(tpopList[0].t0.gameObject); tpopList.RemoveAt(0); }
            bool big = n >= 25;
            var t0 = txt(tpops, $"+{n}<size={(big ? 13 : 11)}>p</size>", big ? 22 : 17, big ? caL : Color.white, TextAnchor.MiddleLeft, true, 2);
            t0.rectTransform.place(0.5f, 0.5f, 0, 0.5f, Vector2.zero, new Vector2(80, 24));
            tpopList.Add(new TPop { t0 = t0, t = 0, x = Random.value * 16 - 8 });
            pop(turfRt, 1.12f, 0.3f);
        }
        float denyT = 9, denyAt = -9;
        void cantUse(string kind)
        {
            if (fxTime - denyAt < 0.14f) return;
            denyAt = fxTime;
            denyIcon.set("sub", UiIcons.subKey(kind), ca);
            denyRt.gameObject.SetActive(true); denyT = 0;
            var tr = sbRt;
            tween(0.35f, k => tr.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(k * 40) * 9 * (1 - k)));
            G.audio?.play("sub_cantuse", new AudioOpts { volume = 0.75f });
        }
    }
}
