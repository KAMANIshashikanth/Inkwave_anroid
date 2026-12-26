// Port of src/boss/bossNav.js — HULLBREAKER navigation: a 0.5 m grid over the stage with two clearance fields: distance to
// the nearest WALL (solid blocks and raised decks taller than it can stride over) and to the nearest DROP (sea, gaps, the
// stage edge, the spawn pads). A pose is valid when the full footprint (claws + legs) clears every wall and the body
// (shell + belly) is over floor: on a narrow pier its legs may splay out over the water, but it never wades in, never pushes
// a claw through a wall and never sets foot on a spawn pad. Paths are A* over cells with room to walk and turn,
// string-pulled into straight legs. Three space.
using System;
using System.Collections.Generic;
using UnityEngine;
using Inkwave.World;

namespace Inkwave.Boss
{
    public class BossNav
    {
        public struct Circ { public float z, r; }
        public static readonly Circ[] WALL_BODY = { new Circ { z = 2.3f, r = 2.5f }, new Circ { z = -1.8f, r = 2.6f } };                                // claws, legs, shell rim vs walls
        public static readonly Circ[] FLOOR_BODY = { new Circ { z = 2.2f, r = 1.45f }, new Circ { z = 0, r = 1.5f }, new Circ { z = -2.3f, r = 1.45f } };   // body over floor
        const float PLAN_WALL = 2.9f, PLAN_FLOOR = 1.8f, STRIDE = 1.35f;
        static readonly float[] PAD_MARGIN = { 3.5f, 1.0f };

        public readonly Level level;
        public readonly float step = 0.5f, x0, z0; public readonly int nx, nz;
        public readonly float[] floor; public readonly byte[] kind;   // 0 floor · 1 wall · 2 drop · 3 spawn pad
        public readonly Vector3[] pads; readonly float padR;
        public float floorY, area;
        public float[] Dw, Dv;
        public byte[] plan; public readonly List<int> planIds = new List<int>();
        static List<(int dx, int dz, float d)> _offs;

        public BossNav(Level level)
        {
            this.level = level;
            var B = level.bounds;
            x0 = B.minX + step / 2; z0 = B.minZ + step / 2;
            nx = Mathf.FloorToInt((B.maxX - B.minX) / step); nz = Mathf.FloorToInt((B.maxZ - B.minZ) / step);
            int N = nx * nz;
            floor = new float[N]; kind = new byte[N];
            pads = level.spawnPads; padR = level.spawnBarrier;
            build();
        }

