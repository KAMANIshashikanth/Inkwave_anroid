// Zone Control's marks on the stage (fx/zoneMarks.js, condensed): every zone's outline painted on the floor as a band
// that follows the ground (sampled down onto the level), the live objective in its holder's ink (white while neutral,
// pulsing), the others as faint ghosts. Not ported from zoneMarks.js: the corner brackets, the reveal sweep and the
// flood front glow (the paint flood itself shows the front).
using System.Collections.Generic;
using UnityEngine;
using Inkwave.World;

namespace Inkwave
{
    public static class ZoneMarks
    {
        class Mark { public Zone zone; public GameObject go; public Material mat; }
        static readonly List<Mark> marks = new List<Mark>();
        static ZoneControl forZ;
        static readonly Hit _hit = new Hit();

        public static void clear()
        {
            foreach (var m in marks) { Ctx.destroy(m.go); Ctx.destroy(m.mat); }
            marks.Clear(); forZ = null;
        }

        public static void build(ZoneControl Z)
        {
            clear();
            if (Z == null) return;
            forZ = Z;
            var sh = Shader.Find("Inkwave/Fx/Tint");
            foreach (var z in Z.zones)
            {
                var v = new List<Vector3>(); var tri = new List<int>();
                foreach (var poly in z.def.polys) strip(poly, z, v, tri);
                if (v.Count == 0) continue;
                var mesh = new Mesh { name = "zone-mark" };
                mesh.SetVertices(v); mesh.SetTriangles(tri, 0); mesh.RecalculateBounds();
                var go = ThreeSpace.create("zone-mark-" + z.id);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mat = new Material(sh) { name = "zone-mark", renderQueue = 3001 };
                mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                marks.Add(new Mark { zone = z, go = go, mat = mat });
            }
        }

        // a band just inside the outline, its points dropped onto the floor that counts for the zone
        static void strip(Vector2[] poly, Zone z, List<Vector3> v, List<int> tri)
        {
            const float W = 0.3f, STEP = 0.5f;
            var pts = new List<Vector2>();
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Length];
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / STEP));
                for (int k = 0; k < n; k++) pts.Add(Vector2.Lerp(a, b, k / (float)n));
            }
            int b0 = v.Count, N = pts.Count;
            Vector2 c = new Vector2(z.center.x, z.center.z);
            for (int i = 0; i < N; i++)
            {
                Vector2 p = pts[i], inward = (c - p).normalized;
                Vector2 q = p + inward * W;
                v.Add(new Vector3(p.x, floorY(p, z), p.y));
                v.Add(new Vector3(q.x, floorY(q, z), q.y));
            }
            for (int i = 0; i < N; i++)
            {
                int a = b0 + i * 2, b = b0 + ((i + 1) % N) * 2;
                tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1);
                tri.Add(a); tri.Add(a + 1); tri.Add(b); tri.Add(a + 1); tri.Add(b + 1); tri.Add(b);   // (both faces: the mirror flips winding)
            }
        }
        static float floorY(Vector2 p, Zone z)
        {
            float top = z.def.y1 + 2;
            var h = G.physics.raycast(new Vector3(p.x, top, p.y), Vector3.down, top - z.def.y0 + 2, _hit, true);
            return (h.hit ? top - h.dist : z.center.y) + 0.035f;
        }

        public static void update()
        {
            var Z = forZ;
            if (Z == null || marks.Count == 0) return;
            if (G.match == null || G.match.zones != Z) { clear(); return; }
            float pulse = 0.5f + 0.5f * Mathf.Sin(G.time * 4);
            foreach (var m in marks)
            {
                bool act = System.Array.IndexOf(Z.active.zones, m.zone) >= 0;
                bool held = m.zone.owner == 0 || m.zone.owner == 1;
                Color col = act && held ? G.teamColors[m.zone.owner] : Color.white;
                var lin = col.linear;
                m.mat.SetVector("_Color", new Vector4(lin.r, lin.g, lin.b, act ? 0.55f + 0.3f * pulse : 0.18f));
            }
        }
    }
}
