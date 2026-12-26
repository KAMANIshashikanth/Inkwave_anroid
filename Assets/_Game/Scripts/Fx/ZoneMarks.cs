// Port of src/fx/zoneMarks.js — Zone Control ground markings (Game/Zones.cs is the rules engine; this only draws).
//
// Every zone of a Zone Control match is drawn ON the floor it covers: the zone's outline(s) are clipped against each
// inkable floor face that holds the zone's paint cells (so uneven / multi-level floors, ramps and bridges all carry their
// own piece, at their own height) and lifted 2 cm off the face. Nothing floats, nothing z-fights.
//
//   active objective   dark keyline · band (neutral: yellow striped with dark; held: the holder's ink) · white pinline ·
//                      dark hairline, an inner glow, a tinted fill and a light curtain rising off the edge; a capture
//                      flashes it
//   inactive zones     a faint dashed ghost outline, so players learn where the next objective will be
//   rotation           the old objective fades back to its ghost; the new one sweeps out from its centre
//   map view           the bands widen and the ghosts strengthen as the camera swoops overhead (G.rig.mapK)
//   distance           the band grows bolder with camera distance so a zone reads from across the stage
//   capture flood      a bright crest rides the ink front out across the zone as it floods with the taker's ink
//   contested          a held zone the other team has inked toward the neutralise line pulses in their colour
//   sound              ZoneSounds: a positional hum at each live zone (neutral / ours / theirs, quickening as a flip
//                      nears), the flood / wipe surges, and the contested warnings
//
// One mesh, one transparent material (Shaders/Fx/ZoneMarks.shader, a single draw). Per-zone state lives in small
// uniform arrays, updated every frame from GameMain (the clock is G.time). Built when a Zone Control match starts,
// cleared when any other match starts or the stage is rebuilt (clear()).
using System;
using System.Collections.Generic;
using Inkwave.World;
using UnityEngine;
using UnityEngine.Rendering;
using static Inkwave.Ctx;

namespace Inkwave
{
    public static class ZoneMarks
    {
        const int MAXZ = 8;              // zones per match (centre 1–2 + two sides; headroom)
        const float GHOST_D = 0.7f;      // the inactive ghost line is drawn within this many metres of the outline (shader: ≤ 0.6)
        const float RING = 2.2f;         // metres of edge band geometry (border + glow); the core fill carries d = RING
        const float CURTAIN = 1.7f;      // light curtain height (m)
        const float LIFT = 0.02f;        // floor overlay offset (m)
        const float SWEEP_T = 0.7f;      // reveal sweep duration (s)
        // neutral band colour (linear): Splat-Zones yellow — or a warm cream when a team's ink is itself yellow
        static readonly Vector4 NEUTRAL_YELLOW = new Vector4(1.0f, 0.8f, 0.3f, 1), NEUTRAL_CREAM = new Vector4(1.0f, 0.93f, 0.78f, 1);
        static Vector4 NEUTRAL = NEUTRAL_YELLOW;

        class St { public Zone zone; public Vector4 col; public float act, sweep, reach, flash, vis, held, warn; public bool active; }

        static GameObject go; static Mesh mesh; static Material mat;
        static ZoneControl Z; static Match match;
        static readonly List<St> state = new List<St>();
        static float? lastT;
        static readonly List<Action> unsubs = new List<Action>();
        static readonly Vector4[] uCol = new Vector4[MAXZ], uSt = new Vector4[MAXZ], uCen = new Vector4[MAXZ], uFl = new Vector4[MAXZ], uTeam = new Vector4[2];
        static readonly int ID_Col = Shader.PropertyToID("_ZCol"), ID_St = Shader.PropertyToID("_ZSt"), ID_Cen = Shader.PropertyToID("_ZCen"), ID_Fl = Shader.PropertyToID("_ZFl"),
            ID_Team = Shader.PropertyToID("_ZTeamC"), ID_Time = Shader.PropertyToID("_ZTime"), ID_Wide = Shader.PropertyToID("_ZWide"), ID_FarK = Shader.PropertyToID("_ZFarK");