        void build()
        {
            var L = level; int N = nx * nz;
            // main floor height: the most common ground level across the stage (0.25 m bins)
            var hist = new Dictionary<int, int>();
            for (int i = 0; i < N; i++) { var (x, z) = xz(i); float g = L.groundHeight(x, z, 30); if (g > -5) { int k = Mathf.RoundToInt(g * 4); hist.TryGetValue(k, out int c0); hist[k] = c0 + 1; } }
            float best = 0; int bn = -1;
            foreach (var kv in hist) if (kv.Value > bn) { bn = kv.Value; best = kv.Key / 4f; }
            floorY = best;
            for (int i = 0; i < N; i++)
            {
                var (x, z) = xz(i);
                // ground under the body: the main floor, or anything low enough to stride over; taller blocks / decks are walls
                float g = L.groundHeight(x, z, best + STRIDE);
                byte k = 0;
                if (!(g >= best - 0.55f)) k = 2;
                else
                {
                    floor[i] = g;
                    foreach (float h in new[] { STRIDE + 0.1f, 2.6f, 3.8f, 5.2f }) if (L.pointInside(new Vector3(x, best + h, z), 0)) { k = 1; break; }
                }
                if (k != 1) for (int t = 0; t < pads.Length; t++) if (Mathf.Sqrt(Sq(x - pads[t].x) + Sq(z - pads[t].z)) < padR + PAD_MARGIN[Mathf.Min(t, 1)]) k = 3;
                kind[i] = k;
                if (k != 0) floor[i] = best;
            }
            Dw = field(k => k == 1, false);
            Dv = field(k => k >= 2, true);
            // plannable cells; keep one connected region: the boss's home ground — big, and toward the far end of the stage from
            // the squad's spawn (team 0), so it never wanders up to the squad's pad
            var ok = new byte[N];
            for (int i = 0; i < N; i++) ok[i] = (byte)(Dw[i] >= PLAN_WALL && Dv[i] >= PLAN_FLOOR ? 1 : 0);
            var comp = new int[N]; for (int i = 0; i < N; i++) comp[i] = -1;
            int bestC = -1, c = 0; float bestScore = 0;
            var pad = pads[0]; float span = Mathf.Sqrt(Sq(L.bounds.maxX - L.bounds.minX) + Sq(L.bounds.maxZ - L.bounds.minZ));
            var stack = new Stack<int>();
            for (int i = 0; i < N; i++)
            {
                if (ok[i] == 0 || comp[i] >= 0) continue;
                int size = 0; float sx = 0, sz = 0; stack.Push(i); comp[i] = c;
                while (stack.Count > 0)
                {
                    int k = stack.Pop(); size++;
                    var (kx0, kz0) = xz(k); sx += kx0; sz += kz0;
                    int kx = k % nx, kz = k / nx;
                    for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int jx = kx + dx, jz = kz + dz;
                            if (jx < 0 || jz < 0 || jx >= nx || jz >= nz) continue;
                            int j = jz * nx + jx;
                            if (ok[j] != 0 && comp[j] < 0) { comp[j] = c; stack.Push(j); }
                        }
                }
                float score = size * (0.4f + Mathf.Sqrt(Sq(sx / size - pad.x) + Sq(sz / size - pad.z)) / span);
                if (score > bestScore) { bestScore = score; bestC = c; }
                c++;
            }
            plan = new byte[N];
            for (int i = 0; i < N; i++) if (ok[i] != 0 && comp[i] == bestC) { plan[i] = 1; planIds.Add(i); }
            area = planIds.Count * step * step;
        }

        // distance from each cell centre to the nearest matching cell's edge (brute force within 7 m; off-grid counts when edge)
        float[] field(Func<byte, bool> match, bool edge)
        {
            const int R = 14; int N = nx * nz; var D = new float[N];
            if (_offs == null)
            {
                _offs = new List<(int, int, float)>();
                for (int dz = -R; dz <= R; dz++) for (int dx = -R; dx <= R; dx++) { float d = Mathf.Sqrt(dx * dx + dz * dz) * step; if (d <= R * step) _offs.Add((dx, dz, d)); }
                _offs.Sort((a, b) => a.d.CompareTo(b.d));
            }
            for (int iz = 0; iz < nz; iz++) for (int ix = 0; ix < nx; ix++)
                {
                    int i = iz * nx + ix;
                    if (match(kind[i])) { D[i] = 0; continue; }
                    float d = R * step;
                    foreach (var (dx, dz, dd) in _offs)
                    {
                        int jx = ix + dx, jz = iz + dz;
                        bool outside = jx < 0 || jz < 0 || jx >= nx || jz >= nz;
                        if (outside ? edge : match(kind[jz * nx + jx])) { d = Mathf.Max(0, dd - step * 0.5f); break; }
                    }
                    D[i] = d;
                }
            return D;
        }
        static float Sq(float x) => x * x;

