// Port of src/game/minimap.js — the top-down turf map. The HUD frames its textures (corner + the Vortex Strike map) and
// draws the live layer (spawn pads, bombs, slam / blast rings, tempest clouds, sub devices, super-jump travel lines),
// the player dots and the beacons on top in normalised canvas space, so w/h are the canvas size and toCanvas is the only
// projection (canvas px, y down from the top, flipped 180° for the Bravo viewer).
// Layers:
//   base  (CPU raster, per layout + viewer side)  sea with swell, height-tinted surfaces from each block's colour,
//         hillshaded ramps, soft sun shadows cast by tall blocks, contact AO, crisp rims, grates, a 5 m grid
//   ink   (GPU, Shaders/UI/MinimapInk): the web rasterises the gameplay grid on the CPU at ≤ 6 Hz (bilinear field →
//         anti-aliased blobs + emboss) and re-uploads the canvas; here each map pixel stores the paint-atlas uv of the
//         turf face on top of it (lookupTex, built with the base) and the shader samples the live paint atlas, with the
//         same blob edge and emboss. Deviation: no "freshly claimed" flash layer (it needs the previous owner per pixel).
// Resolution: 7 px/m like the web.
using System.Collections.Generic;
using UnityEngine;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class Minimap
    {
        public readonly Level level; public readonly PaintSystem paint;
        public readonly float s; public readonly int w, h;
        public bool flip;
        public int viewerTeam;
        public int version = -1;
        public float time, flashT = 9;
        public Texture2D baseTex, lookupTex;
        bool built;
        float[] hgt, nrm; int[] top;
        Color32[] basePx, lookPx;
        bool dusk;

        public Minimap(Level level, PaintSystem paint, float pxPerM = 7)
        {
            this.level = level; this.paint = paint;
            var B = level.bounds;
            s = pxPerM;
            w = Mathf.RoundToInt((B.maxX - B.minX) * pxPerM);
            h = Mathf.RoundToInt((B.maxZ - B.minZ) * pxPerM);
            baseTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "minimap-base", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            lookupTex = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { name = "minimap-lookup", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
            basePx = new Color32[w * h]; lookPx = new Color32[w * h];
        }

        public void dispose() { destroy(baseTex); destroy(lookupTex); }

        public void setViewerTeam(int team)
        {
            viewerTeam = team;
            bool f = team == 1;
            if (f == flip && built) { version = -1; return; }
            flip = f;
            build();
            version = -1;
        }
        public void ensure() { if (!built) build(); }

        // world (three space) → canvas px (float, y down)
        public Vector2 toCanvas(float x, float z)
        {
            var B = level.bounds;
            float cx = (B.maxX - x) * s, cy = (B.maxZ - z) * s;
            if (flip) { cx = w - cx; cy = h - cy; }
            return new Vector2(cx, cy);
        }
        float worldX(float px) { var B = level.bounds; float c = flip ? w - px : px; return B.maxX - c / s; }
        float worldZ(float py) { var B = level.bounds; float c = flip ? h - py : py; return B.maxZ - c / s; }
        // canvas row (y down) → texture row (y up)
        int idx(int px, int py) => (h - 1 - py) * w + px;

        // ------------------------------------------------------------------------------------------ static layers
        void build()
        {
            int W = w, H = h, N = W * H;
            hgt = new float[N]; for (int i = 0; i < N; i++) hgt[i] = -99;
            top = new int[N]; for (int i = 0; i < N; i++) top[i] = -1;
            nrm = new float[N * 2];
            // 1) every solid block's top surface (ramps included) → height + owning block + normal
            foreach (var b in level.blocks)
            {
                if (!b.solid) continue;
                if (b.hidden && (b.roof || b.perch) && b.aabbMin.y > 3) continue;   // overhead steel: not over the turf
                var n = b.axes[1];
                if (n.y < 0.45f) continue;
                float tx = b.center.x + n.x * b.half.y, ty = b.center.y + n.y * b.half.y, tz = b.center.z + n.z * b.half.y;
                var c0 = toCanvas(b.aabbMax.x, b.aabbMax.z); var c1 = toCanvas(b.aabbMin.x, b.aabbMin.z);
                float x0 = Mathf.Min(c0.x, c1.x), x1 = Mathf.Max(c0.x, c1.x), y0 = Mathf.Min(c0.y, c1.y), y1 = Mathf.Max(c0.y, c1.y);
                int px0 = Mathf.Max(0, Mathf.FloorToInt(x0)), px1 = Mathf.Min(W - 1, Mathf.CeilToInt(x1)), py0 = Mathf.Max(0, Mathf.FloorToInt(y0)), py1 = Mathf.Min(H - 1, Mathf.CeilToInt(y1));
                var a0 = b.axes[0]; var a2 = b.axes[2];
                float cnx = flip ? n.x : -n.x, cny = flip ? n.z : -n.z;
                for (int py = py0; py <= py1; py++)
                {
                    float z = worldZ(py + 0.5f);
                    for (int px = px0; px <= px1; px++)
                    {
                        float x = worldX(px + 0.5f);
                        float y = ty - (n.x * (x - tx) + n.z * (z - tz)) / n.y;
                        float dx = x - b.center.x, dy = y - 0.01f - b.center.y, dz = z - b.center.z;
                        if (Mathf.Abs(dx * a0.x + dy * a0.y + dz * a0.z) > b.half.x || Mathf.Abs(dx * a2.x + dy * a2.y + dz * a2.z) > b.half.z) continue;
                        int i = py * W + px;
                        if (y > hgt[i]) { hgt[i] = y; top[i] = b.id; nrm[i * 2] = cnx; nrm[i * 2 + 1] = cny; }
                    }
                }
            }
            // 2) turf pixels → the paint-atlas uv of the face on top (the ink shader samples the live atlas there)
            var P = paint;
            var faces = new List<Face>();
            foreach (var f in P.paintFaces) if (f.turf) faces.Add(f);
            faces.Sort((a, b) => a.origin.y.CompareTo(b.origin.y));
            for (int i = 0; i < N; i++) lookPx[i] = default;
            float AS = paint.size;
            foreach (var f in faces)
            {
                if (f.n.y < 0.45f || f.grid < 0 || f.atlas == null) continue;
                float ux = f.u.x, uz = f.u.z, vx = f.v.x, vz = f.v.z;
                float uh = ux * ux + uz * uz, vh = vx * vx + vz * vz;
                if (uh < 1e-4f || vh < 1e-4f) continue;
                float bx0 = float.MaxValue, by0 = float.MaxValue, bx1 = float.MinValue, by1 = float.MinValue;
                for (int k = 0; k < 4; k++)
                {
                    int a = k & 1, c = k >> 1;
                    var tc = toCanvas(f.origin.x + ux * f.su * a + vx * f.sv * c, f.origin.z + uz * f.su * a + vz * f.sv * c);
                    bx0 = Mathf.Min(bx0, tc.x); bx1 = Mathf.Max(bx1, tc.x); by0 = Mathf.Min(by0, tc.y); by1 = Mathf.Max(by1, tc.y);
                }
                int px0 = Mathf.Max(0, Mathf.FloorToInt(bx0)), px1 = Mathf.Min(W - 1, Mathf.CeilToInt(bx1)), py0 = Mathf.Max(0, Mathf.FloorToInt(by0)), py1 = Mathf.Min(H - 1, Mathf.CeilToInt(by1));
                float faceTop = f.origin.y + Mathf.Max(0, f.u.y * f.su) + Mathf.Max(0, f.v.y * f.sv);
                for (int py = py0; py <= py1; py++)
                {
                    float z = worldZ(py + 0.5f);
                    for (int px = px0; px <= px1; px++)
                    {
                        int i = py * W + px;
                        if (hgt[i] > faceTop + 0.05f) continue;
                        float x = worldX(px + 0.5f);
                        float dx = x - f.origin.x, dz = z - f.origin.z;
                        float a = (dx * ux + dz * uz) / uh, c = (dx * vx + dz * vz) / vh;
                        if (a < 0 || c < 0 || a >= f.su || c >= f.sv) continue;
                        int iu = Mathf.Clamp(Mathf.FloorToInt(a / f.cu), 0, f.nu - 1), iv = Mathf.Clamp(Mathf.FloorToInt(c / f.cv), 0, f.nv - 1);
                        if (P.dead[f.grid + iv * f.nu + iu] != 0) continue;   // buried inside other geometry
                        // paint uv as Level.cs builds it: (atlas.x + pad + u·ppm) / size; u as 16 bits, v as 15 + a valid bit
                        float pu = (f.atlas.x + f.atlas.pad + a * f.atlas.ppm) / AS, pv = (f.atlas.y + f.atlas.pad + c * f.atlas.ppm) / AS;
                        int u16 = Mathf.Clamp(Mathf.RoundToInt(pu * 65535), 0, 65535), v15 = Mathf.Clamp(Mathf.RoundToInt(pv * 32767), 0, 32767);
                        lookPx[idx(px, py)] = new Color32((byte)(u16 >> 8), (byte)(u16 & 255), (byte)(v15 >> 7), (byte)(((v15 & 127) << 1) | 1));
                    }
                }
            }
            dusk = GameMain.stageTime == "dusk";
            drawBase();
            lookupTex.SetPixels32(lookPx); lookupTex.Apply(false);
            built = true;
        }

        void drawBase()
        {
            int W = w, H = h;
            const float Lx = -0.62f, Ly = -0.78f, shadowSlope = 0.11f;
            var blockCol = new Dictionary<int, Vector3>();
            Vector3 colOf(int id)
            {
                if (blockCol.TryGetValue(id, out var c)) return c;
                var b = level.blocks[id];
                float cr = b.color.r * 255, cg = b.color.g * 255, cb = b.color.b * 255;   // (block colours are sRGB here)
                float k = b.hidden ? 0.35f : 0.52f;
                Vector3 paper = dusk ? new Vector3(236, 214, 196) : new Vector3(242, 236, 222);
                c = new Vector3(cr + (paper.x - cr) * k, cg + (paper.y - cg) * k, cb + (paper.z - cb) * k);
                if (b.grate) c = new Vector3(150, 162, 176);
                if (b.hidden) c = new Vector3(c.x * 0.78f, c.y * 0.78f, c.z * 0.84f);
                blockCol[id] = c;
                return c;
            }
            Vector3 sea0 = dusk ? new Vector3(70, 64, 120) : new Vector3(36, 104, 170), sea1 = dusk ? new Vector3(104, 86, 150) : new Vector3(62, 146, 206);
            for (int py = 0; py < H; py++)
                for (int px = 0; px < W; px++)
                {
                    int i = py * W + px; float hh = hgt[i];
                    if (top[i] < 0)
                    {
                        float wave = 0.5f + 0.5f * Mathf.Sin((px * 0.9f + py * 0.55f) * 0.13f) * Mathf.Sin(py * 0.05f + px * 0.012f);
                        float near = 0;
                        for (int r = 1; r <= 6 && near == 0; r++)
                            if ((px - r >= 0 && top[i - r] >= 0) || (px + r < W && top[i + r] >= 0) || (py - r >= 0 && top[i - r * W] >= 0) || (py + r < H && top[i + r * W] >= 0)) near = 1 - (r - 1) / 6f;
                        float k = 0.25f + wave * 0.35f;
                        basePx[idx(px, py)] = new Color32((byte)Mathf.Min(255, sea0.x + (sea1.x - sea0.x) * k + near * 60), (byte)Mathf.Min(255, sea0.y + (sea1.y - sea0.y) * k + near * 55), (byte)Mathf.Min(255, sea0.z + (sea1.z - sea0.z) * k + near * 40), 255);
                        continue;
                    }
                    var b = level.blocks[top[i]];
                    var c = colOf(top[i]);
                    float lum = 0.9f + Mathf.Max(-0.14f, Mathf.Min(0.16f, hh * 0.035f));
                    float nx = nrm[i * 2], ny = nrm[i * 2 + 1];
                    if (nx * nx + ny * ny > 0.002f) lum *= 1 + (nx * Lx + ny * Ly) * 1.6f;
                    float sh = 0;
                    for (int k = 3; k <= 27; k += 3)
                    {
                        int qx = Mathf.RoundToInt(px + Lx * k), qy = Mathf.RoundToInt(py + Ly * k);
                        if (qx < 0 || qy < 0 || qx >= W || qy >= H) break;
                        float dh = hgt[qx + qy * W] - hh - k * shadowSlope;
                        if (dh > 0) sh = Mathf.Max(sh, Mathf.Min(1, dh / 0.5f) * (1 - k / 30f));
                    }
                    lum *= 1 - sh * 0.3f;
                    float hi = 0; bool lo = false;
                    for (int oy = -2; oy <= 2; oy++)
                        for (int ox = -2; ox <= 2; ox++)
                        {
                            int man = Mathf.Abs(ox) + Mathf.Abs(oy);
                            if (man == 0 || man > 2) continue;
                            int qx = px + ox, qy = py + oy;
                            if (qx < 0 || qy < 0 || qx >= W || qy >= H) continue;
                            int q = qx + qy * W;
                            float dh = (top[q] < 0 ? -3 : hgt[q]) - hh;
                            float wgt = 1f / man;
                            if (dh > 0.3f) hi += wgt * Mathf.Min(1, dh);
                            if (dh < -0.3f && man == 1) lo = true;
                        }
                    lum *= 1 - Mathf.Min(0.28f, hi * 0.07f);
                    float rr = c.x * lum, gg = c.y * lum, bb = c.z * lum;
                    if (lo) { rr *= 0.42f; gg *= 0.4f; bb *= 0.48f; }
                    if (b.grate)
                    {
                        bool hatch = ((px + py) % 4 < 1.5f) || ((px - py + 4000) % 4 < 1.5f);
                        if (hatch) { rr *= 0.62f; gg *= 0.64f; bb *= 0.7f; }
                    }
                    basePx[idx(px, py)] = new Color32((byte)Mathf.Clamp(rr, 0, 255), (byte)Mathf.Clamp(gg, 0, 255), (byte)Mathf.Clamp(bb, 0, 255), 255);
                }
            // a subtle 5 m grid over the deck for scale (#1b1830 at 7 %)
            float step = 5 * s;
            void blend(int px, int py)
            {
                int o = idx(px, py); var c = basePx[o];
                basePx[o] = new Color32((byte)(c.r + (27 - c.r) * 0.07f), (byte)(c.g + (24 - c.g) * 0.07f), (byte)(c.b + (48 - c.b) * 0.07f), 255);
            }
            for (float x = (w % step) / 2; x < w; x += step) { int px = Mathf.RoundToInt(x); if (px < w) for (int py = 0; py < h; py++) blend(px, py); }
            for (float y = (h % step) / 2; y < h; y += step) { int py = Mathf.RoundToInt(y); if (py < h) for (int px = 0; px < w; px++) blend(px, py); }
            baseTex.SetPixels32(basePx);
            baseTex.Apply(false);
        }

        // ------------------------------------------------------------------------------------------ per frame
        public void update(float dt)
        {
            if (!built) build();
            time += dt;
            bool dk = GameMain.stageTime == "dusk";
            if (dk != dusk) { dusk = dk; drawBase(); }
        }
    }
}
