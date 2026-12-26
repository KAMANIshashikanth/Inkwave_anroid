// A uGUI Graphic that draws vector primitives into one mesh: the strokes and fills the web HUD draws with SVG / canvas
// 2D (reticle rings and ticks, charge arcs, the respawn rings, the minimap's live layer, the diorama's jump arcs).
// Usage: shape.begin(); shape.ring(…); shape.line(…); …; shape.end(); — coordinates are local to the RectTransform's
// rect with y DOWN from the top-left corner (the canvas / SVG convention the JS uses), unless `centred` is set, in which
// case (0,0) is the rect's centre and y still points down. One draw call per UiShape; rebuilt only when end() is called.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    [RequireComponent(typeof(CanvasRenderer))]
    public class UiShape : MaskableGraphic
    {
        public bool centred;
        readonly List<UIVertex> verts = new List<UIVertex>(256);
        readonly List<int> tris = new List<int>(512);
        bool building;

        public static UiShape make(Transform parent, string name, bool centred = false)
        {
            var rt = UiKit.node(name, parent);
            var s = rt.gameObject.AddComponent<UiShape>();
            s.raycastTarget = false;
            s.centred = centred;
            return s;
        }

        public void begin() { verts.Clear(); tris.Clear(); building = true; }
        public void end() { building = false; SetVerticesDirty(); }
        public void clear() { begin(); end(); }

        Vector2 P(float x, float y)
        {
            var r = rectTransform.rect;
            return centred ? new Vector2(r.center.x + x, r.center.y - y) : new Vector2(r.xMin + x, r.yMax - y);
        }
        int V(float x, float y, Color32 c)
        {
            var v = UIVertex.simpleVert;
            v.position = P(x, y); v.color = c;
            verts.Add(v);
            return verts.Count - 1;
        }
        void T(int a, int b, int c) { tris.Add(a); tris.Add(b); tris.Add(c); }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (verts.Count == 0) return;
            vh.AddUIVertexStream(verts, tris);
        }

        // ---- fills
        public void disc(float x, float y, float r, Color c, int seg = 0)
        {
            if (r <= 0.01f) return;
            seg = seg > 0 ? seg : Mathf.Clamp(Mathf.CeilToInt(r * 0.9f), 12, 48);
            Color32 cc = c;
            int ctr = V(x, y, cc), first = verts.Count;
            for (int i = 0; i <= seg; i++) { float a = i * Mathf.PI * 2 / seg; V(x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r, cc); }
            for (int i = 0; i < seg; i++) T(ctr, first + i, first + i + 1);
        }
        public void poly(IList<Vector2> pts, Color c)
        {
            if (pts.Count < 3) return;
            Color32 cc = c; int b = verts.Count;
            foreach (var p in pts) V(p.x, p.y, cc);
            for (int i = 1; i < pts.Count - 1; i++) T(b, b + i, b + i + 1);   // convex fan
        }
        public void quad(Vector2 a, Vector2 b, Vector2 c2, Vector2 d, Color c)
        {
            Color32 cc = c; int i0 = V(a.x, a.y, cc), i1 = V(b.x, b.y, cc), i2 = V(c2.x, c2.y, cc), i3 = V(d.x, d.y, cc);
            T(i0, i1, i2); T(i0, i2, i3);
        }
        public void rect(float x, float y, float w, float h, Color c) => quad(new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h), c);

        // ---- strokes
        /** an arc of a ring: angles in radians, 0 = +x, clockwise (y down), from a0 to a1 */
        public void arc(float x, float y, float r, float w, float a0, float a1, Color c, int seg = 0)
        {
            if (w <= 0 || Mathf.Abs(a1 - a0) < 1e-4f) return;
            float span = a1 - a0;
            seg = seg > 0 ? seg : Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(span) * r * 0.25f), 6, 64);
            Color32 cc = c; float ri = r - w / 2, ro = r + w / 2;
            int b = verts.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = a0 + span * i / seg, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                V(x + cs * ri, y + sn * ri, cc); V(x + cs * ro, y + sn * ro, cc);
            }
            for (int i = 0; i < seg; i++) { int k = b + i * 2; T(k, k + 1, k + 3); T(k, k + 3, k + 2); }
        }
        public void ring(float x, float y, float r, float w, Color c, int seg = 0) => arc(x, y, r, w, 0, Mathf.PI * 2, c, seg);
        /** a progress ring: starts at 12 o'clock and runs clockwise for frac of the circle (SVG rotate(-90) + dashoffset) */
        public void progress(float x, float y, float r, float w, float frac, Color c, bool caps = true)
        {
            frac = Mathf.Clamp01(frac);
            if (frac <= 0.001f) return;
            float a0 = -Mathf.PI / 2, a1 = a0 + frac * Mathf.PI * 2;
            arc(x, y, r, w, a0, a1, c);
            if (caps && frac < 0.999f) { disc(x + Mathf.Cos(a0) * r, y + Mathf.Sin(a0) * r, w / 2, c, 10); disc(x + Mathf.Cos(a1) * r, y + Mathf.Sin(a1) * r, w / 2, c, 10); }
        }
        /** a dashed ring: dash and gap lengths in px along the circumference, phase in px */
        public void dashedRing(float x, float y, float r, float w, float dash, float gap, float phase, Color c)
        {
            float C = Mathf.PI * 2 * r; if (C < 1 || dash <= 0) return;
            float step = dash + gap;
            for (float s = -((phase % step) + step) % step; s < C; s += step)
            {
                float s0 = Mathf.Max(0, s), s1 = Mathf.Min(C, s + dash);
                if (s1 > s0) arc(x, y, r, w, s0 / r, s1 / r, c, Mathf.Max(2, Mathf.CeilToInt((s1 - s0) * 0.3f)));
            }
        }
        public void line(float x0, float y0, float x1, float y1, float w, Color c, bool roundCaps = false)
        {
            float dx = x1 - x0, dy = y1 - y0, L = Mathf.Sqrt(dx * dx + dy * dy);
            if (L < 1e-4f) { if (roundCaps) disc(x0, y0, w / 2, c, 10); return; }
            float nx = -dy / L * w / 2, ny = dx / L * w / 2;
            quad(new Vector2(x0 + nx, y0 + ny), new Vector2(x1 + nx, y1 + ny), new Vector2(x1 - nx, y1 - ny), new Vector2(x0 - nx, y0 - ny), c);
            if (roundCaps) { disc(x0, y0, w / 2, c, 10); disc(x1, y1, w / 2, c, 10); }
        }
        readonly List<Vector2> _pl = new List<Vector2>(64);
        /** a polyline with mitred joins (round caps optional) */
        public void polyline(IList<Vector2> pts, float w, Color c, bool roundCaps = true)
        {
            int n = pts.Count; if (n < 2) return;
            Color32 cc = c; int b = verts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 d0 = i > 0 ? (pts[i] - pts[i - 1]).normalized : (pts[1] - pts[0]).normalized;
                Vector2 d1 = i < n - 1 ? (pts[i + 1] - pts[i]).normalized : d0;
                Vector2 t = (d0 + d1); if (t.sqrMagnitude < 1e-6f) t = d1; t.Normalize();
                Vector2 nrm = new Vector2(-t.y, t.x);
                float k = Mathf.Max(0.35f, Vector2.Dot(nrm, new Vector2(-d1.y, d1.x)));
                float h = Mathf.Min(w * 2, w / 2 / k);
                V(pts[i].x + nrm.x * h, pts[i].y + nrm.y * h, cc); V(pts[i].x - nrm.x * h, pts[i].y - nrm.y * h, cc);
            }
            for (int i = 0; i < n - 1; i++) { int k = b + i * 2; T(k, k + 2, k + 3); T(k, k + 3, k + 1); }
            if (roundCaps) { disc(pts[0].x, pts[0].y, w / 2, c, 10); disc(pts[n - 1].x, pts[n - 1].y, w / 2, c, 10); }
        }
        /** a quadratic Bézier from a to b with control q (from u0 to u1 of the curve) */
        public void quadCurve(Vector2 a, Vector2 q, Vector2 b, float w, Color c, float u0 = 0, float u1 = 1, int seg = 20, bool roundCaps = true)
        {
            _pl.Clear();
            for (int i = 0; i <= seg; i++) _pl.Add(qAt(a, q, b, Mathf.Lerp(u0, u1, i / (float)seg)));
            polyline(_pl, w, c, roundCaps);
        }
        /** dots along a quadratic, spaced `gap` px apart, phase-shifted (moving dashes of a dotted stroke) */
        public void quadDots(Vector2 a, Vector2 q, Vector2 b, float r, float gap, float phase, Color c, float u0 = 0, float u1 = 1)
        {
            const int N = 32;
            float acc = 0, next = ((phase % gap) + gap) % gap;
            Vector2 prev = qAt(a, q, b, u0);
            if (next < 0.01f) disc(prev.x, prev.y, r, c, 8);
            for (int i = 1; i <= N; i++)
            {
                Vector2 p = qAt(a, q, b, Mathf.Lerp(u0, u1, i / (float)N));
                float L = (p - prev).magnitude;
                while (acc + L >= next && L > 1e-4f)
                {
                    float t = (next - acc) / L; var d = Vector2.Lerp(prev, p, t);
                    disc(d.x, d.y, r, c, 8);
                    next += gap;
                }
                acc += L; prev = p;
            }
        }
        public static Vector2 qAt(Vector2 a, Vector2 q, Vector2 b, float u) => (1 - u) * (1 - u) * a + 2 * u * (1 - u) * q + u * u * b;
    }
}