        public (float x, float z) xz(int i) => (x0 + (i % nx) * step, z0 + (i / nx) * step);
        public int cell(float x, float z)
        {
            int ix = Mathf.RoundToInt((x - x0) / step), iz = Mathf.RoundToInt((z - z0) / step);
            if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) return -1;
            return iz * nx + ix;
        }
        public float wallClear(float x, float z) { int i = cell(x, z); return i < 0 ? 0 : Dw[i]; }
        public float floorClear(float x, float z) { int i = cell(x, z); return i < 0 ? 0 : Dv[i]; }
        public int kindAt(float x, float z) { int i = cell(x, z); return i < 0 ? 2 : kind[i]; }
        public float floorAt(float x, float z) { int i = cell(x, z); float f = i < 0 || kind[i] != 0 ? floorY : floor[i]; return f - floorY < 0.45f ? f : floorY; }
        public bool inPad(float x, float z, float margin = 0) { foreach (var p in pads) if (Mathf.Sqrt(Sq(x - p.x) + Sq(z - p.z)) < padR + margin) return true; return false; }
        public bool isPlan(float x, float z) { int i = cell(x, z); return i >= 0 && plan[i] != 0; }

        // the whole footprint fits: claws / legs clear of walls, body over floor
        public bool poseOk(float x, float z, float yaw)
        {
            float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
            foreach (var b in WALL_BODY) if (wallClear(x + s * b.z, z + c * b.z) < b.r) return false;
            foreach (var b in FLOOR_BODY) if (floorClear(x + s * b.z, z + c * b.z) < b.r) return false;
            return true;
        }
        // turning on the spot: the claws clear the walls at the new heading and the belly stays over floor
        public bool turnOk(float x, float z, float yaw)
        {
            float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
            foreach (var b in WALL_BODY) if (wallClear(x + s * b.z, z + c * b.z) < b.r) return false;
            return floorClear(x, z) >= FLOOR_BODY[1].r;
        }
        // how far the body can travel straight along yaw before the pose stops fitting; wall = a solid is what stops it
        public (float dist, bool wall) cast(float x, float z, float yaw, float maxDist, float stepLen = 0.25f)
        {
            float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
            float d = 0;
            while (d + stepLen <= maxDist && poseOk(x + s * (d + stepLen), z + c * (d + stepLen), yaw)) d += stepLen;
            bool wall = false;
            if (d + stepLen <= maxDist)
            {
                // what's just ahead of the claws: a wall bonks; an edge or the pad makes it dig in and skid
                var f = WALL_BODY[0]; float fx = x + s * (d + f.z), fz = z + c * (d + f.z);
                for (int k = 0; k <= 8 && !wall; k++)
                {
                    float a = -0.9f + k / 8f * 1.8f;
                    float px = fx + Mathf.Sin(yaw + a) * (f.r + 0.6f), pz = fz + Mathf.Cos(yaw + a) * (f.r + 0.6f);
                    if (kindAt(px, pz) == 1) wall = true;
                }
            }
            return (d, wall);
        }

        bool cellOk(int i, float slack = 0) => i >= 0 && Dw[i] >= PLAN_WALL - slack && Dv[i] >= PLAN_FLOOR - slack;
        // straight walk between two points stays on plannable ground
        public bool lineOk(float ax, float az, float bx, float bz, float slack = 0.3f)
        {
            float d = Mathf.Sqrt(Sq(bx - ax) + Sq(bz - az)); int n = Mathf.Max(1, Mathf.CeilToInt(d / (step * 0.8f)));
            for (int k = 0; k <= n; k++) { float t = k / (float)n; if (!cellOk(cell(ax + (bx - ax) * t, az + (bz - az) * t), slack)) return false; }
            return true;
        }
        // the plannable cell nearest to (x, z)
        public int nearestPlan(float x, float z)
        {
            int ix = Mathf.RoundToInt((x - x0) / step), iz = Mathf.RoundToInt((z - z0) / step);
            for (int r = 0; r < 60; r++)
            {
                int best = -1; float bd = float.PositiveInfinity;
                for (int dz = -r; dz <= r; dz++) for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                        int jx = ix + dx, jz = iz + dz;
                        if (jx < 0 || jz < 0 || jx >= nx || jz >= nz) continue;
                        int j = jz * nx + jx;
                        if (plan[j] == 0) continue;
                        float d = dx * dx + dz * dz;
                        if (d < bd) { bd = d; best = j; }
                    }
                if (best >= 0) return best;
            }
            return planIds.Count > 0 ? planIds[0] : -1;
        }

        float[] _g; int[] _from; uint[] _seen, _closed; uint _stamp;
        // A* over plannable cells (prefers open floor), string-pulled into a few straight legs. Returns [[x, z], …] or null
        public List<Vector2> path(float ax0, float az0, float bx1, float bz1)
        {
            int a = nearestPlan(ax0, az0), b = nearestPlan(bx1, bz1);
            if (a < 0 || b < 0) return null;
            int N = nx * nz;
            if (_g == null) { _g = new float[N]; _from = new int[N]; _seen = new uint[N]; _closed = new uint[N]; }
            uint st = ++_stamp;
            var (bx, bz) = xz(b);
            float h(int i) { var (x, z) = xz(i); return Mathf.Sqrt(Sq(x - bx) + Sq(z - bz)); }
            var heap = new MinHeap();
            _g[a] = 0; _from[a] = -1; _seen[a] = st; heap.push(a, h(a));
            int it = 0;
            while (heap.size > 0 && it++ < 40000)
            {
                int cur = heap.pop();
                if (cur == b) break;
                if (_closed[cur] == st) continue;
                _closed[cur] = st;
                int cx = cur % nx, cz = cur / nx;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int jx = cx + dx, jz = cz + dz;
                        if (jx < 0 || jz < 0 || jx >= nx || jz >= nz) continue;
                        int j = jz * nx + jx;
                        if (plan[j] == 0) continue;
                        float ng = _g[cur] + Mathf.Sqrt(dx * dx + dz * dz) * step * (1 + Mathf.Max(0, 5 - Dw[j]) * 0.1f + Mathf.Max(0, 3 - Dv[j]) * 0.15f);
                        if (_seen[j] != st || ng < _g[j]) { _seen[j] = st; _g[j] = ng; _from[j] = cur; heap.push(j, ng + h(j)); }
                    }
            }
            if (_seen[b] != st) return null;
            var cells = new List<int>();
            for (int k = b; k != -1; k = _from[k]) { cells.Add(k); if (cells.Count > 8000) break; }
            cells.Reverse();
            var outp = new List<Vector2>();
            var (c0x, c0z) = xz(cells[0]); outp.Add(new Vector2(c0x, c0z));
            int ii = 0;
            while (ii < cells.Count - 1)
            {
                int jj = cells.Count - 1;
                var (pax, paz) = xz(cells[ii]);
                while (jj > ii + 1) { var (qx, qz) = xz(cells[jj]); if (lineOk(pax, paz, qx, qz)) break; jj--; }
                var (ox, oz) = xz(cells[jj]); outp.Add(new Vector2(ox, oz));
                ii = jj;
            }
            return outp;
        }

        // a plannable point: rnd() → [0,1)
        public (float x, float z) randomPoint(Func<float> rnd) { if (planIds.Count == 0) return (0, 0); return xz(planIds[(int)(rnd() * planIds.Count)]); }

        class MinHeap
        {
            readonly List<int> ids = new List<int>(); readonly List<float> pr = new List<float>();
            public int size => ids.Count;
            public void push(int id, float p)
            {
                int i = ids.Count; ids.Add(id); pr.Add(p);
                while (i > 0) { int j = (i - 1) >> 1; if (pr[j] <= p) break; ids[i] = ids[j]; pr[i] = pr[j]; i = j; }
                ids[i] = id; pr[i] = p;
            }
            public int pop()
            {
                int top = ids[0], lid = ids[ids.Count - 1]; float lp = pr[pr.Count - 1];
                ids.RemoveAt(ids.Count - 1); pr.RemoveAt(pr.Count - 1);
                if (ids.Count > 0)
                {
                    int i = 0, n = ids.Count;
                    for (; ; )
                    {
                        int l = i * 2 + 1, r = l + 1, m = i; float mp = lp;
                        if (l < n && pr[l] < mp) { m = l; mp = pr[l]; }
                        if (r < n && pr[r] < mp) { m = r; mp = pr[r]; }
                        if (m == i) break;
                        ids[i] = ids[m]; pr[i] = pr[m]; i = m;
                    }
                    ids[i] = lid; pr[i] = lp;
                }
                return top;
            }
        }
    }
}
