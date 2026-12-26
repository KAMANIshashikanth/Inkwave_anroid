// Port of src/game/zones.js — Zone Control, the rules engine (no UI). A match with mode "zones" owns one (match.zones).
// Online (netEvent / follower) is not ported: offline only.
//
// There is a central objective (one zone, or two zones that must BOTH be held) and one side zone per team half (Alpha's
// is given; Bravo's is its 180° mirror). Only one objective is operational at a time: the centre to start with, then
// every 30–60 s the operational one swaps between the centre and a side zone.
//   • coverage: the share of the zone's inkable floor each team has inked. Taking a zone needs ≥ 80 %; a held zone is
//     neutralised when the other team inks ≥ 40 % of it. An objective is held when a team holds all of its zones.
//   • countdown: each team starts at 100. Holding the operational objective counts you down — 1 pt/s at the centre; a
//     side zone on your own half 1 pt / 2 s; a side zone on the enemy's half 1 pt / 0.5 s. A team at 0 wins on the spot.
//   • penalty: losing the objective to the other team (not merely going neutral) costs ROUND(0.75 × (start − end))
//     (+1 if start was 100) — a lock counted off (holding the objective) before the count moves again. Not the score.
//   • specials: while one team holds the objective, the other team's gauges fill at 4.5 p/s; while nobody holds it, the
//     team that's behind fills at 1.5 p/s.
//   • time (5 min) + overtime (see timeUp / overtimeStep). The last 30 s and overtime are played on the centre only.
//   • ink: taking a zone floods it with the taker's ink (PaintSystem.flood; nobody is credited); an objective that
//     becomes operational is wiped back to bare floor first (in step with the zone marks' reveal).
// Events: zones:zone { data zone, owner } · zones:control { owner, prev, id = objective } · zones:penalty { team, amount }
//   zones:active { id = objective, final, moved } · zones:contest { owner = holder, share } · zones:overtime { team = losing }
//   zones:end { team = winner, reason }
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class Zone
    {
        public int id, home, owner = -1; public string kind; public ZoneDef def;
        public readonly float[] share = new float[2];
        public float hold, warnT = -99; public bool warnArmed = true;
        public int[] cells; public Vector3 center; public float reach;
        public FloodRegion region;
        public float floodT0 = -99, floodDur, floodReach; public int floodTeam; public bool floodLinear;   // (the marks read the front)
    }
    public class ZoneObjective { public string id; public Zone[] zones; public int home; }

    public class ZoneControl
    {
        const float FINAL = ZONES.finalCentre, WARN = ZONES.warn, WARN_GAP = 4, MIN_STINT = 10, FILL_T = 0.6f, WIPE_T = 0.7f;
        public readonly Match match;
        public readonly List<Zone> zones = new List<Zone>();
        public readonly ZoneObjective[] objectives;
        public ZoneObjective active;
        public int owner = -1, lastOwner = -1, otLosing = -1;
        public float neutralT, clock, nextSwap, overtimeT, sampleT;
        public readonly float[] count = { ZONES.count, ZONES.count }, penalty = { 0, 0 }, start = { ZONES.count, ZONES.count }, holdT = { 0, 0 };
        readonly float?[] tieEnd = { null, null };
        public bool final, overtime, placeholder;
        public int? winner; public string reason;
        public readonly List<(float t, int team, float start, float end, int penalty, float next)> log = new List<(float, int, float, float, int, float)>();

        static ZoneDef mirror(ZoneDef z) { var m = new ZoneDef { y0 = z.y0, y1 = z.y1 }; foreach (var p in z.polys) m.polys.Add(p.Select(q => new Vector2(-q.x, -q.y)).ToArray()); return m; }
        static bool insidePoly(Vector2[] poly, float x, float z)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                float xi = poly[i].x, zi = poly[i].y, xj = poly[j].x, zj = poly[j].y;
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
            }
            return inside;
        }
        /** a point on (or just above) a zone: inside one of its outlines, near its floor heights (match.js inZone) */
        public static bool inZone(ZoneDef def, Vector3 p)
        {
            if (p.y < def.y0 - 1 || p.y > def.y1 + 2.5f) return false;
            foreach (var poly in def.polys) if (insidePoly(poly, p.x, p.z)) return true;
            return false;
        }

        // placeholder zones when a stage has none: a 10 × 10 m square at mid, side zones a third of the way to each spawn
        static ZoneSet placeholderZones(Level level)
        {
            var pad = level.spawnPads[0];
            Vector2[] sq(float cx, float cz, float h) => new[] { new Vector2(cx - h, cz - h), new Vector2(cx + h, cz - h), new Vector2(cx + h, cz + h), new Vector2(cx - h, cz + h) };
            var c = new ZoneDef(); c.polys.Add(sq(0, 0, 5));
            var s = new ZoneDef(); s.polys.Add(sq(pad.x * 0.4f, pad.z * 0.45f, 4));
            return new ZoneSet { placeholder = true, center = new[] { c }, side = s };
        }

        // the paint-grid cells of a zone: every live turf cell whose centre lies inside the outline and within [y0, y1]
        static void zoneCells(Zone zn)
        {
            var L = G.level; var P = G.paint; var def = zn.def;
            var cells = new List<int>();
            float cx = 0, cy = 0, cz = 0;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var p in def.polys) foreach (var q in p) { x0 = Mathf.Min(x0, q.x); x1 = Mathf.Max(x1, q.x); z0 = Mathf.Min(z0, q.y); z1 = Mathf.Max(z1, q.y); }
            foreach (var f in L.faces)
            {
                if (!f.turf || f.atlas == null || f.grid < 0) continue;
                for (int j = 0; j < f.nv; j++)
                    for (int i = 0; i < f.nu; i++)
                    {
                        float s = (i + 0.5f) * f.cu, t = (j + 0.5f) * f.cv;
                        var w = f.origin + f.u * s + f.v * t;
                        if (w.x < x0 || w.x > x1 || w.z < z0 || w.z > z1 || w.y < def.y0 || w.y > def.y1) continue;
                        bool any = false; foreach (var p in def.polys) if (insidePoly(p, w.x, w.z)) { any = true; break; }
                        if (!any) continue;
                        int k = f.grid + j * f.nu + i;
                        if (P.dead[k] != 0) continue;
                        cells.Add(k); cx += w.x; cy += w.y; cz += w.z;
                    }
            }
            int n = Mathf.Max(1, cells.Count);
            zn.center = new Vector3(cx / n, cy / n, cz / n);
            float reach = 0;
            foreach (var p in def.polys) foreach (var q in p) reach = Mathf.Max(reach, Mathf.Sqrt(Sq(q.x - zn.center.x) + Sq(q.y - zn.center.z)));
            zn.reach = reach;
            zn.cells = cells.ToArray();
            zn.region = new FloodRegion { cells = zn.cells, polys = def.polys, y0 = def.y0, y1 = def.y1 };
        }
        static float Sq(float x) => x * x;

        public ZoneControl(Match m)
        {
            match = m;
            var Z = ZonesData.get(G.level.layout?.id) ?? placeholderZones(G.level);
            placeholder = Z.placeholder;
            var defs = new List<(ZoneDef d, string kind, int home)>();
            foreach (var c in Z.center) defs.Add((c, "center", -1));
            defs.Add((Z.side, "side", 0)); defs.Add((mirror(Z.side), "side", 1));
            for (int i = 0; i < defs.Count; i++) { var zn = new Zone { id = i, def = defs[i].d, kind = defs[i].kind, home = defs[i].home }; zoneCells(zn); zones.Add(zn); }
            int nc = Z.center.Length;
            objectives = new[]
            {
                new ZoneObjective { id = "center", zones = zones.Take(nc).ToArray(), home = -1 },
                new ZoneObjective { id = "sideA", zones = new[] { zones[nc] }, home = 0 },
                new ZoneObjective { id = "sideB", zones = new[] { zones[nc + 1] }, home = 1 },
            };
            active = objectives[0];
            final = m.time <= FINAL;   // a match this short never rotates
            schedule();
        }

        public float total(int t) => count[t] + penalty[t];
        /** the team currently behind (higher count; the penalty doesn't count), or -1 when level */
        public int losing() => count[0] == count[1] ? -1 : count[0] > count[1] ? 0 : 1;
        float swapDelay() => ZONES.rotateMin + random() * (ZONES.rotateMax - ZONES.rotateMin);
        void schedule()
        {
            float d = swapDelay(), left = match.time - FINAL;
            nextSwap = left - d >= MIN_STINT ? d : active == objectives[0] ? float.PositiveInfinity : Mathf.Max(0.5f, left + 0.5f);
        }

        // a capture floods the zone with the taker's ink; a newly operational zone is wiped to bare floor (and can't be taken
        // while the wipe runs)
        void flood(Zone z, int team)
        {
            bool fill = team == 0 || team == 1;
            float dur = fill ? FILL_T : WIPE_T, reach = fill ? z.reach + 0.4f : z.reach + 3.5f;
            z.floodT0 = G.time; z.floodDur = dur; z.floodReach = reach; z.floodTeam = fill ? team : -1; z.floodLinear = !fill;
            if (!fill) z.hold = clock + dur + 0.05f;
            G.paint?.flood(z.region, fill ? team : -1, new Vector2(z.center.x, z.center.z), z.center.y, reach, dur, !fill);
        }

        // ---- coverage + control of the operational objective's zones
        void sample()
        {
            var grid = G.paint.grid;
            foreach (var z in active.zones)
            {
                int a = 0, b = 0;
                foreach (int c in z.cells) { byte g = grid[c]; if (g == 1) a++; else if (g == 2) b++; }
                int n = Mathf.Max(1, z.cells.Length);
                z.share[0] = a / (float)n; z.share[1] = b / (float)n;
                if (clock < z.hold) continue;   // still being wiped for its turn as the objective
                if (z.owner == -1)
                {
                    int t = z.share[0] >= ZONES.control ? 0 : z.share[1] >= ZONES.control ? 1 : -1;
                    if (t >= 0) zoneOwner(z, t);
                }
                else if (z.share[1 - z.owner] >= ZONES.contest) zoneOwner(z, -1);
                else contest(z);
            }
            int o = active.zones.All(z => z.owner == 0) ? 0 : active.zones.All(z => z.owner == 1) ? 1 : -1;
            if (o != owner) setOwner(o);
        }
        void zoneOwner(Zone z, int t)
        {
            z.owner = t;
            if (t >= 0) { z.warnArmed = true; z.warnT = -99; flood(z, t); }
            emit("zones:zone", new Ev { owner = t, data = new Dictionary<string, object> { ["zone"] = z } });
        }
        void contest(Zone z)
        {
            float o = z.share[1 - z.owner];
            if (o < WARN - 0.08f) { z.warnArmed = true; return; }
            if (o < WARN || !z.warnArmed || clock - z.warnT < WARN_GAP) return;
            z.warnArmed = false; z.warnT = clock;
            emit("zones:contest", new Ev { owner = z.owner, share = o, data = new Dictionary<string, object> { ["zone"] = z } });
        }
        void setOwner(int o)
        {
            int prev = owner;
            owner = o;
            if (o == -1) neutralT = 0;
            else
            {
                int other = 1 - o;
                if (lastOwner == other) penalise(other);
                if (lastOwner != o) { start[o] = total(o); tieEnd[o] = null; }
                lastOwner = o;
            }
            holdT[0] = holdT[1] = 0;
            emit("zones:control", new Ev { owner = o, prev = prev, id = active.id });
        }
        void penalise(int t)
        {
            float st = start[t];
            float end = tieEnd[t] != null ? Mathf.Max(tieEnd[t].Value, total(t)) : total(t);
            int p = Mathf.Max(0, Mathf.RoundToInt(ZONES.penaltyK * (st - end))) + (st == ZONES.count ? 1 : 0);
            penalty[t] += p;
            log.Add((match.duration - match.time, t, st, end, p, total(t)));
            emit("zones:penalty", new Ev { team = t, amount = p, n = p });
        }
        void tick(int t, float dt)
        {
            float rate = active.home < 0 ? ZONES.rateCenter : active.home == t ? ZONES.rateHome : ZONES.rateAway;
            float d = rate * dt, before = count[t], opp = count[1 - t];
            float fromPen = Mathf.Min(penalty[t], d);
            penalty[t] -= fromPen; d -= fromPen;
            count[t] = Mathf.Max(0, count[t] - d);
            if (tieEnd[t] == null && before > opp && count[t] <= opp) tieEnd[t] = opp;
        }
        void fillSpecials(float dt)
        {
            int team; float rate;
            if (owner >= 0) { team = 1 - owner; rate = ZONES.gaugeHeld; }
            else { team = losing(); rate = ZONES.gaugeNeutral; }
            if (team < 0) return;
            foreach (var a in match.actors)
            {
                if (a.team != team || !a.alive || a.specialActive != null) continue;
                bool was = a.specialReady();
                a.special = Mathf.Min(a.specialCost(), a.special + rate * dt);
                if (!was && a.specialReady()) emit("special:ready", new Ev { actor = a });
            }
        }

        // ---- per frame while the match is playing (and through overtime)
        public void update(float dt)
        {
            if (winner != null) return;
            clock += dt;
            sampleT -= dt;
            if (sampleT <= 0) { sampleT = 1 / ZONES.sampleHz; sample(); }
            if (owner >= 0)
            {
                tick(owner, dt);
                holdT[owner] += dt;
                if (count[owner] <= 0 && penalty[owner] <= 0) { end(owner, "knockout"); return; }
            }
            else neutralT += dt;
            fillSpecials(dt);
            if (overtime) overtimeStep(dt);
            else if (!final)
            {
                if (match.time - dt <= FINAL) finalLock();
                else { nextSwap -= dt; if (nextSwap <= 0) swap(); }
            }
        }

        void swap(ZoneObjective to = null, bool fin = false)
        {
            var o = objectives;
            var next = to ?? (active == o[0] ? (random() < 0.5f ? o[1] : o[2]) : o[0]);
            foreach (var z in active.zones) z.owner = -1;
            active = next;
            foreach (var z in next.zones) { z.owner = -1; z.warnArmed = true; flood(z, -1); }
            if (fin) nextSwap = 0; else schedule();
            if (owner != -1) { owner = -1; neutralT = 0; emit("zones:control", new Ev { owner = -1, prev = lastOwner, id = next.id }); }
            sampleT = 0;
            emit("zones:active", new Ev { id = next.id, final = fin, moved = true });
        }
        void finalLock()
        {
            final = true;
            nextSwap = 0;
            var C = objectives[0];
            if (active != C) swap(C, true);
            else emit("zones:active", new Ev { id = C.id, final = true, moved = false });
        }

        /** time's up. Returns true when the match should end now; false = overtime has begun. */
        public bool timeUp()
        {
            int L = losing();
            bool grace = owner == -1 && lastOwner == L && neutralT < ZONES.overtimeGrace;
            if (L >= 0 && (owner == L || grace)) { overtime = true; overtimeT = 0; otLosing = L; emit("zones:overtime", new Ev { team = L }); return false; }
            if (L < 0) { overtime = true; overtimeT = 0; emit("zones:overtime", new Ev { team = -1 }); return false; }   // level: sudden death
            end(1 - L, "time");
            return true;
        }

        // Overtime ends when the losing team's count gets below the winning team's (it wins), the losing team is off the
        // objective for 10 s, the winning team takes the objective, or after 5 minutes.
        void overtimeStep(float dt)
        {
            overtimeT += dt;
            int L = otLosing;
            if (L < 0)
            {
                L = losing();
                if (L < 0) { if (overtimeT >= ZONES.overtimeMax) end(tiebreak(), "overtime-cap"); return; }
            }
            int W = 1 - L;
            if (count[L] < count[W]) { end(L, "comeback"); return; }
            if (owner == W) { end(W, "retake"); return; }
            if (owner != L && neutralT >= ZONES.overtimeGrace) { end(W, "neutralised"); return; }
            if (overtimeT >= ZONES.overtimeMax) end(W, "overtime-cap");
        }
        int tiebreak()
        {
            float a = 0, b = 0;
            foreach (var z in active.zones) { a += z.share[0]; b += z.share[1]; }
            return a == b ? (random() < 0.5f ? 0 : 1) : a > b ? 0 : 1;
        }
        void end(int w, string why)
        {
            if (winner != null) return;
            winner = w; reason = why;
            emit("zones:end", new Ev { team = w, reason = why });
            match.endZones(w, why);
        }
    }
}
