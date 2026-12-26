// hud.js systems pinned to the world view: ally name tags with weapon badges (off-screen: an edge arrow; enemies your
// team has tracked get a dashed tag) — main.js _updateHud builds the markers; death markers (main.js's pooled records
// _deathPool / _addDeathMark / _ageDeathMarks: a squid-skull in the victim's ink over where anyone was splatted, scaled
// by camera distance, a teammate's name under theirs); "Yeah!" cheers over cheering players; damage direction arcs
// pointing at whoever hit you.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Inkwave.Ctx;

namespace Inkwave
{
    // main.js death-mark pool (G.deathMarks: also read by the map diorama and the minimap)
    public class DeathMark
    {
        public bool on, ally, local, vis; public int id, team; public string name = "";
        public float x, y, z, t, k, sx, sy, sc = 1, mx, my;
    }

    public static partial class G
    {
        public static readonly DeathMark[] deathMarks = mkDeathMarks();
        static DeathMark[] mkDeathMarks() { var a = new DeathMark[12]; for (int i = 0; i < a.Length; i++) a[i] = new DeathMark(); return a; }
    }

    public partial class Hud
    {
        RectTransform dmLayer, mkLayer, cheerLayer, ddLayer;
        int dmId;

        // ---------------------------------------------------------------------------------------------- death marks (pool)
        public static void addDeathMark(Actor victim)
        {
            var pool = G.deathMarks;
            DeathMark d = null;
            foreach (var o in pool) if (!o.on) { d = o; break; }
            if (d == null) { d = pool[0]; foreach (var o in pool) if (o.t > d.t) d = o; }   // all showing: recycle the oldest
            var p = victim.pos;
            d.on = true; d.id = ++G.hud.dmId; d.t = 0; d.k = 1; d.vis = false;
            d.x = p.x; d.y = Mathf.Max(p.y, PLAYER.waterY + 0.1f); d.z = p.z;   // lost at sea: on the water where they went in
            d.team = victim.team; d.name = victim.name ?? ""; d.local = victim.isLocal;
        }
        void ageDeathMarks(float dt)
        {
            float life = MATCH.deathMarkLife, fade = MATCH.deathMarkFade;
            foreach (var d in G.deathMarks)
            {
                if (!d.on) continue;
                d.t += dt;
                if (d.t >= life) { d.on = false; continue; }
                d.k = d.t > life - fade ? (life - d.t) / fade : 1;
            }
        }
        public static void clearDeathMarks() { foreach (var d in G.deathMarks) d.on = false; }

        class DmEl { public RectTransform rt, icon; public UiIcons.TwoTone tt; public Image shadow; public Text name; public Image nameBg; public bool on; public int id; public float bornT; }
        readonly DmEl[] dms = new DmEl[12];

        class MkEl { public RectTransform rt, tag, arrow; public Image bg, edge, arrowDisc, arrowTip, caret; public Text name; public UiIcons.TwoTone w; public long key = -1; public string nameS, wS; public Color col; }
        readonly MkEl[] mks = new MkEl[8];

        class CheerEl { public RectTransform rt; public Text t; public Image tail; public bool on; }
        readonly CheerEl[] cheerEls = new CheerEl[8];

        class Dd { public Actor a; public RectTransform rt; public UiIcons.TwoTone tt; public float t, px, pz, hitT; }
        readonly List<Dd> dds = new List<Dd>();