        static bool yellowish(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return false;
            string h = hex.TrimStart('#');
            if (h.Length != 6 || !int.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out int n)) return false;
            float r = (n >> 16) / 255f, g = ((n >> 8) & 255) / 255f, b = (n & 255) / 255f;
            float mx = Mathf.Max(r, Mathf.Max(g, b)), mn = Mathf.Min(r, Mathf.Min(g, b)), c = mx - mn;
            if (c < 0.001f || c / mx < 0.5f) return false;
            float hue = (mx == r ? ((g - b) / c) % 6 : mx == g ? (b - r) / c + 2 : (r - g) / c + 4) * 60;
            return Mathf.Abs(((hue + 360) % 360) - 48) < 14;   // Lemon 56°, Sun 48° (not Tangerine 30°, Lime 81°)
        }

        public static void clear()
        {
            ZoneSounds.stop();
            foreach (var u in unsubs) u();
            unsubs.Clear();
            if (go != null) Ctx.destroy(go);
            if (mesh != null) Ctx.destroy(mesh);
            if (mat != null) Ctx.destroy(mat);
            go = null; mesh = null; mat = null;
            match = null; Z = null; state.Clear(); lastT = null;
        }

        public static void build(ZoneControl z)
        {
            clear();
            if (z == null || G.paint == null || G.level == null) return;
            var sh = Shader.Find("Inkwave/Fx/ZoneMarks");
            if (sh == null) { Debug.LogWarning("[zones] ZoneMarks shader missing"); return; }
            Z = z; match = z.match;
            NEUTRAL = Array.Exists(G.teamHex ?? new string[0], yellowish) ? NEUTRAL_CREAM : NEUTRAL_YELLOW;
            var pos = new List<Vector3>(); var info = new List<Vector4>(); var idx = new List<int>();
            var faces = new List<Face>();
            foreach (var f in G.paint.paintFaces) if (f.grid >= 0) faces.Add(f);
            faces.Sort((x, y) => x.grid.CompareTo(y.grid));
            for (int zi = 0; zi < Mathf.Min(MAXZ, Z.zones.Count); zi++) buildZone(Z.zones[zi], zi, faces, pos, info, idx);
            mesh = new Mesh { name = "zoneMarks", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(pos); mesh.SetUVs(0, info); mesh.SetTriangles(idx, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000);   // (frustumCulled = false: the JS updates from onBeforeRender)
            mat = new Material(sh) { name = "zoneMarks", renderQueue = 2999 };   // before the other transparents
            go = ThreeSpace.create("zoneMarks");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            // per-zone animation state
            for (int i = 0; i < Mathf.Min(MAXZ, Z.zones.Count); i++)
            {
                var zone = Z.zones[i];
                float reach = 0;
                foreach (var p in zone.def.polys) foreach (var q in p) reach = Mathf.Max(reach, Mathf.Sqrt(Sq(q.x - zone.center.x) + Sq(q.y - zone.center.z)));
                uCen[i] = new Vector4(zone.center.x, zone.center.z, reach + 1.5f, 0);
                state.Add(new St { zone = zone, col = NEUTRAL, sweep = reach + 3, reach = reach + 1.5f });
            }
            for (int i = 0; i < MAXZ; i++) { uCol[i] = NEUTRAL; if (i >= state.Count) { uSt[i] = Vector4.zero; uFl[i] = Vector4.zero; } }
            unsubs.Add(on("zones:active", e => { syncActive(true); if (Z != null) ZoneSounds.shifted(Z, match, e.moved); }));
            unsubs.Add(on("zones:zone", e =>
            {
                var zn = e.data != null && e.data.TryGetValue("zone", out var o) ? o as Zone : null;
                var s = zn != null ? state.Find(x => x.zone == zn) : null;
                if (s != null) s.flash = 1;
                if (Z != null) ZoneSounds.flipped(match, zn, e.owner);
            }));
            unsubs.Add(on("zones:contest", e =>
            {
                var zn = e.data != null && e.data.TryGetValue("zone", out var o) ? o as Zone : null;
                if (Z != null) ZoneSounds.contested(match, zn, e.owner);
            }));
            syncActive(false);
            update();
        }

        // ---------------------------------------------------------------------------------------------- 2D helpers
        static float area(List<Vector2> p) { float a = 0; for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].x * p[i].y - p[i].x * p[j].y; return a / 2; }
        // Sutherland–Hodgman against one affine half-plane f(x, z) = a·x + b·z + c ≥ 0
        static List<Vector2> clipHalf(List<Vector2> poly, Vector3 pl)
        {
            var o = new List<Vector2>(); int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 P = poly[i], Q = poly[(i + 1) % n];
                float fp = pl.x * P.x + pl.y * P.y + pl.z, fq = pl.x * Q.x + pl.y * Q.y + pl.z;
                if (fp >= 0) o.Add(P);
                if ((fp >= 0) != (fq >= 0)) { float t = fp / (fp - fq); o.Add(new Vector2(P.x + (Q.x - P.x) * t, P.y + (Q.y - P.y) * t)); }
            }
            return o;
        }
        static List<Vector2> clip(List<Vector2> poly, List<Vector3> planes) { var p = poly; foreach (var pl in planes) { if (p.Count < 3) return p; p = clipHalf(p, pl); } return p; }
        // segment [P, Q] against half-planes → (t0, t1) or null
        static Vector2? clipSeg(Vector2 P, Vector2 Q, List<Vector3> planes)
        {
            float t0 = 0, t1 = 1;
            foreach (var pl in planes)
            {
                float fp = pl.x * P.x + pl.y * P.y + pl.z, fq = pl.x * Q.x + pl.y * Q.y + pl.z;
                if (fp < 0 && fq < 0) return null;
                if (fp < 0) t0 = Mathf.Max(t0, fp / (fp - fq));
                else if (fq < 0) t1 = Mathf.Min(t1, fp / (fp - fq));
            }
            return t1 - t0 > 1e-4f ? new Vector2(t0, t1) : (Vector2?)null;
        }
        // inset of a polygon (CCW in x/z with inward normals) by d, mitred
        static List<Vector2> inset(List<Vector2> poly, List<Vector2> nrm, float d)
        {
            int n = poly.Count; var o = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                int h = (i + n - 1) % n;
                Vector2 n0 = nrm[h], n1 = nrm[i];
                float k = 1 + n0.x * n1.x + n0.y * n1.y;
                float mx = (n0.x + n1.x) / Mathf.Max(k, 0.2f), mz = (n0.y + n1.y) / Mathf.Max(k, 0.2f);   // miter vector (|m| = 1/cos(θ/2))
                o.Add(new Vector2(poly[i].x + mx * d, poly[i].y + mz * d));
            }
            return o;
        }
        // the largest inset (≤ want) that keeps the polygon from folding over: a fraction of its narrowest width
        static float safeInset(List<Vector2> poly, List<Vector2> nrm, float want)
        {
            float minW = float.PositiveInfinity;
            for (int i = 0; i < poly.Count; i++)
            {
                float far = 0;
                foreach (var q in poly) far = Mathf.Max(far, (q.x - poly[i].x) * nrm[i].x + (q.y - poly[i].y) * nrm[i].y);
                minW = Mathf.Min(minW, far);
            }
            return Mathf.Min(want, minW * 0.42f);
        }
        // ear clipping (THREE.ShapeUtils.triangulateShape for a simple polygon); a fan when it gets stuck
        static void triangulate(List<Vector2> p, List<int> o)
        {
            int n = p.Count; if (n < 3) return;
            var V = new List<int>(n);
            bool ccw = area(p) > 0;
            for (int i = 0; i < n; i++) V.Add(ccw ? i : n - 1 - i);
            int guard = 0;
            while (V.Count > 3 && guard++ < 4 * n)
            {
                bool cut = false;
                for (int i = 0; i < V.Count; i++)
                {
                    int ia = V[(i + V.Count - 1) % V.Count], ib = V[i], ic = V[(i + 1) % V.Count];
                    Vector2 A = p[ia], B = p[ib], C = p[ic];
                    float cr = (B.x - A.x) * (C.y - A.y) - (B.y - A.y) * (C.x - A.x);
                    if (cr <= 1e-9f) continue;   // reflex (or degenerate)
                    bool inside = false;
                    foreach (int j in V)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        if (inTri(p[j], A, B, C)) { inside = true; break; }
                    }
                    if (inside) continue;
                    o.Add(ia); o.Add(ib); o.Add(ic);
                    V.RemoveAt(i); cut = true; break;
                }
                if (!cut) break;
            }
            for (int i = 1; i < V.Count - 1; i++) { o.Add(V[0]); o.Add(V[i]); o.Add(V[i + 1]); }
        }
        static bool inTri(Vector2 P, Vector2 A, Vector2 B, Vector2 C)
        {
            float d1 = (P.x - B.x) * (A.y - B.y) - (A.x - B.x) * (P.y - B.y), d2 = (P.x - C.x) * (B.y - C.y) - (B.x - C.x) * (P.y - C.y), d3 = (P.x - A.x) * (C.y - A.y) - (C.x - A.x) * (P.y - A.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        class Region { public List<Vector3> planes = new List<Vector3>(), cut = new List<Vector3>(); public float ky, kz, k0; public float bx0, bx1, bz0, bz1; public float y(float x, float z) => ky * x + kz * z + k0; }
        class Outline { public List<Vector2> P, nrm, tan, Q; public List<float> len, S; public int n; public float D; }

        // the paint faces that hold the zone's cells (cells come in face order: walk forward, binary search on a jump)
        static List<Face> facesOf(Zone zone, List<Face> faces)
        {
            var set = new List<Face>(); var seen = new HashSet<Face>();
            int lo = 0;
            foreach (int cell in zone.cells)
            {
                var fl = lo < faces.Count ? faces[lo] : null;
                if (!(fl != null && cell >= fl.grid && cell < fl.grid + fl.nu * fl.nv))
                {
                    int a = 0, b = faces.Count - 1;
                    while (a < b) { int m = (a + b + 1) >> 1; if (faces[m].grid <= cell) a = m; else b = m - 1; }
                    lo = a;
                }
                if (seen.Add(faces[lo])) set.Add(faces[lo]);
            }
            return set;
        }

        static bool overlaps(Region R, List<Vector2> pts)
        {
            float x0 = float.PositiveInfinity, x1 = float.NegativeInfinity, z0 = float.PositiveInfinity, z1 = float.NegativeInfinity;
            foreach (var p in pts) { x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y); }
            return !(x1 < R.bx0 || x0 > R.bx1 || z1 < R.bz0 || z0 > R.bz1);
        }

        static Outline outline(List<Vector2> poly)
        {
            var P = new List<Vector2>();
            foreach (var p in poly) { if (P.Count == 0 || (p - P[P.Count - 1]).magnitude > 1e-4f) P.Add(p); }
            while (P.Count > 2 && (P[0] - P[P.Count - 1]).magnitude <= 1e-4f) P.RemoveAt(P.Count - 1);
            if (P.Count < 3) return null;
            int n = P.Count; var O = new Outline { P = P, n = n, nrm = new List<Vector2>(n), tan = new List<Vector2>(n), len = new List<float>(n), S = new List<float>(n) };
            float acc = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 A = P[i], B = P[(i + 1) % n];
                float ex = B.x - A.x, ez = B.y - A.y, L = Mathf.Sqrt(ex * ex + ez * ez); if (L == 0) L = 1;
                O.tan.Add(new Vector2(ex / L, ez / L)); O.nrm.Add(new Vector2(-ez / L, ex / L)); O.len.Add(L); O.S.Add(acc); acc += L;
            }
            O.D = safeInset(P, O.nrm, RING);
            O.Q = inset(P, O.nrm, O.D);
            return O;
        }

        static void buildZone(Zone zone, int zi, List<Face> faces, List<Vector3> pos, List<Vector4> info, List<int> idx)
        {
            var def = zone.def;
            float y0 = def.y0 - 0.05f, y1 = def.y1 + 0.05f;
            var zf = facesOf(zone, faces);
            // per face: its xz region as half-planes, the zone's height range on it (sloped faces: two more half-planes — where
            // a ramp leaves the range is a real edge of the zone, so it gets a border too) and its plane height y(x, z)
            var regions = new List<Region>();
            foreach (var f in zf)
            {
                Vector3 o = f.origin, u = f.u, v = f.v, n = f.n;
                if (Mathf.Abs(n.y) < 1e-4f) continue;   // (a wall face: no floor to draw on)
                var C = new List<Vector2> { new Vector2(o.x, o.z), new Vector2(o.x + u.x * f.su, o.z + u.z * f.su), new Vector2(o.x + u.x * f.su + v.x * f.sv, o.z + u.z * f.su + v.z * f.sv), new Vector2(o.x + v.x * f.sv, o.z + v.z * f.sv) };
                float ccw = area(C) > 0 ? 1 : -1;
                var R = new Region();
                for (int i = 0; i < 4; i++)
                {
                    Vector2 P = C[i], Q = C[(i + 1) % 4];
                    float ex = Q.x - P.x, ez = Q.y - P.y;
                    float a = -ez * ccw, b = ex * ccw;   // inward normal
                    R.planes.Add(new Vector3(a, b, -(a * P.x + b * P.y)));
                }
                // y(x, z) = o.y − (n.x (x − o.x) + n.z (z − o.z)) / n.y
                R.ky = -n.x / n.y; R.kz = -n.z / n.y; R.k0 = o.y + (n.x * o.x + n.z * o.z) / n.y;
                if (Mathf.Abs(n.y) < 0.999f)
                {
                    float g = Mathf.Sqrt(R.ky * R.ky + R.kz * R.kz);   // normalised: f = metres from the cut line
                    R.cut.Add(new Vector3(R.ky / g, R.kz / g, (R.k0 - y0) / g));
                    R.cut.Add(new Vector3(-R.ky / g, -R.kz / g, (y1 - R.k0) / g));
                }
                R.bx0 = R.bz0 = float.PositiveInfinity; R.bx1 = R.bz1 = float.NegativeInfinity;
                foreach (var c in C) { R.bx0 = Mathf.Min(R.bx0, c.x); R.bx1 = Mathf.Max(R.bx1, c.x); R.bz0 = Mathf.Min(R.bz0, c.y); R.bz1 = Mathf.Max(R.bz1, c.y); }
                regions.Add(R);
            }
            // kind 0: the outer edge band (d < GHOST_D: the ghost line lives here) · 0.25: the inner band + the core fill —
            // the vertex shader folds those (and the curtains) away while the zone is inactive (they would only discard)
            void emitPoly(Region R, List<Vector2> poly, Func<float, float, Vector2> attr, bool fan, float kind = 0)
            {
                if (poly.Count < 3) return;
                int b = pos.Count;
                foreach (var p in poly) { pos.Add(new Vector3(p.x, R.y(p.x, p.y) + LIFT, p.y)); var ds = attr(p.x, p.y); info.Add(new Vector4(zi, kind, ds.x, ds.y)); }
                if (fan) { for (int i = 1; i < poly.Count - 1; i++) { idx.Add(b); idx.Add(b + i); idx.Add(b + i + 1); } return; }
                var tri = new List<int>(); triangulate(poly, tri);
                foreach (int t in tri) idx.Add(b + t);
            }
            foreach (var part0 in def.polys)
            {
                if (part0 == null || part0.Length < 3) continue;
                var part = new List<Vector2>(part0);
                if (area(part) < 0) part.Reverse();   // CCW (x·z' − x'·z > 0)
                var whole = outline(part);
                if (whole == null) continue;
                foreach (var R in regions)
                {
                    if (!overlaps(R, part)) continue;
                    var O = R.cut.Count > 0 ? outline(clip(part, R.cut)) : whole;
                    if (O == null) continue;
                    var poly = O.P; int n = O.n;
                    // edge band: one trapezoid per edge, d = distance from that edge's line, s = arc length along the outline
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n;
                        var trap = new List<Vector2> { poly[i], poly[j], O.Q[j], O.Q[i] };
                        if (!overlaps(R, trap)) continue;
                        Vector2 A = poly[i], nn = O.nrm[i], tt = O.tan[i]; float s0 = O.S[i];
                        var cut = clip(trap, R.planes);
                        float nA = nn.x * A.x + nn.y * A.y;
                        Vector2 attrF(float x, float z) => new Vector2(Mathf.Max(0, (x - A.x) * nn.x + (z - A.y) * nn.y), s0 + (x - A.x) * tt.x + (z - A.y) * tt.y);
                        emitPoly(R, clipHalf(cut, new Vector3(-nn.x, -nn.y, nA + GHOST_D)), attrF, true);          // d ≤ GHOST_D
                        emitPoly(R, clipHalf(cut, new Vector3(nn.x, nn.y, -nA - GHOST_D)), attrF, true, 0.25f);   // d ≥ GHOST_D
                    }
                    // core fill
                    float D = O.D;
                    if (overlaps(R, O.Q)) emitPoly(R, clip(O.Q, R.planes), (x, z) => new Vector2(D, 0), false, 0.25f);
                    // light curtain along the outline, 4 cm inside it (clear of any wall the outline is snapped to)
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n; var nn = O.nrm[i];
                        Vector2 A = poly[i] + nn * 0.04f, B = poly[j] + nn * 0.04f;
                        if (!overlaps(R, new List<Vector2> { A, B })) continue;
                        var tt = clipSeg(A, B, R.planes);
                        if (tt == null) continue;
                        float ax = A.x + (B.x - A.x) * tt.Value.x, az = A.y + (B.y - A.y) * tt.Value.x;
                        float bx = A.x + (B.x - A.x) * tt.Value.y, bz = A.y + (B.y - A.y) * tt.Value.y;
                        float ya = R.y(ax, az) + LIFT, yb = R.y(bx, bz) + LIFT;
                        float sa = O.S[i] + tt.Value.x * O.len[i], sb = O.S[i] + tt.Value.y * O.len[i];
                        int b = pos.Count;
                        pos.Add(new Vector3(ax, ya, az)); pos.Add(new Vector3(bx, yb, bz)); pos.Add(new Vector3(bx, yb + CURTAIN, bz)); pos.Add(new Vector3(ax, ya + CURTAIN, az));
                        info.Add(new Vector4(zi, 1, 0, sa)); info.Add(new Vector4(zi, 1, 0, sb)); info.Add(new Vector4(zi, 1, 1, sb)); info.Add(new Vector4(zi, 1, 1, sa));
                        idx.Add(b); idx.Add(b + 1); idx.Add(b + 2); idx.Add(b); idx.Add(b + 2); idx.Add(b + 3);
                    }
                }
            }
        }

        static void syncActive(bool animate)
        {
            if (Z == null) return;
            foreach (var s in state)
            {
                bool on = Array.IndexOf(Z.active.zones, s.zone) >= 0;
                if (on && !s.active) { s.sweep = animate ? 0 : s.reach + 2; if (animate) s.flash = 0.6f; }
                s.active = on;
            }
        }

        static Vector4 lin(Color c) { var l = c.linear; return new Vector4(l.r, l.g, l.b, 1); }

        /** per frame (GameMain): the zones' animation state → uniforms, and the hums */
        public static void update()
        {
            if (Z == null || mat == null) return;
            if (G.match == null || G.match.zones != Z) { clear(); return; }
            if (match.state == "results") { clear(); return; }
            float t = G.time;
            float dt = lastT == null ? 0 : Mathf.Min(0.25f, Mathf.Max(0, t - lastT.Value));
            lastT = t;
            var tc = G.teamColors;
            uTeam[0] = lin(tc[0]); uTeam[1] = lin(tc[1]);
            bool over = Z.winner != null && match.state != "playing";
            for (int i = 0; i < state.Count; i++)
            {
                var s = state[i]; var z = s.zone;
                // capture flood front (zones.js zone.flood; the radius function PaintSystem.flood runs the ink with)
                var F = uFl[i];
                if (z.floodTeam >= 0 && t - z.floodT0 < z.floodDur && z.floodDur > 0)
                {
                    float x = Mathf.Max(0, (t - z.floodT0) / z.floodDur);
                    F.x = z.floodReach * (z.floodLinear ? x : 1 - (1 - x) * (1 - x));
                    F.y = x < 0.85f ? 1 : (1 - x) / 0.15f;
                }
                else F.y = 0;
                // contested: held, and the other team is past the warning line toward the neutralise line
                float warnS = ZONES.warn - 0.05f;
                float cz = s.active && z.owner >= 0 ? Mathf.Clamp01((z.share[1 - z.owner] - warnS) / (ZONES.contest - warnS)) : 0;
                s.warn += (cz - s.warn) * (1 - Mathf.Exp(-dt * 6));
                F.z = s.warn; if (z.owner >= 0) F.w = 1 - z.owner;
                uFl[i] = F;
                var target = z.owner >= 0 ? lin(tc[z.owner]) : NEUTRAL;
                float k = 1 - Mathf.Exp(-dt * 9);
                s.col = Vector4.Lerp(s.col, target, k);
                s.act += ((s.active ? 1 : 0) - s.act) * (1 - Mathf.Exp(-dt * (s.active ? 14 : 6)));
                if (s.active && s.sweep < s.reach + 2) s.sweep = Mathf.Min(s.reach + 2, s.sweep + dt * (s.reach + 2) / SWEEP_T);
                s.flash = Mathf.Max(0, s.flash - dt * 1.6f);
                s.held += ((z.owner >= 0 ? 1 : 0) - s.held) * k;
                uCen[i].w = s.held;
                s.vis += ((over ? 0.55f : 1) - s.vis) * (1 - Mathf.Exp(-dt * 4));
                uCol[i] = s.col;
                uSt[i] = new Vector4(s.act, s.sweep, s.flash, s.vis);
            }
            mat.SetVectorArray(ID_Col, uCol); mat.SetVectorArray(ID_St, uSt); mat.SetVectorArray(ID_Cen, uCen); mat.SetVectorArray(ID_Fl, uFl);
            mat.SetVectorArray(ID_Team, uTeam);
            mat.SetFloat(ID_Time, t); mat.SetFloat(ID_Wide, G.rig != null ? G.rig.mapK : 0); mat.SetFloat(ID_FarK, 1);
            ZoneSounds.update(Z, match, dt);
        }
        static float Sq(float x) => x * x;

        // ------------------------------------------------------------------------------------------------ sound
        // The zones' own sounds: a positional hum at each live zone — its timbre saying who holds it (neutral / ours /
        // theirs, relative to the viewer) and its pulse quickening, pitch lifting as a flip nears — plus the flood / wipe
        // surges at the zone and the contested warnings (2D, rate-limited). The web drives one live synth per zone
        // (audio.js zone_hum { mode, tension }); the bake renders zone_hum_<mode>_<0|1> (Tools/bake/pages/audio.js), so here
        // each zone runs the two loops of its mode, crossfaded by the tension (a change of hands crossfades the pair).
        static class ZoneSounds
        {
            const float HUM_DT = 1 / 6f;
            class Hum { public string mode; public AudioLoop lo, hi; public float k; }
            static readonly Dictionary<Zone, Hum> hums = new Dictionary<Zone, Hum>();
            static readonly List<Zone> drop = new List<Zone>();
            static float acc, warnT = -99;
            static Vector3 zonePos(Zone z) => new Vector3(z.center.x, z.center.y + 1, z.center.z);
            static int me(Match m) { var a = m?.local; return a != null && (a.team == 0 || a.team == 1) ? a.team : 0; }
            static bool live(Match m) => m != null && !m.attract && G.mode == "match" && G.audio != null && m.state == "playing";

            public static void update(ZoneControl Z, Match m, float dt)
            {
                acc += dt;
                if (acc < HUM_DT) return;
                float step = Mathf.Min(1, acc); acc = 0;
                bool on = live(m) && !m.paused && Z.winner == null;
                int my = me(m);
                if (on)
                    foreach (var z in Z.active.zones)
                    {
                        string mode = z.owner < 0 ? "neutral" : z.owner == my ? "ours" : "theirs";
                        hums.TryGetValue(z, out var h);
                        if (h == null || h.mode != mode)
                        {
                            float k0 = h?.k ?? 0;
                            if (h != null) { h.lo?.stop(0.6f); h.hi?.stop(0.6f); }
                            var p = zonePos(z);
                            h = new Hum { mode = mode, k = k0, lo = G.audio.loop($"zone_hum_{mode}_0", new AudioOpts { pos = p, volume = 0 }), hi = G.audio.loop($"zone_hum_{mode}_1", new AudioOpts { pos = p, volume = 0 }) };
                            hums[z] = h;
                        }
                        float tension = z.owner >= 0 ? (z.share[1 - z.owner] - 0.08f) / (ZONES.contest - 0.08f) : (Mathf.Max(z.share[0], z.share[1]) - 0.35f) / (ZONES.control - 0.35f);
                        h.k += (Mathf.Clamp01(tension) - h.k) * Mathf.Min(1, step * 4);
                        float vol = (mode == "neutral" ? 0.8f : 0.95f) * (1 + 0.6f * h.k);
                        // equal-power crossfade between the calm and the tense loop
                        h.lo?.set(volume: vol * Mathf.Cos(h.k * Mathf.PI / 2));
                        h.hi?.set(volume: vol * Mathf.Sin(h.k * Mathf.PI / 2));
                    }
                drop.Clear();
                foreach (var kv in hums) if (!on || Array.IndexOf(Z.active.zones, kv.Key) < 0) drop.Add(kv.Key);
                foreach (var z in drop) { var h = hums[z]; h.lo?.stop(0.6f); h.hi?.stop(0.6f); hums.Remove(z); }
            }

            // a zone was taken: the ink surge rolls out from it (a little brighter when it's ours)
            public static void flipped(Match m, Zone zone, int owner)
            {
                if (!live(m) || zone == null || !(owner == 0 || owner == 1)) return;
                G.audio.play("zone_flood", new AudioOpts { pos = zonePos(zone), pitch = owner == me(m) ? 1.06f : 0.9f });
            }

            // a new objective: its old ink drains away as it's revealed
            public static void shifted(ZoneControl Z, Match m, bool moved)
            {
                if (!live(m) || !moved) return;
                foreach (var z in Z.active.zones) G.audio.play("zone_wipe", new AudioOpts { pos = zonePos(z) });
            }

            // contested: our hold is being inked back → the alarm; theirs is nearly broken → the go-go chirps
            public static void contested(Match m, Zone zone, int holder)
            {
                if (!live(m) || zone == null || !(holder == 0 || holder == 1)) return;
                float now = G.time;
                if (now - warnT < 2.5f) return;
                warnT = now;
                G.audio.play(holder == me(m) ? "zone_warn" : "zone_chance");
            }

            public static void stop() { foreach (var h in hums.Values) { h.lo?.stop(0.3f); h.hi?.stop(0.3f); } hums.Clear(); acc = 0; }
        }
    }
}
