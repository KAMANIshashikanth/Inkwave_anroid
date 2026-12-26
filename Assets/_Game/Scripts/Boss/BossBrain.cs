// Port of src/boss/bossBrain.js — HULLBREAKER's mind. Walks its home ground on the boss nav, spreads its attention across
// the squad (not always the nearest kid; never anyone on a spawn pad), picks moves that suit the moment, faces its mark
// before any aimed move, and turns each into a move record the hazards replay.
// Phases: 66 % / 33 % → a roar (invulnerable beat, never mid-move) and a nastier move set; crablets from phase 2,
// Shell Frenzy + an exposed belly in phase 3. Three space.
using System;
using System.Collections.Generic;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave.Boss
{
    public class BossBrain
    {
        static readonly float[] SPEED = { 0, 2.9f, 3.3f, 3.8f };         // walk (m/s) by phase
        static readonly float[] TURN = { 0, 1.25f, 1.45f, 1.75f };       // turn rate (rad/s)
        static readonly float[] COOL = { 0, 1.05f, 0.8f, 0.6f };         // gap between moves (+ up to COOL_RND)
        static readonly float[] COOL_RND = { 0, 0.8f, 0.6f, 0.45f };
        static readonly float[] PREF = { 0, 10, 9, 8 };                  // preferred distance to its mark
        static float r3(float x) => Mathf.Round(x * 1000) / 1000;
        static float hyp(float x, float z) => Mathf.Sqrt(x * x + z * z);

        class Plan { public string id; public float? face; public Func<float> faceFn; public Lane lane; public float t; }
        class Lane { public float yaw, L; public bool wall; }

        readonly BossEntity b;
        readonly Func<float> rnd;
        float cool;
        List<Vector2> path; int pi; (float x, float z)? goal; float goalT, stuckT;
        readonly Dictionary<int, float> attn = new Dictionary<int, float>(), dmgBy = new Dictionary<int, float>();
        string last; float cdCrablets, cdFrenzy;
        float retarget; Plan plan; float speed;
        int pendingPhase;
        int crabSeq = 1;
        bool _spawned;
        public string force;   // audits: force the next move (-smoketest-bossmove)
        // audits (smoke summary): plans chosen / dropped (could not line up) by move, metres walked, target distances
        public static readonly SortedDictionary<string, int> STATS = new SortedDictionary<string, int>();
        public static float walked, tdSum; public static int tdN;
        static void stat(string k) { STATS.TryGetValue(k, out int n); STATS[k] = n + 1; }
        readonly List<int> _keys = new List<int>();
        static readonly FxOpts BURST_SPAWN = new FxOpts { count = 8, speed = 3.5f, size = 0.1f };

        public BossBrain(BossEntity boss)
        {
            b = boss;
            rnd = rng((uint)(random() * 2147483647f));
            cool = 2.4f;
        }

        float pace => BOSS.paceDiff(b.difficulty);
        public void noteDamage(Actor atk, float d) { if (atk != null && !atk.boss) { dmgBy.TryGetValue(atk.slot, out float v); dmgBy[atk.slot] = v + d; } }
        public void checkPhase()
        {
            float f = b.hpFrac(); int want = f <= BOSS.phases[1] ? 3 : f <= BOSS.phases[0] ? 2 : 1;
            if (want > b.phase && want > pendingPhase) pendingPhase = want;
        }
        public void onDefeat() { b.move = null; path = null; plan = null; }

        static void decayAll(Dictionary<int, float> d, float k, List<int> keys) { keys.Clear(); keys.AddRange(d.Keys); foreach (var key in keys) d[key] *= k; }

        // ------------------------------------------------------------------------------------------ per frame
        public void update(float dt)
        {
            string st = b.match.state;
            b.bt += dt;
            float px = b.pos.x, pz = b.pos.z, pyaw = b.yaw;
            cdCrablets -= dt; cdFrenzy -= dt;
            decayAll(dmgBy, Mathf.Exp(-dt / 8), _keys);   // "who hurt me lately"
            // intro: it bursts out of its home ground, roars, then the round starts
            if (!b.visible && b.bt >= BOSS.introAt) { b.visible = true; b.anim = 1; b.animT0 = b.bt; }
            if (b.anim == 1 && b.bt - b.animT0 >= BOSS.introLen) b.anim = 0;
            if (b.anim == 2 && b.bt - b.animT0 >= BOSS.roarLen) { b.anim = 0; b.invuln = false; cool = Mathf.Min(cool, 0.9f * pace); }
            if (!b.dead && b.visible)
            {
                if (st == "playing")
                {
                    _crabs(dt);
                    if (b.move != null) _runMove(dt);
                    else if (b.anim == 2) { /* roaring */ }
                    else if (pendingPhase > b.phase) _roar();
                    else _idle(dt);
                }
                else if (b.move != null) { b.move = null; b.stunned = false; }   // time's up mid-move: hazards stop (fizzled)
            }
            b.stunned = b.move != null && b.move.p.stun && BossHazards.movePhaseAt(b.move, b.bt - b.move.t0) == "rec";
            // floor height (strides over curbs / planters: follow the main floor, eased)
            float fy = b.nav.floorAt(b.pos.x, b.pos.z);
            b.pos.y += (fy - b.pos.y) * Mathf.Min(1, dt * 5);
            if (dt > 0) { b.vel = new Vector3((b.pos.x - px) / dt, 0, (b.pos.z - pz) / dt); b.turn = angleDiff(pyaw, b.yaw) / dt; }
        }

        void _roar()
        {
            b.phase = pendingPhase; pendingPhase = 0;
            b.anim = 2; b.animT0 = b.bt; b.invuln = true;
            path = null; plan = null;
            if (b.phase >= 2) cdCrablets = Mathf.Min(cdCrablets, 2);
            if (b.phase >= 3) cdFrenzy = Mathf.Min(cdFrenzy, 3);
        }

        // ------------------------------------------------------------------------------------------ between moves
        void _idle(float dt)
        {
            retarget -= dt; goalT -= dt; cool -= dt;
            if (retarget <= 0 || b.targetActor() == null) _pickTarget();
            var t = b.targetActor();
            if (cool <= 0 && t != null)
            {
                if (plan == null) { plan = _choose(t); if (plan != null) { plan.t = 0; stat("plan " + plan.id); tdSum += hyp(t.pos.x - b.pos.x, t.pos.z - b.pos.z); tdN++; } }
                var P = plan;
                if (P != null)
                {
                    P.t += dt;
                    // aimed moves wait until it faces its mark (it keeps turning, never sliding sideways)
                    if (P.face == null) { _start(P, t); return; }
                    float want = P.faceFn != null ? P.faceFn() : P.face.Value;
                    float dy = angleDiff(b.yaw, want);
                    if (Mathf.Abs(dy) < 0.16f || (P.id != "charge" && P.t > 1.2f && Mathf.Abs(dy) < 0.6f)) { _start(P, t); return; }   // (a slam / sweep reads fine a little off-axis)
                    if (!_turn(want, dt) || P.t > 2.4f) { stat("drop " + P.id + (P.t > 2.4f ? " slow" : " blocked")); plan = null; cool = 0.3f; last = P.id; }   // can't line up here: rethink
                    speed = 0;
                    return;
                }
            }
            _walk(dt, t);
        }

        void _pickTarget()
        {
            var nav = b.nav;
            retarget = 3 + rnd() * 2.5f;
            Actor best = null; float bs = float.NegativeInfinity;
            foreach (var a in G.actors)
            {
                if (!a.alive || a.team != 0 || a.superJumpState != null || nav.inPad(a.pos.x, a.pos.z, 3)) continue;
                int k = a.slot; float d = hyp(a.pos.x - b.pos.x, a.pos.z - b.pos.z);
                dmgBy.TryGetValue(k, out float dm); attn.TryGetValue(k, out float at);
                float s = -d * 0.1f + dm * 0.004f - at * 1.4f + rnd() * 1.3f;
                if (s > bs) { bs = s; best = a; }
            }
            decayAll(attn, 0.8f, _keys);
            if (best != null) { int k = best.slot; attn.TryGetValue(k, out float at); attn[k] = at + 1; if (b.target != k) goalT = 0; b.target = k; }
            else b.target = -1;
        }

        void _walk(float dt, Actor t)
        {
            var nav = b.nav; int ph = b.phase;
            if (goal == null || goalT <= 0 || (path != null && pi >= path.Count && goalT < 1.5f)) _pickGoal(t);
            float want = b.yaw; bool go = false;
            if (path != null && pi < path.Count)
            {
                var wp = path[pi];
                while (hyp(wp.x - b.pos.x, wp.y - b.pos.z) < 1.1f && pi < path.Count - 1) wp = path[++pi];
                float d = hyp(wp.x - b.pos.x, wp.y - b.pos.z);
                if (pi >= path.Count - 1 && d < 1.1f) pi = path.Count;
                else { want = Mathf.Atan2(wp.x - b.pos.x, wp.y - b.pos.z); go = true; }
            }
            if (!go && t != null) want = Mathf.Atan2(t.pos.x - b.pos.x, t.pos.z - b.pos.z);   // arrived: face its mark
            float dy = angleDiff(b.yaw, want);
            _turn(want, dt);
            float vmax = SPEED[ph] * (go ? clamp(1 - Mathf.Abs(dy) / 0.9f, 0, 1) : 0);
            speed += clamp(vmax - speed, -4 * dt, 3 * dt);
            if (speed > 0.01f)
            {
                float nx = b.pos.x + Mathf.Sin(b.yaw) * speed * dt, nz = b.pos.z + Mathf.Cos(b.yaw) * speed * dt;
                if (nav.poseOk(nx, nz, b.yaw)) { b.pos.x = nx; b.pos.z = nz; stuckT = 0; walked += speed * dt; }
                else { speed = 0; stuckT += dt; if (stuckT > 0.8f) { stuckT = 0; goalT = 0; path = null; } }
            }
        }
        // turn toward yaw at the phase's rate, only through headings its body fits. Hemmed in (a claw would meet a wall),
        // it sidles toward open floor while it turns — up the clearance field, never off it → false when it can't do either
        bool _turn(float want, float dt)
        {
            var nav = b.nav; float dy = angleDiff(b.yaw, want);
            if (Mathf.Abs(dy) < 1e-3f) return true;
            float ny = b.yaw + clamp(dy, -TURN[b.phase] * dt, TURN[b.phase] * dt);
            if (nav.turnOk(b.pos.x, b.pos.z, ny)) { b.yaw = ny; return true; }
            float room(float x, float z) => nav.wallClear(x, z) + Mathf.Min(nav.floorClear(x, z), 3) * 0.5f;
            float r = SPEED[b.phase] * 0.55f * dt, here = room(b.pos.x, b.pos.z);
            bool found = false; float bx = 0, bz = 0, bs = here + 1e-3f;
            for (int k = 0; k < 8; k++)
            {
                float a = k / 8f * Mathf.PI * 2, x = b.pos.x + Mathf.Sin(a) * r, z = b.pos.z + Mathf.Cos(a) * r;
                if (!nav.turnOk(x, z, b.yaw)) continue;
                float sc = room(x, z);
                if (sc > bs) { bs = sc; bx = x; bz = z; found = true; }
            }
            if (!found) return false;
            b.pos.x = bx; b.pos.z = bz;
            if (nav.turnOk(b.pos.x, b.pos.z, ny)) b.yaw = ny;
            return true;
        }

        void _pickGoal(Actor t)
        {
            var nav = b.nav; var pad = nav.pads[0];
            goalT = 3 + rnd() * 2.5f;
            bool found = false; float gx = 0, gz = 0, bs = float.NegativeInfinity;
            for (int i = 0; i < 16; i++)
            {
                var (x, z) = nav.randomPoint(rnd);
                int ci = nav.cell(x, z);
                float s = Mathf.Min(nav.Dw[ci], 6) * 0.7f + Mathf.Min(nav.Dv[ci], 4) * 0.4f - hyp(x - b.pos.x, z - b.pos.z) * 0.07f + rnd() * 1.5f;
                if (t != null) s -= Mathf.Abs(hyp(x - t.pos.x, z - t.pos.z) - PREF[b.phase]);
                else s -= hyp(x - b.home.x, z - b.home.z) * 0.2f;
                if (hyp(x - pad.x, z - pad.z) < 18) s -= 12;   // never camps the squad's spawn
                if (s > bs) { bs = s; gx = x; gz = z; found = true; }
            }
            if (!found) return;
            goal = (gx, gz);
            path = nav.path(b.pos.x, b.pos.z, gx, gz);
            pi = 1;
        }

        // ------------------------------------------------------------------------------------------ choosing a move
        Plan _choose(Actor t)
        {
            var nav = b.nav; int ph = b.phase;
            float fx = b.pos.x + Mathf.Sin(b.yaw) * 2, fz = b.pos.z + Mathf.Cos(b.yaw) * 2;
            float d = hyp(t.pos.x - fx, t.pos.z - fz);
            int near = 0, far = 0;
            foreach (var a in G.actors)
            {
                if (!a.alive || a.team != 0 || nav.inPad(a.pos.x, a.pos.z, 1)) continue;
                float dd = hyp(a.pos.x - b.pos.x, a.pos.z - b.pos.z);
                if (dd < 10.5f) near++;
                if (dd > 13) far++;
            }
            float aimAt() => Mathf.Atan2(t.pos.x - b.pos.x, t.pos.z - b.pos.z);
            var W = new List<(string id, float w)>();
            W.Add(("slam", d < 11 ? 3 + near * 0.6f : 0.25f));
            W.Add(("barrage", 1.3f + far * 0.45f + (d > 12 ? 1 : 0)));
            W.Add(("sweep", d > 5 && d < 17 ? 2.1f : 0.4f));
            // charge only down a real lane toward (roughly) its mark
            var lane = _lane(aimAt());
            W.Add(("charge", lane != null ? (d > 5.5f ? 2.2f : 1.2f) : 0));
            int liveCrabs = 0; foreach (var c in b.crabs.Values) if (!c.dead) liveCrabs++;
            if (ph >= 2 && cdCrablets <= 0 && liveCrabs < 3) W.Add(("crablets", 2.4f));
            if (ph >= 3 && cdFrenzy <= 0) W.Add(("frenzy", 1.1f + near * 0.9f));
            for (int i = 0; i < W.Count; i++) if (W[i].id == last) W[i] = (W[i].id, W[i].w * 0.3f);   // don't repeat itself
            float sum = 0; foreach (var w in W) sum += w.w;
            float r = rnd() * sum; string id = "barrage";
            foreach (var w in W) { r -= w.w; if (r <= 0) { id = w.id; break; } }
            if (force != null) { id = force; force = null; if (id == "charge" && lane == null) id = "barrage"; if (id == "crablets" && ph < 2) id = "barrage"; }
            switch (id)
            {
                case "slam": case "sweep": return new Plan { id = id, face = aimAt(), faceFn = aimAt };
                case "charge": return new Plan { id = id, face = lane.yaw, lane = lane };
                default: return new Plan { id = id, face = null };
            }
        }
        // a charge lane: roughly toward its mark, long enough to be worth it (longer is better; a wall at the end best)
        static readonly float[] LANE_O = { 0, 0.25f, -0.25f, 0.5f, -0.5f, 0.8f, -0.8f, 1.1f, -1.1f, 1.45f, -1.45f, 1.8f, -1.8f };   // (piers: along the pier)
        Lane _lane(float yaw)
        {
            Lane best = null; float bs = float.NegativeInfinity;
            foreach (float o in LANE_O)
            {
                float y = yaw + o;
                if (!b.nav.turnOk(b.pos.x, b.pos.z, y)) continue;
                var c = b.nav.cast(b.pos.x, b.pos.z, y, 34);
                if (c.dist < HZ.chargeMin) continue;
                float s = Mathf.Min(c.dist, 22) * 0.2f - Mathf.Abs(o) * 1.6f + (c.wall ? 1 : 0);
                if (s > bs) { bs = s; best = new Lane { yaw = y, L = c.dist, wall = c.wall }; }
            }
            return best;
        }

        // build the record: everything needed to reproduce the move from its start time
        void _start(Plan P, Actor t)
        {
            int ph = b.phase; float pc = BossHazards.PACE[ph]; var M = BossHazards.MOVES[P.id];
            plan = null; speed = 0; path = null;
            float fwx = Mathf.Sin(b.yaw), fwz = Mathf.Cos(b.yaw), y = b.pos.y;
            float tele = Mathf.Max(BossHazards.MIN_TELE, M.tele * pc);
            float act = M.act * pc, rec = M.rec * pc; MoveP p;
            switch (P.id)
            {
                case "slam":
                    {
                        float x = b.pos.x + fwx * 4.3f, z = b.pos.z + fwz * 4.3f;
                        p = new MoveP { x = r3(x), y = r3(b.nav.floorAt(x, z)), z = r3(z), rings = ph >= 3 ? new[] { 0, 0.6f } : ph >= 2 ? new[] { 0, 0.9f } : new[] { 0f } };
                        act = 1.2f;
                        break;
                    }
                case "barrage":
                    {
                        int n = new[] { 0, 4, 5, 7 }[ph]; var pts = new List<Vector4>();
                        var cands = new List<Actor>();
                        foreach (var a in G.actors) if (a.alive && a.team == 0 && a.superJumpState == null && !b.nav.inPad(a.pos.x, a.pos.z, HZ.barrelR + 1)) cands.Add(a);
                        // spread: every kid gets one before anyone gets two; far ones first (the barrage is its long-range answer)
                        var keyed = new List<(Actor a, float k)>();
                        foreach (var a in cands) keyed.Add((a, -hyp(a.pos.x - b.pos.x, a.pos.z - b.pos.z) + (rnd() - 0.5f) * 6));
                        keyed.Sort((p1, p2) => p1.k.CompareTo(p2.k));
                        cands.Clear(); foreach (var kv in keyed) cands.Add(kv.a);
                        for (int i = 0; i < n && cands.Count > 0; i++)
                        {
                            var a = cands[i % cands.Count]; bool extra = i >= cands.Count;
                            float ang = rnd() * Mathf.PI * 2, off = extra ? 3 + rnd() * 2.5f : 0;
                            float x = a.pos.x + a.vel.x * 0.3f + Mathf.Cos(ang) * off, z = a.pos.z + a.vel.z * 0.3f + Mathf.Sin(ang) * off;
                            float g = G.level.groundHeight(x, z, a.pos.y + 1);
                            if (!(g > PLAYER.waterY) || b.nav.inPad(x, z, HZ.barrelR + 0.5f)) { x = a.pos.x; z = a.pos.z; }
                            float gy = G.level.groundHeight(x, z, a.pos.y + 1);
                            if (!(gy > PLAYER.waterY) || b.nav.inPad(x, z, HZ.barrelR + 0.5f)) continue;
                            pts.Add(new Vector4(r3(x), r3(gy), r3(z), r3(tele + pts.Count * HZ.barrelGap)));
                        }
                        if (pts.Count == 0) { cool = 0.5f; last = "barrage"; return; }
                        p = new MoveP { sx = r3(b.pos.x - fwx * 0.6f), sy = r3(y + 5.4f), sz = r3(b.pos.z - fwz * 0.6f), b = pts };
                        act = pts[pts.Count - 1].w - tele + HZ.barrelFlight + 0.1f;
                        break;
                    }
                case "sweep":
                    {
                        float c = Mathf.Atan2(t.pos.x - b.pos.x, t.pos.z - b.pos.z), span = new[] { 0, 1.9f, 2.2f, 2.5f }[ph], dir = rnd() < 0.5f ? 1 : -1;
                        p = new MoveP { ox = r3(b.pos.x + fwx * 3.3f), oy = r3(y + 2.3f), oz = r3(b.pos.z + fwz * 3.3f), y = r3(y), a0 = r3(c - dir * span / 2), a1 = r3(c + dir * span / 2), c = r3(b.yaw) };
                        break;
                    }
                case "charge":
                    {
                        var L = P.lane ?? _lane(b.yaw);
                        if (L == null) { cool = 0.4f; last = "charge"; return; }
                        var c = b.nav.cast(b.pos.x, b.pos.z, b.yaw, 34);   // re-cast from where it actually stands now
                        if (c.dist < HZ.chargeMin) { cool = 0.4f; last = "charge"; return; }
                        p = new MoveP { x = r3(b.pos.x), y = r3(y), z = r3(b.pos.z), yaw = r3(b.yaw), L = r3(c.dist), wall = c.wall, v = HZ.chargeSpeed[ph], stun = true };
                        act = BossHazards.chargeTime(p);
                        rec = HZ.stun[ph];
                        break;
                    }
                case "crablets":
                    p = new MoveP { n = ph >= 3 ? 5 : 3 };
                    cdCrablets = 14 * pace;
                    break;
                case "frenzy":
                    {
                        bool roomy = b.nav.wallClear(b.pos.x, b.pos.z) >= 5 && b.nav.floorClear(b.pos.x, b.pos.z) >= 3.9f;
                        p = new MoveP { x = r3(b.pos.x), y = r3(y), z = r3(b.pos.z), rot0 = r3(rnd() * Mathf.PI * 2), spin = roomy, stun = true };
                        cdFrenzy = 11 * pace;
                        break;
                    }
                default: return;
            }
            var rec0 = new BossMove { id = P.id, t0 = r3(b.bt), s = (uint)(rnd() * 1e9f), d = new[] { r3(tele), r3(act), r3(rec) }, p = p };
            b.move = rec0;
            b.hz.add(rec0);
            _spawned = false;
        }

        // ------------------------------------------------------------------------------------------ playing a move
        void _runMove(float dt)
        {
            var m = b.move; float u = b.bt - m.t0; var T = BossHazards.moveTimes(m); var p = m.p;
            if (u >= T.end)
            {
                b.move = null; last = m.id;
                cool = (COOL[b.phase] + rnd() * COOL_RND[b.phase]) * pace;
                goalT = 0;
                return;
            }
            switch (m.id)
            {
                case "charge":
                    {
                        float s = BossHazards.chargeDist(p, u, T.tele);
                        b.pos.x = p.x + Mathf.Sin(p.yaw) * s; b.pos.z = p.z + Mathf.Cos(p.yaw) * s; b.yaw = p.yaw;
                        break;
                    }
                case "sweep":
                    // the body leans into the beam a little (the cannon does the rest)
                    if (u >= T.tele && u <= T.tele + T.act)
                    {
                        float want = p.c + angleDiff(p.c, BossHazards.beamAngle(m, u)) * 0.5f;
                        if (b.nav.turnOk(b.pos.x, b.pos.z, want)) b.yaw = want;
                    }
                    break;
                case "frenzy":
                    if (p.spin && u >= T.tele && u <= T.tele + T.act) b.yaw += dt * 4.2f * Mathf.Min(1, Mathf.Min((u - T.tele) / 0.4f, (T.tele + T.act - u) / 0.4f));
                    break;
                case "crablets":
                    if (!_spawned && u >= T.tele) { _spawned = true; _spawnCrabs(p.n); }
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------ crablets
        void _spawnCrabs(int n)
        {
            float bx = -Mathf.Sin(b.yaw), bz = -Mathf.Cos(b.yaw);
            for (int i = 0; i < n; i++)
            {
                float side = (i - (n - 1) / 2f) * 1.1f, x0 = b.pos.x + bx * 3.6f + bz * side, z0 = b.pos.z + bz * 3.6f - bx * side;
                float x = x0, z = z0, g = G.level.groundHeight(x, z, b.pos.y + 1.5f);
                if (!(g > PLAYER.waterY) || b.nav.inPad(x, z, 0.8f)) { x = b.pos.x + bz * side; z = b.pos.z - bx * side; g = b.pos.y; }
                var c = new BossCrab { id = crabSeq++, x = x, y = g, z = z, yaw = b.yaw + Mathf.PI + side * 0.4f, hp = HZ.crabHp, age = 0, tgt = -1, speed = 0, dead = false, retgt = 0 };
                b.crabs[c.id] = c;
                G.fx?.burst(new Vector3(x, g + 0.4f, z), Vector3.up, G.teamColors[1], BURST_SPAWN);
            }
        }

        static readonly float[] CRAB_O = { 0, 0.5f, -0.5f, 1.0f, -1.0f, 1.6f, -1.6f };
        readonly List<BossCrab> _crabList = new List<BossCrab>();
        void _crabs(float dt)
        {
            var nav = b.nav; var L = G.level; float sp = b.phase < HZ.crabSpeed.Length && HZ.crabSpeed[b.phase] > 0 ? HZ.crabSpeed[b.phase] : HZ.crabSpeed[2];
            _crabList.Clear(); _crabList.AddRange(b.crabs.Values);
            foreach (var c in _crabList)
            {
                if (c.dead) continue;
                c.age += dt; c.retgt -= dt;
                if (c.age > HZ.crabLife) { b.crabPop(c, false); continue; }
                if (c.retgt <= 0)
                {
                    c.retgt = 0.4f;
                    Actor best = null; float bd = 30;
                    foreach (var a in G.actors)
                    {
                        if (!a.alive || a.team != 0 || nav.inPad(a.pos.x, a.pos.z, 0.5f)) continue;
                        float d = hyp(a.pos.x - c.x, a.pos.z - c.z);
                        if (d < bd) { bd = d; best = a; }
                    }
                    c.tgt = best != null ? best.slot : -1;
                }
                Actor t = null;
                if (c.tgt >= 0) foreach (var a in G.actors) if (a.slot == c.tgt && a.team == 0) { t = a; break; }
                if (t != null && t.alive && hyp(t.pos.x - c.x, t.pos.z - c.z) < 1.05f && Mathf.Abs(t.pos.y - c.y) < 1.3f) { b.crabPop(c, false); continue; }
                bool moved = false;
                if (t != null && t.alive)
                {
                    float want = Mathf.Atan2(t.pos.x - c.x, t.pos.z - c.z);
                    foreach (float o in CRAB_O)
                    {
                        float yaw = want + o, nx = c.x + Mathf.Sin(yaw) * sp * dt, nz = c.z + Mathf.Cos(yaw) * sp * dt;
                        if (nav.inPad(nx, nz, 0.8f)) continue;
                        float g = L.groundHeight(nx, nz, c.y + 0.7f);
                        if (!(g > PLAYER.waterY + 0.3f) || g < c.y - 1.4f || L.pointInside(new Vector3(nx, g + 0.3f, nz), 0)) continue;
                        c.x = nx; c.z = nz; c.y += (g - c.y) * Mathf.Min(1, dt * 12);
                        c.yaw += angleDiff(c.yaw, yaw) * Mathf.Min(1, dt * 10);
                        moved = true; break;
                    }
                }
                c.speed += ((moved ? sp : 0) - c.speed) * Mathf.Min(1, dt * 8);
            }
        }
    }
}
