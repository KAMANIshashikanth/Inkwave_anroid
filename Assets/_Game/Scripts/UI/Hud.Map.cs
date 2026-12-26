// hud.js minimap frame (_updMap): the corner map (minimap.js textures + the live layer: spawn pads, slam / blast rings,
// super-jump landings + your team's travel lines, respawn pulses, tempest clouds, bombs with their arming blink, sub
// devices — mines and beacons only your own team's — and the Vortex Strike targets), the player dots (yours with a
// facing arrow; enemies only while visible to your team, tracked ones pinging) and the death markers. The big map opens
// only for Vortex Strike targeting (main.js: map.expanded = strikeAim); the held-map Super Jump view is the 3D diorama
// (Diorama.cs). Strike aim on the map: drag (touch) or move the mouse to slide the target, FIRE launches.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class Hud
    {
        public Minimap minimap;
        RectTransform mapRt, mapFrame, mapDotsRt, mapDmRt; Image mapDim;
        RawImage mapBase, mapInk, mapFlash; UiShape mapLive; Text mapLabel, mapTitle;
        Image mapEdge, mapRim;
        float mapT, mapV, composeAcc; int composeN;
        readonly List<RectTransform> mapDots = new List<RectTransform>();
        class DotParts { public Image fill, edge, ping, arrowInk; public RectTransform arrow; }
        readonly List<DotParts> dotParts = new List<DotParts>();
        readonly List<Image> mapDms = new List<Image>();
        Level mapLevel;

        class MapFx { public string kind; public float x, z, r, t, life; public int team; public Actor actor; }
        readonly List<MapFx> mapFx = new List<MapFx>();

        void buildMap()
        {
            mapDim = UiKit.image(el, "mapDim", new Color(10 / 255f, 8 / 255f, 18 / 255f, 0)); mapDim.rectTransform.fill(); mapDim.enabled = false;
            mapRt = UiKit.node("map", el);
            var sh = UiKit.roundImage(mapRt, "shadow", new Color(0, 0, 0, 0.35f), 1.5f * 12.8f + 4); sh.rectTransform.fill(-4, -9, -4, -1);
            mapEdge = UiKit.roundImage(mapRt, "edge", K, 1.5f * 12.8f + 4); mapEdge.rectTransform.fill(-4, -4, -4, -4);
            mapRim = UiKit.roundImage(mapRt, "rim", Color.white, 1.5f * 12.8f + 2); mapRim.rectTransform.fill(-2, -2, -2, -2);
            mapFrame = UiKit.node("frame", mapRt); mapFrame.fill();
            var mask = UiKit.roundImage(mapFrame, "mask", Color.white, 1.5f * 12.8f); mask.rectTransform.fill();
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var inner = mask.transform;
            mapBase = mkRaw(inner, "base"); mapInk = mkRaw(inner, "ink"); mapFlash = mkRaw(inner, "flash");
            mapLive = UiShape.make(inner, "live"); mapLive.rectTransform.fill();
            mapDmRt = UiKit.node("dms", inner); mapDmRt.fill();
            mapDotsRt = UiKit.node("dots", inner); mapDotsRt.fill();
            var gloss = UiKit.roundImage(inner, "gloss", new Color(1, 1, 1, 0.07f), 12); gloss.rectTransform.place(0.5f, 1, 0.5f, 1, new Vector2(0, -4), new Vector2(0, 0)); gloss.rectTransform.anchorMin = new Vector2(0.04f, 0.78f); gloss.rectTransform.anchorMax = new Vector2(0.96f, 0.97f); gloss.rectTransform.offsetMin = gloss.rectTransform.offsetMax = Vector2.zero;
            for (int i = 0; i < 12; i++)
            {
                var d = img(mapDmRt, "dm", icon("hud_deathmark_ink"), Color.white);
                d.rectTransform.place(0, 1, 0.5f, 0.5f, Vector2.zero, new Vector2(19, 18));
                var b2 = img(d.transform, "base", icon("hud_deathmark"), Color.white); b2.rectTransform.fill(); b2.transform.SetAsFirstSibling();
                d.enabled = false; b2.enabled = false;
                mapDms.Add(d);
            }
            for (int i = 0; i < 8; i++)
            {
                var d = UiKit.node("dot", mapDotsRt);
                d.place(0, 1, 0.5f, 0.5f, Vector2.zero, new Vector2(14, 14));
                var ring = img(d, "ping", UiSprites.ring, Color.white); ring.rectTransform.fill(-4, -4, -4, -4); ring.enabled = false;
                var k = img(d, "edge", UiSprites.disc, K); k.rectTransform.fill(-2, -2, -2, -2);
                img(d, "fill", UiSprites.disc, Color.white).rectTransform.fill();
                var ar = UiKit.node("arrow", d); ar.place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(20, 22));
                UiIcons.twoTone(ar, "hud", "arrow", Color.white).rt.fill();
                ar.gameObject.SetActive(false);
                d.gameObject.SetActive(false);
                mapDots.Add(d);
                dotParts.Add(new DotParts { fill = d.Find("fill").GetComponent<Image>(), edge = d.Find("edge").GetComponent<Image>(), ping = ring, arrow = ar, arrowInk = ar.GetComponentsInChildren<Image>()[1] });
            }
            mapLabel = txt(mapRt, "MAP", 11, Color.white, TextAnchor.MiddleLeft, false, 1); mapLabel.rectTransform.place(0, 1, 0, 0, new Vector2(4, 4), new Vector2(120, 16));
            // the strike legend (hud.js iw-map__legend while targeting): beside the map, clear of the special banner
            mapTitle = txt(mapRt, "VORTEX STRIKE", 2.4f * 12.8f, Color.white, TextAnchor.UpperLeft, true, 3); mapTitle.rectTransform.place(1, 1, 0, 1, new Vector2(1.6f * 12.8f, 0), new Vector2(360, 40));
            var mapSub = txt(mapTitle.transform, "Pick a spot · FIRE to launch", 14, MUTE, TextAnchor.UpperLeft, false, 1); mapSub.rectTransform.place(0, 0, 0, 1, new Vector2(2, -4), new Vector2(360, 20));
            mapTitle.gameObject.SetActive(false);
            buildDiorama();
        }
        RawImage mkRaw(Transform p, string n) { var rt = UiKit.node(n, p); var r = rt.gameObject.AddComponent<RawImage>(); r.raycastTarget = false; rt.fill(); return r; }

        void layoutMapFrame() { mapBox = default; }
        Vector4 mapBox;

        Material inkMat;
        void minimapRecolor() { if (inkMat != null) { inkMat.SetColor("_TeamA", G.teamColors[0]); inkMat.SetColor("_TeamB", G.teamColors[1]); } }

        /** a new stage layout (GameMain build): the minimap is rebuilt for it */
        public void setLevel(Level level, PaintSystem paint)
        {
            if (mapLevel == level && minimap != null) return;
            minimap?.dispose();
            mapLevel = level;
            float ppm = G.quality != null && G.quality.id == "low" ? 5 : 7;
            minimap = new Minimap(level, paint, ppm);
            mapBase.texture = minimap.baseTex;
            if (inkMat == null) inkMat = new Material(Shader.Find("Inkwave/UI/MinimapInk")) { name = "minimap-ink" };
            inkMat.SetTexture("_Paint", paint.texture);
            mapInk.material = inkMat; mapInk.texture = minimap.lookupTex;
            mapFlash.enabled = false;
            minimapRecolor();
            mapFx.Clear();
        }

        // map fx from the bus (minimap.js pushFx)
        void bindMapFx()
        {
            unsubs.Add(on("special:slam", e => pushFx(new MapFx { kind = "slam", x = e.pos.x, z = e.pos.z, team = e.actor is Actor a ? a.team : 0, r = e.radius > 0 ? e.radius : 4, life = 0.9f })));
            unsubs.Add(on("bomb:explode", e => pushFx(new MapFx { kind = "boom", x = e.pos.x, z = e.pos.z, team = Mathf.Max(0, e.team), r = e.radius > 0 ? e.radius : 3, life = 0.7f })));
            unsubs.Add(on("superjump", e => { if (e.phase == "flight" && e.actor is Actor a && a.superJumpState != null && !a.superJumpState.home) pushFx(new MapFx { kind = "jump", x = e.to.x, z = e.to.z, team = a.team, actor = a, life = 3 }); }));
            unsubs.Add(on("superjump:land", e => { foreach (var f in mapFx) if (f.kind == "jump" && f.actor == e.actor) f.life = Mathf.Min(f.life, f.t + 0.35f); }));
            unsubs.Add(on("respawn", e => { if (e.actor is Actor a && G.level != null) { var p = G.level.spawnPads[a.team]; pushFx(new MapFx { kind = "spawn", x = p.x, z = p.z, team = a.team, life = 0.8f }); } }));
        }
        void pushFx(MapFx f) { if (minimap == null || !live()) return; if (mapFx.Count > 40) mapFx.RemoveAt(0); mapFx.Add(f); }

        // ---------------------------------------------------------------------------------------------- per frame
        bool L_mapShow, L_strike; int L_mapExp = -1;
        void updMap(Match m, Actor a, float dt)
        {
            if (minimap == null || a == null) { if (mapRt.gameObject.activeSelf) mapRt.gameObject.SetActive(false); updDiorama(m, a, dt); return; }
            var sp = a.specialActive;
            bool strikeAim = sp != null && sp.id == "strike" && sp.data is Strike.State st && st.aiming;
            bool show = G.settings.minimap || strikeAim;
            if (show != L_mapShow) { L_mapShow = show; mapRt.gameObject.SetActive(show); if (!show) { mapDim.color = alpha(mapDim.color, 0); mapDim.enabled = false; } }
            minimap.viewerTeam = a.team;
            if (minimap.flip != (a.team == 1)) minimap.setViewerTeam(a.team);
            minimap.update(dt);
            updDiorama(m, a, dt);
            if (!show) return;
            if (strikeAim != L_strike)
            {
                L_strike = strikeAim;
                mapTitle.gameObject.SetActive(strikeAim);
                mapLabel.gameObject.SetActive(!strikeAim);
            }
            int target = strikeAim && m.state == "playing" ? 1 : 0;
            if (target != L_mapExp) { L_mapExp = target; if (target == 1) G.audio?.play("ui_click", new AudioOpts { volume = 0.5f }); }
            // spring (k 190, c 21)
            float acc = 190 * (target - mapT) - 21 * mapV;
            float sdt = Mathf.Min(dt, 0.05f);
            mapV += acc * sdt; mapT += mapV * sdt;
            if (Mathf.Abs(target - mapT) < 0.001f && Mathf.Abs(mapV) < 0.001f) { mapT = target; mapV = 0; }
            mapDim.color = new Color(10 / 255f, 8 / 255f, 18 / 255f, 0.6f * Mathf.Clamp01(mapT));
            mapDim.enabled = mapT > 0.005f;   // a full-screen layer: never draw it transparent
            float asp = (float)minimap.w / Mathf.Max(1, minimap.h);
            Vector2 fit(float sz) => asp >= 1 ? new Vector2(sz, sz / asp) : new Vector2(sz * asp, sz);
            Vector2 s0 = fit(14.5f * u), s1 = fit(Mathf.Min(H * 0.78f, W * 0.6f));
            float bw = Mathf.Lerp(s0.x, s1.x, mapT), bh = Mathf.Lerp(s0.y, s1.y, mapT);
            float x0 = mapOnRight ? W - 2.2f * u - s0.x : 2.2f * u;
            float x = Mathf.Lerp(x0, (W - s1.x) / 2, mapT), yTop = Mathf.Lerp(H - 2.2f * u - s0.y, (H - s1.y) / 2 + u * 1.2f, mapT);
            var box = new Vector4(x, yTop, bw, bh);
            if (box != mapBox) { mapBox = box; mapRt.place(0, 1, 0, 1, new Vector2(x, -yTop), new Vector2(bw, bh)); }
            // strike targeting: drag / mouse deltas slide the target across the map
            if (strikeAim && mapT > 0.5f && G.input != null)
            {
                float k = H / Mathf.Max(1, Screen.height), dpx = G.input.mouse.dx, dpy = G.input.mouse.dy;
                if (G.input.touch.active && GameMain.instance?.touch != null) k = H / Mathf.Max(1, Screen.height) * GameMain.instance.touch.dpScaleK;
                float cx = dpx * k / (bw / minimap.w), cy = dpy * k / (bh / minimap.h);
                float sg = minimap.flip ? -1 : 1;
                if (Mathf.Abs(cx) + Mathf.Abs(cy) > 0) G.specials?.aimMove(a, new Vector3(-cx / minimap.s * sg, 0, -cy / minimap.s * sg));
            }
            // the live layer recomposes at ~20 Hz (minimap.js MAP_COMPOSE_EVERY = 3)
            composeAcc += dt; composeN++;
            if (composeN >= 3 || mapV != 0) { composeLive(composeAcc, bw, bh, a); composeN = 0; composeAcc = 0; }
            updMapDots(m, a, bw, bh);
            updMapDeaths(bw, bh);
        }

        // canvas px → frame px
        Vector2 mp(float x, float z, float bw, float bh) { var c = minimap.toCanvas(x, z); return new Vector2(c.x * bw / minimap.w, c.y * bh / minimap.h); }

        void composeLive(float dt, float bw, float bh, Actor me)
        {
            var L = mapLive; float s = minimap.s * bw / minimap.w;   // px per metre on screen
            float t = minimap.time;
            L.begin();
            // spawn pads
            var pads = G.level.spawnPads;
            for (int team = 0; team < 2; team++)
            {
                var p = mp(pads[team].x, pads[team].z, bw, bh);
                float r = (G.level.spawnBarrier > 0 ? G.level.spawnBarrier : 4) * s * 0.62f;
                Color c = G.teamColors[team];
                L.disc(p.x, p.y, r, alpha(c, 0.28f));
                L.ring(p.x, p.y, r, 3 * bw / 300, K); L.ring(p.x, p.y, r, 1.6f * bw / 300, Color.white);
                L.disc(p.x, p.y, r * 0.45f + 1.2f, K); L.disc(p.x, p.y, r * 0.45f, c);
            }
            // transient effects
            for (int i = mapFx.Count - 1; i >= 0; i--)
            {
                var f = mapFx[i];
                f.t += dt;
                if (f.t >= f.life) { mapFx.RemoveAt(i); continue; }
                var p = mp(f.x, f.z, bw, bh);
                float k = f.t / f.life; Color col = G.teamColors[f.team];
                if (f.kind == "slam" || f.kind == "boom")
                {
                    float r = f.r * s * (0.3f + 0.7f * (1 - Mathf.Pow(1 - k, 3)));
                    L.disc(p.x, p.y, r, alpha(col, (1 - k) * 0.45f));
                    L.ring(p.x, p.y, r, f.kind == "slam" ? 2.5f : 2, alpha(Color.white, 1 - k));
                }
                else if (f.kind == "jump")
                {
                    if (f.actor != null && f.actor.superJumpState != null && f.actor.team == me.team) continue;
                    float pulse = 0.5f + 0.5f * Mathf.Sin(t * 10), r = s * (1.1f + 0.35f * pulse);
                    L.ring(p.x, p.y, r + 1, 3, K); L.ring(p.x, p.y, r, 2, col);
                    L.line(p.x - r * 1.5f, p.y, p.x - r * 0.5f, p.y, 2, col); L.line(p.x + r * 0.5f, p.y, p.x + r * 1.5f, p.y, 2, col);
                    L.line(p.x, p.y - r * 1.5f, p.x, p.y - r * 0.5f, 2, col); L.line(p.x, p.y + r * 0.5f, p.x, p.y + r * 1.5f, 2, col);
                }
                else if (f.kind == "spawn") { float r = s * (2 + 5 * k); L.ring(p.x, p.y, r, 2, alpha(Color.white, 1 - k)); }
            }
            // ink tempest clouds
            var P = G.projectiles;
            if (P != null && P.cloudList != null)
                foreach (var cl in P.cloudList)
                {
                    if (cl.group == null) continue;
                    var wp = ThreeSpace.toThree(cl.group.position);
                    var p = mp(wp.x, wp.z, bw, bh);
                    Color col = G.teamColors[cl.team];
                    float r = (Config.SPECIALS.TryGetValue("storm", out var sd) && sd.radius > 0 ? sd.radius : 3.4f) * s;
                    float left = Mathf.Max(0, 1 - cl.t / (cl.dur > 0 ? cl.dur : 6.5f));
                    L.disc(p.x, p.y, r, alpha(col, 0.22f));
                    L.dashedRing(p.x, p.y, r, 2, 4, 4, -t * 12, col);
                    L.arc(p.x, p.y, r + 3, 2.4f, -Mathf.PI / 2, -Mathf.PI / 2 + left * TAU, Color.white);
                    cloud(L, p.x, p.y - 1, s * 1.1f, col);
                }
            // bombs
            if (P != null)
                foreach (var b in P.bombs)
                {
                    var p = mp(b.pos.x, b.pos.z, bw, bh);
                    Color col = G.teamColors[Mathf.Clamp(b.team, 0, 1)];
                    if (b.kind == "storm") { cloud(L, p.x, p.y, s * 0.8f, col); continue; }
                    bool armed = b.fuse >= 0;
                    float fuse = Config.SUBS["bomb"].fuse > 0 ? Config.SUBS["bomb"].fuse : 1;
                    float k = armed ? 1 - b.fuse / fuse : 0;
                    if (armed) { float blink = 0.5f + 0.5f * Mathf.Sin(b.age * (10 + k * 30)); L.disc(p.x, p.y, (Config.SUBS["bomb"].radius > 0 ? Config.SUBS["bomb"].radius : 3) * s * (0.5f + 0.5f * k), alpha(col, 0.35f + blink * 0.4f)); }
                    float r = s * 0.62f;
                    L.disc(p.x, p.y, r + 1.5f, K); L.disc(p.x, p.y, r, col); L.disc(p.x - r * 0.3f, p.y - r * 0.3f, r * 0.3f, new Color(1, 1, 1, 0.75f));
                }
            // sub devices: your team's beacons + mines (mines stay secret), everyone's sprinklers, curtains and clouds
            var S = G.subs;
            if (S != null)
                foreach (var it in S.items)
                {
                    string st = it.state;
                    if (st == "dead" || st == "fly") continue;
                    if ((st == "beacon" || st == "mine") && it.team != me.team) continue;
                    var p = mp(it.pos.x, it.pos.z, bw, bh);
                    Color col = G.teamColors[Mathf.Clamp(it.team, 0, 1)];
                    if (st == "curtain")
                    {
                        float hw = it.sub.width / 2;
                        var pa = mp(it.pos.x + it.tan.x * hw, it.pos.z + it.tan.z * hw, bw, bh); var pb = mp(it.pos.x - it.tan.x * hw, it.pos.z - it.tan.z * hw, bw, bh);
                        L.line(pa.x, pa.y, pb.x, pb.y, s * 0.55f + 2, K, true); L.line(pa.x, pa.y, pb.x, pb.y, s * 0.55f, col, true);
                        continue;
                    }
                    if (st == "cloud" || st == "mist") { L.disc(p.x, p.y, it.sub.radius * s, alpha(st == "mist" ? hex("#6b4a8c") : col, 0.3f)); continue; }
                    float r = s * (st == "beacon" ? 0.75f : 0.55f);
                    L.disc(p.x, p.y, r + 1.5f, K);
                    if (st == "beacon") L.poly(new[] { new Vector2(p.x, p.y - r * 1.2f), new Vector2(p.x + r, p.y + r * 0.7f), new Vector2(p.x - r, p.y + r * 0.7f) }, col);
                    else L.disc(p.x, p.y, r, col);
                    if (st == "spray") L.ring(p.x, p.y, it.sub.sprayRadius * s * 0.8f, 1.5f, alpha(col, 0.5f));
                }
            // Vortex Strike targets (specials.js drawMap): the local cursor while aiming, everyone's landing rings
            foreach (var o in G.actors)
            {
                var spc = o.specialActive;
                if (spc == null || spc.id != "strike" || !(spc.data is Strike.State ss)) continue;
                if (ss.aiming && !o.isLocal) continue;
                var p = mp(ss.target.x, ss.target.z, bw, bh);
                Color col = G.teamColors[o.team];
                float r = (spc.def.radius > 0 ? spc.def.radius : 3.5f) * s;
                float pulse = 0.5f + 0.5f * Mathf.Sin(t * 8);
                L.disc(p.x, p.y, r, alpha(col, ss.aiming ? 0.2f + 0.1f * pulse : 0.32f));
                L.ring(p.x, p.y, r, 3.5f, K); L.ring(p.x, p.y, r, 2, ss.aiming ? Color.white : col);
                if (ss.aiming) { L.line(p.x - r * 1.4f, p.y, p.x - r * 0.4f, p.y, 2, Color.white); L.line(p.x + r * 0.4f, p.y, p.x + r * 1.4f, p.y, 2, Color.white); L.line(p.x, p.y - r * 1.4f, p.x, p.y - r * 0.4f, 2, Color.white); L.line(p.x, p.y + r * 0.4f, p.x, p.y + r * 1.4f, 2, Color.white); }
            }
            jumpLines(L, s, t, me, bw, bh);
            L.end();
        }

        static void cloud(UiShape L, float x, float y, float r, Color col)
        {
            L.disc(x - r * 0.55f, y + r * 0.1f, r * 0.55f + 1.5f, K); L.disc(x + r * 0.55f, y + r * 0.1f, r * 0.5f + 1.5f, K); L.disc(x, y - r * 0.25f, r * 0.7f + 1.5f, K);
            L.disc(x - r * 0.55f, y + r * 0.1f, r * 0.55f, col); L.disc(x + r * 0.55f, y + r * 0.1f, r * 0.5f, col); L.disc(x, y - r * 0.25f, r * 0.7f, col);
            L.disc(x - r * 0.15f, y - r * 0.45f, r * 0.25f, new Color(1, 1, 1, 0.6f));
        }

        // super jumps in progress on your team: a travel line take-off → landing, dots streaming toward the landing ahead
        // of the jumper, the flown part a thin trail; a landing ring closing in while charging. Yours bold.
        public static bool superJumpInfo(Actor a, out Vector3 from, out Vector3 to, out string phase, out float k, out float e, out bool home)
        {
            from = to = default; phase = ""; k = e = 0; home = false;
            var s = a?.superJumpState;
            if (s == null) return false;
            if (s.phase == "flight") { from = s.from; to = s.to; }
            else
            {
                if (s.target is Actor ta) to = ta.jumpAnchor(); else if (s.target is Vector3 v) to = v; else return false;
                from = a.pos;
            }
            bool flight = s.phase == "flight";
            phase = flight ? "flight" : "charge";
            k = Mathf.Clamp01(flight ? s.t / (s.dur > 0 ? s.dur : 1) : s.t / 0.75f);
            e = flight ? (k < 0.5f ? 2 * k * k : 1 - Mathf.Pow(-2 * k + 2, 2) / 2) : 0;
            home = s.home;
            return true;
        }
        void jumpLines(UiShape L, float s, float t, Actor me, float bw, float bh)
        {
            foreach (var a in G.actors)
            {
                if (!a.alive || a.team != me.team || !superJumpInfo(a, out var jf, out var jt, out var phase, out var jk, out var je, out var home)) continue;
                var A = mp(jf.x, jf.z, bw, bh); var B = mp(jt.x, jt.z, bw, bh);
                float dx = B.x - A.x, dy = B.y - A.y, len = Mathf.Sqrt(dx * dx + dy * dy);
                bool self = a.isLocal; Color col = G.teamColors[a.team]; float w = self ? 1 : 0.62f;
                bool flight = phase == "flight";
                float pulse = 0.5f + 0.5f * Mathf.Sin(t * 10), lk = flight ? 0 : Mathf.Pow(1 - jk, 2);
                float r = home ? 0 : s * (self ? 4.6f + 0.6f * pulse : 4.4f + 0.3f * pulse) * (1 + lk * 1.3f);
                float done = flight ? je : 0;
                float reach = Mathf.Max(done, Mathf.Min(flight ? 1 : 1 - Mathf.Pow(1 - jk, 3), 1 - (r * 0.9f) / Mathf.Max(1, len)));
                Vector2 P0 = A + new Vector2(dx, dy) * done, R = A + new Vector2(dx, dy) * reach;
                if (len > 2)
                {
                    if (done > 0.002f) L.line(A.x, A.y, P0.x, P0.y, 0.85f * s * w, alpha(col, self ? 0.7f : 0.4f), true);
                    if (reach - done > 0.002f)
                    {
                        L.line(P0.x, P0.y, R.x, R.y, 2.7f * s * w, alpha(K, self ? 0.62f : 0.4f), true);
                        float gap = 3.1f * s * w;
                        L.quadDots(P0, (P0 + R) / 2, R, 0.78f * s * w, gap, len * done - t * 5.5f * s, self ? Color.white : col);
                    }
                }
                if (!home)
                {
                    L.disc(B.x, B.y, r, alpha(col, self ? 0.22f : 0.12f));
                    L.ring(B.x, B.y, r, (self ? 1.15f : 0.7f) * s, alpha(K, self ? 1 : 0.7f));
                    L.ring(B.x, B.y, r, (self ? 0.6f : 0.36f) * s, alpha(self ? Color.white : col, self ? 1 : 0.7f));
                    if (self)
                    {
                        float a0 = r * 1.12f, a1 = r * 1.5f;
                        L.line(B.x - a1, B.y, B.x - a0, B.y, 0.95f * s, K); L.line(B.x + a0, B.y, B.x + a1, B.y, 0.95f * s, K); L.line(B.x, B.y - a1, B.x, B.y - a0, 0.95f * s, K); L.line(B.x, B.y + a0, B.x, B.y + a1, 0.95f * s, K);
                        L.line(B.x - a1, B.y, B.x - a0, B.y, 0.48f * s, col); L.line(B.x + a0, B.y, B.x + a1, B.y, 0.48f * s, col); L.line(B.x, B.y - a1, B.x, B.y - a0, 0.48f * s, col); L.line(B.x, B.y + a0, B.x, B.y + a1, 0.48f * s, col);
                    }
                }
            }
        }

        void updMapDots(Match m, Actor me, float bw, float bh)
        {
            int n = 0;
            foreach (var o in m.actors)
            {
                if (!o.alive) continue;
                bool tracked = o.team != me.team && o.status.track > 0 && o.status.trackTeam == me.team;
                if (o.team != me.team && !o.isLocal && o.anim.form == "swim" && !tracked) continue;   // submerged enemies are hidden
                if (n >= mapDots.Count) break;
                var d = mapDots[n++];
                if (!d.gameObject.activeSelf) d.gameObject.SetActive(true);
                var p = mp(o.pos.x, o.pos.z, bw, bh);
                d.anchoredPosition = new Vector2(p.x, -p.y);
                float sz = o.isLocal ? 16 : 12;
                d.sizeDelta = new Vector2(sz, sz);
                var dp = dotParts[n - 1];
                var fill = dp.fill;
                fill.color = G.teamColors[o.team];
                var ar = dp.arrow;
                if (ar.gameObject.activeSelf != o.isLocal) ar.gameObject.SetActive(o.isLocal);
                if (o.isLocal) { ar.localRotation = Quaternion.Euler(0, 0, -((-o.yaw + (minimap.flip ? Mathf.PI : 0)) * Mathf.Rad2Deg)); dp.arrowInk.color = G.teamColors[o.team]; fill.enabled = false; dp.edge.enabled = false; }
                else { fill.enabled = true; dp.edge.enabled = true; }
                var ping = dp.ping;
                ping.enabled = tracked;
                if (tracked) { float k = (minimap.time % 1f); ping.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.5f, 1.6f, k); ping.color = alpha(G.teamColors[o.team], 1 - k); }
            }
            for (int i = n; i < mapDots.Count; i++) if (mapDots[i].gameObject.activeSelf) mapDots[i].gameObject.SetActive(false);
        }

        void updMapDeaths(float bw, float bh)
        {
            for (int i = 0; i < mapDms.Count; i++)
            {
                var e = mapDms[i]; var d = G.deathMarks[i];
                var b2 = e.transform.GetChild(0).GetComponent<Image>();
                if (!d.on) { if (e.enabled) { e.enabled = false; b2.enabled = false; } continue; }
                e.enabled = true; b2.enabled = true;
                e.rectTransform.anchoredPosition = new Vector2(Mathf.Clamp01(d.mx) * bw, -Mathf.Clamp01(d.my) * bh);
                e.rectTransform.localScale = Vector3.one * (mapT > 0.5f ? 1.35f : 1);
                e.color = alpha(G.teamColors[d.team], d.k); b2.color = alpha(Color.white, d.k);
            }
        }

        // ---------------------------------------------------------------------------------------------- zones (Task 16)
        void buildZoneCounters() { }
        void layoutZoneCounters(float tw, float th, float yTop) { }
        void bindZones() { bindMapFx(); }
        void startZonesHud(Match m) { zonesKO = -1; }
        float zonesKO = -1;
    }
}
