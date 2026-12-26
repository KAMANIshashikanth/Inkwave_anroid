// Port of src/game/showcase.js (Task 15): the studio overlay drawn over the live arena for the loadout screen (one
// squidkid on the ink-dipped pedestal), the locker (same pedestal, closer framing, drag to spin, look changes with a
// reaction) and the results (your team on a tiered ink podium: a confetti storm and ink bombs on a win, a cool drizzle
// and slumped kids on a defeat).
// Rendering: a studio camera (its own layer) renders into a transparent RenderTexture shown by a RawImage just under the
// menu canvas, with a lens shift that puts the subject in the free part of the screen (showcase.js measures the DOM
// for that; the uGUI menus pass it in). The kids are the game's Character (Character.cs), parented to a studio root under
// the three-space world far below the stage (no physics, so no foot IK). The grade pass skips the studio camera
// (StageGrade.skipCamera) so the texture keeps its alpha.
// Geometry: the pedestal drum (bevelled top, groove, flange) and its ink coat (a glossy cap with drips) are built here
// from showcase.js's PED / DRUM dimensions. Simplified: no ink crowns / bubbles / contact shadows and no studio rim
// lights (the kid shader takes the scene's sun + ambient).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class Showcase : MonoBehaviour
    {
        public static Showcase I;
        public const int LAYER = 30;
        const float TAU = Mathf.PI * 2;
        static readonly Vector3 STUDIO = new Vector3(0, -300, 0);   // three space, far under every stage

        // showcase.js dimensions (metres)
        const float PED_R = 0.64f, PED_BEVEL = 0.09f, PED_INK = 0.014f, DRUM_INK = 0.013f, CHAR_H = 1.62f;
        struct Slot { public float x, z, R, top, yaw; }
        static readonly Slot[] SLOTS =
        {
            new Slot { x = 0, z = 0, R = 0.7f, top = 0.72f, yaw = 0 },
            new Slot { x = -1.34f, z = -0.14f, R = 0.63f, top = 0.46f, yaw = 0.2f },
            new Slot { x = 1.34f, z = -0.14f, R = 0.63f, top = 0.46f, yaw = -0.2f },
            new Slot { x = 2.55f, z = -0.36f, R = 0.56f, top = 0.22f, yaw = -0.34f },
        };

        Camera cam; RenderTexture rt; RawImage img; Canvas canvas;
        Transform studio;
        Material bodyMat, inkMat, fxMat;
        GameObject pedestal; readonly List<GameObject> drums = new List<GameObject>();
        readonly List<Character> chars = new List<Character>();
        readonly List<AnimState> anims = new List<AnimState>();
        public string mode;           // 'loadout' | 'locker' | 'results' | null
        string lastMode; float outT, fadeIn;
        float t; Color color = new Color(1, 0.54f, 0.08f);
        bool won;
        // pedestal state
        string phase, weapon, hopWeapon; float spin, spinVel, sinceDrag = 99, hopT = -99, landT = -99, emT0; bool emerged;
        CharacterStyle.Style style;
        class Look { public CharacterStyle.Style style; public string cause, kind; public float t0, spin; public bool swapped, landed, dove; }
        Look look, lookNext; float danceBack = -1;
        bool dragging; float dragX;
        // framing: the free screen area's centre (fractions of the screen) and the subject's height on screen
        public Vector2 focus = new Vector2(0.78f, 0.5f);
        float shotT = 9; string shotFrom;
        // results
        readonly List<float> landAt = new List<float>(); readonly List<bool> landed = new List<bool>();
        int cannon; float confRate;

        public static Showcase ensure()
        {
            if (I != null) return I;
            var go = new GameObject("Showcase");
            I = go.AddComponent<Showcase>();
            I.build();
            return I;
        }

        void build()
        {
            studio = ThreeSpace.create("showcase-studio").transform;
            studio.localPosition = STUDIO;
            var camGo = new GameObject("ShowcaseCamera");
            cam = camGo.AddComponent<Camera>();
            cam.cullingMask = 1 << LAYER;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.allowHDR = false; cam.allowMSAA = true;
            cam.enabled = false;
            var cd = camGo.AddComponent<UniversalAdditionalCameraData>();
            cd.renderPostProcessing = false; cd.renderShadows = true; cd.antialiasing = AntialiasingMode.None;
            StageGrade.skipCamera = cam;
            // the overlay: a RawImage under the menus (20) and over the HUD (10) / touch layer (15)
            var cgo = new GameObject("ShowcaseCanvas");
            canvas = cgo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 19;
            var rgo = new GameObject("img", typeof(RectTransform));
            rgo.transform.SetParent(cgo.transform, false);
            img = rgo.AddComponent<RawImage>(); img.raycastTarget = false;
            var irt = (RectTransform)rgo.transform; irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one; irt.offsetMin = irt.offsetMax = Vector2.zero;
            canvas.enabled = false;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            bodyMat = new Material(lit) { name = "showcase-body" };
            bodyMat.SetColor("_BaseColor", hex("#f2ede4")); bodyMat.SetFloat("_Smoothness", 0.35f);
            inkMat = new Material(lit) { name = "showcase-ink" };
            inkMat.SetFloat("_Smoothness", 0.92f);
            fxMat = new Material(Shader.Find("Inkwave/Debug/VertexColorLit") ?? lit) { name = "showcase-confetti" };
            fxMesh = new Mesh { name = "showcase-confetti" }; fxMesh.MarkDynamic();
            fxGo = ThreeSpace.create("confetti", studio);
            fxGo.AddComponent<MeshFilter>().sharedMesh = fxMesh;
            var fr = fxGo.AddComponent<MeshRenderer>(); fr.sharedMaterial = fxMat; fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fxGo.layer = LAYER;
        }

        void ensureRT()
        {
            int w = Mathf.Max(64, Screen.width), h = Mathf.Max(64, Screen.height);
            if (G.input != null && G.input.touch.active) { w = Mathf.RoundToInt(w * 0.75f); h = Mathf.RoundToInt(h * 0.75f); }   // phones: 3/4 res
            if (rt != null && rt.width == w && rt.height == h) return;
            if (rt != null) { cam.targetTexture = null; rt.Release(); Destroy(rt); }
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "showcase", antiAliasing = G.input != null && G.input.touch.active ? 2 : 4 };
            rt.Create();
            cam.targetTexture = rt;
            img.texture = rt;
        }

        // ------------------------------------------------------------------------------------------ geometry
        // a lathe around +y from a (radius, y) profile, top to bottom
        static Mesh lathe(List<Vector2> prof, int segs, string name)
        {
            var v = new List<Vector3>(); var tri = new List<int>();
            for (int i = 0; i <= segs; i++)
            {
                float a = i * TAU / segs, c = Mathf.Cos(a), s = Mathf.Sin(a);
                foreach (var p in prof) v.Add(new Vector3(c * p.x, p.y, s * p.x));
            }
            int n = prof.Count;
            for (int i = 0; i < segs; i++)
                for (int j = 0; j < n - 1; j++)
                {
                    int a = i * n + j, b = (i + 1) * n + j;
                    tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1);
                }
            var m = new Mesh { name = name }; m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
        // the drum body: a bevelled top, a groove, a flange, down out of shot
        static Mesh drumMesh(float R, float bevel, float grooveY, float flangeY, float flangeOut, float bottom)
        {
            var p = new List<Vector2> { new Vector2(0, 0) };
            for (int i = 0; i <= 6; i++) { float a = i / 6f * Mathf.PI / 2; p.Add(new Vector2(R - bevel + Mathf.Sin(a) * bevel, -bevel + Mathf.Cos(a) * bevel)); }
            p.Add(new Vector2(R, grooveY + 0.01f)); p.Add(new Vector2(R - 0.022f, grooveY + 0.006f)); p.Add(new Vector2(R - 0.022f, grooveY - 0.006f)); p.Add(new Vector2(R, grooveY - 0.01f));
            p.Add(new Vector2(R, flangeY + 0.02f)); p.Add(new Vector2(R + flangeOut, flangeY)); p.Add(new Vector2(R + flangeOut, flangeY - 0.06f)); p.Add(new Vector2(R + 0.02f, flangeY - 0.08f));
            p.Add(new Vector2(R + 0.02f, bottom));
            return lathe(p, 96, "showcase-drum");
        }
        // the ink coat: a cap a hair over the top, rolling over the bevel, plus drips down the side
        static Mesh inkMesh(float R, float bevel, float ink, int seed, int nDrips)
        {
            var p = new List<Vector2> { new Vector2(0, ink) };
            for (int i = 0; i <= 6; i++) { float a = i / 6f * Mathf.PI / 2; p.Add(new Vector2(R - bevel + Mathf.Sin(a) * (bevel + ink), -bevel + Mathf.Cos(a) * (bevel + ink))); }
            p.Add(new Vector2(R + ink, -bevel - 0.03f)); p.Add(new Vector2(R + ink * 0.3f, -bevel - 0.045f));
            var cap = lathe(p, 96, "showcase-ink");
            var v = new List<Vector3>(cap.vertices); var tri = new List<int>(cap.triangles);
            var rng = Ctx.rng(seed);
            for (int d = 0; d < nDrips; d++)
            {
                float a = rng() * TAU, w = Mathf.Lerp(0.036f, 0.07f, rng()), L = rng() < 0.3f ? Mathf.Lerp(0.18f, 0.3f, rng()) : Mathf.Lerp(0.05f, 0.14f, rng());
                float r = R + ink * 0.6f, y0 = -bevel - 0.02f;
                int b = v.Count; const int N = 6;
                for (int k = 0; k <= N; k++)
                {
                    float f = k / (float)N, ww = w * (k == N ? 0.35f : 1 - 0.25f * f), y = y0 - L * f;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float aa = a + s * ww / (2 * r);
                        v.Add(new Vector3(Mathf.Cos(aa) * r, y, Mathf.Sin(aa) * r));
                    }
                    float am = a; v.Add(new Vector3(Mathf.Cos(am) * (r + w * 0.22f), y, Mathf.Sin(am) * (r + w * 0.22f)));
                }
                for (int k = 0; k < N; k++)
                {
                    int i0 = b + k * 3, i1 = i0 + 3;
                    tri.Add(i0); tri.Add(i0 + 2); tri.Add(i1); tri.Add(i1); tri.Add(i0 + 2); tri.Add(i1 + 2);
                    tri.Add(i0 + 2); tri.Add(i0 + 1); tri.Add(i1 + 2); tri.Add(i1 + 2); tri.Add(i0 + 1); tri.Add(i1 + 1);
                }
            }
            var m = new Mesh { name = "showcase-inkcoat" }; m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
        GameObject mkPart(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = ThreeSpace.create(name, parent);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.layer = LAYER;
            return go;
        }
        GameObject buildPedestal()
        {
            var g = ThreeSpace.create("pedestal", studio);
            g.layer = LAYER;
            mkPart("body", g.transform, drumMesh(PED_R, PED_BEVEL, -0.235f, -0.5f, 0.075f, -3f), bodyMat);
            mkPart("ink", g.transform, inkMesh(PED_R, PED_BEVEL, PED_INK, 5, 14), inkMat);
            return g;
        }
        GameObject buildDrum(Slot S, int i)
        {
            var g = ThreeSpace.create("drum" + i, studio);
            g.layer = LAYER;
            mkPart("body", g.transform, drumMesh(S.R, 0.09f, -0.2f, -0.44f, 0.065f, -3.2f), bodyMat);
            mkPart("ink", g.transform, inkMesh(S.R, 0.09f, DRUM_INK, 9 + i, 8), inkMat);
            return g;
        }

        static void setLayer(Transform t)
        {
            t.gameObject.layer = LAYER;
            for (int i = 0; i < t.childCount; i++) setLayer(t.GetChild(i));
        }
        static AnimState anim() => new AnimState { grounded = true, form = "kid", ink = 1 };

        Character mkChar(string weaponId, CharacterStyle.Style st, string name)
        {
            var c = new Character(color, weaponId ?? "shooter", st?.Clone(), name, false);
            c.root.SetParent(studio, false);
            setLayer(c.root);
            return c;
        }

        void clearChars()
        {
            foreach (var c in chars) c.dispose();
            chars.Clear(); anims.Clear(); landAt.Clear(); landed.Clear();
            parts.Clear();
        }

        // ------------------------------------------------------------------------------------------ API
        static CharacterStyle.Style profileStyle() => G.profile?.style != null ? G.profile.style.Clone() : new CharacterStyle.Style();

        public void showLoadout(string weaponId, Color col, CharacterStyle.Style st = null) => showPedestal("loadout", weaponId, col, st);
        public void showLocker(CharacterStyle.Style st, Color col, string weaponId = null) => showPedestal("locker", weaponId ?? weapon ?? G.profile?.weapon ?? "shooter", col, st);

        void showPedestal(string m, string weaponId, Color col, CharacterStyle.Style st)
        {
            var lk = st != null ? st.Clone() : profileStyle();
            bool onStage = (mode == "loadout" || mode == "locker") && chars.Count > 0;
            bool resume = !onStage && outT > 0 && (lastMode == "loadout" || lastMode == "locker") && chars.Count > 0;
            bool fresh = !onStage && !resume;
            if (resume) outT = 0;
            color = col;
            inkMat.SetColor("_BaseColor", col);
            if (fresh)
            {
                clearChars();
                foreach (var d in drums) d.SetActive(false);
                if (pedestal == null) pedestal = buildPedestal();
                pedestal.SetActive(true);
                var c = mkChar(weaponId, lk, "preview");
                chars.Add(c); var a = anim(); a.grounded = false; anims.Add(a);
                style = lk; look = lookNext = null; danceBack = -1;
                t = 0; fadeIn = 0; emT0 = 0; spin = 0; spinVel = 0; sinceDrag = 99; hopT = -99; hopWeapon = null;
                phase = "emerge"; landT = -99; emerged = false; weapon = weaponId;
                shotFrom = null;
            }
            else if (mode != m) { shotFrom = (mode == "loadout" || mode == "locker") ? mode : lastMode; shotT = 0; }
            mode = m; lastMode = m;
            enable(true);
            var ch = chars[0];
            ch.setColor(col);
            if (!fresh)
            {
                if (weaponId != weapon) { weapon = weaponId; hopWeapon = weaponId; hopT = t; if (phase == "pose") phase = "hop"; }
                if (st != null && !same(lk, look?.style ?? style)) setStyle(lk, "swap");
            }
        }

        static bool same(CharacterStyle.Style a, CharacterStyle.Style b) => a != null && b != null && a.hair == b.hair && a.skin == b.skin && a.outfit == b.outfit && a.eyes == b.eyes && a.hat == b.hat && a.brows == b.brows;

        /** Change the pedestal kid's look with a reaction. cause: 'hair' | 'eyes' | 'skin' | 'outfit' | 'preset' | 'random'. */
        public void setStyle(CharacterStyle.Style st, string cause = "swap")
        {
            var lk = st.Clone();
            if (!(mode == "loadout" || mode == "locker") || chars.Count == 0) { style = lk; return; }
            var want = lookNext?.style ?? look?.style ?? style;
            if (same(lk, want)) return;
            string kind = cause == "preset" || cause == "random" ? "dip" : "pop";
            var L = look;
            if (L != null && !L.swapped) { L.style = lk; if (kind == "dip" && L.kind == "pop") L.kind = "dip"; L.cause = cause; return; }
            if (L != null || phase != "pose") { lookNext = new Look { style = lk, cause = cause, kind = kind }; return; }
            startLook(lk, cause, kind);
        }
        void startLook(CharacterStyle.Style st, string cause, string kind)
        {
            float sp = cause == "outfit" ? TAU : cause == "hair" ? -TAU : 0;
            look = new Look { style = st, cause = cause, kind = kind, t0 = t, spin = sp };
            danceBack = -1;
            if (kind == "dip") { phase = "dip"; chars[0].trigger("jump"); }
        }
        Character swapChar(CharacterStyle.Style st, string dance = "lobby_pose")
        {
            var old = chars[0];
            var c = mkChar(weapon, st, "preview");
            c.root.localPosition = old.root.localPosition; c.root.localRotation = old.root.localRotation; c.root.localScale = old.root.localScale;
            if (dance != null)
            {
                c.setDance(dance);
                var a = anims[0]; bool g = a.grounded;
                for (int i = 0; i < 16; i++) { a.time += 0.05f; c.update(0.05f, a); }
                a.grounded = g;
            }
            old.dispose();
            chars[0] = c;
            style = st.Clone();
            return c;
        }

        /** results: your team on the podium (styles[0] = you on the centre top tier) */
        public void showResults(bool win, Color col, List<(string weapon, CharacterStyle.Style style, string name)> kids)
        {
            clearChars();
            if (pedestal != null) pedestal.SetActive(false);
            while (drums.Count < SLOTS.Length) drums.Add(buildDrum(SLOTS[drums.Count], drums.Count));
            mode = "results"; lastMode = "results";
            won = win; t = 0; fadeIn = 0; cannon = 0;
            color = col; inkMat.SetColor("_BaseColor", col);
            int n = Mathf.Min(kids.Count, SLOTS.Length);
            for (int i = 0; i < drums.Count; i++) drums[i].SetActive(i < Mathf.Max(1, n));
            for (int i = 0; i < n; i++)
            {
                var S = SLOTS[i];
                var c = mkChar(kids[i].weapon, kids[i].style, kids[i].name);
                var a = anim();
                c.root.localRotation = Quaternion.Euler(0, S.yaw * Mathf.Rad2Deg, 0);
                if (!won) { c.setDance("defeat"); for (int k = 0; k < i * 7 + 3; k++) { a.time += 0.1f; c.update(0.1f, a); } }
                else c.root.gameObject.SetActive(false);
                chars.Add(c); anims.Add(a);
                landAt.Add(won ? 0.46f + i * 0.13f + (i == 3 ? 0.05f : 0) : -1);
                landed.Add(!won);
            }
            enable(true);
        }

        public void hide()
        {
            if (mode == null) return;
            if (chars.Count > 0) { lastMode = mode; outT = 0.2f; }
            mode = null;
        }

        void enable(bool on)
        {
            if (on) ensureRT();
            cam.enabled = on; canvas.enabled = on;
        }

        // ------------------------------------------------------------------------------------------ per frame
        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            string m = mode;
            if (m == null && outT > 0)
            {
                outT -= dt;
                if (outT <= 0) { clearChars(); if (pedestal != null) pedestal.SetActive(false); foreach (var d in drums) d.SetActive(false); updParts(0); enable(false); return; }
                m = lastMode;
            }
            if (m == null || chars.Count == 0) { if (cam.enabled) enable(false); return; }
            ensureRT();
            t += dt; shotT += dt;
            fadeIn = Mathf.Min(1, fadeIn + dt / 0.25f);
            float op = mode != null ? 1 - Mathf.Pow(1 - fadeIn, 3) : Mathf.Clamp01(outT / 0.2f);
            img.color = new Color(1, 1, 1, op);
            if (m == "loadout" || m == "locker") { updDrag(dt); updPedestal(dt); cameraPedestal(m); }
            else { updResults(dt); cameraResults(); }
            updParts(dt);
            if ((Time.frameCount & 31) == 0) foreach (var c in chars) setLayer(c.root);   // (weapon / prop models attach lazily)
        }

        // turntable drag: a finger / the mouse on the free (right) part of the screen
        void updDrag(float dt)
        {
            var ms = UnityEngine.InputSystem.Mouse.current;
            var ts = UnityEngine.InputSystem.Touchscreen.current;
            bool down = false; float x = 0;
            if (ts != null && ts.primaryTouch.press.isPressed) { down = true; x = ts.primaryTouch.position.ReadValue().x; }
            else if (ms != null && ms.leftButton.isPressed) { down = true; x = ms.position.ReadValue().x; }
            if (down && !dragging && x > Screen.width * 0.6f) { dragging = true; dragX = x; spinVel = 0; }
            if (!down) dragging = false;
            if (dragging)
            {
                float dx = (x - dragX) / Mathf.Max(1, Screen.dpi > 0 ? Screen.dpi / 96f : 1);
                spin += dx * 0.011f;
                spinVel = Mathf.Lerp(spinVel, dx * 0.011f / Mathf.Max(0.008f, dt), 0.5f);
                dragX = x; sinceDrag = 0;
            }
        }

        static float c01(float x) => x < 0 ? 0 : x > 1 ? 1 : x;
        static float eOut3(float x) { x = 1 - c01(x); return 1 - x * x * x; }
        static float eInOut(float x) { x = c01(x); return x * x * x * (x * (x * 6 - 15) + 10); }
        static float backOut(float x, float k = 1.70158f) { x = c01(x) - 1; return 1 + x * x * ((k + 1) * x + k); }
        static float wobble(float x, float f = 17, float z = 7) => x < 0 ? 0 : Mathf.Exp(-x * z) * Mathf.Sin(x * f);
        static float sstep(float a, float b, float x) { float k = c01((x - a) / (b - a)); return k * k * (3 - 2 * k); }

        void updPedestal(float dt)
        {
            float stageY = -0.95f * (1 - backOut(t / 0.6f, 1.25f));
            pedestal.transform.localPosition = new Vector3(0, stageY, 0);
            if (!dragging)
            {
                spin += spinVel * dt;
                spinVel *= Mathf.Exp(-3.4f * dt);
                sinceDrag += dt;
                if (sinceDrag > 2.4f && Mathf.Abs(spinVel) < 0.35f) spin = damp(spin, Mathf.Round(spin / TAU) * TAU, 1.1f, dt);
            }
            float sway = 0.17f * Mathf.Sin((t - 1.6f) * 0.5f) * sstep(1.6f, 4, t);
            float yawStage = spin + sway;
            pedestal.transform.localRotation = Quaternion.Euler(0, yawStage * Mathf.Rad2Deg, 0);
            var c = chars[0]; var a = anims[0];
            float y = 0, sy = 1, twirl = 0, vy = 0; bool air = false;
            var L = look;
            if (phase == "dip" && L != null)
            {
                float tl = t - L.t0, ant = 0.09f, T = 0.4f, Hh = 0.22f, y1 = -1.5f;
                if (tl < ant) sy = 1 - 0.12f * Mathf.Sin(Mathf.PI * 0.5f * tl / ant);
                else
                {
                    float x = Mathf.Min(1, (tl - ant) / T);
                    float b = 2 * Hh + 2 * Mathf.Sqrt(Hh * Hh - Hh * y1), aa = y1 - b;
                    y = aa * x * x + b * x; vy = (2 * aa * x + b) / T; air = true;
                    twirl = 1.2f * eInOut(x);
                    a.form = x > 0.3f ? "squid" : "kid";
                    sy = 1 + 0.12f * c01(vy / 3) - 0.06f * c01(-vy / 6);
                    if (!L.dove && y < 0 && vy < 0) { L.dove = true; burst(0, PED_INK, 0, 18, 1.1f); G.audio?.play("squid_in", new AudioOpts { volume = 0.7f }); }
                    if (x >= 1)
                    {
                        c = swapChar(L.style, null);
                        a.form = "kid"; a.grounded = false;
                        L.swapped = true;
                        phase = "emerge"; emT0 = t - 0.02f; emerged = false;
                        y = y1; air = true; twirl = 0;
                    }
                }
            }
            if (phase == "emerge")
            {
                float t0 = 0.12f, y0 = -1.45f, tp = 0.4f, peak = 0.3f;
                float g = 2 * (peak - y0) / (tp * tp), v0 = g * tp;
                float te = t - emT0 - t0;
                if (te < 0) { y = y0; air = true; }
                else
                {
                    y = y0 + v0 * te - 0.5f * g * te * te; vy = v0 - g * te; air = true;
                    if (!emerged && y > 0) { emerged = true; burst(0, PED_INK, 0, 22, 1.25f); c.trigger("jump"); if (L != null) G.audio?.play("squid_out", new AudioOpts { volume = 0.7f }); }
                    if (te > tp && y <= 0)
                    {
                        y = 0; air = false; phase = "pose"; landT = t;
                        c.trigger("land", 7);
                        burst(0, PED_INK, 0, 12, 0.7f);
                        if (L != null && L.kind == "dip") { c.setDance("victory"); danceBack = t + 1.7f; sparkle(14); look = null; }
                        else c.setDance("lobby_pose");
                    }
                    sy = 1 + 0.16f * c01(vy / 7);
                }
                twirl = -0.6f * (1 - eOut3(c01(te / 0.55f)));
            }
            else if (phase == "hop")
            {
                float tw = t - hopT, ant = 0.075f, T = 0.46f, Hh = 0.3f;
                if (tw < ant) sy = 1 - 0.1f * Mathf.Sin(Mathf.PI * 0.5f * tw / ant);
                else if (tw < ant + T)
                {
                    float x = (tw - ant) / T;
                    y = 4 * Hh * x * (1 - x); vy = 4 * Hh * (1 - 2 * x) / T; air = true;
                    twirl = TAU * eInOut(x);
                    sy = 1 + 0.12f * c01(vy / 3) - 0.04f * c01(-vy / 3);
                    if (hopWeapon != null && x > 0.12f) { c.setWeapon(hopWeapon); setLayer(c.root); hopWeapon = null; c.setDance(null); c.trigger("jump"); }
                }
                else { phase = "pose"; landT = t; c.trigger("land", 6); c.setDance("lobby_pose"); burst(0, PED_INK, 0, 16, 1.0f); }
            }
            if (phase == "pose")
            {
                float tl = t - landT;
                sy = 1 - 0.13f * wobble(tl, 15, 6.5f);
                if (L != null && L.kind == "pop")
                {
                    float lt = t - L.t0, ant = 0.085f, T = 0.34f, Hh = L.cause == "outfit" ? 0.2f : 0.13f;
                    if (lt < ant) { sy *= 1 - 0.15f * Mathf.Sin(Mathf.PI * 0.5f * lt / ant); y -= 0.015f * (lt / ant); }
                    else
                    {
                        if (!L.swapped) { c = swapChar(L.style); L.swapped = true; c.trigger("jump"); burst(0, PED_INK, 0, 14, 0.85f); sparkle(L.cause == "eyes" ? 6 : 9); }
                        float x = (lt - ant) / T;
                        if (x < 1) { y += 4 * Hh * x * (1 - x); vy = 4 * Hh * (1 - 2 * x) / T; air = true; twirl += L.spin * eInOut(x); sy = 1 + 0.1f * c01(vy / 2.2f) - 0.05f * c01(-vy / 2.2f); }
                        else
                        {
                            if (!L.landed) { L.landed = true; c.trigger("land", L.cause == "outfit" ? 6 : 4.5f); landT = t; c.trigger(L.cause == "outfit" ? "admire" : L.cause == "hair" ? "hairflip" : "wink"); }
                            if (x > 1.35f) look = null;
                        }
                    }
                }
                if (look == null && lookNext != null) { var nx = lookNext; lookNext = null; startLook(nx.style, nx.cause, nx.kind); }
                if (danceBack > 0 && t > danceBack) { danceBack = -1; c.setDance("lobby_pose"); }
            }
            a.time = G.time; a.grounded = !air; a.vy = vy;
            float sxz = 1 / Mathf.Sqrt(sy);
            c.root.localPosition = new Vector3(0, stageY + PED_INK * 0.5f + y, 0);
            c.root.localScale = new Vector3(sxz, sy, sxz);
            c.root.localRotation = Quaternion.Euler(0, (-0.45f + yawStage + twirl) * Mathf.Rad2Deg, 0);
            c.update(dt, a);
            // (showcase.js also drifts additive sparkles and bubbles round the pedestal: not ported — opaque quads read as paper)
        }
        float sparkAcc;

        void updResults(float dt)
        {
            int n = chars.Count;
            for (int i = 0; i < Mathf.Max(1, n) && i < drums.Count; i++)
            {
                var S = SLOTS[i];
                float k = backOut((t - 0.04f * i) / 0.72f, 1.15f);
                drums[i].transform.localPosition = new Vector3(S.x, S.top - 2.4f * (1 - k), S.z);
            }
            for (int i = 0; i < n; i++)
            {
                var c = chars[i]; var a = anims[i]; var S = SLOTS[i];
                float dkY = drums[i].transform.localPosition.y + DRUM_INK;
                a.time = G.time;
                float y = dkY - DRUM_INK * 0.5f, sy = 1, vy = 0; bool air = false;
                if (won)
                {
                    float T = 0.5f, Hh = 3.1f, g = 2 * Hh / (T * T), tf = t - (landAt[i] - T);
                    if (tf < 0) c.root.gameObject.SetActive(false);
                    else if (tf < T) { c.root.gameObject.SetActive(true); air = true; y += Hh - 0.5f * g * tf * tf; vy = -g * tf; sy = 1 + 0.1f * c01(-vy / 12); }
                    else
                    {
                        c.root.gameObject.SetActive(true);
                        if (!landed[i]) { landed[i] = true; c.trigger("land", 9); c.setDance("victory"); burst(S.x, dkY, S.z, i == 0 ? 22 : 14, i == 0 ? 1.15f : 0.95f); }
                        sy = 1 - 0.15f * wobble(t - landAt[i], 14, 6);
                    }
                }
                a.grounded = !air; a.vy = vy;
                float sxz = 1 / Mathf.Sqrt(sy);
                c.root.localPosition = new Vector3(S.x, y, S.z);
                c.root.localScale = new Vector3(sxz, sy, sxz);
                c.update(dt, a);
            }
            if (won)
            {
                if (cannon == 0 && t > 0.98f) { cannon = 1; confettiBurst(-3.3f, 0.1f, 0.8f, 0.42f, 1, -0.12f, 95, 8.8f, 0.7f); confettiBurst(4.3f, 0.1f, 0.8f, -0.42f, 1, -0.12f, 95, 8.8f, 0.7f); }
                if (cannon == 1 && t > 1.3f) { cannon = 2; confettiBurst(-3.0f, 0.2f, 0.6f, 0.3f, 1, -0.1f, 45, 7.2f, 0.8f); confettiBurst(4.0f, 0.2f, 0.6f, -0.3f, 1, -0.1f, 45, 7.2f, 0.8f); }
                if (t > 0.9f)
                {
                    confRate += dt * Mathf.Lerp(30, 5, sstep(1.5f, 7, t));
                    while (confRate >= 1) { confRate -= 1; spawn(Random.Range(-2.9f, 4.0f), 3.9f, Random.Range(-1.1f, 1.0f), Random.Range(-0.3f, 0.3f), -0.6f, 0, 0.06f, confettiColor(), 6, true); }
                }
            }
            else if (t > 1.0f)
            {
                confRate += dt * 2.4f * 6;
                while (confRate >= 1) { confRate -= 1; spawn(-2.4f + Random.value * 5.6f, 3.6f + Random.value * 0.8f, -0.8f + Random.value * 1.4f, 0, -2.5f, 0, 0.02f + Random.value * 0.012f, Color.Lerp(color, new Color(0.55f, 0.65f, 0.95f), 0.5f), 3, false, true); }
            }
        }

        // ------------------------------------------------------------------------------------------ camera
        void place(Vector3 target, float yaw, float pitch, float dist, float fov, Vector2 at)
        {
            var three = new ThreeCam { fov = fov, near = 0.05f, far = 90, aspect = (float)Screen.width / Mathf.Max(1, Screen.height) };
            var tgt = STUDIO + target;
            three.position = tgt + new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), -Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch)) * dist;
            three.lookAt(tgt);
            three.apply(cam);
            // lens shift: the target lands on `at` (fractions of the screen, y up)
            var P = Matrix4x4.Perspective(fov, three.aspect, 0.05f, 90);
            P[0, 2] = -(2 * at.x - 1); P[1, 2] = -(2 * at.y - 1);
            cam.projectionMatrix = P;
        }
        void cameraPedestal(string m)
        {
            float fy = m == "locker" ? 0.8f : 0.62f, dist = m == "locker" ? 7.2f : 8.6f, fov = 26, pitch = m == "locker" ? -0.08f : -0.1f;
            if (shotFrom != null && shotT < 0.75f)
            {
                float k = eInOut(shotT / 0.75f);
                float fy0 = shotFrom == "locker" ? 0.8f : 0.62f, d0 = shotFrom == "locker" ? 7.2f : 8.6f, p0 = shotFrom == "locker" ? -0.08f : -0.1f;
                fy = Mathf.Lerp(fy0, fy, k); dist = Mathf.Lerp(d0, dist, k); pitch = Mathf.Lerp(p0, pitch, k);
            }
            float intro = 1 + 0.25f * (1 - eOut3(t / 1.2f));
            place(new Vector3(0, fy, 0), 0, pitch, dist * intro, fov, focus);
        }
        void cameraResults()
        {
            float e = eOut3(t / 2.5f);
            float yaw = -0.3f * (1 - e) + 0.02f * Mathf.Sin(t * 0.33f) * e;
            float pitch = (won ? -0.075f : -0.15f) + 0.08f * (1 - e) + 0.007f * Mathf.Sin(t * 0.21f + 1) * e;
            float dist = 10.5f * (1 + 0.32f * (1 - e)) * (1 - 0.045f * eInOut((t - 2.5f) / 13));
            place(new Vector3(0.6f, SLOTS[0].top + 0.55f, 0), yaw, pitch, dist, 22, focus);
        }

        // ------------------------------------------------------------------------------------------ confetti / sparkles / ink
        class P { public Vector3 p, v; public float s, life, age, rot, rv; public Color c; public bool flutter, drop; }
        readonly List<P> parts = new List<P>();
        Mesh fxMesh; GameObject fxGo;
        readonly List<Vector3> fv = new List<Vector3>(); readonly List<Color> fc = new List<Color>(); readonly List<int> ft = new List<int>(); readonly List<Vector3> fn = new List<Vector3>();
        Color confettiColor()
        {
            float r = Random.value;
            return r < 0.4f ? color : r < 0.6f ? Color.Lerp(color, Color.white, 0.5f) : r < 0.8f ? new Color(1, 0.84f, 0.3f) : Color.white;
        }
        void spawn(float x, float y, float z, float vx, float vy, float vz, float s, Color c, float life, bool flutter, bool drop = false)
        {
            if (parts.Count > 700) return;
            parts.Add(new P { p = new Vector3(x, y, z), v = new Vector3(vx, vy, vz), s = s, c = c, life = life, rot = Random.value * TAU, rv = Random.Range(-9f, 9f), flutter = flutter, drop = drop });
        }
        void confettiBurst(float x, float y, float z, float dx, float dy, float dz, int n, float speed, float spread)
        {
            var d = new Vector3(dx, dy, dz).normalized;
            for (int i = 0; i < n; i++)
            {
                var r = Random.insideUnitSphere * spread;
                var v = (d + r).normalized * speed * (0.6f + Random.value * 0.6f);
                spawn(x, y, z, v.x, v.y, v.z, 0.05f + Random.value * 0.03f, confettiColor(), 5 + Random.value * 2, true);
            }
        }
        void burst(float x, float y, float z, int n, float power)
        {
            for (int i = 0; i < n; i++)
            {
                float a = Random.value * TAU, sp = (1.2f + Random.value * 1.6f) * power;
                spawn(x + Mathf.Sin(a) * 0.15f, y + 0.02f, z + Mathf.Cos(a) * 0.15f, Mathf.Sin(a) * sp * 0.6f, sp * 1.4f, Mathf.Cos(a) * sp * 0.6f, 0.03f + Random.value * 0.03f, color, 1.2f, false, true);
            }
        }
        void sparkle(int n) { for (int i = 0; i < n; i++) { float a = Random.value * TAU, r = 0.3f + Random.value * 0.4f; spawn(Mathf.Sin(a) * r, 0.4f + Random.value * 1.3f, Mathf.Cos(a) * r, 0, 0.5f, 0, 0.025f, Color.Lerp(color, Color.white, 0.5f), 0.8f, false); } }

        void updParts(float dt)
        {
            fv.Clear(); fc.Clear(); ft.Clear(); fn.Clear();
            var camRight = cam.transform.right; var camUp = cam.transform.up;
            // the quads face the camera; positions are three-space under the studio (mirrored z → flip the basis)
            Vector3 R = new Vector3(camRight.x, camRight.y, -camRight.z), U = new Vector3(camUp.x, camUp.y, -camUp.z);
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                var q = parts[i];
                q.age += dt;
                if (q.age >= q.life) { parts.RemoveAt(i); continue; }
                if (q.flutter) { q.v *= Mathf.Exp(-1.6f * dt); q.v.y -= 2.2f * dt; q.v.x += Mathf.Sin(q.age * 5 + q.rot) * 0.8f * dt; }
                else q.v.y -= (q.drop ? 9.5f : 0.4f) * dt;
                q.p += q.v * dt; q.rot += q.rv * dt;
                if (q.p.y < -3) { parts.RemoveAt(i); continue; }
                float k = q.age > q.life - 0.4f ? (q.life - q.age) / 0.4f : 1;
                float s = q.s * k, cs = Mathf.Cos(q.rot), sn = Mathf.Sin(q.rot);
                Vector3 a1 = (R * cs + U * sn) * s, a2 = (-R * sn + U * cs) * s * (q.flutter ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(q.age * 7 + q.rot)) : 1);
                int b = fv.Count;
                fv.Add(q.p - a1 - a2); fv.Add(q.p + a1 - a2); fv.Add(q.p + a1 + a2); fv.Add(q.p - a1 + a2);
                for (int j = 0; j < 4; j++) { fc.Add(q.c); fn.Add(Vector3.up); }
                ft.Add(b); ft.Add(b + 1); ft.Add(b + 2); ft.Add(b); ft.Add(b + 2); ft.Add(b + 3);
                ft.Add(b); ft.Add(b + 2); ft.Add(b + 1); ft.Add(b); ft.Add(b + 3); ft.Add(b + 2);   // (both sides)
            }
            fxMesh.Clear();
            fxMesh.SetVertices(fv); fxMesh.SetColors(fc); fxMesh.SetNormals(fn); fxMesh.SetTriangles(ft, 0, false);
            fxMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 40);
        }

        void OnDestroy()
        {
            clearChars();
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (I == this) I = null;
        }
    }
}
