// Port of src/fx/swimWake.js — swim wakes drawn into the ink surface itself (Shaders/Level/Level.shader, "swim wakes",
// under INK_RIPPLES). Up to 4 swimmers near the camera — the local player always first — each keep a 12-point trail of
// where they swam (a new point every ~0.75 m, the live head as the last point, breaks where they left the ink). The
// shader turns every trail segment into an expanding ripple (their envelope opens into the V-wake) and pushes a glossy
// mound up over the submerged body. Uploaded as globals in Unity world (three space with z mirrored), like the ripples.
using System.Collections.Generic;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class SwimWake
    {
        const int SLOTS = 4, PTS = 12;
        const float LIFE = 1.15f, SPACING = 0.75f, BREAK = -9;

        class Slot
        {
            public Actor actor; public readonly List<Vector4> pts = new List<Vector4>(PTS + 2);
            public float k, speedK; public Vector3 fwd = new Vector3(0, 0, 1), head; public Vector3? last; public bool swimming;
        }
        readonly Slot[] slots = new Slot[SLOTS];
        readonly List<Actor> cand = new List<Actor>(8);
        readonly Dictionary<Actor, float> d2 = new Dictionary<Actor, float>();
        readonly System.Comparison<Actor> byDist;
        readonly Vector4[] W = new Vector4[SLOTS * PTS], B = new Vector4[SLOTS], H = new Vector4[SLOTS], F = new Vector4[SLOTS];
        static readonly int ID_Wake = Shader.PropertyToID("_Wake"), ID_WakeB = Shader.PropertyToID("_WakeB"), ID_SwimH = Shader.PropertyToID("_SwimH"),
            ID_SwimF = Shader.PropertyToID("_SwimF"), ID_WakeTime = Shader.PropertyToID("_WakeTime");

        public SwimWake()
        {
            for (int i = 0; i < SLOTS; i++) { slots[i] = new Slot(); B[i] = H[i] = new Vector4(0, -999, 0, 0); F[i] = new Vector4(0, 0, 1, 0); }
            for (int i = 0; i < W.Length; i++) W[i] = new Vector4(0, 0, 0, BREAK);
            byDist = (x, y) => d2[x].CompareTo(d2[y]);
            upload();
        }

        public void reset()
        {
            foreach (var s in slots) { s.actor = null; s.pts.Clear(); s.k = 0; s.last = null; s.swimming = false; }
            upload();
        }

        static bool isBreak(Vector4 p) => p.w == BREAK;

        public void update(float dt, Vector3 camPos)
        {
            float now = G.time;
            var m = G.match;
            // who is in the ink near the camera
            cand.Clear(); d2.Clear();
            if (m != null && m.state != "results")
            {
                foreach (var a in m.actors)
                {
                    if (!a.alive) continue;
                    string f = a.anim.form;
                    if (f != "swim" && f != "climb") continue;
                    float dd = (a.pos - camPos).sqrMagnitude;
                    if (!a.isLocal && dd > 38 * 38) continue;
                    cand.Add(a); d2[a] = a.isLocal ? -1 : dd;
                }
                if (cand.Count > 1) cand.Sort(byDist);
            }
            foreach (var s in slots) s.swimming = false;
            foreach (var a in cand)
            {
                Slot s = null;
                foreach (var o in slots) if (o.actor == a) { s = o; break; }
                if (s == null) foreach (var o in slots) if (o.actor == null) { s = o; break; }
                if (s == null && a.isLocal)
                {   // the local player always gets one: take the farthest bot's
                    float worst = float.MinValue;
                    foreach (var o in slots) { float od = o.actor != null && d2.TryGetValue(o.actor, out var v) ? v : float.MaxValue; if (o.actor != null && od > worst) { worst = od; s = o; } }
                    if (s != null) { s.pts.Clear(); s.last = null; s.k = 0; }
                }
                if (s == null) continue;
                if (s.actor != a) { s.actor = a; s.pts.Clear(); s.last = null; s.k = 0; }
                s.swimming = true;
            }
            foreach (var s in slots)
            {
                var a = s.actor;
                if (a == null) continue;
                // expire old points (a break marker at the front is meaningless)
                while (s.pts.Count > 0 && (isBreak(s.pts[0]) || now - s.pts[0].w > LIFE)) s.pts.RemoveAt(0);
                if (s.swimming)
                {
                    var p = a.pos; var v = a.vel; float sp = v.magnitude;
                    if (sp > 0.6f) s.fwd = new Vector3(v.x, a.anim.form == "climb" ? v.y : 0, v.z).normalized;
                    s.speedK = damp(s.speedK, clamp(sp / 11.8f, 0, 1), 10, dt);
                    // teleports / re-entries start a new trail (never draw a ripple across a jump or a respawn)
                    if (s.last.HasValue && (s.last.Value - p).sqrMagnitude > 2.5f * 2.5f)
                    {
                        if (s.pts.Count > 0 && !isBreak(s.pts[s.pts.Count - 1])) s.pts.Add(new Vector4(0, 0, 0, BREAK));
                        s.last = null;
                    }
                    if (!s.last.HasValue || (s.last.Value - p).sqrMagnitude > SPACING * SPACING)
                    {
                        if (sp > 0.8f || !s.last.HasValue) { s.pts.Add(new Vector4(p.x, p.y, p.z, now)); s.last = p; }
                    }
                    s.head = p;
                    s.k = damp(s.k, 1, 14, dt);
                }
                else
                {
                    // left the ink (jumped, emerged, splatted): the mound sinks away, the trail ages out, then the slot frees
                    if (s.pts.Count > 0 && !isBreak(s.pts[s.pts.Count - 1])) s.pts.Add(new Vector4(0, 0, 0, BREAK));
                    s.last = null;
                    s.k = damp(s.k, 0, 16, dt);
                    bool anyLive = false; foreach (var o in s.pts) if (!isBreak(o)) { anyLive = true; break; }
                    if (s.k < 0.004f && !anyLive) { s.actor = null; s.pts.Clear(); s.k = 0; }
                }
                while (s.pts.Count > PTS - 1) s.pts.RemoveAt(0);
            }
            // upload (three space → Unity world: z mirrored)
            for (int si = 0; si < SLOTS; si++)
            {
                var s = slots[si]; int b = si * PTS, n = 0;
                if (s.actor != null)
                {
                    float cx = 0, cy = 0, cz = 0; int c = 0;
                    foreach (var o in s.pts)
                    {
                        W[b + n++] = isBreak(o) ? new Vector4(0, 0, 0, BREAK) : new Vector4(o.x, o.y, -o.z, o.w);
                        if (!isBreak(o)) { cx += o.x; cy += o.y; cz += o.z; c++; }
                    }
                    // the live head closes the trail while swimming (age 0 at the body)
                    if (s.swimming) { W[b + n++] = new Vector4(s.head.x, s.head.y, -s.head.z, now); cx += s.head.x; cy += s.head.y; cz += s.head.z; c++; }
                    if (c > 0)
                    {
                        cx /= c; cy /= c; cz /= c;
                        float r = 0;
                        for (int i = 0; i < n; i++) { var w = W[b + i]; if (w.w != BREAK) r = Mathf.Max(r, new Vector3(w.x - cx, w.y - cy, -w.z - cz).magnitude); }
                        r = Mathf.Max(r, new Vector3(s.head.x - cx, s.head.y - cy, s.head.z - cz).magnitude);
                        B[si] = new Vector4(cx, cy, -cz, r + 1.6f);
                    }
                    else B[si] = new Vector4(0, -999, 0, 0);
                    H[si] = new Vector4(s.head.x, s.head.y, -s.head.z, s.k);
                    F[si] = new Vector4(s.fwd.x, s.fwd.y, -s.fwd.z, s.speedK);
                }
                else { B[si] = new Vector4(0, -999, 0, 0); H[si] = new Vector4(0, -999, 0, 0); }
                for (int i = n; i < PTS; i++) W[b + i] = new Vector4(0, 0, 0, BREAK);
            }
            upload();
            Shader.SetGlobalFloat(ID_WakeTime, now);
        }

        void upload()
        {
            Shader.SetGlobalVectorArray(ID_Wake, W);
            Shader.SetGlobalVectorArray(ID_WakeB, B);
            Shader.SetGlobalVectorArray(ID_SwimH, H);
            Shader.SetGlobalVectorArray(ID_SwimF, F);
        }
    }
}
