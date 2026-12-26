// Port of src/ui/diorama.js — the map diorama overlay. While the map is held the camera rig swoops the rendered view up
// into a tilted overhead shot of the live stage (CameraRig.mapK); this layer pins the people and places onto it:
//   · you (arrow = facing), your three teammates (weapon badge, name, [1]–[3]; greyed with a countdown while splatted),
//     your base ([4]) and your team's jump beacons ([5]–[9], [0], oldest first) — enemies are not shown
//   · tap a pin (touch), or steer the virtual cursor with the mouse / right stick and click, or press the number keys,
//     to Super Jump — an ink arc previews the jump, and once you (or a teammate) jump it stays up as the travel line:
//     drawn out while charging, travelled in flight with the jumper's pin riding it, a landing ring on the floor
//   · a miniature finish: tilt-shift bands, a soft vignette, the stage name
//   · death markers (G.deathMarks)
//   · splatted: the map still opens to PLAN the Super Jump taken on respawn — picks queue it (PlayerController.queueJump),
//     the queued pin is marked, the arc runs from your base, and a panel shows the respawn countdown + the plan
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        const int NPIN = 11;      // 0–2 allies, 3 base, 4 you, 5–10 team jump beacons
        RectTransform dio, dioPinsRt, dioDmRt, dioCursor, dioPlan, dioHead;
        CanvasGroup dioGroup;
        UiShape dioArc;
        Text dioTitle, dioWhen, dioFoot, dioPlanN, dioPlanT, dioPlanS;
        UiShape dioPlanRing;
        float dioHeadY;
        bool dioOn, dioPlanning; float dioK, dioCx = 0.5f, dioCy = 0.62f, dioJclk; int dioHover = -1; bool dioHasCursor;
        readonly List<SubItem> _dioBeacons = new List<SubItem>();
        readonly Dictionary<Actor, Vector2> dioJpos = new Dictionary<Actor, Vector2>();
        readonly List<Actor> _dioAllies = new List<Actor>(3);
        readonly List<Vector2> _dioRing = new List<Vector2>(21);

        class Pin
        {
            public RectTransform rt, badge; public Image ground, stem, disc, edge, pulse; public UiIcons.TwoTone icon; public Text name, state, key, queue;
            public float x, y; public bool vis, ok, queued; public object target; public string keyS = "", weapon; public float flashT = 9;
        }
        readonly Pin[] pins = new Pin[NPIN];
        readonly Image[] dioDms = new Image[12];

        void buildDiorama()
        {
            dio = UiKit.node("diorama", el); dio.SetSiblingIndex(0);
            dioGroup = dio.gameObject.AddComponent<CanvasGroup>(); dioGroup.alpha = 0; dioGroup.blocksRaycasts = false;
            // tilt-shift bands + vignette
            var tTop = UiKit.image(dio, "tiltTop", new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.55f), UiKit.vgradient); tTop.rectTransform.anchorMin = new Vector2(0, 0.82f); tTop.rectTransform.anchorMax = Vector2.one; tTop.rectTransform.offsetMin = tTop.rectTransform.offsetMax = Vector2.zero; tTop.rectTransform.localScale = new Vector3(1, -1, 1);
            var tBot = UiKit.image(dio, "tiltBot", new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.55f), UiKit.vgradient); tBot.rectTransform.anchorMin = Vector2.zero; tBot.rectTransform.anchorMax = new Vector2(1, 0.18f); tBot.rectTransform.offsetMin = tBot.rectTransform.offsetMax = Vector2.zero;
            var vig = UiKit.image(dio, "vig", new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.5f), vignette()); vig.rectTransform.fill();
            dioArc = UiShape.make(dio, "arcs"); dioArc.rectTransform.fill();
            dioDmRt = UiKit.node("dms", dio); dioDmRt.fill();
            for (int i = 0; i < 12; i++)
            {
                var d = img(dioDmRt, "dm", icon("hud_deathmark_ink"), Color.white); d.rectTransform.place(0, 0, 0.5f, 0, Vector2.zero, new Vector2(30, 28));
                var b = img(d.transform, "base", icon("hud_deathmark"), Color.white); b.rectTransform.fill(); b.transform.SetAsFirstSibling();
                d.gameObject.SetActive(false);
                dioDms[i] = d;
            }
            dioPinsRt = UiKit.node("pins", dio); dioPinsRt.fill();
            for (int i = 0; i < NPIN; i++) pins[i] = mkPin(i);
            dioCursor = UiKit.node("cursor", dio); dioCursor.place(0, 0, 0.5f, 0.5f, Vector2.zero, new Vector2(34, 34));
            img(dioCursor, "ring", UiSprites.ring, Color.white).rectTransform.fill();
            img(dioCursor, "dot", UiSprites.disc, Color.white).rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(6, 6));
            dioCursor.gameObject.SetActive(false);
            dioHead = UiKit.node("head", dio);
            var kick = txt(dioHead, "STAGE MAP", 12, MUTE, TextAnchor.MiddleLeft, false, 1); kick.rectTransform.place(0, 1, 0, 1, Vector2.zero, new Vector2(400, 16));
            dioTitle = txt(dioHead, "", 40, Color.white, TextAnchor.MiddleLeft, true, 3); dioTitle.rectTransform.place(0, 1, 0, 1, new Vector2(0, -16), new Vector2(600, 44));
            dioTitle.rectTransform.pivot = new Vector2(0, 0.5f); dioTitle.rectTransform.localRotation = Quaternion.Euler(0, 0, 2);
            dioWhen = txt(dioHead, "", 12, MUTE, TextAnchor.MiddleLeft, false, 1); dioWhen.rectTransform.place(0, 1, 0, 1, new Vector2(0, -62), new Vector2(400, 16));
            dioFoot = txt(dio, "", 14, Color.white, TextAnchor.MiddleCenter, false, 1.2f); dioFoot.supportRichText = true;
            // splatted: the respawn countdown + the plan
            dioPlan = UiKit.node("plan", dio);
            var pbg = UiKit.roundImage(dioPlan, "bg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.9f), 26); pbg.rectTransform.fill();
            var rr = UiKit.node("ring", dioPlan); rr.place(0, 0.5f, 0, 0.5f, new Vector2(6, 0), new Vector2(58, 58));
            dioPlanRing = UiShape.make(rr, "shape", true); dioPlanRing.rectTransform.fill();
            dioPlanN = txt(rr, "5", 22, Color.white, TextAnchor.MiddleCenter, true, 0); dioPlanN.rectTransform.fill();
            dioPlanT = txt(dioPlan, "", 18, Color.white, TextAnchor.LowerLeft, true, 0); dioPlanT.rectTransform.place(0, 0.5f, 0, 0, new Vector2(74, 0), new Vector2(320, 24));
            dioPlanS = txt(dioPlan, "", 12, MUTE, TextAnchor.UpperLeft, false, 0); dioPlanS.rectTransform.place(0, 0.5f, 0, 1, new Vector2(74, -2), new Vector2(320, 18));
            dioPlan.gameObject.SetActive(false);
            dio.gameObject.SetActive(false);   // (inactive, not just transparent: its full-screen layers would still draw)
        }

        Pin mkPin(int i)
        {
            bool self = i == 4, home = i == 3, beacon = i >= 5;
            var p = new Pin { rt = UiKit.node("pin" + i, dioPinsRt) };
            p.rt.place(0, 0, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
            p.ground = img(p.rt, "ground", UiSprites.disc, new Color(0, 0, 0, 0.35f)); p.ground.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(26, 9)); p.ground.preserveAspect = false;
            p.stem = UiKit.image(p.rt, "stem", Color.white); p.stem.rectTransform.place(0.5f, 0.5f, 0.5f, 0, Vector2.zero, new Vector2(3, 22));
            p.badge = UiKit.node("badge", p.rt); p.badge.place(0.5f, 0.5f, 0.5f, 0, new Vector2(0, 20), new Vector2(self ? 34 : 40, self ? 34 : 40));
            p.pulse = img(p.badge, "pulse", UiSprites.ring, alpha(Color.white, 0)); p.pulse.rectTransform.fill(-6, -6, -6, -6);
            p.edge = img(p.badge, "edge", UiSprites.disc, K); p.edge.rectTransform.fill(-3, -3, -3, -3);
            p.disc = img(p.badge, "disc", UiSprites.disc, Color.white); p.disc.rectTransform.fill();
            var ic = UiKit.node("icon", p.badge); ic.anchorMin = new Vector2(0.14f, 0.14f); ic.anchorMax = new Vector2(0.86f, 0.86f); ic.offsetMin = ic.offsetMax = Vector2.zero;
            p.icon = self ? UiIcons.twoTone(ic, "hud", "arrow", Color.white) : home ? homeIcon(ic) : beacon ? UiIcons.sub(ic, "beacon", Color.white) : UiIcons.weapon(ic, "shooter", Color.white);
            p.icon.rt.fill();
            if (!self)
            {
                var kb = img(p.badge, "keyBg", UiSprites.disc, K); kb.rectTransform.place(1, 1, 0.5f, 0.5f, new Vector2(-2, -2), new Vector2(18, 18));
                p.key = txt(kb.transform, (beacon ? i % 10 : i + 1).ToString(), 11, Color.white); p.key.rectTransform.fill();
                if (G.input != null && G.input.touch.active) kb.gameObject.SetActive(false);
                int idx = i;
                var hit = UiKit.image(p.badge, "hit", new Color(0, 0, 0, 0), null, true); hit.rectTransform.fill(-14, -14, -14, -14);
                UiKit.press(hit.gameObject, () => dioJump(idx), null);
            }
            p.name = txt(p.rt, self ? "YOU" : home ? "BASE" : beacon ? "BEACON" : "", 12, Color.white, TextAnchor.MiddleCenter, false, 1.2f);
            p.name.rectTransform.place(0.5f, 0.5f, 0.5f, 0, new Vector2(0, self ? 58 : 64), new Vector2(160, 16));
            p.state = txt(p.rt, "", 11, Color.white, TextAnchor.MiddleCenter, false, 1.2f); p.state.rectTransform.place(0.5f, 0.5f, 0.5f, 0, new Vector2(0, 30), new Vector2(40, 16));
            if (!self && !home) { p.queue = txt(p.rt, "ON RESPAWN", 10, HV, TextAnchor.MiddleCenter, false, 1.2f); p.queue.rectTransform.place(0.5f, 0.5f, 0.5f, 0, new Vector2(0, 78), new Vector2(120, 14)); p.queue.enabled = false; }
            p.rt.gameObject.SetActive(false);
            return p;
        }
        static readonly Color HV = UiTheme.HV;
        // the base pin's icon has no ink layer (white + outline only): a one-layer TwoTone
        static UiIcons.TwoTone homeIcon(Transform p)
        {
            var t = new UiIcons.TwoTone { rt = UiKit.node("icon:hud", p) };
            t.baseImg = UiKit.image(t.rt, "base", Color.white, UiIcons.load("Icons/hud_home")); t.baseImg.preserveAspect = true; t.baseImg.rectTransform.fill();
            t.inkImg = UiKit.image(t.rt, "ink", Color.clear); t.inkImg.enabled = false;
            return t;
        }

        void dioHeadText()
        {
            var md = Config.mapById(GameMain.startMap);
            dioTitle.text = md != null ? md.name : "";
            dioWhen.text = GameMain.stageTime == "dusk" ? "DUSK" : "DAY";
            bool touch = G.input != null && G.input.touch.active;
            dioFoot.text = dioPlanning ? (touch ? "Tap a teammate or beacon to plan your Super Jump · BASE clears the plan" : "Pick a teammate or beacon to plan your Super Jump · [4] base clears the plan")
                                       : (touch ? "Tap a teammate, your base or a beacon to Super Jump · tap MAP to close" : "Click a pin or press [1] – [4] to Super Jump · release [TAB] to close");
            dioFoot.text = keycaps(dioFoot.text);
        }

        void updDiorama(Match m, Actor me, float dt)
        {
            float k = G.rig != null ? G.rig.mapK : 0;
            bool was = dioOn;
            dioK = k; dioOn = k > 0.002f && me != null && m != null && !m.attract;
            if (dioOn != was)
            {
                dio.gameObject.SetActive(dioOn);
                dioGroup.blocksRaycasts = dioOn;
                if (dioOn) { dioCx = 0.5f; dioCy = 0.62f; dioHover = -1; dioHasCursor = false; G.audio?.play("ui_toggle", new AudioOpts { volume = 0.4f, pitch = 0.85f }); dioHeadText(); }
                else if (G.rig != null) G.rig.dioLook = Vector2.zero;
                foreach (var r in new[] { xh, mkLayer, mapRt, promptRt, callouts, dmLayer }) setAlpha(r, dioOn ? 0 : 1);
                if (spl != null) { setAlpha(spl.rt, dioOn ? 0 : 1); spl.tint.gameObject.SetActive(!dioOn); }
            }
            if (!dioOn) return;
            dioGroup.alpha = Mathf.SmoothStep(0, 1, Mathf.Clamp01((k - 0.3f) / 0.65f));
            // (left-handed touch: the top buttons are top-left, so the head starts under them)
            dioHeadY = mapOnRight ? rightTop(7.6f * u) : 7.6f * u;
            dioHead.place(0, 1, 0, 1, new Vector2(2.6f * u, -dioHeadY), new Vector2(600, 80));
            dioTitle.fontSize = Mathf.RoundToInt(3.1f * u);
            dioFoot.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 2.2f * u), new Vector2(W * 0.8f, 22));
            var cam = viewCam;
            if (cam == null) return;
            var allies = _dioAllies; allies.Clear();
            foreach (var o in G.actors) if (o.team == me.team && o != me && allies.Count < 3) allies.Add(o);
            Color col = G.teamColors[me.team];
            bool canJump = me.alive && me.canSuperJump();
            var ctl = m.controller;
            bool planning = ctl != null && !me.alive && m.state == "playing";
            var q = planning ? ctl.jumpQueue : null;
            if (planning != dioPlanning) { dioPlanning = planning; dioHeadText(); dioPlan.gameObject.SetActive(planning); }
            _dioBeacons.Clear();
            if (G.subs != null) { G.subs.beaconsFor(me.team, _dioBeacons); _dioBeacons.Sort((x, y) => x.born.CompareTo(y.born)); }
            dioArc.begin();
            liveJumps(dt, me, cam);
            for (int i = 0; i < NPIN; i++)
            {
                var p = pins[i];
                Vector3? tgt = null; bool ok = false, dead = false; string label = "", st = "", weapon = null;
                if (i >= 5)
                {
                    var b = i - 5 < _dioBeacons.Count ? _dioBeacons[i - 5] : null;
                    if (b != null) { tgt = b.pos; ok = true; label = "BEACON"; st = b.uses > 1 ? "×" + Mathf.RoundToInt(b.uses) : ""; }
                    p.target = b;
                    p.queued = q != null && b != null && q.kind == "beacon" && q.target == (object)b;
                }
                else if (i < 3)
                {
                    var o = i < allies.Count ? allies[i] : null;
                    if (o != null)
                    {
                        tgt = o.pos; ok = o.alive && (planning || o.superJumpState == null); label = o.name; weapon = o.weaponId ?? "shooter";
                        dead = !o.alive; if (dead) st = Mathf.Max(1, Mathf.CeilToInt(o.respawnTimer)).ToString(); else if (o.superJumpState != null) st = "↑";
                    }
                    p.target = o;
                    p.queued = q != null && o != null && q.kind == "ally" && q.target == (object)o;
                }
                else if (i == 3) { tgt = G.level?.spawnPads[me.team]; ok = tgt != null; p.queued = false; }
                else { tgt = me.pos; ok = true; dead = !me.alive; p.queued = false; }
                p.ok = ok && (canJump || planning) && i != 4;
                if (tgt == null) { if (p.vis) { p.vis = false; p.rt.gameObject.SetActive(false); } continue; }
                var t3 = tgt.Value;
                Vector3 sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(new Vector3(t3.x, t3.y + 0.1f, t3.z)));
                if (sp.z < 0) { if (p.vis) { p.vis = false; p.rt.gameObject.SetActive(false); } continue; }
                Vector2 c = toCanvas(sp);
                Actor rideA = i == 4 ? me : i < 3 && i < allies.Count ? allies[i] : null;
                if (rideA != null && dioJpos.TryGetValue(rideA, out var ride)) c = ride;
                p.x = c.x; p.y = H - c.y;   // y down (the JS space) for the hover / arcs
                if (!p.vis) { p.vis = true; p.rt.gameObject.SetActive(true); }
                p.rt.anchoredPosition = c;
                float pinK = Mathf.SmoothStep(0, 1, Mathf.Clamp01((k - 0.62f) / 0.38f));
                p.rt.localScale = Vector3.one * Mathf.Lerp(0.6f, 1, pinK);
                if (i == 4)
                {
                    float f = me.yaw;
                    Vector3 s2 = cam.WorldToScreenPoint(ThreeSpace.toUnity(new Vector3(t3.x + Mathf.Sin(f) * 3, t3.y + 0.1f, t3.z + Mathf.Cos(f) * 3)));
                    Vector2 d = toCanvas(s2) - toCanvas(sp);
                    p.icon.rt.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(-d.x, d.y) * Mathf.Rad2Deg);
                }
                // hover / queued / flash pulse
                p.flashT += dt;
                float pulse = p.flashT < 0.5f ? 1 - p.flashT / 0.5f : (p.queued ? 0.5f + 0.5f * Mathf.Sin(dioJclk * 6) : 0);
                p.pulse.color = alpha(p.queued ? HV : Color.white, pulse);
                string key = $"{label}|{st}|{(dead ? 1 : 0)}|{(p.ok ? 1 : 0)}|{(dioHover == i ? 1 : 0)}|{weapon}|{(p.queued ? 1 : 0)}|{col}";
                if (key == p.keyS) continue;
                p.keyS = key;
                if (i < 3)
                {
                    p.name.text = label;
                    if (weapon != p.weapon) { p.weapon = weapon; p.icon.set("weapon", UiIcons.weaponKey(weapon), Color.white); }
                }
                p.state.text = st;
                Color badge = i == 4 ? col : dead ? hex("#4a4458") : i == 3 ? Color.white : col;
                p.disc.color = i == 3 ? K : badge;
                p.edge.color = dioHover == i && p.ok ? Color.white : K;
                p.stem.color = alpha(Color.white, p.ok || i == 4 ? 0.9f : 0.4f);
                p.badge.localScale = Vector3.one * (dioHover == i && p.ok ? 1.18f : 1);
                p.icon.baseImg.color = alpha(Color.white, p.ok || i == 4 ? 1 : 0.45f);
                if (i == 4) p.icon.tint(col);
                if (p.queue != null) p.queue.enabled = p.queued;
            }
            dioDeathMarks(cam, me);
            if (planning) dioPlanUpd(me, q);
            // the virtual cursor (pointer stays locked: mouse deltas / right stick) snaps to pins and tilts the diorama
            var inp = G.input;
            bool touch = inp != null && inp.touch.active;
            if (inp != null && !touch)
            {
                float mdx = inp.locked ? inp.mouse.dx : 0, mdy = inp.locked ? inp.mouse.dy : 0;
                float sx = 0, sy = 0;
                if (inp.pad != null) { sx = inp.padAxis(2); sy = inp.padAxis(3); if (Mathf.Sqrt(sx * sx + sy * sy) < 0.15f) sx = sy = 0; }
                if (mdx != 0 || mdy != 0 || sx != 0 || sy != 0)
                {
                    dioCx = Mathf.Clamp(dioCx + mdx / Screen.width * 1.1f + sx * dt * 0.75f, 0.02f, 0.98f);
                    dioCy = Mathf.Clamp(dioCy + mdy / Screen.height * 1.1f + sy * dt * 0.75f, 0.04f, 0.96f);
                    dioHasCursor = true;
                }
                int best = -1; float bd = 72;
                for (int i = 0; i < NPIN; i++)
                {
                    if (i == 4 || !pins[i].vis) continue;
                    float d = Mathf.Sqrt((pins[i].x - dioCx * W) * (pins[i].x - dioCx * W) + (pins[i].y - 34 - dioCy * H) * (pins[i].y - 34 - dioCy * H));
                    if (d < bd) { bd = d; best = i; }
                }
                if (best != dioHover) { dioHover = best; if (best >= 0 && k > 0.7f) G.audio?.play("ui_hover", new AudioOpts { volume = 0.4f }); }
                dioCursor.gameObject.SetActive(dioHasCursor);
                dioCursor.anchoredPosition = new Vector2(dioCx * W, H - dioCy * H);
                dioCursor.localScale = Vector3.one * (dioHover >= 0 ? 1.25f : 1);
                if (G.rig != null) G.rig.dioLook = new Vector2((dioCx - 0.5f) * 2, (dioCy - 0.55f) * 2);
                if (k > 0.7f)
                {
                    bool click = (inp.locked && inp.mouse.leftPressed) || inp.padPressed.Contains(0);
                    if (click && dioHover >= 0) dioJump(dioHover);
                    for (int i = 0; i < 4; i++) if (inp.wasPressed("Digit" + (i + 1))) pins[i].flashT = 0;
                    for (int i = 5; i < NPIN; i++) if (pins[i].vis && inp.wasPressed("Digit" + (i % 10))) pins[i].flashT = 0;
                }
            }
            // the planned-jump arc
            Pin sp0 = pins[4], hp = dioHover >= 0 ? pins[dioHover] : null; bool showArc;
            if (planning)
            {
                sp0 = pins[3];
                if (!(hp != null && hp.ok && dioHover != 3)) { hp = null; foreach (var pp in pins) if (pp.queued) { hp = pp; break; } }
                showArc = hp != null && hp.vis && sp0.vis && hp != sp0;
            }
            else showArc = hp != null && hp.vis && sp0.vis && canJump && (dioHover == 3 || hp.ok);
            if (showArc)
            {
                var a0 = new Vector2(sp0.x, sp0.y); var a1 = new Vector2(hp.x, hp.y);
                var ctlP = lobCtl(a0, a1);
                dioArc.quadCurve(a0, ctlP, a1, 9, K, 0, 1, 24);
                dioArc.quadCurve(a0, ctlP, a1, 5, col, 0, 1, 24);
                dioArc.quadDots(a0, ctlP, a1, 1.6f, 14, -dioJclk * 40, Color.white);
            }
            dioArc.end();
        }

        // the super-jump lob on screen: a quadratic bowed out to the side facing up-screen
        static Vector2 lobCtl(Vector2 a, Vector2 b)
        {
            float len = Mathf.Max(1, (b - a).magnitude);
            float nx = -(b.y - a.y) / len, ny = (b.x - a.x) / len;
            if (ny > 0 || (ny == 0 && nx < 0)) { nx = -nx; ny = -ny; }
            float lift = Mathf.Min(170, len * 0.4f + 30);
            return new Vector2((a.x + b.x) / 2 + nx * lift, (a.y + b.y) / 2 + ny * lift - lift * 0.25f);
        }

        void liveJumps(float dt, Actor me, Camera cam)
        {
            dioJpos.Clear();
            dioJclk += dt;
            float t = dioJclk;
            int n = 0;
            for (int pass = 0; pass < 2 && n < 4; pass++)
                foreach (var a in G.actors)
                {
                    if (n >= 4) break;
                    if ((pass == 0) != (a == me) || !a.alive || a.team != me.team || !superJumpInfo(a, out var jf, out var jt, out var phase, out var jk, out var je, out var home)) continue;
                    Vector3 s0 = cam.WorldToScreenPoint(ThreeSpace.toUnity(jf + Vector3.up * 0.1f)), s1 = cam.WorldToScreenPoint(ThreeSpace.toUnity(jt + Vector3.up * 0.1f));
                    if (s0.z < 0 || s1.z < 0) continue;
                    Vector2 c0 = toCanvas(s0), c1 = toCanvas(s1);
                    var A = new Vector2(c0.x, H - c0.y); var B = new Vector2(c1.x, H - c1.y);
                    var Q = lobCtl(A, B);
                    bool flight = phase == "flight", self = a == me;
                    float reach = flight ? 1 : 1 - Mathf.Pow(1 - jk, 3), done = flight ? je : 0;
                    n++;
                    if (flight) { var at = UiShape.qAt(A, Q, B, done); dioJpos[a] = new Vector2(at.x, H - at.y); }
                    Color col = G.teamColors[a.team];
                    float w = self ? 1 : 0.62f;
                    if (done > 0.002f) dioArc.quadCurve(A, Q, B, 3 * w, alpha(col, self ? 0.7f : 0.45f), 0, done, 16);
                    if (reach - done > 0.002f)
                    {
                        dioArc.quadCurve(A, Q, B, 9 * w, alpha(K, self ? 0.7f : 0.45f), done, reach, 20);
                        dioArc.quadCurve(A, Q, B, 5 * w, col, done, reach, 20);
                        dioArc.quadDots(A, Q, B, 1.6f * w, 15, -t * 40, Color.white, done, reach);
                    }
                    if (!home)
                    {
                        float pulse = 0.5f + 0.5f * Mathf.Sin(t * 9);
                        float R = (self ? 1.2f + 0.3f * pulse : 0.9f + 0.15f * pulse) * (1 + (flight ? 0 : Mathf.Pow(1 - jk, 2) * 1.8f));
                        var ring = _dioRing; ring.Clear();
                        for (int s = 0; s <= 20; s++)
                        {
                            float ang = s / 20f * Mathf.PI * 2;
                            Vector3 rp = cam.WorldToScreenPoint(ThreeSpace.toUnity(new Vector3(jt.x + Mathf.Cos(ang) * R, jt.y + 0.06f, jt.z + Mathf.Sin(ang) * R)));
                            Vector2 rc = toCanvas(rp); ring.Add(new Vector2(rc.x, H - rc.y));
                        }
                        dioArc.polyline(ring, 5 * w, K, false); dioArc.polyline(ring, 2.6f * w, self ? Color.white : col, false);
                    }
                }
        }

        void dioDeathMarks(Camera cam, Actor me)
        {
            for (int i = 0; i < 12; i++)
            {
                var e = dioDms[i]; var d = G.deathMarks[i];
                if (!d.on) { if (e.gameObject.activeSelf) e.gameObject.SetActive(false); continue; }
                Vector3 sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(new Vector3(d.x, d.y + 0.2f, d.z)));
                if (sp.z < 0) { if (e.gameObject.activeSelf) e.gameObject.SetActive(false); continue; }
                if (!e.gameObject.activeSelf) e.gameObject.SetActive(true);
                e.rectTransform.anchoredPosition = toCanvas(sp);
                e.color = alpha(G.teamColors[d.team], d.k);
                e.transform.GetChild(0).GetComponent<Image>().color = alpha(Color.white, d.k);
            }
        }

        void dioPlanUpd(Actor me, JumpPlan q)
        {
            int n = Mathf.Max(0, Mathf.CeilToInt(me.respawnTimer));
            dioPlanN.text = n.ToString();
            float frac = 1 - Mathf.Clamp01(me.respawnTimer / Mathf.Max(0.1f, PLAYER.respawnTime));
            float R = 26;
            dioPlanRing.begin(); dioPlanRing.ring(0, 0, R, 6, new Color(1, 1, 1, 0.18f)); dioPlanRing.progress(0, 0, R, 6, frac, Color.white); dioPlanRing.end();
            dioPlanT.text = q != null ? $"SUPER JUMP → {q.name}" : "RESPAWN AT BASE";
            dioPlanS.text = q != null ? "on respawn · pick BASE to clear" : "pick a teammate or beacon to Super Jump in";
            float w = 74 + Mathf.Max(dioPlanT.preferredWidth, dioPlanS.preferredWidth) + 16;
            dioPlan.place(0, 1, 0, 1, new Vector2(2.2f * u, -(dioHeadY + 7.8f * u)), new Vector2(w, 70));
        }

        void dioJump(int i)
        {
            var me = local; var m = M;
            if (me == null || m == null) return;
            var p = pins[i];
            var ctl = m.controller;
            if (!me.alive && ctl != null && m.state == "playing")
            {
                if (i != 4) { ctl.queueJump(i == 3 ? "base" : i >= 5 ? "beacon" : "ally", i == 3 ? null : p.target); p.flashT = 0; }
                return;
            }
            if (!me.canSuperJump() || !p.ok) { G.audio?.play("ui_error", new AudioOpts { volume = 0.5f }); return; }
            bool ok = false;
            if (i == 3) ok = me.superJump(G.level.spawnPads[me.team]);
            else if (i >= 5 && p.target is SubItem b) ok = G.subs.jumpToBeacon(me, b);
            else if (p.target is Actor o && o.alive && o.superJumpState == null) ok = me.superJump(o);
            p.flashT = 0;
            if (!ok) G.audio?.play("ui_error", new AudioOpts { volume = 0.5f });
            else if (G.input != null && G.input.touch.active) GameMain.instance?.touch?.clearMap();   // the jump starts: close the map latch
        }
    }
}
