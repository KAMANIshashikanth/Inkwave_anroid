// The bots' Zone Control layer — port of bots.js ZonePlan + the brain's _zone* methods.
// One plan per ZoneControl, shared by every bot in a zones match: each zone's paint cells mapped to the nav nodes you'd
// stand on to ink them, built once; the live zones' ink re-scanned ~3×/s into per-node "need" (cells not yet ours, enemy
// ink weighted up); and per-team roles, re-dealt on every rotation / change of hands (and every 2 s):
//   paint — ink the zone's neediest patches (everyone, when the zone isn't ours; rollers / brushes / buckets always)
//   guard — hold it: stand on its enemy-facing edge, touch up and re-ink enemy ink (2–3 bots while we hold it)
//   watch — chargers / spinners: a perch on our side with a sightline over the zone, inking it from range
//   push  — 1–2 bots press forward past the zone while we hold it
// Two-zone centres split the team, more bodies on the zone we don't hold.
// Retaking (anti-snowball, no number fudging): while the other team holds the objective, bots off the zone regroup at a
// staging point just outside it on our side (role 'stage'), then push together once ≥ 3 are gathered or a teammate's
// special is ready ('push' wave: everyone inks one zone — on a two-zone centre the weaker one, which is enough to break
// the hold), chaining specials one after another; bombs go onto the zone's enemy ink; respawners super jump to the group.
using System.Collections.Generic;
using Inkwave.World;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class BotBrain
    {
        public static readonly HashSet<string> PAINTERS = new HashSet<string> { "roller", "brush", "bucket", "slosher" };

        // aim pitch that lobs a thrown sub (weapons.js throwVelocity: pitch + 0.28, +1.5 up, from 1.35 m, gravity 24) d metres
        // out to a spot dy above our feet; null when out of reach
        static float? lobPitch(float d, float dy, float speed)
        {
            float? best = null; float be = float.PositiveInfinity;
            for (float p = -0.5f; p <= 0.75f; p += 0.025f)
            {
                float tp = clamp(p + 0.28f, -0.3f, 1.1f), vx = Mathf.Cos(tp) * speed, vy = Mathf.Sin(tp) * speed + 1.5f, disc = vy * vy + 48 * (1.35f - dy);
                if (disc < 0) continue;
                float e = Mathf.Abs(vx * (vy + Mathf.Sqrt(disc)) / 24 - d);
                if (e < be) { be = e; best = p; }
            }
            return be < 1.2f ? best : null;
        }

        public struct ZoneRole { public string role; public int zone; }

        public class ZonePlan
        {
            public class StageSpot { public float x, y, z; public List<int> spots; }
            public class Info
            {
                public int[] cellNode; public List<int> nodes; public List<int>[] nb; public int reach; public float R;
                public List<int> ring, far; public List<Vector2[]> parts; public float y0, y1; public StageSpot[] stage;
                public readonly float[][] need = new float[2][]; public readonly float[] needSum = new float[2]; public readonly ushort[][] ink = new ushort[2][];
            }
            public class Wave { public string state = "free"; public float t0; public int zone = -1, pushes; }

            public readonly ZoneControl Z;
            public readonly Info[] info;
            float t = -1, roleT = -1; string sig = "";
            public readonly Dictionary<Actor, ZoneRole>[] roles = { new Dictionary<Actor, ZoneRole>(), new Dictionary<Actor, ZoneRole>() };
            // per-team retake wave: 'free' (we hold it / it's neutral) · 'stage' (regrouping) · 'push' (going in together)
            public readonly Wave[] waves = { new Wave(), new Wave() };
            public readonly float[] spNext = { 0, 0 };   // chained specials on a push: the next one may go at this time
            readonly int[] focus = { -1, -1 };

            public ZonePlan(ZoneControl z)
            {
                Z = z;
                var faces = new List<Face>();
                foreach (var f in G.level.faces) if (f.turf && f.atlas != null && f.grid >= 0) faces.Add(f);
                faces.Sort((x, y) => x.grid.CompareTo(y.grid));
                var starts = new int[faces.Count];
                for (int i = 0; i < faces.Count; i++) starts[i] = faces[i].grid;
                info = new Info[Z.zones.Count];
                for (int i = 0; i < Z.zones.Count; i++) info[i] = build(Z.zones[i], faces, starts);
            }

            static Info build(Zone z, List<Face> faces, int[] starts)
            {
                var nav = G.nav; var cells = z.cells; int n = cells.Length;
                var idx = new Dictionary<int, int>(); var nodes = new List<int>(); var cellNode = new int[n];
                float cx = z.center.x, cy = z.center.y, cz = z.center.z;
                float R = 2;
                for (int i = 0; i < n; i++)
                {
                    cellNode[i] = -1;
                    int k = cells[i];
                    int lo = 0, hi = starts.Length - 1;
                    while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (starts[mid] <= k) lo = mid; else hi = mid - 1; }
                    var f = faces[lo]; int loc = k - f.grid;
                    float s = (loc % f.nu + 0.5f) * f.cu, tt = (loc / f.nu + 0.5f) * f.cv;
                    var w = f.origin + f.u * s + f.v * tt;
                    R = Mathf.Max(R, Mathf.Sqrt(Sq(w.x - cx) + Sq(w.z - cz)));
                    int id = nav.nearest(w, 1.0f);
                    if (id < 0) continue;
                    var nd = nav.nodes[id];
                    if (Mathf.Sqrt(Sq(nd.x - w.x) + Sq(nd.z - w.z)) > 2.2f || Mathf.Abs(nd.y - w.y) > 1.8f) continue;   // nowhere to stand near it
                    if (!idx.TryGetValue(id, out int li)) { li = nodes.Count; idx[id] = li; nodes.Add(id); }
                    cellNode[i] = li;
                }
                int reach = 0; for (int i = 0; i < n; i++) if (cellNode[i] >= 0) reach++;
                // neighbourhoods (≤ 2.3 m, same level) so a pick weighs the patch round a node, not one square metre
                var nb = new List<int>[nodes.Count];
                for (int i = 0; i < nodes.Count; i++)
                {
                    var A = nav.nodes[nodes[i]]; var o = new List<int>();
                    for (int j = 0; j < nodes.Count; j++)
                    {
                        var B = nav.nodes[nodes[j]];
                        if (Mathf.Abs(A.x - B.x) < 2.4f && Mathf.Abs(A.z - B.z) < 2.4f && Mathf.Abs(A.y - B.y) < 1 && Mathf.Sqrt(Sq(A.x - B.x) + Sq(A.z - B.z)) <= 2.3f) o.Add(j);
                    }
                    nb[i] = o;
                }
                // nav nodes round the zone: ring (on / by it: guard + watch spots), far (3–18 m out: push)
                var ring = new List<int>(); var far = new List<int>();
                foreach (int id in nav.validIds)
                {
                    var q = nav.nodes[id]; float d = Mathf.Sqrt(Sq(q.x - cx) + Sq(q.z - cz));
                    if (q.zone >= 0) continue;
                    if (d <= R + 16) ring.Add(id);
                    if (d >= R + 3 && d <= R + 18) far.Add(id);
                }
                // staging spots: a patch of ground 3–9 m outside the zone on each team's own side (toward its spawn)
                var stage = new StageSpot[2];
                for (int t = 0; t < 2; t++)
                {
                    var p = G.level.spawnPads[t]; float ex = p.x - cx, ez = p.z - cz, el = Mathf.Sqrt(ex * ex + ez * ez); if (el == 0) el = 1;
                    int best = -1; float bs = float.NegativeInfinity;
                    foreach (int id in ring)
                    {
                        var q = nav.nodes[id]; float dx = q.x - cx, dz = q.z - cz, d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d < R + 3 || d > R + 9 || q.wet == 2) continue;
                        float sc = (dx * ex + dz * ez) / (d * el) * 3 - Mathf.Abs(d - (R + 5)) * 0.3f - Mathf.Abs(q.y - cy) * 0.35f - (q.wet != 0 ? 1 : 0);
                        if (sc > bs) { bs = sc; best = id; }
                    }
                    if (best < 0) continue;
                    var b = nav.nodes[best]; var spots = new List<int>();
                    foreach (int id in ring) { var q = nav.nodes[id]; if (Mathf.Sqrt(Sq(q.x - b.x) + Sq(q.z - b.z)) < 3.2f && Mathf.Abs(q.y - b.y) < 1.2f && q.wet != 2) spots.Add(id); }
                    if (spots.Count == 0) spots.Add(best);
                    stage[t] = new StageSpot { x = b.x, y = b.y, z = b.z, spots = spots };
                }
                var I = new Info
                {
                    cellNode = cellNode, nodes = nodes, nb = nb, reach = reach, R = R,
                    ring = ring.Count > 0 ? ring : new List<int>(nodes), far = far.Count > 0 ? far : new List<int>(ring.Count > 0 ? ring : nodes),
                    parts = z.def.polys, y0 = z.def.y0, y1 = z.def.y1, stage = stage,
                };
                for (int t = 0; t < 2; t++) { I.need[t] = new float[nodes.Count]; I.ink[t] = new ushort[nodes.Count]; }
                return I;
            }

            public bool isActive(int zi) { foreach (var z in Z.active.zones) if (z.id == zi) return true; return false; }
            public ZoneRole roleOf(Actor a) => roles[a.team].TryGetValue(a, out var r) ? r : new ZoneRole { role = "paint", zone = Z.active.zones[0].id };
            // unit xz direction from a zone toward team t's enemy spawn
            public Vector2 enemyDir(Zone zone, int t)
            {
                var p = G.level.spawnPads[1 - t]; float dx = p.x - zone.center.x, dz = p.z - zone.center.z, l = Mathf.Sqrt(dx * dx + dz * dz); if (l == 0) l = 1;
                return new Vector2(dx / l, dz / l);
            }
            // standing on (or right at the edge of) zone zi?
            public bool onZone(int zi, Vector3 p)
            {
                var I = info[zi]; var c = Z.zones[zi].center;
                return Mathf.Sqrt(Sq(p.x - c.x) + Sq(p.z - c.z)) < I.R + 1.5f && p.y > I.y0 - 1.5f && p.y < I.y1 + 2.5f;
            }
            // is (x, y, z) on a live zone?
            public bool onActive(float x, float y, float z)
            {
                foreach (var zn in Z.active.zones)
                {
                    var I = info[zn.id];
                    if (y < I.y0 - 1.5f || y > I.y1 + 2.5f) continue;
                    foreach (var poly in I.parts)
                    {
                        bool ins = false;
                        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                        {
                            float xi = poly[i].x, zi = poly[i].y, xj = poly[j].x, zj = poly[j].y;
                            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) ins = !ins;
                        }
                        if (ins) return true;
                    }
                }
                return false;
            }
            // the most-needed spot of zone zi for team t (e.g. a Vortex Strike's landing point)
            public NavNode hotspot(int zi, int t)
            {
                if (zi < 0 || !isActive(zi)) zi = Z.active.zones[0].id;
                var I = info[zi]; var need = I.need[t];
                float bv = -1; int bi = -1;
                for (int li = 0; li < I.nodes.Count; li++) { float v = 0; foreach (int k in I.nb[li]) v += need[k]; if (v > bv) { bv = v; bi = li; } }
                return bi >= 0 ? G.nav.nodes[I.nodes[bi]] : null;
            }

            public void tick()
            {
                float now = G.time;
                if (t >= 0 && now - t < 0.33f && now >= t) return;
                t = now;
                var grid = G.paint.grid;
                foreach (var z in Z.active.zones)
                {
                    var I = info[z.id]; var c = z.cells; var cn = I.cellNode;
                    float[] n0 = I.need[0], n1 = I.need[1]; ushort[] k0 = I.ink[0], k1 = I.ink[1];
                    System.Array.Clear(n0, 0, n0.Length); System.Array.Clear(n1, 0, n1.Length); System.Array.Clear(k0, 0, k0.Length); System.Array.Clear(k1, 0, k1.Length);
                    float s0 = 0, s1 = 0;
                    for (int i = 0; i < c.Length; i++)
                    {
                        int li = cn[i];
                        if (li < 0) continue;
                        byte g = grid[c[i]];
                        if (g == 1) k0[li]++; else if (g == 2) k1[li]++;
                        if (g != 1) { float v = g == 2 ? 1.5f : 1; n0[li] += v; s0 += v; }
                        if (g != 2) { float v = g == 1 ? 1.5f : 1; n1[li] += v; s1 += v; }
                    }
                    I.needSum[0] = s0; I.needSum[1] = s1;
                }
                wave(0, now); wave(1, now);
                var sb = new System.Text.StringBuilder();
                sb.Append(Z.active.id).Append(':').Append(Z.owner).Append(':');
                foreach (var z in Z.active.zones) sb.Append(z.owner).Append(',');
                sb.Append(':').Append(waves[0].state).Append(waves[1].state);
                string s = sb.ToString();
                if (s != sig || now - roleT > 2 || now < roleT) { sig = s; roleT = now; assign(0); assign(1); }
            }

            // retake waves for team t (only while the other team holds the objective)
            void wave(int t, float now)
            {
                var W = waves[t];
                if (Z.owner != 1 - t) { W.state = "free"; W.zone = -1; return; }
                if (W.state == "free")
                {
                    // go for one zone: on a two-zone centre the one they hold least firmly (neutralising either breaks their hold)
                    var zs = Z.active.zones; var b = zs[0];
                    foreach (var z in zs) if (z.share[1 - t] < b.share[1 - t]) b = z;
                    W.zone = b.id; W.state = "stage"; W.t0 = now;
                }
                var I = info[W.zone]; var st = I.stage[t]; var c = Z.zones[W.zone].center;
                int alive = 0, gathered = 0; bool sp = false;
                foreach (var a in G.actors)
                {
                    if (a.team != t || a.bot == null || !a.alive) continue;
                    alive++;
                    float dc = Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z));
                    bool near = (st != null && Mathf.Sqrt(Sq(a.pos.x - st.x) + Sq(a.pos.z - st.z)) < 8) || dc < I.R + 2;
                    if (near) gathered++;
                    if (a.specialReady() && dc < I.R + 18) sp = true;
                }
                if (W.state == "stage")
                {
                    float waited = now - W.t0;
                    if ((alive >= 3 && gathered >= 3) || (sp && gathered >= 2) || (gathered >= alive && alive > 0 && waited > 7) || waited > 15)
                    {
                        W.state = "push"; W.t0 = now; W.pushes++; spNext[t] = now;
                    }
                }
                else if (W.state == "push" && alive <= 1 && now - W.t0 > 4) { W.state = "stage"; W.t0 = now; }   // wiped out: regroup
            }

            void assign(int t)
            {
                var act = Z.active.zones; var prev = roles[t]; var o = new Dictionary<Actor, ZoneRole>();
                var bots = new List<Actor>();
                foreach (var a in G.actors) if (a.team == t && a.bot != null) bots.Add(a);
                bool holdAll = Z.owner == t;
                // 0 mid · 1 painter · 2 long range (chargers always keep a perch; spinners only while we hold — else they ink it)
                int kind(Actor a) => a.weapon.kind == "charger" || (LONG.Contains(a.weapon.kind) && holdAll) ? 2 : PAINTERS.Contains(a.weapon.kind) ? 1 : 0;
                bool wasPush(Actor a) => prev.TryGetValue(a, out var r) && r.role == "push";
                // pushers, only while we hold the whole objective: one, or two once it's safely inked (mid-range kits first)
                int nPush = 0;
                if (holdAll && bots.Count >= 3)
                {
                    bool safe = true; foreach (var z in act) if (z.share[t] < 0.9f) safe = false;
                    nPush = bots.Count >= 4 && safe ? 2 : 1;
                }
                var cand = new List<Actor>();
                foreach (var a in bots) if (kind(a) != 2) cand.Add(a);
                cand.Sort((x, y) =>
                {
                    int c = (wasPush(y) ? 1 : 0) - (wasPush(x) ? 1 : 0);
                    if (c != 0) return c;
                    c = kind(x) - kind(y);
                    return c != 0 ? c : x.slot - y.slot;
                });
                var pushers = new HashSet<Actor>();
                for (int i = 0; i < Mathf.Min(nPush, cand.Count); i++) pushers.Add(cand[i]);
                // zone per bot on a two-zone centre: one bot keeps a zone we hold, the rest go for the other; holding neither, 3
                // pile onto the one we're closest to taking (then move on) rather than splitting 2 / 2 (hysteresis: bots stay
                // put unless the other zone is clearly closer)
                var zoneOf = new Dictionary<Actor, int>();
                if (act.Length == 1) foreach (var a in bots) zoneOf[a] = act[0].id;
                else
                {
                    Zone z0 = act[0], z1 = act[1];
                    float w0 = z0.owner == t ? 1 : 3, w1 = z1.owner == t ? 1 : 3;
                    if (w0 == 3 && w1 == 3)
                    {
                        int pf = focus[t];
                        float f0 = z0.share[t] + (pf == z0.id ? 0.1f : 0), f1 = z1.share[t] + (pf == z1.id ? 0.1f : 0);
                        if (f0 >= f1) w1 = 1; else w0 = 1;
                        focus[t] = f0 >= f1 ? z0.id : z1.id;
                    }
                    int cap0 = Mathf.RoundToInt(bots.Count * w0 / (w0 + w1));
                    Vector3 pos(Actor a) => a.alive ? a.pos : G.level.spawnPads[t];
                    float dd(Actor a, Zone z) => Mathf.Sqrt(Sq(pos(a).x - z.center.x) + Sq(pos(a).z - z.center.z));
                    float key(Actor a) => dd(a, z0) - dd(a, z1) + (prev.TryGetValue(a, out var r) ? (r.zone == z0.id ? -5 : r.zone == z1.id ? 5 : 0) : 0);
                    var order = new List<Actor>(bots);
                    order.Sort((x, y) => key(x).CompareTo(key(y)));
                    for (int i = 0; i < order.Count; i++) zoneOf[order[i]] = i < cap0 ? z0.id : z1.id;
                }
                var W = waves[t];
                foreach (var a in bots)
                {
                    string role = pushers.Contains(a) ? "push" : kind(a) == 2 ? "watch" : holdAll && kind(a) != 1 ? "guard" : "paint";
                    int zone = zoneOf[a];
                    if (W.state != "free")
                    {
                        // locked out: everyone goes for the one zone; off it, wait at the staging spot until the push
                        zone = W.zone;
                        if (role != "watch" && W.state == "stage" && !(a.alive && onZone(W.zone, a.pos))) role = "stage";
                    }
                    o[a] = new ZoneRole { role = role, zone = zone };
                }
                // painters (rollers / brushes / buckets) guard by re-inking when we hold it: 'paint' already does that
                roles[t] = o;
            }
        }

        static ZonePlan _zplan;
        public static ZonePlan zonePlan()
        {
            var m = G.match; var Z = m?.zones;
            if (Z == null || m.attract || m.practice || G.nav == null || G.paint == null) return null;
            if (_zplan == null || _zplan.Z != Z) _zplan = new ZonePlan(Z);
            _zplan.tick();
            return _zplan;
        }
        static float Sq(float x) => x * x;

        // brain state (unused in Turf War): role + zone from the team plan, the hold timer at a guard / watch spot, and the
        // needy patch of the zone being aimed at
        string zRole; int zZone = -1; float zHoldUntil, zHoldDur, zAimT, zFace, zJumpAt, zBombScan; int zFail; ZoneObjective _zAct;
        class ZAim { public float x, y, z, d; }
        class ZBomb { public float yaw, pitch, t; public bool release; }
        ZAim _zAim; ZBomb zBomb;
        void resetZones() { zRole = null; zZone = -1; zHoldUntil = zHoldDur = zAimT = zFace = zJumpAt = zBombScan = 0; zFail = 0; _zAct = null; _zAim = null; zBomb = null; }

        // after respawning: super jump to the teammate (or jump beacon) closest to our zone when it's a long way off
        void zoneJump(ZonePlan P, float minD = 24, float chance = 0.8f)
        {
            var r = P.roleOf(a); var c = P.Z.zones[r.zone].center; float R = P.info[r.zone].R;
            float dSelf = Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z));
            if (dSelf < minD || random() > chance || r.role == "push") return;
            Actor best = null; SubItem bestB = null; float bd = Mathf.Min(dSelf - 12, R + 14);
            var W = P.waves[a.team]; var st = W.state != "free" ? P.info[r.zone].stage[a.team] : null;
            if (st != null)
            {
                // locked out: land with the group at the staging spot, never alone on their zone
                bd = 9;
                foreach (var o in G.actors)
                {
                    if (o == a || o.team != a.team || !o.alive || o.superJumpState != null || o.hp < PLAYER.hp * 0.45f || P.onZone(r.zone, o.pos)) continue;
                    float d = Mathf.Sqrt(Sq(o.pos.x - st.x) + Sq(o.pos.z - st.z));
                    if (d < bd && Vector3.Distance(o.pos, a.pos) > 18) { bd = d; best = o; }
                }
                if (best == null) return;
                if (a.superJump(best)) { path = null; goalTimer = 0; }
                return;
            }
            foreach (var o in G.actors)
            {
                if (o == a || o.team != a.team || !o.alive || o.superJumpState != null || o.hp < PLAYER.hp * 0.45f) continue;
                float d = Mathf.Sqrt(Sq(o.pos.x - c.x) + Sq(o.pos.z - c.z));
                if (d < bd && Vector3.Distance(o.pos, a.pos) > 18) { bd = d; best = o; }
            }
            foreach (var b in G.subs.beaconsFor(a.team, _beacons))
            {
                float d = Mathf.Sqrt(Sq(b.pos.x - c.x) + Sq(b.pos.z - c.z));
                if (d < bd - 2 && Vector3.Distance(b.pos, a.pos) > 18) { bd = d; bestB = b; best = null; }
            }
            bool ok = bestB != null ? G.subs.jumpToBeacon(a, bestB) : best != null && a.superJump(best);
            if (ok) { path = null; goalTimer = 0; }
        }

        // per frame: a rotation or a changed role / zone re-targets straight away
        void zoneSync(ZonePlan P)
        {
            var r = P.roleOf(a);
            if (P.Z.active != _zAct || r.role != zRole || r.zone != zZone)
            {
                bool rotated = P.Z.active != _zAct && _zAct != null;
                _zAct = P.Z.active; zRole = r.role; zZone = r.zone;
                goalTimer = 0; zHoldUntil = 0; zHoldDur = 0; zAimT = 0; _zAim = null;
                if (rotated && mode == "paint") path = null;
                if (rotated) zJumpAt = t + 0.4f + random() * 2;   // the objective moved a long way off: maybe jump there
            }
            // (after a rotation, a bot far from the new zone and not in a fight super jumps to a teammate already on it)
            if (zJumpAt > 0 && t >= zJumpAt)
            {
                zJumpAt = 0;
                if (mode == "paint" && target == null && a.alive && a.specialActive == null) zoneJump(P, 34, 0.5f);
            }
        }

        // take the fight? In range, or the foe is on / by our zone; otherwise keep inking the objective
        bool zoneEngage(ZonePlan P)
        {
            var tg = target;
            if (tg == null) return false;
            if (zRole == "push") return true;
            float d = Mathf.Sqrt(Sq(tg.pos.x - a.pos.x) + Sq(tg.pos.z - a.pos.z)), range = rangeOf();
            if (d < range * (zRole == "watch" ? 1.05f : 1.25f)) return true;
            if (zRole == "watch" || zRole == "stage") return false;   // (stagers wait for the group)
            var c = P.Z.zones[zZone].center;
            return Mathf.Sqrt(Sq(tg.pos.x - c.x) + Sq(tg.pos.z - c.z)) < P.info[zZone].R + 5;
        }
        // in a fight: watchers keep their perch while the foe is in range; guards don't chase more than ~10 m off the zone
        bool zoneHoldGround(ZonePlan P)
        {
            var tg = target; float range = rangeOf();
            float d = Mathf.Sqrt(Sq(tg.pos.x - a.pos.x) + Sq(tg.pos.z - a.pos.z));
            if (zRole == "watch") return d < range * 1.05f && d > 3;
            if (zRole == "stage") return d > 4;                          // hold the staging spot: shoot, don't chase
            if (zRole == "push" || d < 4) return false;
            // guards / painters: never chase a foe further off the zone than we are (shoot from here, then back to the ink)
            var c = P.Z.zones[zZone].center; float R = P.info[zZone].R;
            float tz = Mathf.Sqrt(Sq(tg.pos.x - c.x) + Sq(tg.pos.z - c.z)), sz = Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z));
            return tz > R + (zRole == "guard" ? 3 : 6) && tz > sz + 2;
        }

        // next spot to go to for our role
        void pickZoneGoal(ZonePlan P)
        {
            var nav = G.nav; int tm = a.team; var r = P.roleOf(a); int zi = r.zone; var I = P.info[zi]; var zone = P.Z.zones[zi];
            zRole = r.role; zZone = zi; zHoldDur = 0;
            string role = r.role;
            float needFrac = I.needSum[tm] / Mathf.Max(1, I.reach);
            // a guard with touch-ups to do paints; a watcher with nowhere to perch (or a zone slipping away) paints too
            if (role == "guard" && needFrac > 0.1f) role = "paint";
            int id = -1; float hold = 0;
            if (role == "stage")
            {
                // regroup just outside the zone on our side and wait for the push (the plan flips us to 'paint' when it goes)
                var st = I.stage[tm];
                if (st != null) { id = st.spots[(int)(random() * st.spots.Count)]; hold = 2 + random() * 2; goalTimer = 12; }
                else role = "guard";
            }
            if (role == "push") { id = zonePushNode(P, I, zone); goalTimer = 4 + random() * 3; }
            else if (role == "watch")
            {
                id = zoneWatchNode(P, I, zone);
                if (id >= 0) { hold = 3 + random() * 3; goalTimer = 12; }
            }
            else if (role == "guard" && id < 0) { id = zoneGuardNode(P, I, zone); hold = 1 + random() * 1.6f; goalTimer = 7; }
            if (id < 0) { id = zonePaintNode(P, I, zone); hold = 0; goalTimer = 3.5f + random() * 2; }
            // nothing left to ink on it: stand guard on it (or, failing that, press on past it)
            if (id < 0) { id = zoneGuardNode(P, I, zone); hold = 1 + random() * 1.5f; goalTimer = 6; }
            if (id < 0) { id = zonePushNode(P, I, zone); hold = 0; goalTimer = 4 + random() * 3; }
            if (id < 0) { pickPaintGoal(); return; }
            var n = nav.nodes[id];
            if (pathTo(n.pos, 0.3f)) { zHoldDur = hold; zFail = 0; }
            else if (++zFail >= 3) { zFail = 0; wiggle(0.8f); }   // no way out of here (off the nav mesh): shake loose
        }

        readonly List<Actor> _zMates = new List<Actor>();
        List<Actor> zoneMates()
        {
            _zMates.Clear();
            foreach (var o in G.actors) if (o != a && o.team == a.team && o.bot != null && o.alive && o.bot.goal >= 0) _zMates.Add(o);
            return _zMates;
        }

        // the neediest reachable patch of the zone (its not-ours ink round a node), nearby first, away from teammates' goals
        int zonePaintNode(ZonePlan P, ZonePlan.Info I, Zone zone)
        {
            var nav = G.nav; var need = I.need[a.team]; int N = I.nodes.Count;
            if (N == 0) return -1;
            var mates = zoneMates();
            int best = -1; float bs = float.NegativeInfinity;
            int step = N > 110 ? 2 : 1;
            for (int li = (int)(random() * step); li < N; li += step)
            {
                float v = 0;
                foreach (int k in I.nb[li]) v += need[k];
                if (v < 4) continue;
                var n = nav.nodes[I.nodes[li]];
                float d = Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) + Mathf.Abs(n.y - a.pos.y) * 1.5f;
                float sc = Mathf.Min(v, 60) * 0.25f - d * 0.16f + random() * 2;
                foreach (var m in mates) { var g = nav.nodes[m.bot.goal]; if (Mathf.Sqrt(Sq(g.x - n.x) + Sq(g.z - n.z)) < 3.5f) sc -= 4; }
                if (sc > bs) { bs = sc; best = I.nodes[li]; }
            }
            return best;
        }
        // a spot on / at the edge of the zone, on its enemy-facing side, apart from the other guards
        int zoneGuardNode(ZonePlan P, ZonePlan.Info I, Zone zone)
        {
            var nav = G.nav; var c = zone.center; var e = P.enemyDir(zone, a.team);
            var mates = zoneMates();
            int best = -1; float bs = float.NegativeInfinity;
            for (int k = 0; k < 40; k++)
            {
                int id = I.ring[(int)(random() * I.ring.Count)];
                var n = nav.nodes[id];
                float dx = n.x - c.x, dz = n.z - c.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d > I.R + 3 || n.wet == 2) continue;
                float side = (dx * e.x + dz * e.y) / Mathf.Max(d, 1);
                float sc = side * 2 + (d > I.R * 0.4f ? 1 : 0) - Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) * 0.05f + random() * 1.5f - Mathf.Abs(n.y - c.y) * 0.5f;
                foreach (var m in mates) { var g = nav.nodes[m.bot.goal]; if (Mathf.Sqrt(Sq(g.x - n.x) + Sq(g.z - n.z)) < 4) sc -= 3; }
                if (sc > bs) { bs = sc; best = id; }
            }
            return best;
        }
        // long range: a perch on our side of the zone, a little above it if possible, that can see it
        readonly List<(float sc, int id)> _zCands = new List<(float, int)>();
        int zoneWatchNode(ZonePlan P, ZonePlan.Info I, Zone zone)
        {
            var nav = G.nav; var c = zone.center; var e = P.enemyDir(zone, a.team); float range = rangeOf();
            var mates = zoneMates();
            float dMax = Mathf.Min(range * 0.85f, I.R + 12), dMin = Mathf.Min(I.R * 0.55f, dMax - 2);
            _zCands.Clear();
            for (int k = 0; k < 70; k++)
            {
                int id = I.ring[(int)(random() * I.ring.Count)];
                var n = nav.nodes[id];
                float dx = n.x - c.x, dz = n.z - c.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d < dMin || d > dMax || n.wet == 2) continue;
                float side = (dx * e.x + dz * e.y) / Mathf.Max(d, 1);
                float sc = clamp(n.y - c.y, -2, 4) * 1.1f - side * 1.6f - Mathf.Abs(d - range * 0.55f) * 0.1f - Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) * 0.04f + random() * 1.2f - (n.wet != 0 ? 1.5f : 0);
                foreach (var m in mates) { var g = nav.nodes[m.bot.goal]; if (Mathf.Sqrt(Sq(g.x - n.x) + Sq(g.z - n.z)) < 5) sc -= 4; }
                _zCands.Add((sc, id));
            }
            _zCands.Sort((x, y) => y.sc.CompareTo(x.sc));
            var to = new Vector3(c.x, c.y + 0.6f, c.z);
            for (int k = 0; k < Mathf.Min(6, _zCands.Count); k++)
            {
                var n = nav.nodes[_zCands[k].id];
                if (G.physics.los(new Vector3(n.x, n.y + 1.4f, n.z), to)) return _zCands[k].id;
            }
            return -1;
        }
        // pressure forward: unclaimed / enemy turf 3–18 m past the zone toward the enemy's side (never camping their spawn)
        int zonePushNode(ZonePlan P, ZonePlan.Info I, Zone zone)
        {
            var nav = G.nav; var c = zone.center; var e = P.enemyDir(zone, a.team); var ep = G.level.spawnPads[1 - a.team];
            int best = -1; float bs = float.NegativeInfinity;
            if (I.far.Count == 0) return -1;
            for (int k = 0; k < 28; k++)
            {
                int id = I.far[(int)(random() * I.far.Count)];
                var n = nav.nodes[id];
                if (n.zone >= 0 || n.wet == 2 || Mathf.Sqrt(Sq(n.x - ep.x) + Sq(n.z - ep.z)) < 22) continue;
                float dx = n.x - c.x, dz = n.z - c.z, d = Mathf.Sqrt(dx * dx + dz * dz), side = (dx * e.x + dz * e.y) / Mathf.Max(d, 1);
                if (side < -0.1f) continue;
                var near = G.paint.regionStats(n.x, n.y, n.z, 3, a.team, _stats);
                if (near.n == 0) continue;
                float v = near.empty + near.enemy * 1.4f;
                float sc = v * 10 + side * 2 - Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) * 0.1f + random() * 1.5f - (n.wet != 0 ? 1.5f : 0);
                if (sc > bs) { bs = sc; best = id; }
            }
            return best;
        }

        // a needy patch of our zone in reach of where we stand (re-picked ~1×/s); null = the normal paint scan decides
        ZAim zoneAim(ZonePlan P, float dt, bool moving, Vector3 move)
        {
            zAimT -= dt;
            if (zAimT <= 0)
            {
                zAimT = 0.7f + random() * 0.4f;
                _zAim = null;
                var w = a.weapon; int zi = zZone;
                if (zi < 0 || !P.isActive(zi)) return null;
                var I = P.info[zi]; var need = I.need[a.team]; var nav = G.nav;
                float far = CHARGES.Contains(w.kind) ? Mathf.Min(rangeOf() * 0.9f, 16) : w.kind == "bucket" || w.kind == "slosher" ? 7 : w.kind == "blaster" ? 6 : 5.5f;
                var c = P.Z.zones[zi].center;
                if (Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z)) > I.R + far) return null;
                float bs = float.NegativeInfinity; NavNode bp = null;
                for (int li = 0; li < I.nodes.Count; li++)
                {
                    if (need[li] < 3) continue;
                    var n = nav.nodes[I.nodes[li]]; float d = Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z));
                    if (d < 1.4f || d > far || Mathf.Abs(n.y - a.pos.y) > 3.5f) continue;
                    float sc = need[li] - d * 0.35f;
                    if (sc > bs) { bs = sc; bp = n; }
                }
                if (bp != null)
                {
                    // (short-range kids only look aside for it when they're standing, or it's roughly the way they're going)
                    bool ahead = !moving || Mathf.Abs(angleDiff(Mathf.Atan2(move.x, move.z), Mathf.Atan2(bp.x - a.pos.x, bp.z - a.pos.z))) < 1.1f;
                    if (CHARGES.Contains(w.kind) || ahead) _zAim = new ZAim { x = bp.x, y = bp.y, z = bp.z };
                }
            }
            var z = _zAim;
            if (z != null) z.d = Mathf.Sqrt(Sq(z.x - a.pos.x) + Sq(z.z - a.pos.z));
            return z;
        }

        // specials: break a hold on the zone (standing on / facing it), or defend it when foes turn up
        // (gauges fill fast in this mode — 4.5 p/s while the other team holds — so they're spent readily)
        bool zoneSpecial(ZonePlan P, bool fighting = false)
        {
            int tm = a.team, zi = zZone; var W = P.waves[tm];
            if (zi < 0 || !P.isActive(zi)) return false;
            if (W.state == "stage" && !fighting) return false;                // saved for the push
            if (W.state == "push" && G.time < P.spNext[tm]) return false;     // chained: one teammate at a time
            var zone = P.Z.zones[zi]; var I = P.info[zi]; var c = zone.center;
            float dz = Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z));
            if (dz > I.R + 12) return false;
            bool ours = P.Z.owner == tm;
            int foes = 0;
            foreach (var o in G.actors) if (o.team != tm && o.alive && Mathf.Sqrt(Sq(o.pos.x - c.x) + Sq(o.pos.z - c.z)) < I.R + 8) foes++;
            if (ours && foes == 0) return false;                                 // holding it quietly: keep it for the push-back
            string id = a.specialId != null && Config.SPECIALS.TryGetValue(a.specialId, out var sd) && sd.kind != null ? sd.kind : a.specialId;
            if ((id == "sonar" || id == "bubbler" || id == "wail" || id == "zooka" || id == "stamp" || id == "crab") && foes == 0) return false;
            // thrown / aimed ones go where we look: only while facing the zone or standing on it (fights: wantSpecial's aim)
            bool thrown = id == "storm" || id == "barrage" || id == "booyah" || id == "zooka" || id == "wail" || id == "blower";
            if (thrown && !fighting && dz > I.R * 0.7f && Mathf.Abs(angleDiff(aimYaw, Mathf.Atan2(c.x - a.pos.x, c.z - a.pos.z))) > 0.6f) { zFace = 0.8f; return false; }
            bool go = random() < (fighting ? 0.03f : W.state == "push" ? 0.2f : 0.08f);
            if (go && W.state == "push") P.spNext[tm] = G.time + 2.2f + random() * 0.8f;
            return go;
        }

        // a thrown sub onto the biggest patch of their ink on our zone in lobbing range (re-looked-for twice a second);
        // returns the aim to hold (yaw, pitch, release) while it's thrown
        ZBomb zoneBombAim(ZonePlan P, float dt)
        {
            if (zBomb != null) { zBomb.t -= dt; if (zBomb.t <= 0) zBomb = null; return zBomb; }
            zBombScan -= dt;
            var sub = a.sub ?? Config.SUBS["bomb"];
            if (zBombScan > 0 || bombCd > 0 || !THROWN.Contains(sub.kind) || a.ink < sub.inkCost + 10 || zRole == "watch") return null;
            if (Kits.sub(sub.kind)?.blocked(a, sub) ?? false) return null;   // one already out (Torpedo / Boomerang): don't wind up a throw
            zBombScan = 0.5f;
            int tm = a.team, zi = zZone;
            if (zi < 0 || !P.isActive(zi)) return null;
            var zone = P.Z.zones[zi];
            if (zone.owner != 1 - tm && zone.share[1 - tm] < 0.25f) return null;   // only to open up a zone they hold / are taking
            var I = P.info[zi]; var ink = I.ink[1 - tm]; var nav = G.nav;
            float bv = 24, bd = 0; NavNode bn = null;
            for (int li = 0; li < I.nodes.Count; li++)
            {
                if (ink[li] < 6) continue;
                var n = nav.nodes[I.nodes[li]]; float d = Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z));
                if (d < 4.5f || d > 12 || Mathf.Abs(n.y - a.pos.y) > 3) continue;
                float v = 0; foreach (int k in I.nb[li]) v += ink[k];
                if (v > bv) { bv = v; bn = n; bd = d; }
            }
            if (bn == null) return null;
            var pitch = lobPitch(bd, bn.y - a.pos.y, sub.throwSpeed > 0 ? sub.throwSpeed : 13.5f);
            if (pitch == null) return null;
            zBomb = new ZBomb { yaw = Mathf.Atan2(bn.x - a.pos.x, bn.z - a.pos.z), pitch = pitch.Value, t = 1.1f };
            return zBomb;
        }
    }
}
