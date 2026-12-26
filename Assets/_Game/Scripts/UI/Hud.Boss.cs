// hud-boss.js — the Boss Battle HUD layer (docs/BOSS.md "UI"), driven by the boss:* bus events:
//   boss bar (top centre, under the timer): emblem on a spinning splat, name tape, phase pips, HP with 66 / 33 % notches,
//   white chip-away trail, damage + weak-point flashes, OPEN! stun state with a draining stun meter, phase-change
//   shield, phase-3 enrage; the title card on boss:intro (splat band + slammed letters, ~2.7 s); move callouts pinned to
//   the boss on screen (kept out of the crosshair zone; edge-pinned with an arrow when it's off screen; CHARGE! shows the
//   charge direction); combo damage numbers + CRIT! / IMMUNE pops for your own hits; phase banners; SUNK! / TIME'S UP
//   endings; the squad line-up vs HULLBREAKER; the roster slots show the 8-kid squad in squad ink.
using System.Collections.Generic;
using Inkwave.Boss;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        const string BOSS_NAME = "HULLBREAKER", BOSS_EPITHET = "The Rust-Shelled Terror";
        static readonly float[] NOTCHES = { 2 / 3f, 1 / 3f };
        static readonly Color GOLD = hex("#ffd23f"), RAGE = hex("#ff2d55");
        static readonly HashSet<string> CALL_MOVES = new HashSet<string> { "slam", "barrage", "sweep", "charge", "crablets", "frenzy" };
        static readonly Dictionary<string, string> MOVE_LABELS = new Dictionary<string, string>
        { ["slam"] = "SLAM!", ["barrage"] = "INCOMING!", ["sweep"] = "SWEEP!", ["charge"] = "CHARGE!", ["crablets"] = "BROOD!", ["frenzy"] = "FRENZY!", ["open"] = "OPEN!" };

        class BNum { public RectTransform rt; public Text txt; public float sum, last, born, jx; public Vector3 w; public bool weak, outq; }
        class BossS
        {
            public float hp = 1, max = 1, shown = 1, chip = 1, chipHold, stunDur, shieldT, visT, tickT, hitT = -9, weakT = -9, critT = -9, immT = -9, openT, callT;
            public bool gotHp, sawStun, dead, ended; public int phase = 1; public float? introT, cx, cy;
            public BNum combo; public readonly List<BNum> nums = new List<BNum>();
            public int La = -1, Lc = -1, Lpc = -1; public bool Llow, Lsh, Ledge;
        }
        bool bossOn; BossEntity bBoss; BossS BS = new BossS(); float bT;
        Color bInk, bInkL, bInkD, bWeak;
        RectTransform bbRt, bbEmb, bbPlate, bbTrack, bbClip, bbOpen, bbPctRt, bbStars, bbStun, bossOver, bnumLayer;
        Image bbFill, bbChip, bbEdge, bbFlash, bbStunFill, bbShield, bbEmbSplat, bbPlateBg, bbPlateRim, bbX, bbGloss, bbClipBg, bbEmbRing; Text bbName, bbRage, bbPct, bbPctSm, bbPhaseLbl;
        UiIcons.Art bbArt; readonly Image[] bbPips = new Image[3]; readonly RectTransform[] bbNotch = new RectTransform[2]; readonly Image[] bbNotchD = new Image[2], bbNotchL = new Image[2];
        RectTransform bmvRt, bmvPill, bmvEdgeRt; Image bmvBg, bmvRim, bmvIconBg, bmvIcon, bmvDir, bmvEdge; Text bmvTxt; string bmvMove; bool bmvOn;
        float bbHitK, bbWeakK, bbPhaseK, bbIntroK = 1, bbGoneK, bbOpenK, bbNotchK0, bbNotchK1, bbPctK, bbEmbWeakK;

        // ============================================================================================ build
        void buildBoss()
        {
            bbRt = UiKit.node("bossbar", el); bbRt.SetSiblingIndex(0);
            // emblem: spinning splat + round badge with the art
            bbEmb = UiKit.node("emb", bbRt);
            bbEmbSplat = img(bbEmb, "splat", icon("bsplat_44_60_9_3"), Color.white);
            bbEmbRing = img(bbEmb, "ring", UiSprites.disc, K);
            var white = img(bbEmbRing.transform, "white", UiSprites.disc, Color.white); white.rectTransform.fill(3, 3, 3, 3);
            var disc = img(white.transform, "bg", UiSprites.disc, hex("#2a2338")); disc.rectTransform.fill(3, 3, 3, 3);
            disc.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            bbArt = UiIcons.art(disc.transform, "boss_emblem", Color.white, Color.white);
            bbStars = UiKit.node("stars", bbEmb);
            for (int i = 0; i < 3; i++) { var s = img(bbStars, "s" + i, UiIcons.glyph("star"), GOLD); s.gameObject.AddComponent<Outline>().effectColor = K; }
            bbX = img(bbEmb, "x", UiIcons.glyph("close"), Color.white); bbX.gameObject.AddComponent<Outline>().effectColor = K;
            // plate
            bbPlate = UiKit.node("plate", bbRt);
            var pk = UiKit.roundImage(bbPlate, "edge", K, 16); pk.rectTransform.fill(-6, -6, -6, -6);
            bbPlateRim = UiKit.roundImage(bbPlate, "rim", Color.white, 14); bbPlateRim.rectTransform.fill(-3, -3, -3, -3);
            bbPlateBg = UiKit.roundImage(bbPlate, "bg", new Color(21 / 255f, 18 / 255f, 28 / 255f, 0.94f), 12); bbPlateBg.rectTransform.fill();
            bbName = txt(bbPlate, BOSS_NAME, 20, Color.white, TextAnchor.MiddleLeft, true, 3);
            var rageBg = UiKit.roundImage(bbPlate, "rage", RAGE, 6); rageBg.gameObject.AddComponent<Outline>().effectColor = K;
            bbRage = txt(rageBg.transform, "ENRAGED", 10, Color.white, TextAnchor.MiddleCenter, false); bbRage.rectTransform.fill();
            bbPhaseLbl = txt(bbPlate, "PHASE", 10, alpha(Color.white, 0.66f), TextAnchor.MiddleRight, false);
            for (int i = 0; i < 3; i++) { var p = UiKit.roundImage(bbPlate, "pip" + i, alpha(Color.white, 0.14f), 2); p.gameObject.AddComponent<Outline>().effectColor = K; p.rectTransform.localRotation = Quaternion.Euler(0, 0, 45); bbPips[i] = p; }
            bbTrack = UiKit.node("track", bbPlate);
            bbClipBg = UiKit.roundImage(bbTrack, "clip", hex("#0b0910"), 7); bbClipBg.rectTransform.fill();
            bbClipBg.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            bbClip = bbClipBg.rectTransform;
            bbChip = UiKit.image(bbClip, "chip", hex("#fff3e6"));
            bbFill = UiKit.image(bbClip, "fill", Color.white);
            bbGloss = UiKit.image(bbFill.transform, "gloss", alpha(Color.white, 0.35f));
            bbEdge = UiKit.image(bbClip, "edge", Color.white);
            bbFlash = UiKit.image(bbClip, "flash", alpha(Color.white, 0)); bbFlash.rectTransform.fill();
            for (int i = 0; i < 2; i++)
            {
                var n = UiKit.node("notch" + i, bbTrack);
                bbNotchL[i] = UiKit.image(n, "line", K); bbNotchL[i].gameObject.AddComponent<Outline>().effectColor = alpha(Color.white, 0.8f);
                bbNotchD[i] = UiKit.roundImage(n, "dia", Color.white, 2); bbNotchD[i].gameObject.AddComponent<Outline>().effectColor = K; bbNotchD[i].rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
                bbNotch[i] = n;
            }
            bbShield = img(bbTrack, "shield", UiIcons.glyph("lock"), Color.white); bbShield.gameObject.AddComponent<Outline>().effectColor = K;
            bbStun = UiKit.node("stun", bbPlate);
            var sk = UiKit.roundImage(bbStun, "edge", K, 8); sk.rectTransform.fill(-4, -4, -4, -4);
            var sw = UiKit.roundImage(bbStun, "rim", Color.white, 7); sw.rectTransform.fill(-2, -2, -2, -2);
            var sbg = UiKit.roundImage(bbStun, "bg", K, 6); sbg.rectTransform.fill(); sbg.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            bbStunFill = UiKit.image(sbg.transform, "fill", GOLD); bbStunFill.rectTransform.fill();
            // percentage disc
            bbPctRt = UiKit.node("pct", bbRt);
            var ck = img(bbPctRt, "edge", UiSprites.disc, K); ck.rectTransform.fill(-6, -6, -6, -6);
            var cw = img(bbPctRt, "rim", UiSprites.disc, Color.white); cw.rectTransform.fill(-3, -3, -3, -3);
            img(bbPctRt, "bg", UiSprites.disc, K).rectTransform.fill();
            bbPct = txt(bbPctRt, "100", 22, Color.white, TextAnchor.MiddleCenter, true, 0);
            bbPctSm = txt(bbPctRt, "%", 10, alpha(Color.white, 0.7f), TextAnchor.MiddleCenter, false);
            // OPEN! badge
            bbOpen = UiKit.node("open", bbRt);
            var ok = UiKit.roundImage(bbOpen, "edge", K, 26); ok.rectTransform.fill(-3, -3, -3, -3);
            var og = UiKit.roundImage(bbOpen, "bg", GOLD, 24); og.rectTransform.fill();
            var oi = img(bbOpen, "icon", icon("move_open"), Color.white); oi.name = "icon";
            var ot = txt(bbOpen, "OPEN!", 22, K, TextAnchor.MiddleLeft, true, 0); ot.name = "label";
            bbEmb.SetAsLastSibling(); bbPctRt.SetAsLastSibling(); bbOpen.SetAsLastSibling();   // (z-index 2: over the plate)
            bbRt.gameObject.SetActive(false);
            // move callout (one reusable pill that follows the boss on screen)
            bmvRt = UiKit.node("bmv", el); bmvRt.SetSiblingIndex(1);
            bmvEdgeRt = UiKit.node("edge", bmvRt);
            bmvEdge = img(bmvEdgeRt, "arrow", UiIcons.glyph("next"), Color.white); bmvEdge.gameObject.AddComponent<Outline>().effectColor = K;
            bmvPill = UiKit.node("pill", bmvRt);
            var bk = UiKit.roundImage(bmvPill, "edge", K, 30); bk.rectTransform.fill(-5, -5, -5, -5);
            bmvRim = UiKit.roundImage(bmvPill, "rim", Color.white, 28); bmvRim.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
            bmvBg = UiKit.roundImage(bmvPill, "bg", new Color(21 / 255f, 18 / 255f, 28 / 255f, 0.92f), 26); bmvBg.rectTransform.fill();
            bmvIconBg = img(bmvPill, "iconbg", UiSprites.disc, Color.white); bmvIconBg.gameObject.AddComponent<Outline>().effectColor = K;
            bmvIcon = img(bmvIconBg.transform, "icon", icon("move_slam"), Color.white);
            bmvTxt = txt(bmvPill, "SLAM!", 16, Color.white, TextAnchor.MiddleLeft, true, 2.5f);
            bmvDir = img(bmvPill, "dir", UiIcons.glyph("next"), GOLD); bmvDir.gameObject.AddComponent<Outline>().effectColor = K;
            bmvRt.gameObject.SetActive(false);
            bnumLayer = UiKit.node("bnums", el); bnumLayer.SetSiblingIndex(2); bnumLayer.fill();
            // big moments survive setVisible(false) (intro, results hand-over) and clearOver()
            bossOver = UiKit.node("bossOver", root); bossOver.fill();
        }

        void layoutBoss()
        {
            if (bbRt == null) return;
            float bw = 52 * u, emb = 7.6f * u, pct = 5.4f * u, ph = 5.9f * u;
            bbRt.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, -6.7f * u - emb / 2), new Vector2(bw, emb));
            bbEmb.place(0, 0.5f, 0.5f, 0.5f, new Vector2(emb / 2, 0), new Vector2(emb, emb)); bbEmb.localRotation = Quaternion.Euler(0, 0, 6);
            bbEmbSplat.rectTransform.fill(-0.22f * emb, -0.22f * emb, -0.22f * emb, -0.22f * emb);
            bbEmbRing.rectTransform.fill(0.04f * emb, 0.04f * emb, 0.04f * emb, 0.04f * emb);
            bbArt.rt.anchorMin = Vector2.zero; bbArt.rt.anchorMax = Vector2.one; bbArt.rt.offsetMin = new Vector2(-0.04f * emb, -0.1f * emb); bbArt.rt.offsetMax = new Vector2(0.04f * emb, -0.02f * emb);
            bbStars.place(0.5f, 0.96f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            foreach (Transform s in bbStars) ((RectTransform)s).sizeDelta = new Vector2(1.6f * u, 1.6f * u);
            bbX.rectTransform.fill(0.14f * emb, 0.14f * emb, 0.14f * emb, 0.14f * emb);
            float pl = emb - 2.9f * u, pw = bw - pl - pct + 1.3f * u;
            bbPlate.place(0, 0.5f, 0, 0.5f, new Vector2(pl, 0), new Vector2(pw, ph)); bbPlate.localRotation = Quaternion.Euler(0, 0, 1);
            float padL = 3.4f * u, padR = 1.3f * u, padT = 0.5f * u, headH = 2.2f * u;
            bbName.fontSize = Mathf.RoundToInt(1.85f * u);
            bbName.rectTransform.place(0, 1, 0, 1, new Vector2(padL, -padT - 0.2f * u), new Vector2(pw * 0.55f, headH));
            var rageRt = (RectTransform)bbRage.transform.parent;
            rageRt.place(0, 1, 0, 1, new Vector2(padL + bbName.preferredWidth + 0.6f * u, -padT - 0.35f * u), new Vector2(6.2f * u, 1.5f * u)); rageRt.localRotation = Quaternion.Euler(0, 0, 4);
            bbRage.fontSize = Mathf.RoundToInt(0.95f * u);
            float pipS = 1.0f * u, pipG = 0.3f * u;
            for (int i = 0; i < 3; i++) bbPips[i].rectTransform.place(1, 1, 0.5f, 0.5f, new Vector2(-padR - pipS / 2 - (2 - i) * (pipS + pipG + 0.4f * u), -padT - headH / 2), new Vector2(pipS, pipS));
            bbPhaseLbl.fontSize = Mathf.RoundToInt(0.95f * u);
            bbPhaseLbl.rectTransform.place(1, 1, 1, 0.5f, new Vector2(-padR - 3 * (pipS + pipG + 0.4f * u) - 0.2f * u, -padT - headH / 2), new Vector2(6 * u, headH));
            float trH = 2.15f * u;
            bbTrack.place(0, 1, 0, 1, new Vector2(padL, -padT - headH - 0.3f * u), new Vector2(pw - padL - padR, trH));
            bbChip.rectTransform.anchorMin = Vector2.zero; bbFill.rectTransform.anchorMin = Vector2.zero; bbChip.rectTransform.offsetMin = bbChip.rectTransform.offsetMax = Vector2.zero; bbFill.rectTransform.offsetMin = bbFill.rectTransform.offsetMax = Vector2.zero;
            bbGloss.rectTransform.anchorMin = new Vector2(0, 0.56f); bbGloss.rectTransform.anchorMax = new Vector2(1, 0.9f); bbGloss.rectTransform.offsetMin = new Vector2(0.4f * u, 0); bbGloss.rectTransform.offsetMax = new Vector2(-0.4f * u, 0);
            bbEdge.rectTransform.anchorMin = new Vector2(0, 0); bbEdge.rectTransform.anchorMax = new Vector2(0, 1); bbEdge.rectTransform.pivot = new Vector2(1, 0.5f); bbEdge.rectTransform.sizeDelta = new Vector2(4, 0);
            float tw = pw - padL - padR;
            for (int i = 0; i < 2; i++)
            {
                bbNotch[i].place(0, 0, 0.5f, 0, new Vector2(NOTCHES[i] * tw, -0.35f * u), new Vector2(0, trH + 0.7f * u));
                bbNotchL[i].rectTransform.place(0.5f, 0, 0.5f, 0, Vector2.zero, new Vector2(5, trH + 0.7f * u));
                bbNotchD[i].rectTransform.place(0.5f, 1, 0.5f, 0.5f, new Vector2(0, 0.2f * u), new Vector2(1.1f * u, 1.1f * u));
            }
            bbShield.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(2.6f * u, 2.6f * u));
            bbStun.place(0, 0, 0, 0.5f, new Vector2(padL, -0.95f * u + 0.375f * u), new Vector2(pw - padL - padR, 0.75f * u));
            bbStunFill.rectTransform.pivot = new Vector2(0, 0.5f);
            bbPctRt.place(1, 0.5f, 0.5f, 0.5f, new Vector2(-pct / 2, 0), new Vector2(pct, pct)); bbPctRt.localRotation = Quaternion.Euler(0, 0, -5);
            bbPct.fontSize = Mathf.RoundToInt(1.75f * u); bbPct.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-0.3f * u, -0.25f * u), new Vector2(pct, pct * 0.6f));
            bbPctSm.fontSize = Mathf.RoundToInt(0.8f * u); bbPctSm.rectTransform.place(0.5f, 0.5f, 0, 0.5f, new Vector2(0.15f * u + bbPct.preferredWidth / 2 - 0.3f * u, -0.45f * u), new Vector2(2 * u, u));
            bbOpen.place(1, 0.5f, 0, 0.5f, new Vector2(0.6f * u, 0), new Vector2(9.8f * u, 3 * u)); bbOpen.localRotation = Quaternion.Euler(0, 0, 7);
            var oi = (RectTransform)bbOpen.Find("icon"); oi.place(0, 0.5f, 0, 0.5f, new Vector2(0.45f * u, 0), new Vector2(2.1f * u, 2.1f * u));
            var ot = bbOpen.Find("label").GetComponent<Text>(); ot.fontSize = Mathf.RoundToInt(2 * u); ot.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(2.9f * u, 0), new Vector2(7 * u, 3 * u));
            // callout pill
            bmvIconBg.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(0.3f * u, 0), new Vector2(2.1f * u, 2.1f * u));
            bmvIcon.rectTransform.fill(0.12f * 2.1f * u, 0.12f * 2.1f * u, 0.12f * 2.1f * u, 0.12f * 2.1f * u);
            bmvTxt.fontSize = Mathf.RoundToInt(1.4f * u);
            bmvEdge.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(5.2f * u + 0.65f * u, 0), new Vector2(1.6f * u, 1.6f * u));
            layoutCall();
        }
        void layoutCall()
        {
            float w = 0.3f * u + 2.1f * u + 0.4f * u + bmvTxt.preferredWidth + 0.85f * u + (bmvMove == "charge" ? 2.6f * u : 0);
            bmvPill.place(0, 0, 0.5f, 0.5f, Vector2.zero, new Vector2(w, 2.7f * u));
            bmvTxt.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(2.8f * u, 0), new Vector2(bmvTxt.preferredWidth + 2, 2.7f * u));
            bmvDir.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-0.55f * u, 0), new Vector2(2.2f * u, 2.2f * u));
            bmvDir.enabled = bmvMove == "charge";
        }

        void bindBoss()
        {
            unsubs.Add(on("boss:spawn", e => bossSpawn(e.boss as BossEntity)));
            unsubs.Add(on("boss:intro", e => bossIntro(e.boss as BossEntity)));
            unsubs.Add(on("boss:hp", e => bossHp(e.amount, e.max)));
            unsubs.Add(on("boss:move", e => bossMove(e.id, e.phase)));
            unsubs.Add(on("boss:hit", e => bossHit(e)));
            unsubs.Add(on("boss:stun", e => bossStun(e.len)));
            unsubs.Add(on("boss:phase", e => bossPhase(e.n)));
            unsubs.Add(on("boss:defeat", e => bossDefeat()));
        }

        // ============================================================================================ mode
        /** every match intro (and boss:spawn) */
        void bossSetMode(bool onoff, BossEntity boss)
        {
            bossOn = onoff;
            bBoss = onoff ? boss ?? bBoss : null;
            BS = new BossS();
            bbRt.gameObject.SetActive(onoff);
            foreach (Transform c in bnumLayer) Destroy(c.gameObject);
            foreach (Transform c in bossOver) Destroy(c.gameObject);
            bmvOn = false; bmvRt.gameObject.SetActive(false);
            bbHitK = bbWeakK = bbPhaseK = bbGoneK = bbOpenK = bbNotchK0 = bbNotchK1 = bbPctK = bbEmbWeakK = 0; bbIntroK = 1;
            bbShield.enabled = false; bbShield.rectTransform.localScale = Vector3.one * 0.4f;   // (BS.Lsh starts false)
            bossColors();
            setEmblem(false);
            bossPips(1);
            for (int i = 0; i < 2; i++) bbNotchD[i].color = Color.white;
            var b = bBoss;
            if (b != null && b.maxHp > 0) { BS.max = b.maxHp; BS.hp = BS.shown = BS.chip = clamp(b.hp / b.maxHp, 0, 1); }
            writeBossBar(true);
            bbRt.localScale = Vector3.one; setAlpha(bbRt, 1);
        }
        void bossColors()
        {
            bInk = G.teamColors[1]; bInkL = light(bInk); bInkD = darkc(bInk); bWeak = G.teamColors[0];
            bbEmbSplat.color = alpha(bInk, 0.95f);
            bbArt.tint(bInk, bWeak);
            bmvIconBg.color = bInk; bmvRim.color = bInkL;
            bbFill.color = bInk;
        }
        void setEmblem(bool cracked)
        {
            var parent = bbArt.rt.parent; var old = bbArt.rt;
            bbArt = UiIcons.art(parent, cracked ? "boss_emblem_cracked" : "boss_emblem", bInk, bWeak);
            bbArt.rt.anchorMin = old.anchorMin; bbArt.rt.anchorMax = old.anchorMax; bbArt.rt.offsetMin = old.offsetMin; bbArt.rt.offsetMax = old.offsetMax;
            Destroy(old.gameObject);
        }
        BossEntity bb() => bBoss ?? G.match?.boss;
        bool mineA(object a) => a is Actor x && (x == local || x.isLocal);
        void bsnd(string n, float vol, float pitch) => G.audio?.play(n, new AudioOpts { volume = vol, pitch = pitch });
        // world-space anchor: a model socket, else the boss root + a height (three space)
        bool bossAnchor(string name, float up, out Vector3 w)
        {
            w = default; var b = bb();
            if (b == null) return false;
            if (name != "shellTop" && b.model != null) { try { var v = b.model.getSocket(name); if (v != Vector3.zero) { w = v + Vector3.up * up; return true; } } catch { } }
            w = new Vector3(b.pos.x, b.pos.y + (name == "shellTop" ? 5.2f : 3.2f) + up, b.pos.z);
            return true;
        }
        // three space → canvas (x right, y up from the bottom); behind = behind the camera
        bool bossScreen(Vector3 w, out Vector2 p, out bool behind)
        {
            p = default; behind = false; var cam = viewCam;
            if (cam == null) return false;
            var sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(w));
            behind = sp.z < 0; p = toCanvas(sp);
            return true;
        }

        // ============================================================================================ events
        void bossSpawn(BossEntity boss) { if (boss == null) return; if (!bossOn || bBoss != boss) bossSetMode(true, boss); }

        void bossIntro(BossEntity boss)
        {
            if (!bossOn) bossSetMode(true, boss);
            BS.introT = 0; BS.shown = 0; BS.chip = 0;
            writeBossBar(true);
            bbIntroK = 0;   // drops in as the title card wipes out
            titleCard();
        }

        void bossHp(float hp, int max)
        {
            if (!bossOn) return;
            var S = BS;
            if (max > 0) S.max = max;
            float t = clamp(hp / Mathf.Max(1e-6f, S.max), 0, 1);
            S.gotHp = true;
            float prev = S.hp; S.hp = t;
            if (t < prev - 1e-5f)
            {
                // a new white chip segment starts only once the last one has caught up
                if (S.chip <= S.shown + 0.003f) S.chipHold = 0.6f;
                if (bT - S.hitT > 0.07f) { S.hitT = bT; bbHitK = 1; bbPctK = 1; }
                for (int i = 0; i < 2; i++) if (prev > NOTCHES[i] && t <= NOTCHES[i]) { bbNotchD[i].color = bInkL; if (i == 0) bbNotchK0 = 1; else bbNotchK1 = 1; }
            }
        }

        void bossMove(string id, string phase)
        {
            if (!bossOn || BS.dead || id == null) return;
            if (!CALL_MOVES.Contains(id)) { if (phase != "act" && BS.openT <= 0) hideCall(); return; }
            if (phase == "tele") { if (BS.openT > 0) return; showCall(id); bsnd("ui_hover", 0.4f, 0.7f); }
            else if (phase == "act") { if (bmvMove == id && bmvOn) pop(bmvPill, 1.35f, 0.35f); }
            else if (phase == "rec" && BS.openT <= 0) hideCall();
        }
        void showCall(string id)
        {
            bmvMove = id;
            bmvIcon.sprite = icon("move_" + id) ?? icon("move_open");
            bmvTxt.text = MOVE_LABELS.TryGetValue(id, out var l) ? l : id.ToUpperInvariant();
            bool open = id == "open";
            bmvBg.color = open ? GOLD : new Color(21 / 255f, 18 / 255f, 28 / 255f, 0.92f);
            bmvRim.color = open ? Color.white : bInkL;
            bmvIconBg.color = open ? Color.white : bInk; bmvIcon.color = open ? GOLD : Color.white;
            bmvTxt.color = open ? K : Color.white;
            layoutCall();
            BS.callT = 0; bmvOn = true; bmvRt.gameObject.SetActive(true);
            var pill = bmvPill;
            tween(0.42f, q => { if (!pill) return; float e = easeOutBack(q, 2.2f); pill.localScale = Vector3.one * Mathf.LerpUnclamped(0.2f, 1, e); pill.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(12, 0, e)); });
        }
        void hideCall() { bmvOn = false; bmvRt.gameObject.SetActive(false); BS.cx = null; }

        void bossHit(Ev e)
        {
            if (!bossOn || BS.dead) return;
            var S = BS; bool mine = mineA(e.attacker);
            if (e.crab) { if (mine) { lastHitDmg = e.damage; hitMarker("hit"); } return; }
            Vector3 w;
            if (e.blocked)
            {
                // invulnerable beat (phase change / intro): a grey IMMUNE pop instead of numbers
                if (mine && bT - S.immT > 0.6f) { S.immT = bT; if (e.pos != Vector3.zero) w = e.pos; else if (!bossAnchor("shellTop", -1, out w)) return; bossCrit(w, "IMMUNE"); }
                return;
            }
            if (e.weak && bT - S.weakT > 0.12f) { S.weakT = bT; bbWeakK = 1; bbEmbWeakK = 1; }
            if (!mine) return;
            // reticle: the HUD's own hit marker (heavier for weak points)
            lastHitDmg = e.weak ? Mathf.Max(70, e.damage) : Mathf.Max(24, e.damage);
            hitMarker("hit");
            if (e.pos != Vector3.zero) w = e.pos;
            else if (!bossAnchor(e.weak ? (S.phase >= 3 || S.openT > 0 ? "belly" : random() < 0.5f ? "eyeL" : "eyeR") : "shellTop", e.weak ? 0 : -1.2f, out w)) return;
            addBossNum(w, e.damage, e.weak);
            if (e.weak && bT - S.critT > 0.22f) { S.critT = bT; bossCrit(w, "CRIT!"); }
        }

        void bossStun(float dur)
        {
            if (!bossOn || BS.dead) return;
            var S = BS;
            S.stunDur = S.openT = Mathf.Max(0.5f, dur > 0 ? dur : 3);
            S.sawStun = false;
            bbOpenK = 0.0001f;
            showCall("open");
            bsnd("special_ready", 0.45f, 1.25f);
        }

        void bossPhase(int phase)
        {
            if (!bossOn) return;
            phase = Mathf.Clamp(phase, 1, 3);
            if (phase <= BS.phase) return;
            BS.phase = phase; BS.shieldT = 1.8f;
            bossPips(phase);
            if (phase >= 3) setEmblem(true);
            bbPhaseK = 1;
            if (phase == 2) bossBanner("PHASE 2!", "Crablets incoming — pop them fast!", 2);
            else bossBanner("SHELL CRACKED!", "Final phase · hit the glowing belly!", 3);
        }

        void bossDefeat()
        {
            if (!bossOn || BS.dead) return;
            var S = BS;
            S.dead = true; S.hp = 0; S.openT = 0;
            hideCall();
            bbGoneK = 0.0001f;
            bossEnding(true);
        }

        /** banner('timesup') in boss mode lands here: true when handled */
        bool bossTimesUp()
        {
            if (!bossOn) return false;
            if (BS.dead || BS.ended) return true;
            hideCall();
            bossEnding(false);
            return true;
        }

        /** contextual prompt: the turf tutorial line becomes a boss one; OPEN! gets its own nudge */
        string bossPrompt(string p)
        {
            if (BS.openT > 0.4f && !BS.dead) return "It’s OPEN — unload on it!";
            if (p != null && p.ToLowerInvariant().Contains("turf wins")) return BS.phase >= 3 ? "Shell cracked — hit the glowing belly!" : "Shoot HULLBREAKER — its glowing eyes take extra damage!";
            return p;
        }

        // ============================================================================================ per frame
        void updBoss(float dt)
        {
            if (!bossOn) return;
            bT += dt;
            var S = BS; var b = bb();
            if (b != null && !S.gotHp && b.maxHp > 0) { float t0 = clamp(b.hp / b.maxHp, 0, 1); if (Mathf.Abs(t0 - S.hp) > 1e-5f) { bossHp(b.hp, Mathf.RoundToInt(b.maxHp)); S.gotHp = false; } }
            if (b != null && b.dead && !S.dead && S.hp <= 0.001f) bossDefeat();
            // HP display: intro fill, else a quick ease toward the target; the white chip lags then drains
            if (S.introT != null)
            {
                S.introT += dt;
                S.visT = visible ? S.visT + dt : 0;
                float k = clamp(Mathf.Min(S.introT.Value - 2.25f, S.visT - 0.2f) / 1.05f, 0, 1);
                S.shown = S.chip = S.hp * easeOutCubic(k);
                if (k > 0 && k < 1 && (S.tickT -= dt) <= 0) { S.tickT = 0.055f; bsnd("xp_tick", 0.45f, 0.6f + k * 0.7f); }
                if (k >= 1) S.introT = null;
            }
            else
            {
                S.shown += (S.hp - S.shown) * Mathf.Min(1, dt * 16);
                if (Mathf.Abs(S.hp - S.shown) < 1e-4f) S.shown = S.hp;
                if (S.chipHold > 0) S.chipHold -= dt;
                else S.chip = Mathf.Max(S.shown, S.chip - dt * Mathf.Max(0.2f, (S.chip - S.shown) * 2.2f));
                if (S.chip < S.shown) S.chip = S.shown;
            }
            writeBossBar(false);
            // stun window + phase shield
            if (S.openT > 0)
            {
                S.openT -= dt;
                if (b != null && b.stunned) S.sawStun = true;
                if (b != null && S.sawStun && !b.stunned && S.openT > 0.2f) S.openT = 0;   // ended early
                if (S.openT <= 0 && bmvMove == "open") hideCall();
            }
            if (S.shieldT > 0) S.shieldT -= dt;
            bool sh = S.shieldT > 0 || (b != null && b.invuln);
            if (sh != S.Lsh) { S.Lsh = sh; bbShield.enabled = sh; }
            animBossBar(dt, sh);
            // callout follows the boss
            if (bmvOn)
            {
                S.callT += dt;
                if (S.callT > 3.2f && bmvMove != "open") hideCall();
                else placeCall(dt);
            }
            updBossNums();
        }

        void writeBossBar(bool force)
        {
            var S = BS;
            int a = Mathf.RoundToInt(S.shown * 4000), c = Mathf.RoundToInt(S.chip * 4000);
            if (force || a != S.La) { S.La = a; bbFill.rectTransform.anchorMax = new Vector2(S.shown, 1); bbEdge.rectTransform.anchoredPosition = new Vector2(S.shown * bbClip.rect.width + 2, 0); }
            if (force || c != S.Lc) { S.Lc = c; bbChip.rectTransform.anchorMax = new Vector2(S.chip, 1); }
            int pc = S.shown > 0 && S.shown < 0.01f ? 1 : Mathf.CeilToInt(S.shown * 100 - 1e-6f);
            if (force || pc != S.Lpc) { S.Lpc = pc; bbPct.text = pc.ToString(); }
            bool low = S.shown <= 0.2f && S.shown > 0;
            if (low != S.Llow || force) { S.Llow = low; bbPct.color = low ? GOLD : Color.white; }
        }

        void bossPips(int phase)
        {
            for (int i = 0; i < 3; i++)
            {
                bool on = i < phase, cur = i == phase - 1;
                bbPips[i].color = cur ? (phase == 3 ? RAGE : Color.white) : on ? bInkL : alpha(Color.white, 0.14f);
                bbPips[i].rectTransform.localScale = Vector3.one * (cur ? 1.25f : 1);
            }
        }

        // the CSS animations, as decaying envelopes
        void animBossBar(float dt, bool shield)
        {
            var S = BS; float t = bT;
            bbEmbSplat.rectTransform.localRotation = Quaternion.Euler(0, 0, -t * 360 / 22);
            // intro drop-in (after the title card's 1.95 s), the gone fade after the defeat
            if (bbIntroK < 1) { bbIntroK = Mathf.Min(1, bbIntroK + dt / 2.65f); }
            float ik = clamp((bbIntroK * 2.65f - 1.95f) / 0.7f, 0, 1), ie = easeOutBack(ik, 1.8f);
            float gone = 0;
            if (bbGoneK > 0) { bbGoneK += dt; gone = clamp((bbGoneK - 1.3f) / 0.6f, 0, 1); }
            bbRt.anchoredPosition = new Vector2(0, -6.7f * u - 3.8f * u + (1 - ie) * 5 * u + gone * 4 * u);
            bbRt.localScale = Vector3.one * (Mathf.LerpUnclamped(0.7f, 1, ie) * Mathf.Lerp(1, 0.9f, gone));
            setAlpha(bbRt, Mathf.Min(ik, 1 - gone));
            // hit / weak flash, weak ring, pct bump, shake on a phase change / the defeat
            bbHitK = Mathf.Max(0, bbHitK - dt / 0.14f); bbWeakK = Mathf.Max(0, bbWeakK - dt / 0.3f); bbPctK = Mathf.Max(0, bbPctK - dt / 0.2f); bbEmbWeakK = Mathf.Max(0, bbEmbWeakK - dt / 0.3f);
            float fl = Mathf.Max(bbHitK * 0.55f, bbWeakK * 0.55f);
            bbFlash.color = bbWeakK > bbHitK ? alpha(light(bWeak), fl) : alpha(Color.white, fl);
            bbPctRt.localScale = Vector3.one * (1 + 0.12f * bbPctK);
            bbEmb.localScale = Vector3.one * (1 + 0.12f * bbEmbWeakK);
            bbEmbRing.color = Color.Lerp(K, GOLD, bbEmbWeakK);
            float shake = 0;
            if (bbPhaseK > 0) { bbPhaseK = Mathf.Max(0, bbPhaseK - dt / 0.5f); shake = Mathf.Sin((1 - bbPhaseK) * 26) * 0.5f * u * bbPhaseK; }
            if (S.dead && bbGoneK > 0 && bbGoneK < 0.6f) shake = Mathf.Sin(bbGoneK * 26) * 0.5f * u * (1 - bbGoneK / 0.6f);
            bbPlate.anchoredPosition = new Vector2(7.6f * u - 2.9f * u + shake, 0);
            // notch breaks
            if (bbNotchK0 > 0) bbNotchK0 = Mathf.Max(0, bbNotchK0 - dt / 0.5f);
            if (bbNotchK1 > 0) bbNotchK1 = Mathf.Max(0, bbNotchK1 - dt / 0.5f);
            bbNotchD[0].rectTransform.localScale = Vector3.one * (1 + 1.2f * bbNotchK0); bbNotchD[1].rectTransform.localScale = Vector3.one * (1 + 1.2f * bbNotchK1);
            // fill: low-HP pulse, enrage tint, shield desaturation
            Color fill = bInk;
            if (S.phase >= 3) fill = Color.Lerp(bInk, RAGE, 0.38f);
            if (S.Llow) fill = Color.Lerp(fill, Color.white, 0.22f * (0.5f - 0.5f * Mathf.Cos(t * TAU / 0.7f)));
            if (shield) { float g = fill.grayscale; fill = Color.Lerp(fill, new Color(g, g, g), 0.7f) * 0.85f; fill.a = 1; }
            bbFill.color = fill;
            bbShield.rectTransform.localScale = Vector3.one * (shield ? 1 : 0.4f);
            // plate rim: OPEN! gold, enrage pulse
            bool open = S.openT > 0;
            bbPlateRim.color = open ? GOLD : S.phase >= 3 ? Color.Lerp(Color.white, hex("#ff2846"), 0.5f - 0.5f * Mathf.Cos(t * TAU / 1.1f)) : Color.white;
            var rageRt = bbRage.transform.parent;
            if (rageRt.gameObject.activeSelf != (S.phase >= 3)) rageRt.gameObject.SetActive(S.phase >= 3);
            if (S.phase >= 3) rageRt.localScale = Vector3.one * (1 + 0.1f * (0.5f - 0.5f * Mathf.Cos(t * TAU / 0.8f)));
            // stun meter + OPEN! badge + stars
            if (bbStun.gameObject.activeSelf != open) bbStun.gameObject.SetActive(open);
            if (open) bbStunFill.rectTransform.localScale = new Vector3(clamp(S.openT / Mathf.Max(0.01f, S.stunDur), 0, 1), 1, 1);
            if (open) bbOpenK = Mathf.Min(1, bbOpenK + dt / 0.4f); else bbOpenK = Mathf.Max(0, bbOpenK - dt / 0.15f);
            if (bbOpen.gameObject.activeSelf != bbOpenK > 0) bbOpen.gameObject.SetActive(bbOpenK > 0);
            if (bbOpenK > 0) bbOpen.localScale = Vector3.one * (Mathf.LerpUnclamped(0.2f, 1, easeOutBack(bbOpenK, 2.2f)) * (open && bbOpenK >= 1 ? 1 + 0.12f * (0.5f - 0.5f * Mathf.Cos(t * TAU / 0.55f)) : 1));
            if (bbStars.gameObject.activeSelf != open) bbStars.gameObject.SetActive(open);
            if (open) { int i = 0; foreach (Transform s in bbStars) { float a = (t / 1.1f + i / 3f) * TAU; ((RectTransform)s).anchoredPosition = new Vector2(Mathf.Cos(a) * 3 * u, Mathf.Sin(a) * 0.9f * u); i++; } }
            if (bbX.enabled != S.dead) bbX.enabled = S.dead;
        }

        void placeCall(float dt)
        {
            var S = BS;
            if (!bossAnchor("shellTop", 1.9f, out var w) || !bossScreen(w, out var sp, out bool behind)) return;
            float x = sp.x, y = H - sp.y;   // (y down from the top, as the CSS)
            bool edge = false; float ang = 0;
            float dx = x - W / 2, dy = y - H / 2;
            if (behind) { dx = -dx; dy = -dy; if (Mathf.Abs(dx) < 1 && Mathf.Abs(dy) < 1) dy = 1; }
            float mx = u * 7, myT = u * 16, myB = u * 7;
            if (!behind && x >= mx && x <= W - mx && y < myT) y = myT;   // on screen but tall: just under the boss bar
            if (behind || x < mx || x > W - mx || y > H - myB)
            {
                edge = true;
                ang = Mathf.Atan2(dy, dx);
                float ex = W / 2 - mx, ey = (H - myT - myB) / 2, cyE = myT + ey;
                float k = Mathf.Min(ex / Mathf.Max(1e-3f, Mathf.Abs(Mathf.Cos(ang))), ey / Mathf.Max(1e-3f, Mathf.Abs(Mathf.Sin(ang))));
                x = W / 2 + Mathf.Cos(ang) * k; y = cyE + Mathf.Sin(ang) * k;
            }
            else
            {
                // never over the crosshair: push out of an ellipse around the centre (upward when dead centre)
                float rx = u * 15, ry = u * 10.5f;
                float ddx = x - W / 2, ddy = y - H / 2, r = (ddx / rx) * (ddx / rx) + (ddy / ry) * (ddy / ry);
                if (r < 1) { if (r < 1e-4f) { x = W / 2; y = H / 2 - ry; } else { float s = 1 / Mathf.Sqrt(r); x = W / 2 + ddx * s; y = H / 2 + ddy * s; } }
            }
            if (S.cx == null) { S.cx = x; S.cy = y; }
            float kk = Mathf.Min(1, dt * 12);
            S.cx += (x - S.cx.Value) * kk; S.cy += (y - S.cy.Value) * kk;
            bmvRt.place(0, 1, 0.5f, 0.5f, new Vector2(S.cx.Value, -S.cy.Value), Vector2.zero);
            if (edge != S.Ledge) { S.Ledge = edge; bmvEdgeRt.gameObject.SetActive(edge); }
            if (edge) bmvEdgeRt.localRotation = Quaternion.Euler(0, 0, -ang * Mathf.Rad2Deg);
            bmvEdge.color = bInkL;
            // CHARGE!: the arrow points where it's going to run (the charge heading, projected)
            if (bmvMove == "charge")
            {
                var b = bb(); float da = 0;
                if (b != null)
                {
                    float yaw = b.move != null && b.move.id == "charge" ? b.move.p.yaw : b.yaw;
                    float fx = Mathf.Sin(yaw), fz = Mathf.Cos(yaw);
                    if (bossScreen(new Vector3(b.pos.x, b.pos.y + 1, b.pos.z), out var a0, out bool b0) && bossScreen(new Vector3(b.pos.x + fx * 6, b.pos.y + 1, b.pos.z + fz * 6), out var a1, out bool b1) && !b0 && !b1)
                        da = Mathf.Atan2(a1.y - a0.y, a1.x - a0.x);
                }
                bmvDir.rectTransform.localRotation = Quaternion.Euler(0, 0, da * Mathf.Rad2Deg);
                bmvDir.rectTransform.anchoredPosition = new Vector2(-0.55f * u + 0.18f * 2.2f * u * (0.5f - 0.5f * Mathf.Cos(bT * TAU / 0.5f)), 0);
            }
        }

        // ---------------------------------------------------------------- damage numbers
        void addBossNum(Vector3 w, float dmg, bool weak)
        {
            var S = BS; var c = S.combo;
            if (c == null || c.outq || bT - c.last > 0.45f)
            {
                var rt = UiKit.node("bnum", bnumLayer);
                var tx = txt(rt, "0", 1.75f * u, Color.white, TextAnchor.MiddleCenter, true, 3); tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(20 * u, 4 * u));
                c = S.combo = new BNum { rt = rt, txt = tx, w = w, last = bT, born = bT, jx = (random() - 0.5f) * 2 };
                S.nums.Add(c);
                while (S.nums.Count > 6) { var o = S.nums[0]; S.nums.RemoveAt(0); if (o.rt) Destroy(o.rt.gameObject); }
            }
            c.sum += dmg; c.last = bT;
            c.w += (w - c.w) * 0.35f;
            if (weak && !c.weak) { c.weak = true; c.txt.color = GOLD; }
            c.txt.text = fmtInt(c.sum);
            float s = clamp(0.85f + Mathf.Log10(Mathf.Max(1, c.sum)) * 0.16f + (c.weak ? 0.2f : 0), 0.85f, 1.6f);
            c.txt.fontSize = Mathf.RoundToInt(1.75f * u * s);
            pop(c.txt.transform, 1.35f, 0.22f);
        }
        void bossCrit(Vector3 w, string text)
        {
            if (!bossScreen(w, out var p, out bool behind) || behind) return;
            bool crit = text == "CRIT!";
            var rt = UiKit.node("bcrit", bnumLayer);
            rt.place(0, 0, 0.5f, 0.5f, new Vector2(p.x, p.y + 2.4f * u), Vector2.zero);
            if (crit) { var burst = img(rt, "burst", UiSprites.ring, alpha(light(bWeak), 0.9f)); burst.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(6.4f * u, 6.4f * u)); }
            var tx = txt(rt, text, (crit ? 2.1f : 1.5f) * u, crit ? GOLD : hex("#c9c3d8"), TextAnchor.MiddleCenter, true, 3);
            tx.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(16 * u, 4 * u)); tx.rectTransform.localRotation = Quaternion.Euler(0, 0, 9);
            Vector2 p0 = rt.anchoredPosition;
            tween(0.8f, q =>
            {
                if (!rt) return;
                float sc = q < 0.14f ? Mathf.Lerp(0.3f, 1.2f, q / 0.14f) : q < 0.26f ? Mathf.Lerp(1.2f, 1, (q - 0.14f) / 0.12f) : 1;
                float a = q < 0.14f ? q / 0.14f : q < 0.7f ? 1 : 1 - (q - 0.7f) / 0.3f;
                float yy = q < 0.7f ? Mathf.Lerp(0, u, q / 0.7f) : Mathf.Lerp(u, 2.2f * u, (q - 0.7f) / 0.3f);
                rt.localScale = Vector3.one * sc; rt.anchoredPosition = p0 + new Vector2(0, yy); setAlpha(rt, a);
            }, () => { if (rt) Destroy(rt.gameObject); });
        }
        void updBossNums()
        {
            var S = BS;
            for (int i = S.nums.Count - 1; i >= 0; i--)
            {
                var c = S.nums[i]; float age = bT - c.last;
                if (age > 1.05f || !c.rt) { if (c.rt) Destroy(c.rt.gameObject); S.nums.RemoveAt(i); if (S.combo == c) S.combo = null; continue; }
                if (age > 0.45f && !c.outq) c.outq = true;
                if (!bossScreen(c.w, out var p, out bool behind) || behind) { setAlpha(c.rt, 0); continue; }
                float rise = (bT - c.born) * u * 1.6f + (c.outq ? (age - 0.45f) * u * 5 : 0);
                setAlpha(c.rt, c.outq ? 1 - clamp((age - 0.45f) / 0.5f, 0, 1) : 1);
                c.rt.place(0, 0, 0.5f, 0.5f, new Vector2(p.x + c.jx * u, p.y + u * 1.5f + rise), Vector2.zero);
            }
        }

        // ---------------------------------------------------------------- big moments
        void titleCard()
        {
            foreach (Transform c in bossOver) if (c.name == "btc") Destroy(c.gameObject);
            var rt = UiKit.node("btc", bossOver);
            rt.place(0.5f, 0.84f, 0.5f, 1, Vector2.zero, new Vector2(W * 1.1f, 17 * u));
            var band = UiKit.node("band", rt); band.place(0.5f, 0.5f, 0, 0.5f, new Vector2(-W * 0.55f, -0.4f * u), new Vector2(W * 1.1f, 17 * u * 0.76f)); band.localRotation = Quaternion.Euler(0, 0, 3.5f);
            var bandBg = UiKit.image(band, "ink", bInk); bandBg.rectTransform.fill();
            var t1 = UiKit.image(band, "k1", K); t1.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(0, 0.4f * u)); t1.rectTransform.anchorMax = new Vector2(1, 1);
            var t2 = UiKit.image(band, "w1", Color.white); t2.rectTransform.place(0, 1, 0, 1, new Vector2(0, -0.4f * u), new Vector2(0, 0.55f * u)); t2.rectTransform.anchorMax = new Vector2(1, 1);
            var b1 = UiKit.image(band, "k2", K); b1.rectTransform.place(0, 0, 0, 0, Vector2.zero, new Vector2(0, 0.4f * u)); b1.rectTransform.anchorMax = new Vector2(1, 0);
            var b2 = UiKit.image(band, "w2", Color.white); b2.rectTransform.place(0, 0, 0, 0, new Vector2(0, 0.4f * u), new Vector2(0, 0.55f * u)); b2.rectTransform.anchorMax = new Vector2(1, 0);
            var sa = img(rt, "splatA", icon("bsplat_71_58_10_6"), bInk); sa.rectTransform.place(0.08f, 1, 0, 1, new Vector2(0, 0.4f * 16 * u), new Vector2(16 * u, 16 * u));
            var sb = img(rt, "splatB", icon("bsplat_23_56_9_5"), bInk); sb.rectTransform.place(0.93f, 0, 1, 0, new Vector2(0, -0.46f * 16 * u), new Vector2(16 * u, 16 * u)); sb.rectTransform.localRotation = Quaternion.Euler(0, 0, -70);
            var emb = UiKit.node("emb", rt); emb.place(0.5f, 0.5f, 0, 0.5f, new Vector2(-36 * u, 0), new Vector2(15 * u, 15 * u));
            UiIcons.art(emb, "boss_emblem", bInk, bWeak).rt.fill();
            var txtRt = UiKit.node("txt", rt); txtRt.place(0.5f, 0.5f, 0, 0.5f, new Vector2(-19 * u, 0.6f * u), new Vector2(50 * u, 13 * u));
            var tag = UiKit.roundImage(txtRt, "tag", K, 6); tag.gameObject.AddComponent<Outline>().effectColor = Color.white;
            var tagIc = img(tag.transform, "swords", UiIcons.glyph("swords"), GOLD); tagIc.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(0.5f * u, 0), new Vector2(1.3f * u, 1.3f * u));
            var tagT = txt(tag.transform, "BOSS BATTLE", 1.05f * u, Color.white, TextAnchor.MiddleLeft, false); tagT.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(2.1f * u, 0), new Vector2(14 * u, 2 * u));
            tag.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(tagT.preferredWidth + 2.8f * u, 2.1f * u)); tag.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
            var name = UiKit.node("name", txtRt); name.place(0, 0.5f, 0, 0.5f, new Vector2(0, 0), new Vector2(50 * u, 7 * u)); name.localRotation = Quaternion.Euler(0, 0, 3.5f);
            var letters = new List<Text>(); float x = 0;
            foreach (char ch in BOSS_NAME)
            {
                var l = txt(name, ch.ToString(), 6.6f * u, Color.white, TextAnchor.MiddleCenter, true, 5);
                float lw = l.preferredWidth; l.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(x, 0), new Vector2(lw, 7 * u)); x += lw; letters.Add(l);
            }
            var epi = UiKit.image(txtRt, "epi", Color.white);
            var epiT = txt(epi.transform, BOSS_EPITHET.ToUpperInvariant(), 1.2f * u, K, TextAnchor.MiddleCenter, false); epiT.rectTransform.fill();
            epi.rectTransform.place(0, 0, 0, 0, new Vector2(1.4f * u, 0), new Vector2(epiT.preferredWidth + 1.6f * u, 2.2f * u)); epi.rectTransform.localRotation = Quaternion.Euler(0, 0, 2.5f);
            const float D = 2.75f;
            tween(D, q =>
            {
                if (!rt) return;
                float T = q * D;
                // the band wipes in from the left, holds, then wipes out to the right
                float inK = clamp(T / (0.11f * D), 0, 1), outK = clamp((T - 0.76f * D) / (0.14f * D), 0, 1);
                band.anchoredPosition = new Vector2(-W * 0.55f + W * 1.1f * outK, -0.4f * u); band.sizeDelta = new Vector2(W * 1.1f * (easeOutCubic(inK) - outK), band.sizeDelta.y);
                float sk(float d) => easeOutBack(clamp((T - d) / 0.5f, 0, 1), 2.2f);
                sa.rectTransform.localScale = Vector3.one * sk(0.06f); sb.rectTransform.localScale = Vector3.one * sk(0.16f);
                float eq = T / D;
                float es = eq < 0.06f ? 0 : eq < 0.16f ? Mathf.Lerp(0.2f, 1.18f, (eq - 0.06f) / 0.1f) : eq < 0.24f ? Mathf.Lerp(1.18f, 1, (eq - 0.16f) / 0.08f) : eq < 0.78f ? 1 : Mathf.Lerp(1, 0.8f, (eq - 0.78f) / 0.14f);
                emb.localScale = Vector3.one * es; emb.anchoredPosition = new Vector2(-36 * u - (eq > 0.78f ? clamp((eq - 0.78f) / 0.14f, 0, 1) * 8 * u : 0), 0);
                emb.localRotation = Quaternion.Euler(0, 0, eq < 0.16f ? Mathf.Lerp(40, -6, eq / 0.16f) : eq < 0.24f ? Mathf.Lerp(-6, 4, (eq - 0.16f) / 0.08f) : 4);
                setAlpha(emb, eq < 0.06f ? 0 : eq < 0.92f ? 1 : 1 - (eq - 0.92f) / 0.08f);
                for (int i = 0; i < letters.Count; i++)
                {
                    float lk = clamp((T - 0.16f - i * 0.032f) / 0.42f, 0, 1), e = easeOutBack(lk, 2.2f);
                    letters[i].rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(2.6f, 1, e);
                    letters[i].color = alpha(Color.white, clamp(lk / 0.4f, 0, 1));
                }
                float tk = clamp((T - 0.1f) / 0.45f, 0, 1); tag.rectTransform.anchoredPosition = new Vector2(-(1 - easeOutBack(tk)) * 6 * u, 0); setAlpha(tag.rectTransform, tk);
                float pk = clamp((T - 0.62f) / 0.5f, 0, 1); epi.rectTransform.anchoredPosition = new Vector2(1.4f * u + (1 - easeOutBack(pk)) * 8 * u, 0); setAlpha(epi.rectTransform, pk);
                // the jolt as the letters land, then the text slides out to the right
                float jolt = eq > 0.2f && eq < 0.32f ? Mathf.Sin((eq - 0.2f) * 160) * 0.5f * u * (1 - (eq - 0.2f) / 0.12f) : 0;
                float outT = clamp((eq - 0.78f) / 0.14f, 0, 1);
                txtRt.anchoredPosition = new Vector2(-19 * u + jolt + outT * 14 * u, 0.6f * u);
                setAlpha(txtRt, 1 - outT);
                setAlpha(rt, eq < 0.88f ? 1 : 1 - (eq - 0.88f) / 0.12f);
            }, () => { if (rt) Destroy(rt.gameObject); });
            StartCoroutine(delayed(0.08f, () => { if (rt) bsnd("splat_big", 0.7f, 0.7f); }));
        }
        System.Collections.IEnumerator delayed(float s, System.Action fn) { yield return new WaitForSeconds(s); fn(); }

        void bossBanner(string big, string sub, int phase)
        {
            foreach (Transform c in bossOver) if (c.name == "bph") Destroy(c.gameObject);
            var rt = UiKit.node("bph", bossOver); rt.place(0.5f, 0.65f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            var sp = img(rt, "splat", icon(phase == 2 ? "bsplat_44_58_10_6" : "bsplat_51_58_10_6"), alpha(bInk, 0.9f)); sp.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -0.6f * u), new Vector2(15 * u, 15 * u));
            bool rage = phase >= 3;
            var tape = UiKit.image(rt, "tape", rage ? hex("#c8173a") : K);
            var tapeRim = tape.gameObject.AddComponent<Outline>(); tapeRim.effectColor = rage ? hex("#ff8a9e") : bInkL; tapeRim.effectDistance = new Vector2(0.35f * u, -0.35f * u);
            var bt = txt(tape.transform, big, 4.6f * u, rage ? GOLD : Color.white, TextAnchor.MiddleCenter, true, 3); bt.rectTransform.fill();
            tape.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 1.4f * u), new Vector2(bt.preferredWidth + 4.4f * u, 5.6f * u)); tape.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
            Image pill = null;
            if (sub != null)
            {
                pill = UiKit.roundImage(rt, "sub", Color.white, 30); pill.gameObject.AddComponent<Outline>().effectColor = K;
                var st = txt(pill.transform, sub, 1.15f * u, K, TextAnchor.MiddleCenter, false); st.rectTransform.fill();
                pill.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -2.8f * u), new Vector2(st.preferredWidth + 2 * u, 2.4f * u)); pill.rectTransform.localRotation = Quaternion.Euler(0, 0, 1.5f);
            }
            const float D = 2.9f;
            tween(D, q =>
            {
                if (!rt) return;
                float s = q < 0.09f ? Mathf.Lerp(2.2f, 0.92f, q / 0.09f) : q < 0.15f ? Mathf.Lerp(0.92f, 1.04f, (q - 0.09f) / 0.06f) : q < 0.21f ? Mathf.Lerp(1.04f, 1, (q - 0.15f) / 0.06f) : 1;
                rt.localScale = Vector3.one * s;
                rt.anchoredPosition = new Vector2(0, q < 0.82f ? 0 : (q - 0.82f) / 0.18f * 4 * u);
                setAlpha(rt, q < 0.09f ? q / 0.09f : q < 0.82f ? 1 : 1 - (q - 0.82f) / 0.18f);
                sp.rectTransform.localScale = Vector3.one * easeOutBack(clamp(q / 0.15f, 0, 1), 2.2f);
                if (pill != null) { float pk = clamp((q * D - 0.3f) / 0.45f, 0, 1); pill.rectTransform.anchoredPosition = new Vector2((1 - easeOutBack(pk)) * 8 * u, -2.8f * u); }
            }, () => { if (rt) Destroy(rt.gameObject); });
        }

        void bossEnding(bool win)
        {
            var S = BS;
            if (S.ended) return;
            S.ended = true;
            foreach (Transform c in bossOver) if (c.name == "bph" || c.name == "btc") Destroy(c.gameObject);
            foreach (Transform c in bannerLayer) Destroy(c.gameObject);
            var rt = UiKit.node("bend", bossOver); rt.place(0.5f, 0.57f, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            Color self = G.teamColors[0];
            var drops = new List<(RectTransform rt, float a, float d, float s)>();
            for (int i = 0; i < 14; i++)
            {
                var d = img(rt, "drop", UiSprites.disc, win ? self : bInk); d.gameObject.AddComponent<Outline>().effectColor = K;
                float s = 0.5f + random() * 0.9f; d.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(2.6f * u * s, 2.6f * u * s));
                drops.Add((d.rectTransform, i * (360f / 14) + random() * 14, 0.9f + random() * 0.8f, s));
            }
            var sb = img(rt, "splatB", icon(win ? "bsplat_12_60_10_6" : "bsplat_8_60_10_6"), win ? bInk : self); sb.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-5 * u, 2 * u), new Vector2(36 * u, 36 * u)); sb.rectTransform.localRotation = Quaternion.Euler(0, 0, -25);
            var sa = img(rt, "splatA", icon(win ? "bsplat_5_60_11_8" : "bsplat_19_60_11_8"), win ? self : bInk); sa.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(36 * u, 36 * u));
            var emb = UiKit.node("emb", rt); emb.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(14 * u, -11 * u), new Vector2(10 * u, 10 * u));
            UiIcons.art(emb, win ? "boss_emblem_cracked" : "boss_emblem", bInk, bWeak).rt.fill();
            var who = UiKit.roundImage(rt, "who", K, 8); who.gameObject.AddComponent<Outline>().effectColor = Color.white;
            var wt = txt(who.transform, win ? BOSS_NAME : "HULLBREAKER GOT AWAY…", 1.25f * u, Color.white, TextAnchor.MiddleCenter, false); wt.rectTransform.fill();
            who.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 7 * u), new Vector2(wt.preferredWidth + 2.2f * u, 2.4f * u)); who.rectTransform.localRotation = Quaternion.Euler(0, 0, 3);
            string word = win ? "SUNK!" : "TIME'S UP!";
            var row = UiKit.node("word", rt); row.localRotation = Quaternion.Euler(0, 0, 5);
            var letters = new List<Text>(); float x = 0, fs = (win ? 11 : 8.5f) * u;
            foreach (char ch in word)
            {
                var l = txt(row, ch.ToString(), fs, Color.white, TextAnchor.MiddleCenter, true, 6);
                float lw = ch == ' ' ? fs * 0.3f : l.preferredWidth; l.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(x, 0), new Vector2(lw, fs * 1.2f)); x += lw; letters.Add(l);
            }
            row.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -1 * u), new Vector2(x, fs * 1.2f));
            const float D = 5f;
            tween(D, q =>
            {
                if (!rt) return;
                float T = q * D;
                for (int i = 0; i < drops.Count; i++)
                {
                    var (drt, a, dd, s) = drops[i]; float k = clamp((T - 0.1f) / (dd * 1.2f), 0, 1), e = easeOutCubic(k);
                    float ang = (a + 50 * k) * Mathf.Deg2Rad, r = e * 30 * u;
                    drt.anchoredPosition = new Vector2(Mathf.Sin(ang) * r, Mathf.Cos(ang) * r); drt.localScale = Vector3.one * Mathf.Lerp(0.3f, 1, e); setAlpha(drt, k < 0.12f ? k / 0.12f : 1 - k);
                }
                float sq(float d) { float t = clamp((q - d / D) / 1f, 0, 1); return t < 0.12f ? Mathf.Lerp(0.1f, 1.12f, t / 0.12f) : t < 0.2f ? Mathf.Lerp(1.12f, 1, (t - 0.12f) / 0.08f) : Mathf.Lerp(1, 1.1f, (t - 0.2f) / 0.8f); }
                sa.rectTransform.localScale = Vector3.one * sq(0); sb.rectTransform.localScale = Vector3.one * sq(0.06f);
                // SUNK: it bobs, rolls over and goes under · TIME'S UP: it scuttles off, laughing
                if (win)
                {
                    float r = q < 0.15f ? 10 : q < 0.24f ? Mathf.Lerp(10, -6, (q - 0.15f) / 0.09f) : q < 0.34f ? Mathf.Lerp(-6, 150, (q - 0.24f) / 0.1f) : q < 0.56f ? Mathf.Lerp(150, 175, (q - 0.34f) / 0.22f) : Mathf.Lerp(175, 185, clamp((q - 0.56f) / 0.24f, 0, 1));
                    float y = q < 0.24f ? Mathf.Lerp(0, 0.6f, q / 0.24f) : q < 0.34f ? Mathf.Lerp(0.6f, -1.2f, (q - 0.24f) / 0.1f) : q < 0.56f ? Mathf.Lerp(-1.2f, -2.2f, (q - 0.34f) / 0.22f) : Mathf.Lerp(-2.2f, -6, clamp((q - 0.56f) / 0.24f, 0, 1));
                    emb.localRotation = Quaternion.Euler(0, 0, -r); emb.anchoredPosition = new Vector2(14 * u, -11 * u + y * u);
                    emb.localScale = Vector3.one * (q < 0.09f ? Mathf.Lerp(0.2f, 1.2f, q / 0.09f) : q < 0.15f ? 1 : q < 0.56f ? Mathf.Lerp(1, 0.9f, (q - 0.15f) / 0.41f) : Mathf.Lerp(0.9f, 0.6f, clamp((q - 0.56f) / 0.24f, 0, 1)));
                    setAlpha(emb, q < 0.09f ? q / 0.09f : q < 0.56f ? 1 : 1 - clamp((q - 0.56f) / 0.24f, 0, 1));
                }
                else
                {
                    float off = q < 0.5f ? 0 : clamp((q - 0.5f) / 0.4f, 0, 1);
                    emb.anchoredPosition = new Vector2(14 * u + off * W * 0.6f, -11 * u + off * 4 * u + (q > 0.3f && q < 0.5f ? Mathf.Sin((q - 0.3f) / 0.2f * Mathf.PI) * 0.8f * u : 0));
                    emb.localRotation = Quaternion.Euler(0, 0, -(q < 0.16f ? 10 : q < 0.5f ? Mathf.Lerp(-6, 14, 0.5f + 0.5f * Mathf.Sin(q * 40)) : Mathf.Lerp(-6, 24, off)));
                    emb.localScale = Vector3.one * (q < 0.1f ? Mathf.Lerp(0.2f, 1.2f, q / 0.1f) : 1);
                    setAlpha(emb, q < 0.1f ? q / 0.1f : 1);
                }
                for (int i = 0; i < letters.Count; i++)
                {
                    float lk = clamp((T - 0.08f - i * 0.045f) / 0.45f, 0, 1), e = easeOutBack(lk, 2.2f);
                    letters[i].rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(2.6f, 1, e);
                    letters[i].color = alpha(Color.white, clamp(lk / 0.4f, 0, 1));
                }
                float wk = clamp((T - 0.25f) / 0.45f, 0, 1); who.rectTransform.anchoredPosition = new Vector2(-(1 - easeOutBack(wk)) * 6 * u, 7 * u); setAlpha(who.rectTransform, wk);
                setAlpha(rt, q < 0.86f ? 1 : 1 - (q - 0.86f) / 0.14f);
            }, () => { if (rt) Destroy(rt.gameObject); });
        }

        // ---------------------------------------------------------------- the squad line-up vs HULLBREAKER (hud.js boss branch)
        void bossLineup(Match m)
        {
            var rt = UiKit.node("lineup", over);
            rt.place(0.5f, 0.09f, 0.5f, 0, Vector2.zero, new Vector2(60 * u, 20 * u));
            Color col = G.teamColors[0];
            var side = UiKit.node("squad", rt); side.place(0, 0, 0, 0, Vector2.zero, new Vector2(36 * u, 20 * u));
            var nm = txt(side, "YOUR SQUAD", 2.4f * u, col, TextAnchor.MiddleLeft, true, 3); nm.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(30 * u, 3 * u));
            int i = 0;
            foreach (var a in m.actors)
            {
                if (a.team != 0 || i >= 8) continue;
                int colI = i / 4, rowI = i % 4;
                var card = UiKit.node("card", side);
                card.place(0, 1, 0, 1, new Vector2(colI * 17.5f * u, -3.5f * u - rowI * (3.6f * u + 0.55f * u)), new Vector2(16.8f * u, 3.6f * u));
                var ck = UiKit.roundImage(card, "edge", a.isLocal ? Color.white : K, 20); ck.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f);
                var cbg = UiKit.roundImage(card, "bg", col, 18); cbg.rectTransform.fill();
                var wr = UiKit.node("w", card); wr.place(0, 0.5f, 0, 0.5f, new Vector2(0.45f * u, 0), new Vector2(3 * u, 3 * u));
                UiIcons.weapon(wr, a.weaponId, Color.white).rt.fill();
                var an = txt(card, a.name, 1.2f * u, UiTheme.ink(col), TextAnchor.LowerLeft, false); an.rectTransform.place(0, 0.5f, 0, 0, new Vector2(4.0f * u, 0), new Vector2(11 * u, 1.7f * u));
                var wn = txt(card, Config.WEAPONS.TryGetValue(a.weaponId, out var wd) ? wd.name : "", 0.85f * u, alpha(UiTheme.ink(col), 0.8f), TextAnchor.UpperLeft, false); wn.rectTransform.place(0, 0.5f, 0, 1, new Vector2(4.0f * u, 0), new Vector2(11 * u, 1.4f * u));
                if (a.isLocal) { var you = txt(card, "YOU", 1.0f * u, UiTheme.ink(col), TextAnchor.MiddleRight, true, 0); you.rectTransform.place(1, 0.5f, 1, 0.5f, new Vector2(-0.6f * u, 0), new Vector2(4 * u, 2 * u)); }
                float delay = 0.2f + i * 0.06f; setAlpha(card, 0);
                tween(delay + 0.45f, q => { if (!card) return; float T = q * (delay + 0.45f) - delay; float k = Mathf.Clamp01(T / 0.45f); setAlpha(card, k); card.anchoredPosition = new Vector2(colI * 17.5f * u - (1 - easeOutBack(k)) * 6 * u, card.anchoredPosition.y); });
                i++;
            }
            var vs = UiKit.node("vs", rt); vs.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(8 * u, -1.5f * u), new Vector2(6 * u, 6 * u));
            img(vs, "splat", icon("splat_vs"), Color.white).rectTransform.fill();
            txt(vs, "VS", 2.4f * u, K, TextAnchor.MiddleCenter, true, 0).rectTransform.fill();
            pop(vs, 0.3f, 0.5f);
            var foe = UiKit.node("foe", rt); foe.place(1, 0, 1, 0, Vector2.zero, new Vector2(18 * u, 20 * u));
            var fn = txt(foe, BOSS_NAME, 2.4f * u, G.teamColors[1], TextAnchor.MiddleRight, true, 3); fn.rectTransform.place(1, 1, 1, 1, Vector2.zero, new Vector2(24 * u, 3 * u));
            var fc = UiKit.roundImage(foe, "card", G.teamColors[1], 20); fc.rectTransform.place(1, 1, 1, 1, new Vector2(0, -3.5f * u), new Vector2(16 * u, 15 * u));
            var fk = UiKit.roundImage(fc.transform, "edge", K, 22); fk.rectTransform.fill(-2.5f, -2.5f, -2.5f, -2.5f); fk.transform.SetAsFirstSibling();
            var art = UiKit.node("art", fc.transform); art.place(0.5f, 1, 0.5f, 1, new Vector2(0, -0.5f * u), new Vector2(11 * u, 11 * u));
            UiIcons.art(art, "boss_emblem", G.teamColors[1], G.teamColors[0]).rt.fill();
            var ep = txt(fc.transform, BOSS_EPITHET, 1.0f * u, UiTheme.ink(G.teamColors[1]), TextAnchor.MiddleCenter, false); ep.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 0.6f * u), new Vector2(15 * u, 2 * u));
            setAlpha(foe, 0);
            tween(0.6f, q => { if (!foe) return; setAlpha(foe, q); foe.anchoredPosition = new Vector2((1 - easeOutBack(q)) * 6 * u, 0); });
            // out before HULLBREAKER bursts up (boss time 1.8 s) so the title card has the stage
            tween(2.2f, q => { if (!rt) return; float T = q * 2.2f; if (T > 1.65f) setAlpha(rt, 1 - (T - 1.65f) / 0.55f); }, () => { if (rt) Destroy(rt.gameObject); });
        }
    }
}
