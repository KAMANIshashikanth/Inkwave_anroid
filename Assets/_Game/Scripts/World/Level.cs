// Port of src/world/level.js — turns a map layout (oriented boxes) into collision blocks, paintable faces and render
// geometry.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Inkwave.World
{
    // three.js Vector3 arithmetic in double, for the build geometry. level.js builds blocks, faces, the hidden-face test and
    // the lightmap layout checksum in JS doubles; doing the same here (from the baked layout's exact doubles) is what makes
    // the face list and the hash equal the web's — in float, values on a rounding tie (6.095 → 609.5) or a sample exactly
    // on a neighbour's face land either side.
    public struct D3
    {
        public double x, y, z;
        public D3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static D3 of(Vector3 v) => new D3(v.x, v.y, v.z);
        public static D3 of(double[] a) => new D3(a[0], a[1], a[2]);
        public static D3 operator +(D3 a, D3 b) => new D3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static D3 operator -(D3 a, D3 b) => new D3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static D3 operator -(D3 a) => new D3(-a.x, -a.y, -a.z);
        public static D3 operator *(D3 a, double s) => new D3(a.x * s, a.y * s, a.z * s);
        public double dot(D3 b) => x * b.x + y * b.y + z * b.z;
        public static D3 cross(D3 a, D3 b) => new D3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);   // crossVectors
        public double length() => System.Math.Sqrt(x * x + y * y + z * z);
        public D3 normalized() { double l = length(); if (l == 0) l = 1; double k = 1 / l; return new D3(x * k, y * k, z * k); }   // divideScalar(length || 1) = × (1 / length)
        public D3 addScaled(D3 v, double s) => new D3(x + v.x * s, y + v.y * s, z + v.z * s);                    // addScaledVector
        public Vector3 f => new Vector3((float)x, (float)y, (float)z);
    }

    public class Block
    {
        public int id;
        public Vector3 center, half;
        public Vector3[] axes = { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) };
        internal D3 cD, hD, aMinD, aMaxD;   // the build geometry in double (centre, half extents, AABB) — see D3
        internal D3[] axD = { new D3(1, 0, 0), new D3(0, 1, 0), new D3(0, 0, 1) };
        internal double halfD(int k) => k == 0 ? hD.x : k == 1 ? hD.y : hD.z;
        public Vector3 aabbMin, aabbMax;
        public bool paint, solid, grate, roof, perch, noNav, rail, hidden, aligned = true, render;
        public Color color;
        public int pattern;
        public string tag;
        public List<MuralRef> mural;
        public List<Vector3> noPaint;
        public float? bevel;
        public int[] faces = { -1, -1, -1, -1, -1, -1 };
        public float halfAt(int k) => k == 0 ? half.x : k == 1 ? half.y : half.z;
    }

    public class AtlasRect { public float x, y, ppm, pad; }

    public class Face
    {
        public int id, block;
        public Vector3 n, u, v, origin;
        public float su, sv;
        public bool wall, turf, ceiling, paintable, groundedBottom;
        public int pattern, mural = -1;
        public Color color;
        public AtlasRect atlas, light;
        public int grid = -1, nu, nv;
        public float cu, cv;   // gameplay grid cell size on this face (paint)
        internal D3 nD, uD, vD, oD;   // the build geometry in double (the layout checksum hashes these, as the JS does)
        internal double suD, svD;
    }

    public partial class Level
    {
        public readonly LayoutDef layout;
        public readonly StageBounds bounds;
        public readonly Vector3[] spawnPads;
        public readonly float spawnBarrier;
        public readonly List<Block> blocks = new List<Block>();
        public readonly List<Face> faces = new List<Face>();
        public bool hasRails;
        public int renderTris;
        public float lightSize = 1, lightUsed;
        public string layoutHash;
        readonly List<ExtraCollider> extra;
        uint _stamp = 1;

        // extra: collision-only boxes from set dressing — solid, un-inkable, never rendered (the prop mesh is)
        // (dMin … dSize: the bake's exact doubles when the collider came from JSON; null = use the floats)
        public class ExtraCollider { public Vector3 min, max, center, size; public double[] dMin, dMax, dCenter, dSize; public double rotY; public bool obox, roof, rail, perch; }

        public Level(LayoutDef layout, List<ExtraCollider> extra = null)
        {
            this.extra = extra ?? new List<ExtraCollider>();
            this.layout = layout;
            bounds = layout.bounds;
            spawnPads = layout.spawnPads.ToArray();
            spawnBarrier = layout.spawnBarrier;
            build();
        }

        // ---------------------------------------------------------------- blocks
        void build()
        {
            var L = layout;
            var defs = new List<BlockDef>();
            defs.AddRange(L.single);
            defs.AddRange(L.half);
            defs.AddRange(L.half.Select(mirrorDef));
            foreach (var c in extra)
            {
                defs.Add(c.obox
                    ? new BlockDef { kind = "obox", center = c.center, size = c.size, dCenter = c.dCenter, dSize = c.dSize, rotY = c.rotY, paint = false, hidden = true, color = "#888888", roof = c.roof, rail = c.rail, perch = c.perch }
                    : new BlockDef { kind = "box", min = c.min, max = c.max, dMin = c.dMin, dMax = c.dMax, paint = false, hidden = true, color = "#888888", roof = c.roof, rail = c.rail, perch = c.perch });
            }
            foreach (var d in defs) addBlock(d);
            hasRails = blocks.Any(b => b.rail);   // (actors only run the railing foot check where there are rails)
            buildHash();
            foreach (var b in blocks) buildFaces(b);
        }

        void addBlock(BlockDef d)
        {
            bool grate = d.grate == true, rail = d.rail == true;
            var b = new Block
            {
                id = blocks.Count,
                paint = d.paint != false && !grate && !rail, solid = d.solid != false,
                color = Ctx.hex(d.color ?? "#dddddd"),
                pattern = d.pattern ?? PATTERN.plain,
                tag = d.tag,
                mural = d.mural,
                noPaint = d.noPaint,
                grate = grate || rail,          // walkable for kids, squids + ink + shots pass through, never inkable
                roof = d.roof == true,          // off-limits top (roofs, crane legs …): never inkable, anyone landing on it slides off
                perch = d.perch == true,        // a top you can stand on (overhead steel reached by a super jump) but never ink
                noNav = d.noNav == true,        // no route runs along its top (narrow walls a bot would only fall off)
                // rail: railings / fences — kids can't walk through (but can hop up and stand on top), shots + ink + squids
                // pass. Collision-only (the railing you see is a prop): a grate block that is never drawn or inked
                rail = rail,
                hidden = d.hidden == true || rail,   // collision-only (prop colliders, rails)
                render = d.render == true,
                bevel = d.bevel,
            };
            // geometry in double, as level.js _addBlock (inputs: the bake's exact doubles when present, else the floats)
            if (d.kind == "box")
            {
                D3 mn = d.dMin != null ? D3.of(d.dMin) : D3.of(d.min), mx = d.dMax != null ? D3.of(d.dMax) : D3.of(d.max);
                b.cD = new D3((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, (mn.z + mx.z) / 2);
                b.hD = new D3((mx.x - mn.x) / 2, (mx.y - mn.y) / 2, (mx.z - mn.z) / 2);
            }
            else if (d.kind == "obox")
            {
                // box turned about the vertical axis by rotY degrees (a stage laid out at an angle, turned props)
                double a = d.rotY * System.Math.PI / 180, c = System.Math.Cos(a), s = System.Math.Sin(a);
                D3 ctr = d.dCenter != null ? D3.of(d.dCenter) : D3.of(d.center), sz = d.dSize != null ? D3.of(d.dSize) : D3.of(d.size);
                b.cD = ctr;
                b.hD = new D3(sz.x / 2, sz.y / 2, sz.z / 2);
                b.axD = new[] { new D3(c, 0, -s), new D3(0, 1, 0), new D3(s, 0, c) };
                b.aligned = false;
            }
            else
            {
                // Ramp: a thick tilted slab whose top surface runs from low → high and whose underside reaches the floor.
                D3 L0 = d.dLow != null ? D3.of(d.dLow) : D3.of(d.low), H0 = d.dHigh != null ? D3.of(d.dHigh) : D3.of(d.high);
                double width = d.dWidth ?? d.width, thickness = d.dThickness ?? d.thickness;
                D3 s = H0 - L0; double len = s.length(); s = s.normalized();
                D3 flat = new D3(s.x, 0, s.z).normalized();
                D3 side = D3.cross(new D3(0, 1, 0), flat).normalized();
                D3 n = D3.cross(s, side).normalized();
                if (n.y < 0) { n = -n; side = -side; }
                double cosT = n.y;
                double rise = H0.y - L0.y;
                // thin: a free-spanning plank/gangway (keeps its own thickness instead of reaching down to the floor)
                double thick = d.thin ? thickness : System.Math.Max(thickness, rise * cosT + 0.35);
                const double ext = 0.6;   // extend under the floor at the low end
                D3 a = L0.addScaled(s, -ext);
                D3 topMid = (a + H0) * 0.5;
                b.cD = topMid.addScaled(n, -thick / 2);
                b.hD = new D3(width / 2, thick / 2, (len + ext) / 2);
                b.axD = new[] { side, n, s };
                b.aligned = false;
                // keep right-handed: side x n should equal s
                if (D3.cross(side, n).dot(s) < 0) b.axD[0] = -b.axD[0];
            }
            // AABB
            b.aMinD = new D3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            b.aMaxD = new D3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                D3 p = b.cD.addScaled(b.axD[0], ((i & 1) != 0 ? 1 : -1) * b.hD.x)
                           .addScaled(b.axD[1], ((i & 2) != 0 ? 1 : -1) * b.hD.y)
                           .addScaled(b.axD[2], ((i & 4) != 0 ? 1 : -1) * b.hD.z);
                b.aMinD = new D3(System.Math.Min(b.aMinD.x, p.x), System.Math.Min(b.aMinD.y, p.y), System.Math.Min(b.aMinD.z, p.z));
                b.aMaxD = new D3(System.Math.Max(b.aMaxD.x, p.x), System.Math.Max(b.aMaxD.y, p.y), System.Math.Max(b.aMaxD.z, p.z));
            }
            // the runtime's float copies (physics, paint, render)
            b.center = b.cD.f; b.half = b.hD.f;
            b.axes = new[] { b.axD[0].f, b.axD[1].f, b.axD[2].f };
            b.aabbMin = b.aMinD.f; b.aabbMax = b.aMaxD.f;
            blocks.Add(b);
        }

        // 2D spatial hash over XZ for broadphase
        float hashCell, hx0, hz0;
        int hw, hd;
        List<int>[] hash;
        uint[] blockStamp;

        void buildHash()
        {
            float cs = hashCell = 4;
            var bx = bounds;
            hx0 = bx.minX - 8; hz0 = bx.minZ - 8;
            hw = Mathf.CeilToInt((bx.maxX - bx.minX + 16) / cs);
            hd = Mathf.CeilToInt((bx.maxZ - bx.minZ + 16) / cs);
            hash = new List<int>[hw * hd];
            for (int i = 0; i < hash.Length; i++) hash[i] = new List<int>();
            blockStamp = new uint[blocks.Count];
            foreach (var b in blocks)
            {
                int x0 = hxiD(b.aMinD.x), x1 = hxiD(b.aMaxD.x);
                int z0 = hziD(b.aMinD.z), z1 = hziD(b.aMaxD.z);
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) hash[z * hw + x].Add(b.id);
            }
        }
        int hxi(float x) => Math.Max(0, Math.Min(hw - 1, Mathf.FloorToInt((x - hx0) / hashCell)));
        int hzi(float z) => Math.Max(0, Math.Min(hd - 1, Mathf.FloorToInt((z - hz0) / hashCell)));
        int hxiD(double x) => Math.Max(0, Math.Min(hw - 1, (int)Math.Floor((x - hx0) / hashCell)));
        int hziD(double z) => Math.Max(0, Math.Min(hd - 1, (int)Math.Floor((z - hz0) / hashCell)));

        // the build's broadphase + point test in double (faces, the hidden-face test, grounded bottoms — level.js does these
        // in JS doubles, and the face list feeds the lightmap layout checksum)
        List<int> queryBlocksD(double minX, double minZ, double maxX, double maxZ, List<int> outL)
        {
            outL.Clear();
            uint st = ++_stamp;
            int x0 = hxiD(minX), x1 = hxiD(maxX), z0 = hziD(minZ), z1 = hziD(maxZ);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    var cell = hash[z * hw + x];
                    for (int i = 0; i < cell.Count; i++)
                    {
                        int id = cell[i];
                        if (blockStamp[id] != st) { blockStamp[id] = st; outL.Add(id); }
                    }
                }
            return outL;
        }
        static bool pointInBlockD(Block b, D3 p)
        {
            D3 d = p - b.cD;
            return Math.Abs(d.dot(b.axD[0])) < b.hD.x && Math.Abs(d.dot(b.axD[1])) < b.hD.y && Math.Abs(d.dot(b.axD[2])) < b.hD.z;
        }
        readonly List<int> _qtmpD = new List<int>();
        bool pointInsideD(D3 p, int exclude)
        {
            var ids = queryBlocksD(p.x - 0.01, p.z - 0.01, p.x + 0.01, p.z + 0.01, _qtmpD);
            foreach (int id in ids)
            {
                if (id == exclude) continue;
                var b = blocks[id];
                if (!b.solid) continue;
                if (pointInBlockD(b, p)) return true;
            }
            return false;
        }

        // Unique block ids whose hash cells overlap the XZ rectangle.
        public List<int> queryBlocks(float minX, float minZ, float maxX, float maxZ, List<int> outL)
        {
            outL.Clear();
            uint st = ++_stamp;
            int x0 = hxi(minX), x1 = hxi(maxX), z0 = hzi(minZ), z1 = hzi(maxZ);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    var cell = hash[z * hw + x];
                    for (int i = 0; i < cell.Count; i++)
                    {
                        int id = cell[i];
                        if (blockStamp[id] != st) { blockStamp[id] = st; outL.Add(id); }
                    }
                }
            return outL;
        }

        public bool pointInBlock(Block b, Vector3 p, float pad = 0)
        {
            Vector3 d = p - b.center;
            return Mathf.Abs(Vector3.Dot(d, b.axes[0])) < b.half.x + pad &&
                   Mathf.Abs(Vector3.Dot(d, b.axes[1])) < b.half.y + pad &&
                   Mathf.Abs(Vector3.Dot(d, b.axes[2])) < b.half.z + pad;
        }

        readonly List<int> _qtmp = new List<int>(), _qtmp2 = new List<int>();

        public bool pointInside(Vector3 p, float pad = 0, int exclude = -1)
        {
            var ids = queryBlocks(p.x - 0.01f, p.z - 0.01f, p.x + 0.01f, p.z + 0.01f, _qtmp);
            foreach (int id in ids)
            {
                if (id == exclude) continue;
                var b = blocks[id];
                if (!b.solid) continue;
                if (pointInBlock(b, p, pad)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- faces
        void buildFaces(Block b)
        {
            if (b.hidden) return;
            // in double, as level.js _buildFaces (the face list and the hashed origin / su / sv must equal the web's)
            var ax = b.axD;
            double[] h = { b.hD.x, b.hD.y, b.hD.z };
            for (int k = 0; k < 3; k++)
            {
                foreach (int sign in new[] { 1, -1 })
                {
                    D3 n = ax[k] * sign;
                    if (n.y < -0.5)
                    {
                        // underside: only keep if it floats well above the floor (overhangs)
                        double lowest = b.cD.y - h[1];
                        if (lowest < 0.5) continue;
                    }
                    int o0 = k == 0 ? 1 : 0, o1 = k == 2 ? 1 : 2;   // the other two axes, in order
                    int ui, vi;
                    if (Math.Abs(n.y) < 0.5)
                    {
                        // wall: v = the in-plane axis most aligned with world up
                        vi = Math.Abs(ax[o0].y) > Math.Abs(ax[o1].y) ? o0 : o1;
                        ui = o0 == vi ? o1 : o0;
                    }
                    else
                    {
                        ui = Math.Abs(ax[o0].x) >= Math.Abs(ax[o1].x) ? o0 : o1;
                        vi = o0 == ui ? o1 : o0;
                    }
                    D3 v = ax[vi];
                    if (Math.Abs(n.y) < 0.5) { if (v.y < 0) v = -v; }
                    else if (v.z < 0 && Math.Abs(v.z) > 0.3) v = -v;
                    D3 u = D3.cross(v, n);   // u x v = n
                    double su = 2 * h[ui], sv = 2 * h[vi];
                    D3 origin = b.cD.addScaled(n, h[k]).addScaled(u, -su / 2).addScaled(v, -sv / 2);
                    if (faceHidden(b.id, origin, u, v, n, su, sv)) continue;
                    Vector3 nf = n.f;
                    var face = new Face
                    {
                        id = faces.Count, block = b.id, n = nf, u = u.f, v = v.f, origin = origin.f, su = (float)su, sv = (float)sv,
                        nD = n, uD = u, vD = v, oD = origin, suD = su, svD = sv,
                        wall = Math.Abs(n.y) < 0.3, turf = n.y > 0.7, ceiling = n.y < -0.5,
                        paintable = b.paint && n.y > -0.5,
                        pattern = b.pattern, color = b.color,
                    };
                    face.mural = -1;
                    if (b.mural != null) foreach (var m in b.mural) if (n.x * m.n.x + n.y * m.n.y + n.z * m.n.z > 0.9) face.mural = m.id;
                    if (b.noPaint != null) foreach (var m in b.noPaint) if (n.x * m.x + n.y * m.y + n.z * m.z > 0.9) face.paintable = false;
                    if ((b.roof || b.perch) && n.y > 0.5) face.paintable = false;
                    if (face.wall)
                    {
                        D3 p = origin.addScaled(u, su / 2).addScaled(v, -0.06).addScaled(n, 0.06);
                        face.groundedBottom = pointInsideD(p, b.id) || p.y < 0.02;
                    }
                    b.faces[k * 2 + (sign > 0 ? 0 : 1)] = face.id;
                    faces.Add(face);
                }
            }
        }

        // A face is hidden when every sample point just outside it lies inside another solid block (level.js _faceHidden,
        // in double: a sample exactly on a neighbour's face then falls the same side as on the web).
        bool faceHidden(int block, D3 origin, D3 u, D3 v, D3 n, double su, double sv)
        {
            int nu = Math.Max(2, (int)Math.Ceiling(su / 1.25)), nv = Math.Max(2, (int)Math.Ceiling(sv / 1.25));
            for (int j = 0; j <= nv; j++)
                for (int i = 0; i <= nu; i++)
                {
                    double uu = Math.Min(su - 0.05, Math.Max(0.05, ((double)i / nu) * su));
                    double vv = Math.Min(sv - 0.05, Math.Max(0.05, ((double)j / nv) * sv));
                    D3 p = origin.addScaled(u, uu).addScaled(v, vv).addScaled(n, 0.03);
                    if (!pointInsideD(p, block)) return false;
                }
            return true;
        }

        // ---------------------------------------------------------------- baked-lighting atlas
        // Deterministic shelf layout of every rendered face at a fixed density, independent of the paint atlas/quality.
        public bool layoutLightmap(float ppm = 5, int size = 1024, int pad = 2)
        {
            var fs = faces.Where(f => !blocks[f.block].grate).ToList();
            var rects = fs.Select(f => (f, w: (int)Math.Ceiling(f.suD * ppm) + pad * 2, h: (int)Math.Ceiling(f.svD * ppm) + pad * 2)).ToList();
            rects.Sort((a, b) => b.h != a.h ? b.h - a.h : b.w != a.w ? b.w - a.w : a.f.id - b.f.id);
            int x = 0, y = 0, rowH = 0;
            foreach (var r in rects)
            {
                if (x + r.w > size) { x = 0; y += rowH; rowH = 0; }
                r.f.light = new AtlasRect { x = x, y = y, ppm = ppm, pad = pad };
                x += r.w; rowH = Math.Max(rowH, r.h);
            }
            lightSize = size;
            lightUsed = y + rowH;
            // checksum so a stale bake is never applied to a changed layout
            uint hsh = 2166136261;
            unchecked
            {
                foreach (var f in faces)
                    foreach (double val in new[] { f.oD.x, f.oD.y, f.oD.z, f.suD, f.svD })   // (the double build values, as the JS hashes)
                    {
                        hsh ^= (uint)(int)Math.Floor(val * 100.0 + 0.5);   // JS Math.round: halves go toward +∞ (-12.5 → -12)
                        hsh *= 16777619;
                    }
            }
            layoutHash = hsh.ToString("x");
            return lightUsed <= size;
        }

        // ---------------------------------------------------------------- render geometry
        // Every block renders as a rounded box: exposed edges get a real bevel (quarter-round strips + octant corners),
        // edges flush against other geometry stay sharp so floors never show grooves. Bevel vertices map into their face's
        // paint atlas (the padding holds extrapolated ink), so ink wraps smoothly over the rounded edges.
        // Requires faces to have been laid out in the paint atlas (face.atlas) — non-paintable faces render too.
        //
        // Vertex streams (three's custom attributes, packed into Unity's channels):
        //   COLOR      block colour (linear)
        //   uv0 xyzw   paintUv.xy, lightUv.xy
        //   uv1 xyzw   faceUv.xy (metres in the face frame), faceFlags.wall, faceFlags.groundedBottom
        //   uv2 xyzw   faceData: pattern, hasAtlas, su, sv
        //   uv3 xyzw   faceTan.xyz, faceFlags.mural
        public Mesh buildGeometry(float atlasSize, Func<Block, bool> filter = null)
        {
            filter ??= (b => !b.grate);
            var pos = new List<Vector3>(); var nor = new List<Vector3>(); var col = new List<Color>();
            var uv0 = new List<Vector4>(); var uv1 = new List<Vector4>(); var uv2 = new List<Vector4>(); var uv3 = new List<Vector4>();
            var idx = new List<int>();
            float LS = lightSize > 0 ? lightSize : 1;

            int vert(Face f, Vector3 p, Vector3 n)
            {
                int i = pos.Count;
                pos.Add(p); nor.Add(n);
                col.Add(f.color.linear);
                Vector3 q = p - f.origin;
                float cu = Vector3.Dot(q, f.u), cv = Vector3.Dot(q, f.v);
                Vector2 puv = f.atlas != null ? new Vector2((f.atlas.x + f.atlas.pad + cu * f.atlas.ppm) / atlasSize, (f.atlas.y + f.atlas.pad + cv * f.atlas.ppm) / atlasSize) : Vector2.zero;
                Vector2 luv = f.light != null ? new Vector2((f.light.x + f.light.pad + cu * f.light.ppm) / LS, (f.light.y + f.light.pad + cv * f.light.ppm) / LS) : new Vector2(-1, -1);
                uv0.Add(new Vector4(puv.x, puv.y, luv.x, luv.y));
                uv1.Add(new Vector4(cu, cv, f.wall ? 1 : 0, f.groundedBottom ? 1 : 0));
                uv2.Add(new Vector4(f.pattern, f.atlas != null ? 1 : 0, f.su, f.sv));
                uv3.Add(new Vector4(f.u.x, f.u.y, f.u.z, f.mural));
                return i;
            }
            // triangle with winding chosen so it faces along `n` (three's counter-clockwise front)
            void tri(int i0, int i1, int i2, Vector3 n)
            {
                Vector3 c = Vector3.Cross(pos[i1] - pos[i0], pos[i2] - pos[i0]);
                if (Vector3.Dot(c, n) >= 0) { idx.Add(i0); idx.Add(i1); idx.Add(i2); }
                else { idx.Add(i0); idx.Add(i2); idx.Add(i1); }
            }

            foreach (var b in blocks)
            {
                if ((!b.solid && !b.render) || !filter(b)) continue;
                var ax = b.axes;
                float[] h = { b.half.x, b.half.y, b.half.z };
                float minH = Mathf.Min(h[0], Mathf.Min(h[1], h[2]));
                // bevel scales with the block: chunky rounded edges on big structures, finer on crates/ramps/rails
                float bev = Mathf.Min(b.bevel ?? Mathf.Max(0.04f, Mathf.Min(0.13f, minH * 0.14f)), minH * 0.45f);
                int faceOf(int k, int s) => b.faces[k * 2 + (s > 0 ? 0 : 1)];
                // exposed-edge test (both faces rendered and nothing solid hugging the edge)
                var edgeCache = new Dictionary<int, bool>();
                bool bevelled(int k1, int s1, int k2, int s2)
                {
                    if (bev < 0.01f) return false;
                    int key = k1 < k2 ? (k1 * 1000 + (s1 + 1) * 100 + k2 * 10 + (s2 + 1)) : (k2 * 1000 + (s2 + 1) * 100 + k1 * 10 + (s1 + 1));
                    if (edgeCache.TryGetValue(key, out bool cached)) return cached;
                    bool ok = faceOf(k1, s1) >= 0 && faceOf(k2, s2) >= 0;
                    if (ok)
                    {
                        int k3 = 3 - k1 - k2;
                        for (float t = -1; t <= 1; t += 0.25f)
                        {
                            Vector3 E = b.center + ax[k1] * (s1 * h[k1]) + ax[k2] * (s2 * h[k2]) + ax[k3] * (t * h[k3] * 0.98f);
                            Vector3 Q = E + ax[k1] * (s1 * 0.04f) + ax[k2] * (s2 * 0.04f);
                            if (pointInside(Q, 0, b.id)) { ok = false; break; }
                        }
                    }
                    edgeCache[key] = ok;
                    return ok;
                }
                // --- faces (inset where the edge is bevelled)
                for (int k = 0; k < 3; k++)
                    foreach (int s in new[] { 1, -1 })
                    {
                        int fid = faceOf(k, s);
                        if (fid < 0) continue;
                        var f = faces[fid];
                        int i = k == 0 ? 1 : 0, j = k == 2 ? 1 : 2;
                        float ip = bevelled(k, s, i, 1) ? bev : 0, im = bevelled(k, s, i, -1) ? bev : 0;
                        float jp = bevelled(k, s, j, 1) ? bev : 0, jm = bevelled(k, s, j, -1) ? bev : 0;
                        Vector3 cf = b.center + ax[k] * (s * h[k]);
                        int corner(int si, int sj)
                        {
                            float di = si > 0 ? h[i] - ip : -(h[i] - im), dj = sj > 0 ? h[j] - jp : -(h[j] - jm);
                            return vert(f, cf + ax[i] * di + ax[j] * dj, f.n);
                        }
                        int v0 = corner(-1, -1), v1 = corner(1, -1), v2 = corner(1, 1), v3 = corner(-1, 1);
                        tri(v0, v1, v2, f.n); tri(v0, v2, v3, f.n);
                    }
                if (bev < 0.01f) continue;
                // --- edge strips
                const int SEG = 2;   // per half (4 segments per quarter-round)
                for (int k1 = 0; k1 < 3; k1++)
                    for (int k2 = k1 + 1; k2 < 3; k2++)
                        foreach (int s1 in new[] { 1, -1 })
                            foreach (int s2 in new[] { 1, -1 })
                            {
                                if (!bevelled(k1, s1, k2, s2)) continue;
                                int k3 = 3 - k1 - k2;
                                var fa = faces[faceOf(k1, s1)]; var fb = faces[faceOf(k2, s2)];
                                Vector3 nA = ax[k1] * s1, nB = ax[k2] * s2;
                                float endCut(int s3) => faceOf(k3, s3) >= 0 && bevelled(k3, s3, k1, s1) && bevelled(k3, s3, k2, s2) ? bev : 0;
                                float t0 = -h[k3] + endCut(-1), t1 = h[k3] - endCut(1);
                                Vector3 bas = b.center + nA * (h[k1] - bev) + nB * (h[k2] - bev);
                                for (int hf = 0; hf <= 1; hf++)
                                {
                                    var f = hf == 1 ? fb : fa;
                                    var rows = new List<(int r0, int r1, Vector3 n)>();
                                    for (int q = 0; q <= SEG; q++)
                                    {
                                        float th = (Mathf.PI / 4) * (hf + (float)q / SEG);
                                        Vector3 Nn = nA * Mathf.Cos(th) + nB * Mathf.Sin(th);
                                        int r0 = vert(f, bas + ax[k3] * t0 + Nn * bev, Nn);
                                        int r1 = vert(f, bas + ax[k3] * t1 + Nn * bev, Nn);
                                        rows.Add((r0, r1, Nn));
                                    }
                                    for (int q = 0; q < SEG; q++)
                                    {
                                        var (a0, a1, na) = rows[q]; var (b0, b1, _) = rows[q + 1];
                                        tri(a0, a1, b1, na); tri(a0, b1, b0, na);
                                    }
                                }
                            }
                // --- rounded corners (octant patches) where all three edges are bevelled
                const int NC = 3;
                foreach (int s0 in new[] { 1, -1 })
                    foreach (int s1 in new[] { 1, -1 })
                        foreach (int s2 in new[] { 1, -1 })
                        {
                            int[] sg = { s0, s1, s2 };
                            if (!(bevelled(0, s0, 1, s1) && bevelled(0, s0, 2, s2) && bevelled(1, s1, 2, s2))) continue;
                            Vector3 n0 = ax[0] * s0, n1 = ax[1] * s1, n2 = ax[2] * s2;
                            Vector3 c = b.center + n0 * (h[0] - bev) + n1 * (h[1] - bev) + n2 * (h[2] - bev);
                            // map the whole patch to the most "up" face (usually the top) so its ink matches what you see from above
                            int best = 0; float bd = -2;
                            Vector3[] ns = { n0, n1, n2 };
                            for (int a = 0; a < 3; a++) if (ns[a].y > bd) { bd = ns[a].y; best = a; }
                            var f = faces[faceOf(best, sg[best])];
                            var ids = new List<List<int>>();
                            for (int a = 0; a <= NC; a++)
                            {
                                ids.Add(new List<int>());
                                for (int bb = 0; bb <= NC - a; bb++)
                                {
                                    int cc = NC - a - bb;
                                    Vector3 Nn = (n0 * a + n1 * bb + n2 * cc).normalized;
                                    ids[a].Add(vert(f, c + Nn * bev, Nn));
                                }
                            }
                            Vector3 mid = (n0 + n1 + n2).normalized;
                            for (int a = 0; a < NC; a++)
                                for (int bb = 0; bb < NC - a; bb++)
                                {
                                    tri(ids[a][bb], ids[a + 1][bb], ids[a][bb + 1], mid);
                                    if (bb < NC - a - 1) tri(ids[a + 1][bb], ids[a + 1][bb + 1], ids[a][bb + 1], mid);
                                }
                        }
            }
            var mesh = new Mesh { name = "level", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetColors(col);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.SetUVs(3, uv3);
            mesh.SetTriangles(idx, 0, true);
            renderTris = idx.Count / 3;
            return mesh;
        }

        // Highest walkable surface under (x,z) below yMax (used by nav + spawns). Returns y or -Infinity.
        // skipGrates: what a squid would land on (squids drop straight through grates)
        public float groundHeight(float x, float z, float yMax = 50, bool skipGrates = false)
        {
            float best = float.NegativeInfinity;
            var ids = queryBlocks(x - 0.01f, z - 0.01f, x + 0.01f, z + 0.01f, _qtmp2);
            foreach (int id in ids)
            {
                var b = blocks[id];
                if (!b.solid || (skipGrates && b.grate)) continue;
                // intersect vertical line with the block's top face plane
                Vector3 n = b.axes[1];
                if (n.y < 0.5f) continue;
                Vector3 top = b.center + n * b.half.y;
                // plane: n·(p - top) = 0 → y = top.y - (n.x (x-top.x) + n.z (z-top.z)) / n.y
                float y = top.y - (n.x * (x - top.x) + n.z * (z - top.z)) / n.y;
                if (y <= yMax && y > best && pointInBlock(b, new Vector3(x, y - 0.01f, z), 0.001f)) best = y;
            }
            return best;
        }

        static BlockDef mirrorDef(BlockDef d)
        {
            var m = d.copy();
            if (d.mural != null) m.mural = d.mural.Select(x => new MuralRef(-x.n.x, x.n.y, -x.n.z, x.id)).ToList();
            if (d.noPaint != null) m.noPaint = d.noPaint.Select(x => new Vector3(-x.x, x.y, -x.z)).ToList();
            if (d.kind == "box") { m.min = new Vector3(-d.max.x, d.min.y, -d.max.z); m.max = new Vector3(-d.min.x, d.max.y, -d.min.z); }
            else if (d.kind == "obox") m.center = new Vector3(-d.center.x, d.center.y, -d.center.z);
            else { m.low = new Vector3(-d.low.x, d.low.y, -d.low.z); m.high = new Vector3(-d.high.x, d.high.y, -d.high.z); }
            // the exact doubles, mirrored the same way (level.js mirrorDef)
            if (d.dMin != null && d.dMax != null) { m.dMin = new[] { -d.dMax[0], d.dMin[1], -d.dMax[2] }; m.dMax = new[] { -d.dMin[0], d.dMax[1], -d.dMin[2] }; }
            if (d.dCenter != null) m.dCenter = new[] { -d.dCenter[0], d.dCenter[1], -d.dCenter[2] };
            if (d.dLow != null) m.dLow = new[] { -d.dLow[0], d.dLow[1], -d.dLow[2] };
            if (d.dHigh != null) m.dHigh = new[] { -d.dHigh[0], d.dHigh[1], -d.dHigh[2] };
            return m;
        }
    }
}
