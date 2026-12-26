// Port of paint.js flood (Zone Control): ink a whole region with one team's ink (team 0 | 1), or wipe it back to bare
// floor (team -1), as a front running out from `center` (radius = reach · ease(t / dur); everything left is done at dur,
// so dur 0 = at once). region = its live turf cells + outlines + [y0, y1]. The atlas is flooded with the same test the
// cells were picked with (Shaders/Paint/PaintFlood), and the gameplay grid, the coverage counts and `version` change
// with it as the front passes each cell, so what you see and what you swim in agree. Nobody is credited: no turf
// points, no special gauge. A new flood of a region replaces one still running there.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Inkwave.World
{
    public class FloodRegion { public int[] cells; public List<Vector2[]> polys; public float y0 = -2, y1 = 6; }

    public partial class PaintSystem
    {
        const int FLOOD_MAXV = 64, FLOOD_MAXP = 6;
        class FloodPrep { public Mesh geo; public Vector4[] poly = new Vector4[FLOOD_MAXV]; public float[] part = new float[FLOOD_MAXP + 1]; public int parts; public float y0, y1, cx = float.NaN, cz = float.NaN; public int[] order; public float[] dist; public int n; }
        class FloodJob { public FloodRegion region; public FloodPrep prep; public int team; public float t, dur, r = -1, reach, cx, cz; public int i; public bool linear; }
        readonly Dictionary<FloodRegion, FloodPrep> floodPrep = new Dictionary<FloodRegion, FloodPrep>();
        readonly List<FloodJob> floods = new List<FloodJob>();
        Material floodMat;
        MaterialPropertyBlock floodProps;
        public bool flooding => floods.Count > 0;

        /** center (three space x, z), y (for the swell), reach (m), dur (s), linear: the wipe's even front */
        public void flood(FloodRegion region, int team, Vector2 center, float y, float reach, float dur, bool linear)
        {
            if (region?.cells == null || region.cells.Length == 0) return;
            var P = floodPrepFor(region, center.x, center.y);
            for (int k = floods.Count - 1; k >= 0; k--) if (floods[k].region == region) floods.RemoveAt(k);
            var J = new FloodJob
            {
                region = region, prep = P, team = team == 0 || team == 1 ? team : -1, dur = Mathf.Max(0, dur), linear = linear,
                reach = Mathf.Max(0.1f, reach > 0 ? reach : (P.n > 0 ? P.dist[P.n - 1] + 0.2f : 1)), cx = center.x, cz = center.y,
            };
            floods.Add(J);
            // a flood sends a swell out across the fresh ink, riding the front
            if (J.team >= 0) ripple(new Vector3(center.x, y, center.y), 0.03f, 0.45f, J.reach / Mathf.Max(0.2f, J.dur) * 0.85f, Mathf.Max(0.6f, J.dur * 1.6f));
        }

        // a region's cells (live turf only) sorted by distance from the front's centre, plus its atlas quads + outlines
        FloodPrep floodPrepFor(FloodRegion region, float cx, float cz)
        {
            floodPrep.TryGetValue(region, out var P);
            if (P != null && P.cx == cx && P.cz == cz) return P;
            var faces = paintFaces;
            Face faceOf(int k) { int a = 0, b = faces.Count - 1; while (a < b) { int m = (a + b + 1) >> 1; if (faces[m].grid <= k) a = m; else b = m - 1; } return faces[a]; }
            var ids = new List<int>(); var ds = new List<float>(); var box = new Dictionary<Face, int[]>();
            foreach (int k in region.cells)
            {
                var f = faceOf(k);
                if (f == null || f.atlas == null || k < f.grid || k >= f.grid + f.nu * f.nv) continue;
                int l = k - f.grid, i = l % f.nu, j = (l - i) / f.nu;
                if (!box.TryGetValue(f, out var bb)) box[f] = new[] { i, i, j, j };
                else { if (i < bb[0]) bb[0] = i; if (i > bb[1]) bb[1] = i; if (j < bb[2]) bb[2] = j; if (j > bb[3]) bb[3] = j; }
                if (!f.turf || dead[k] != 0) continue;
                float s = (i + 0.5f) * f.cu, t = (j + 0.5f) * f.cv;
                ids.Add(k);
                ds.Add(Mathf.Sqrt(Sq(f.origin.x + f.u.x * s + f.v.x * t - cx) + Sq(f.origin.z + f.u.z * s + f.v.z * t - cz)));
            }
            var ord = new int[ids.Count]; for (int i = 0; i < ord.Length; i++) ord[i] = i;
            Array.Sort(ord, (a, b) => ds[a].CompareTo(ds[b]));
            if (P == null)
            {
                P = new FloodPrep { y0 = region.y0, y1 = region.y1 };
                // one quad per face: the region's cell bounds on it + a cell, clamped to the face's atlas rect incl. padding
                var pos = new List<Vector3>(); var w = new List<Vector3>(); var idx = new List<int>();
                float S = size;
                foreach (var kv in box)
                {
                    var f = kv.Key; var b = kv.Value; var a = f.atlas;
                    float padM = (a.pad - 0.5f) / a.ppm;
                    float u0 = Mathf.Max(-padM, (b[0] - 1) * f.cu), u1 = Mathf.Min(f.su + padM, (b[1] + 2) * f.cu);
                    float v0 = Mathf.Max(-padM, (b[2] - 1) * f.cv), v1 = Mathf.Min(f.sv + padM, (b[3] + 2) * f.cv);
                    int bs = pos.Count;
                    foreach (var (u, v) in new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) })
                    {
                        pos.Add(new Vector3((a.x + a.pad + u * a.ppm) / S * 2 - 1, (a.y + a.pad + v * a.ppm) / S * 2 - 1, 0));
                        w.Add(f.origin + f.u * u + f.v * v);
                    }
                    idx.Add(bs); idx.Add(bs + 1); idx.Add(bs + 2); idx.Add(bs); idx.Add(bs + 2); idx.Add(bs + 3);
                }
                P.geo = new Mesh { name = "paintFlood", indexFormat = IndexFormat.UInt32 };
                P.geo.SetVertices(pos); P.geo.SetUVs(0, w); P.geo.SetTriangles(idx, 0, false);
                P.geo.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
                int nv = 0, np = 0;
                foreach (var poly in region.polys)
                {
                    if (poly == null || poly.Length < 3) continue;
                    if (np >= FLOOD_MAXP || nv + poly.Length > FLOOD_MAXV) { Debug.LogWarning("[paint] flood region outline too detailed; extra parts ignored"); break; }
                    P.part[np++] = nv;
                    foreach (var q in poly) P.poly[nv++] = new Vector4(q.x, q.y, 0, 0);
                }
                P.part[np] = nv; P.parts = np;
                floodPrep[region] = P;
            }
            P.cx = cx; P.cz = cz;
            P.order = new int[ord.Length]; P.dist = new float[ord.Length];
            for (int n = 0; n < ord.Length; n++) { P.order[n] = ids[ord[n]]; P.dist[n] = ds[ord[n]]; }
            P.n = ord.Length;
            return P;
        }
        static float Sq(float x) => x * x;

        // advance every front: flip the cells it reached (grid + counts), then draw the band it crossed into the atlas
        void floodStep(float dt, CommandBuffer c)
        {
            if (floods.Count == 0) return;
            if (floodMat == null) { floodMat = new Material(Shader.Find("Hidden/Inkwave/PaintFlood")) { name = "paint-flood" }; floodProps = new MaterialPropertyBlock(); }
            bool changed = false;
            for (int k = 0; k < floods.Count; k++)
            {
                var J = floods[k]; var P = J.prep;
                J.t += dt;
                bool done = J.t >= J.dur;
                float x = done ? 1 : J.t / J.dur;
                float rad = done ? 1e9f : J.reach * (J.linear ? x : 1 - (1 - x) * (1 - x));
                byte val = (byte)(J.team + 1);
                while (J.i < P.n && P.dist[J.i] <= rad)
                {
                    int cc = P.order[J.i++]; byte was = grid[cc];
                    if (was == val) continue;
                    grid[cc] = val;
                    if (was != 0) counts[was - 1]--;
                    if (val != 0) counts[val - 1]++;
                    changed = true;
                }
                if (rad > J.r && P.parts > 0)
                {
                    floodProps.Clear();
                    floodProps.SetVectorArray("_Poly", P.poly);
                    floodProps.SetFloatArray("_Part", P.part);
                    floodProps.SetFloat("_Parts", P.parts);
                    floodProps.SetVector("_FY", new Vector4(P.y0, P.y1, 0, 0));
                    floodProps.SetVector("_FC", new Vector4(J.cx, J.cz, J.r, Mathf.Min(rad, 1e6f)));
                    floodProps.SetFloat("_Team", J.team);
                    c.DrawMesh(P.geo, Matrix4x4.identity, floodMat, 0, J.team < 0 ? 1 : 0, floodProps);
                    mipsDirty = true;
                }
                J.r = rad;
                if (done) floods.RemoveAt(k--);
            }
            if (changed) version++;
        }

        void floodClear() { floods.Clear(); foreach (var p in floodPrep.Values) if (p.geo != null) UnityEngine.Object.Destroy(p.geo); floodPrep.Clear(); }
    }
}