        void buildWorld()
        {
            dmLayer = UiKit.node("dms", el);
            mkLayer = UiKit.node("markers", el);
            cheerLayer = UiKit.node("cheers", el);
            ddLayer = UiKit.node("dds", el);
            for (int i = 0; i < dms.Length; i++)
            {
                var d = new DmEl { rt = UiKit.node("dm", dmLayer) };
                d.rt.place(0, 0, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
                d.shadow = img(d.rt, "shadow", UiSprites.disc, new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.42f));
                d.icon = UiKit.node("icon", d.rt);
                d.tt = two(d.icon, "hud", "deathmark", Color.white); d.tt.rt.fill();
                d.nameBg = UiKit.roundImage(d.rt, "nameBg", new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.84f), 10);
                d.name = txt(d.nameBg.transform, "", 10, Color.white); d.name.rectTransform.fill();
                d.rt.gameObject.SetActive(false);
                dms[i] = d;
            }
            for (int i = 0; i < mks.Length; i++)
            {
                var m = new MkEl { rt = UiKit.node("mk", mkLayer) };
                m.rt.place(0, 0, 0.5f, 0.5f, Vector2.zero, Vector2.zero);
                m.arrow = UiKit.node("arrow", m.rt); m.arrow.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(30, 30));
                m.arrowTip = img(m.arrow, "tip", UiIcons.glyph("next"), Color.white); m.arrowTip.rectTransform.place(1, 0.5f, 0.3f, 0.5f, Vector2.zero, new Vector2(16, 18));
                var ak = img(m.arrow, "edge", UiSprites.disc, K); ak.rectTransform.fill(-2, -2, -2, -2);
                m.arrowDisc = img(m.arrow, "disc", UiSprites.disc, Color.white); m.arrowDisc.rectTransform.fill();
                m.tag = UiKit.node("tag", m.rt);
                m.edge = UiKit.roundImage(m.tag, "edge", K, 12); m.edge.rectTransform.fill(-2, -2, -2, -2);
                m.bg = UiKit.roundImage(m.tag, "bg", Color.white, 10); m.bg.rectTransform.fill();
                m.caret = img(m.tag, "caret", UiIcons.glyph("next"), Color.white); m.caret.rectTransform.place(0.5f, 0, 0.5f, 1, new Vector2(0, 2), new Vector2(10, 10)); m.caret.rectTransform.localRotation = Quaternion.Euler(0, 0, -90);
                var wr = UiKit.node("w", m.tag); wr.place(0, 0.5f, 0, 0.5f, new Vector2(4, 0), new Vector2(22, 17));
                m.w = UiIcons.weapon(wr, "shooter", Color.white); m.w.rt.fill();
                m.name = txt(m.tag, "", 12, K, TextAnchor.MiddleLeft); m.name.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(28, 0), new Vector2(160, 18));
                m.rt.gameObject.SetActive(false);
                mks[i] = m;
            }
            for (int i = 0; i < cheerEls.Length; i++)
            {
                var c = new CheerEl { rt = UiKit.node("cheer", cheerLayer) };
                c.rt.place(0, 0, 0.5f, 0, Vector2.zero, new Vector2(64, 24));
                c.tail = img(c.rt, "tail", UiSprites.disc, Color.white); c.tail.rectTransform.place(0.34f, 0, 0.5f, 0.5f, new Vector2(0, 0), new Vector2(12, 12));
                var bg = UiKit.roundImage(c.rt, "bg", Color.white, 12); bg.rectTransform.fill();
                c.t = txt(c.rt, "YEAH!", 14, K, TextAnchor.MiddleCenter, true, 0); c.t.rectTransform.fill();
                c.rt.gameObject.SetActive(false);
                cheerEls[i] = c;
            }
        }

        // screen point (Unity screen px) → this canvas (units, origin bottom-left)
        Vector2 toCanvas(Vector3 sp) { float k = H / Mathf.Max(1, Screen.height); return new Vector2(sp.x * k, sp.y * k); }
        static Camera viewCam => GameMain.instance != null && GameMain.instance.cam != null ? GameMain.instance.cam : Camera.main;

        // ---------------------------------------------------------------------------------------------- ally markers
        void updMarkers(Match m, Actor a)
        {
            var cam = viewCam;
            int n = 0;
            bool show = a != null && cam != null && (G.rig?.mapK ?? 0) < 0.3f && m.state != "judge";
            if (show)
                foreach (var o in m.actors)
                {
                    bool tracked = o.team != a.team && o.alive && o.status.track > 0 && o.status.trackTeam == a.team;
                    if (!tracked && (o.isLocal || o.team != a.team || !o.alive)) continue;
                    if (n >= mks.Length) break;
                    Vector3 wp = new Vector3(o.pos.x, o.pos.y + o.smoothY + (o.form == "squid" ? 1.0f : 1.9f) + (o.form == "squid" ? 0 : 0.0f), o.pos.z);
                    Vector3 sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(wp));
                    bool behind = sp.z < 0;
                    Vector2 p = toCanvas(sp);
                    bool onScreen = !behind && p.x > 20 && p.x < W - 20 && p.y > 20 && p.y < H - 20;
                    float ang = 0;
                    if (!onScreen)
                    {
                        float dx = p.x - W / 2, dy = -(p.y - H / 2);   // y down, as the JS
                        if (behind) { dx = -dx; dy = -dy; }
                        ang = Mathf.Atan2(dy, dx);
                        float k = Mathf.Min((W / 2 - 40) / Mathf.Max(1e-3f, Mathf.Abs(Mathf.Cos(ang))), (H / 2 - 40) / Mathf.Max(1e-3f, Mathf.Abs(Mathf.Sin(ang))));
                        p = new Vector2(W / 2 + Mathf.Cos(ang) * k, H / 2 - Mathf.Sin(ang) * k);
                    }
                    float dist = Vector3.Distance(o.pos, a.pos);
                    float far = Mathf.Clamp01((dist - 14) / 20);
                    bool ready = o.alive && o.specialReady();
                    var el2 = mks[n++];
                    Color col = G.teamColors[o.team];
                    long key = o.GetHashCode(); key = key * 100003L + Mathf.RoundToInt(p.x); key = key * 100003L + Mathf.RoundToInt(p.y);
                    key = key * 1009 + (onScreen ? 0 : Mathf.RoundToInt(ang * 100) + 500); key = key * 64 + (onScreen ? 1 : 0) + (ready ? 2 : 0) + (tracked ? 4 : 0) + Mathf.RoundToInt(far * 10) * 8;
                    if (ready) el2.edge.color = Color.Lerp(K, Color.white, 0.7f * (0.5f - 0.5f * Mathf.Cos(t * TAU)));
                    if (el2.key == key) continue;
                    el2.key = key;
                    if (!el2.rt.gameObject.activeSelf) el2.rt.gameObject.SetActive(true);
                    string label = tracked ? $"{o.name} · TRACKED" : o.name;
                    if (el2.nameS != label) { el2.nameS = label; el2.name.text = label; }
                    if (el2.wS != o.weaponId) { el2.wS = o.weaponId; el2.w.set("weapon", UiIcons.weaponKey(o.weaponId), Color.white); }
                    if (el2.col != col) { el2.col = col; el2.bg.color = col; el2.caret.color = col; el2.arrowDisc.color = col; el2.arrowTip.color = col; el2.name.color = UiTheme.ink(col); }
                    if (!ready) el2.edge.color = tracked ? Color.white : K;
                    el2.rt.anchoredPosition = p;
                    el2.arrow.gameObject.SetActive(!onScreen);
                    el2.caret.enabled = onScreen;
                    el2.arrow.localRotation = Quaternion.Euler(0, 0, ang * Mathf.Rad2Deg);
                    float tw = 34 + el2.name.preferredWidth;
                    el2.tag.place(0.5f, 0.5f, 0.5f, onScreen ? 0 : 1, new Vector2(0, onScreen ? 9 : -20), new Vector2(tw, onScreen ? 21 : 17));
                    el2.name.fontSize = onScreen ? 12 : 10;
                    el2.tag.localScale = Vector3.one * (onScreen ? 1 - far * 0.18f : 1);
                    setAlpha(el2.rt, (1 - far * 0.45f) * (onScreen ? 1 : 0.9f));
                }
            for (int i = n; i < mks.Length; i++) if (mks[i].key != -1) { mks[i].key = -1; mks[i].rt.gameObject.SetActive(false); }
        }

        // ---------------------------------------------------------------------------------------------- cheers
        void updCheers()
        {
            var cam = viewCam;
            var list = G.specials?.cheers;
            int n = 0;
            if (list != null && cam != null)
                foreach (var c in list)
                {
                    if (n >= cheerEls.Length) break;
                    var o = c.a;
                    Vector3 sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(new Vector3(o.pos.x, o.pos.y + o.smoothY + 2.25f, o.pos.z)));
                    if (sp.z < 0) continue;
                    Vector2 p = toCanvas(sp);
                    if (p.x < -0.05f * W || p.x > 1.05f * W || p.y < -0.05f * H || p.y > 1.05f * H) continue;
                    var e = cheerEls[n++];
                    if (!e.on) { e.on = true; e.rt.gameObject.SetActive(true); }
                    float k = c.t / 1.1f;
                    float popS = k < 0.12f ? 0.4f + 0.6f * (k / 0.12f) * 1.15f : 1;
                    e.rt.anchoredPosition = new Vector2(p.x, p.y + k * 26);
                    e.rt.localScale = Vector3.one * popS;
                    e.rt.localRotation = Quaternion.Euler(0, 0, 4);
                    float o2 = k > 0.75f ? (1 - k) / 0.25f : 1;
                    setAlpha(e.rt, o2);
                    e.tail.color = G.teamColors[o.team];
                }
            for (int i = n; i < cheerEls.Length; i++) if (cheerEls[i].on) { cheerEls[i].on = false; cheerEls[i].rt.gameObject.SetActive(false); }
        }

        // ---------------------------------------------------------------------------------------------- death markers
        void updDeaths(Match m, Actor a)
        {
            var cam = viewCam;
            bool liveNow = live() && a != null && cam != null;
            for (int i = 0; i < dms.Length; i++)
            {
                var e = dms[i]; var d = G.deathMarks[i];
                if (liveNow && d.on)
                {
                    d.ally = d.team == a.team;
                    Vector3 wp = new Vector3(d.x, d.y + 0.95f, d.z);
                    float dist = Vector3.Distance(ThreeSpace.toUnity(wp), cam.transform.position);
                    Vector3 sp = cam.WorldToScreenPoint(ThreeSpace.toUnity(wp));
                    Vector2 p = toCanvas(sp);
                    d.vis = sp.z > 0 && p.x > -0.04f * W && p.x < 1.04f * W && p.y > -0.04f * H && p.y < 1.04f * H;
                    d.sx = p.x; d.sy = p.y;
                    d.sc = Mathf.Clamp(1.12f - dist / 60, 0.56f, 1);
                    if (minimap != null) { var mp = minimap.toCanvas(d.x, d.z); d.mx = mp.x / minimap.w; d.my = mp.y / minimap.h; }
                }
                bool show = liveNow && d.on && d.vis && (G.rig?.mapK ?? 0) < 0.3f;
                if (!show) { if (e.on) { e.on = false; e.rt.gameObject.SetActive(false); } continue; }
                if (!e.on) { e.on = true; e.rt.gameObject.SetActive(true); }
                if (e.id != d.id)
                {
                    e.id = d.id; e.bornT = fxTime;
                    e.tt.tint(G.teamColors[d.team]);
                    bool named = d.ally && !d.local;
                    e.name.text = named ? d.name : "";
                    e.nameBg.gameObject.SetActive(named);
                    if (named) { e.nameBg.rectTransform.place(0.5f, 0.5f, 0.5f, 1, new Vector2(0, -0.3f * u), new Vector2(e.name.preferredWidth + 14, 0.74f * u + 8)); e.name.fontSize = Mathf.RoundToInt(0.74f * u + 1); }
                }
                e.rt.anchoredPosition = new Vector2(d.sx, d.sy);
                e.rt.localScale = Vector3.one * d.sc;
                e.shadow.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(0.68f * u, 0.2f * u));
                // the icon hangs above the spot; it pops in (iw-dm-in .6 s)
                float age = fxTime - e.bornT, ik = Mathf.Clamp01(age / 0.6f);
                float isc = Mathf.LerpUnclamped(0.15f, 1, easeOutBack(ik, 2.4f));
                e.icon.place(0.5f, 0.5f, 0.5f, 0, new Vector2(0, (1 - ik) * -0.8f * u), new Vector2(3.3f * u, 3.1f * u));
                e.icon.localScale = Vector3.one * isc;
                e.icon.localRotation = Quaternion.Euler(0, 0, 14 * (1 - easeOutBack(ik, 2.4f)));
                float op = d.k * (ik < 0.45f ? ik / 0.45f : 1);
                e.tt.baseImg.color = alpha(Color.white, op); e.tt.inkImg.color = alpha(G.teamColors[d.team], op);
                e.shadow.color = new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.42f * d.k);
                if (e.nameBg.gameObject.activeSelf)
                {
                    float nk = (age - 0.15f) / 3.2f;
                    float no = nk < 0 ? 0 : nk < 0.12f ? nk / 0.12f : nk < 0.78f ? 1 : Mathf.Max(0, 1 - (nk - 0.78f) / 0.22f);
                    e.nameBg.color = new Color(14 / 255f, 11 / 255f, 22 / 255f, 0.84f * no * d.k); e.name.color = alpha(Color.white, no * d.k);
                }
            }
        }

        // ---------------------------------------------------------------------------------------------- damage direction arcs
        void addDamageDir(Actor attacker)
        {
            Dd d = null;
            foreach (var x in dds) if (x.a == attacker) { d = x; break; }
            if (d == null)
            {
                if (dds.Count >= 6) { Destroy(dds[0].rt.gameObject); dds.RemoveAt(0); }
                var rt = UiKit.node("dd", ddLayer);
                rt.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(18 * u, 18 * u));
                var glow = img(rt, "glow", icon("hud_dd_ink"), alpha(G.teamColors[attacker.team], 0.5f)); glow.rectTransform.fill(-6, -6, -6, -6);
                var tt = two(rt, "hud", "dd", light(G.teamColors[attacker.team])); tt.rt.fill();
                d = new Dd { a = attacker, rt = rt, tt = tt };
                dds.Add(d);
            }
            d.t = 0; d.hitT = 0;
            d.px = attacker.pos.x; d.pz = attacker.pos.z;
        }
        void clearDamageDirs() { foreach (var d in dds) Destroy(d.rt.gameObject); dds.Clear(); }
        void updDamageDirs(float dt)
        {
            if (dds.Count == 0) return;
            var rig = G.rig;
            // camera basis in three space: forward (sin yaw, cos yaw), right (−cos yaw, sin yaw)
            float yaw = rig != null ? rig.yaw : 0;
            Vector3 cp = rig?.camera != null ? rig.camera.position : Vector3.zero;
            float fx = Mathf.Sin(yaw), fz = Mathf.Cos(yaw), rx = -Mathf.Cos(yaw), rz = Mathf.Sin(yaw);
            for (int i = dds.Count - 1; i >= 0; i--)
            {
                var d = dds[i];
                d.t += dt; d.hitT += dt;
                if (d.t > 1.6f) { Destroy(d.rt.gameObject); dds.RemoveAt(i); continue; }
                if (d.a != null && d.a.alive) { d.px = d.a.pos.x; d.pz = d.a.pos.z; }
                float vx = d.px - cp.x, vz = d.pz - cp.z;
                float ang = Mathf.Atan2(vx * rx + vz * rz, vx * fx + vz * fz);
                float o = d.t < 1.0f ? 1 : 1 - (d.t - 1.0f) / 0.6f;
                d.rt.localRotation = Quaternion.Euler(0, 0, -ang * Mathf.Rad2Deg);
                float hk = Mathf.Clamp01(d.hitT / 0.32f);
                d.rt.localScale = Vector3.one * Mathf.LerpUnclamped(1.25f, 1, easeOutBack(hk, 2.4f));
                setAlpha(d.rt, o);
            }
        }
    }
}
