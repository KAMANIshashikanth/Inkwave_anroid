// Port of src/boss/bossHazards.js — HULLBREAKER's attacks as geometry. Every hazard is a pure function of its move record
// { id, t0, s, d: [tele, act, rec], p } and the boss clock, so the rings, circles, lanes and beams drawn are exactly what
// hits:
//   · damage to a squidkid is applied victim-side, from what the screen shows;
//   · ink is painted by the sim side (paint() with the slice of boss time it just advanced).
// Also here: the telegraph / hazard visuals (HazardFX), and threat() — what bots read to step out of circles, hop rings
// and take cover. Offline port: no net replication (the records stay host-shaped all the same). Three space.
using System;
using System.Collections.Generic;
using UnityEngine;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave.Boss
{
    // a move's parameters (the union of every move's fields; each move fills its own)
    public class MoveP
    {
        public float x, y, z;                 // slam centre · charge / frenzy start
        public float[] rings;                 // slam: ring start offsets after the telegraph
        public float sx, sy, sz;              // barrage: where the barrels leave the shell
        public List<Vector4> b;               // barrage: (x, y, z, throw time)
        public float ox, oy, oz, a0, a1, c;   // sweep: cannon origin, beam from a0 to a1, body yaw at the start
        public float yaw, L, v;               // charge: heading, lane length, top speed
        public bool wall, stun, spin;         // charge hits a wall · the recovery is a stun · frenzy spins
        public int n;                         // crablets
        public float rot0;                    // frenzy jets' start angle
    }

    public class BossMove
    {
        public string id; public float t0; public uint s; public float[] d = new float[3]; public MoveP p;
        // derived geometry (never part of the record: the JS keeps it in a WeakMap off the record)
        internal float[] reach; internal Dictionary<int, float> beam;
    }

    public class BossThreat { public float level, ax, az, ringIn = -1; public bool cover, lane, beam; }

    public struct MoveTimes { public float tele, act, rec, end; }

    public static class HZ
    {
        public const float slamR = 3.3f, slamDmg = 48, ringSpeed = 9.5f, ringR0 = 2.4f, ringMax = 19, ringW = 0.55f, ringH = 0.5f, ringDmg = 32;
        public const float barrelR = 2.4f, barrelDmg = 52, barrelFlight = 1.3f, barrelGap = 0.26f;
        public const float beamLen = 17, beamW = 0.95f, beamDps = 170;
        public static readonly float[] chargeSpeed = { 0, 13, 14.5f, 16 }; public const float chargeRamp = 0.35f, chargeDmg = 55, chargeMin = 6;
        public static readonly float[] stun = { 0, 4.2f, 3.7f, 3.3f };
        public const float frenzyR = 8.8f, frenzyDps = 52;
        public const float crabR = 2.1f, crabDmg = 40, crabHp = 30, crabLife = 12;
        public static readonly float[] crabSpeed = { 0, 4.4f, 4.4f, 5.2f };
    }

    public class BossHazards
    {
        // ------------------------------------------------------------------------------------------- tuning
        // Seconds per move phase at phase 1 (scaled by PACE[phase]); telegraphs never go below MIN_TELE.
        public struct MoveDef { public float tele, act, rec; }
        public static readonly Dictionary<string, MoveDef> MOVES = new Dictionary<string, MoveDef>
        {
            ["slam"] = new MoveDef { tele = 1.15f, act = 1.9f, rec = 1.0f },
            ["barrage"] = new MoveDef { tele = 0.85f, act = 0, rec = 0.8f },     // act = last throw + flight
            ["sweep"] = new MoveDef { tele = 1.15f, act = 2.1f, rec = 0.9f },
            ["charge"] = new MoveDef { tele = 1.15f, act = 0, rec = 0.9f },      // act = run time; rec = stun when it bonks
            ["crablets"] = new MoveDef { tele = 0.9f, act = 0.8f, rec = 0.6f },
            ["frenzy"] = new MoveDef { tele = 1.2f, act = 3.0f, rec = 1.7f },    // rec: dizzy (a short open window)
        };
        public static readonly float[] PACE = { 1, 1, 0.88f, 0.78f };
        public const float MIN_TELE = 0.7f;
        const float SAFE_PAD = 0.6f;      // squidkids standing on a spawn pad (+ this) are out of reach of every hazard
        public const int REACH_N = 96;    // headings for the floor-clipped extent of rings / danger zones
        const float TAU = Mathf.PI * 2;

        public static MoveTimes moveTimes(BossMove m) => new MoveTimes { tele = m.d[0], act = m.d[1], rec = m.d[2], end = m.d[0] + m.d[1] + m.d[2] };
        // 'tele' | 'act' | 'rec' | null
        public static string movePhaseAt(BossMove m, float u)
        {
            float tele = m.d[0], act = m.d[1], rec = m.d[2];
            if (u < 0) return null;
            if (u < tele) return "tele";
            if (u < tele + act) return "act";
            if (u < tele + act + rec) return "rec";
            return null;
        }
        // charge: distance along the lane at time u (accelerates over chargeRamp, then full speed), and when it arrives
        public static float chargeDist(MoveP p, float u, float tele)
        {
            float t = u - tele;
            if (t <= 0) return 0;
            float v = p.v, a = v / HZ.chargeRamp, r = HZ.chargeRamp;
            float s = t < r ? 0.5f * a * t * t : 0.5f * a * r * r + v * (t - r);
            return Mathf.Min(p.L, s);
        }
        public static float chargeTime(MoveP p) { float v = p.v, r = HZ.chargeRamp, s0 = 0.5f * v * r; return p.L <= s0 ? Mathf.Sqrt(2 * p.L * r / v) : r + (p.L - s0) / v; }
        // a lobbed barrel in flight (k 0..1 of its flight): a high arc from the shell to its circle
        public static Vector3 barrelPos(MoveP p, Vector4 b, float k)
        {
            float peak = 5 + 0.35f * Mathf.Sqrt(Sq(b.x - p.sx) + Sq(b.z - p.sz));
            return new Vector3(p.sx + (b.x - p.sx) * k, p.sy + (b.y - p.sy) * k + peak * 4 * k * (1 - k), p.sz + (b.z - p.sz) * k);
        }
        public static float beamAngle(BossMove m, float u) { var p = m.p; float k = clamp((u - m.d[0]) / m.d[1], 0, 1); return p.a0 + (p.a1 - p.a0) * smoothstep(0, 1, k); }
        static float ringStart(BossMove m, int k) => m.d[0] + m.p.rings[k];
        static float ringRadius(BossMove m, int k, float u) => HZ.ringR0 + HZ.ringSpeed * (u - ringStart(m, k));
        static float Sq(float x) => x * x;
        static float hDist(Vector3 p, float x, float z) => Mathf.Sqrt(Sq(p.x - x) + Sq(p.z - z));
        static float hDist3(float x0, float z0, float x1, float z1) => Mathf.Sqrt(Sq(x0 - x1) + Sq(z0 - z1));

        static readonly Vector3 UP = Vector3.up, DOWN = Vector3.down;
        readonly Hit _hit = new Hit(), _hit2 = new Hit();

        public readonly BossEntity boss;
        public readonly List<BossMove> moves = new List<BossMove>();       // active + recently finished (barrels outlive their move)
        readonly HashSet<(float t0, int kind, int i, int who)> hits = new HashSet<(float, int, int, int)>();   // one-shot hits dealt
        float prevBt, _fxDt;
        public float dead = -1;            // boss time of the defeat: nothing lands after it
        public readonly HazardFX fx;
        readonly BossThreat _thr = new BossThreat();
        readonly SplatOpts _so = new SplatOpts();
        static readonly FxOpts BURST_FIZZLE = new FxOpts { count = 10, speed = 4, size = 0.1f };

        public BossHazards(BossEntity boss) { this.boss = boss; fx = new HazardFX(); }

        public bool add(BossMove m)
        {
            foreach (var x in moves) if (x.t0 == m.t0) return false;   // idempotent by t0
            moves.Add(m);
            return true;
        }
        public BossMove current(float bt)
        {
            for (int i = moves.Count - 1; i >= 0; i--) { var m = moves[i]; if (bt >= m.t0 && bt < m.t0 + moveTimes(m).end) return m; }
            return null;
        }
        // defeat / time's up: every pending hazard stops here; barrels still in the air burst harmlessly where they are
        public void fizzle(float bt)
        {
            if (dead >= 0) return;
            dead = bt;
            foreach (var m in moves)
            {
                if (m.id != "barrage") continue;
                foreach (var b in m.p.b)
                {
                    float k = (bt - m.t0 - b.w) / HZ.barrelFlight;
                    if (k > 0 && k < 1) G.fx?.burst(barrelPos(m.p, b, k), UP, fx.color, BURST_FIZZLE);
                }
            }
        }

        // hazards still able to hurt at boss time bt (a move stays listed until its last barrel / ring is spent)
        public bool _live(BossMove m, float bt)
        {
            float u = bt - m.t0; var T = moveTimes(m);
            float extra = m.id == "slam" ? (HZ.ringMax - HZ.ringR0) / HZ.ringSpeed + (m.p.rings.Length > 0 ? m.p.rings[m.p.rings.Length - 1] : 0) : 0;
            return u >= 0 && u < T.end + extra + 0.2f && (dead < 0 || bt < dead);
        }

        public void update(float dt, float bt, bool live)
        {
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var m = moves[i];
                if (bt - m.t0 > moveTimes(m).end + 4) { moves.RemoveAt(i); float t0 = m.t0; hits.RemoveWhere(k => k.t0 == t0); }
            }
            float prev = prevBt;
            if (live) _hurtLocal(prev, bt, dt);
            prevBt = bt;
            // the visuals once per rendered frame (an earlier physics substep is never drawn: Character.deferPose)
            _fxDt += dt;
            if (!Character.deferPose) { fx.draw(this, bt, _fxDt, live); _fxDt = 0; }
        }

        // ------------------------------------------------------------------------------- victim-side damage
        const int K_IMPACT = 0, K_RING = 1, K_BARREL = 2, K_RAM = 3;
        bool once(BossMove m, int kind, int i, Actor a)
        {
            var k = (m.t0, kind, i, a.slot);
            if (hits.Contains(k)) return false;
            hits.Add(k); return true;
        }
        void _hurtLocal(float bt0, float bt1, float dt)
        {
            float mul = boss.dmgMul;
            foreach (var a in G.actors)
            {
                if (a.remote || !a.alive || a.team == 1) continue;
                if (boss.nav.inPad(a.pos.x, a.pos.z, SAFE_PAD)) continue;
                foreach (var m in moves)
                {
                    if (!_live(m, bt1)) continue;
                    float u0 = bt0 - m.t0, u1 = bt1 - m.t0;
                    var p = m.p; float tele = m.d[0];
                    switch (m.id)
                    {
                        case "slam":
                            {
                                if (u0 < tele && u1 >= tele && hDist(a.pos, p.x, p.z) < HZ.slamR + 0.35f && a.pos.y < p.y + 2 && once(m, K_IMPACT, 0, a)) _damage(a, HZ.slamDmg * mul);
                                for (int k = 0; k < p.rings.Length; k++)
                                {
                                    if (u1 < ringStart(m, k)) continue;
                                    float r0 = ringRadius(m, k, Mathf.Max(u0, ringStart(m, k))), r1 = ringRadius(m, k, u1);
                                    if (r0 > HZ.ringMax) continue;
                                    float d = hDist(a.pos, p.x, p.z);
                                    // swept band (no tunnelling at a low frame rate); the wave hugs the floor: a hop clears it
                                    if (d > r0 - HZ.ringW - 0.25f && d < r1 + HZ.ringW + 0.25f && a.pos.y < p.y + HZ.ringH && a.pos.y > p.y - 0.8f &&
                                        d < reachAt(m, p.x, p.z, a.pos.x, a.pos.z, HZ.ringMax) + 0.3f && once(m, K_RING, k, a)) _damage(a, HZ.ringDmg * mul);
                                }
                                break;
                            }
                        case "barrage":
                            for (int i = 0; i < p.b.Count; i++)
                            {
                                var b = p.b[i]; float land = b.w + HZ.barrelFlight;
                                if (u0 < land && u1 >= land && hDist(a.pos, b.x, b.z) < HZ.barrelR + 0.35f && Mathf.Abs(a.pos.y - b.y) < 2.2f && once(m, K_BARREL, i, a)) _damage(a, HZ.barrelDmg * mul);
                            }
                            break;
                        case "sweep":
                            {
                                if (u1 < tele || u1 > tele + m.d[1] || a.submerged) break;   // diving under your own ink ducks the beam
                                float ang = beamAngle(m, u1), len = beamLen(m, ang);
                                float sx = Mathf.Sin(ang), sz = Mathf.Cos(ang), dx = a.pos.x - p.ox, dz = a.pos.z - p.oz;
                                float along = dx * sx + dz * sz, lat = Mathf.Abs(dx * sz - dz * sx);
                                if (along > 1.5f && along < len + 0.4f && lat < HZ.beamW + PLAYER.radius && a.pos.y < p.y + 2.4f &&
                                    _los(p.ox, p.oy, p.oz, a.pos.x, a.pos.y + 0.9f, a.pos.z)) _damage(a, HZ.beamDps * mul * dt);
                                break;
                            }
                        case "charge":
                            {
                                if (u1 < tele || u1 > tele + m.d[1]) break;
                                float s = chargeDist(p, u1, tele), bx = p.x + Mathf.Sin(p.yaw) * s, bz = p.z + Mathf.Cos(p.yaw) * s;
                                foreach (var c in BossNav.WALL_BODY)
                                {
                                    float cx = bx + Mathf.Sin(p.yaw) * c.z, cz = bz + Mathf.Cos(p.yaw) * c.z;
                                    if (Mathf.Sqrt(Sq(a.pos.x - cx) + Sq(a.pos.z - cz)) < c.r + 0.35f && a.pos.y < p.y + 3.5f)
                                    {
                                        if (once(m, K_RAM, 0, a))
                                        {
                                            // bowled aside, away from the lane, and popped up
                                            float side = (a.pos.x - bx) * Mathf.Cos(p.yaw) - (a.pos.z - bz) * Mathf.Sin(p.yaw) >= 0 ? 1 : -1;
                                            a.vel.x += Mathf.Cos(p.yaw) * side * 9 + Mathf.Sin(p.yaw) * 5; a.vel.z += -Mathf.Sin(p.yaw) * side * 9 + Mathf.Cos(p.yaw) * 5; a.vel.y = 7;
                                            a.grounded = false;
                                            _damage(a, HZ.chargeDmg * mul);
                                        }
                                        break;
                                    }
                                }
                                break;
                            }
                        case "frenzy":
                            if (u1 < tele || u1 > tele + m.d[1]) break;
                            if (hDist(a.pos, p.x, p.z) < HZ.frenzyR && a.pos.y < p.y + 3 && _los(p.x, p.y + 1.6f, p.z, a.pos.x, a.pos.y + 0.8f, a.pos.z)) _damage(a, HZ.frenzyDps * mul * dt);
                            break;
                    }
                }
            }
        }
        // a crablet burst — every squidkid nearby takes the hit
        public void crabBurst(float x, float y, float z, int id)
        {
            foreach (var a in G.actors)
            {
                if (a.remote || !a.alive || a.team == 1 || boss.nav.inPad(a.pos.x, a.pos.z, SAFE_PAD)) continue;
                if (Mathf.Sqrt(Sq(a.pos.x - x) + Sq(a.pos.z - z)) < HZ.crabR && Mathf.Abs(a.pos.y - y) < 1.6f) _damage(a, HZ.crabDmg * boss.dmgMul);
            }
        }
        void _damage(Actor a, float dmg) { if (dmg > 0) a.damage(dmg, boss.attacker, "boss"); }
        bool _los(float x0, float y0, float z0, float x1, float y1, float z1) => G.physics.los(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));

        // How far a ground hazard centred on (x, z) spreads along each of REACH_N headings before its floor ends — a wall,
        // a drop (sea, trench), a spawn pad. The shockwave stops there, and the drawn rings / danger zones are clipped to it,
        // so nothing floats over a gap or runs through a wall. Cached on the move (the stage doesn't change).
        public float[] reach(BossMove m, float x, float z, float R)
        {
            if (m.reach != null) return m.reach;
            var nav = boss.nav; var o = new float[REACH_N];
            for (int k = 0; k < REACH_N; k++)
            {
                float a = (k + 0.5f) / REACH_N * TAU, sx = Mathf.Sin(a), sz = Mathf.Cos(a);
                float r = 0;
                while (r < R && (r < 1.2f || nav.kindAt(x + sx * r, z + sz * r) == 0)) r += 0.35f;
                o[k] = Mathf.Min(r, R);
            }
            return m.reach = o;
        }
        public float reachAt(BossMove m, float x, float z, float px, float pz, float R)
        {
            float a = Mathf.Atan2(px - x, pz - z);
            int k = Mathf.FloorToInt((a < 0 ? a + TAU : a) / TAU * REACH_N) % REACH_N;
            return reach(m, x, z, R)[k];
        }

        // the beam stops at the first wall along it (cached per move + angle bucket; walls don't move)
        public float beamLen(BossMove m, float ang)
        {
            m.beam ??= new Dictionary<int, float>();
            int key = Mathf.RoundToInt(ang * 90);
            if (!m.beam.TryGetValue(key, out float L))
            {
                var p = m.p; float a = key / 90f;
                var h = G.physics.raycast(new Vector3(p.ox, p.y + 1.0f, p.oz), new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)), HZ.beamLen, _hit, true);
                L = h.hit ? h.dist : HZ.beamLen;
                m.beam[key] = L;
            }
            return L;
        }

        // ------------------------------------------------------------------------------- sim side: paint the boss ink
        void splat(float x, float y, float z, float r)
        {
            if (boss.nav.inPad(x, z, 0.3f)) return;
            var g = G.physics.raycast(new Vector3(x, y + 1.5f, z), DOWN, 4, _hit2, true);
            if (!g.hit || g.point.y < PLAYER.waterY) return;
            _so.seed = random();
            G.paint.splat(g.point + g.normal * 0.08f, r, 1, _so);
        }
        static void steps(float u0, float u1, float start, float every, Action<int, float> fn)
        {
            int k0 = Mathf.FloorToInt((u0 - start) / every), k1 = Mathf.FloorToInt((u1 - start) / every);
            for (int k = Mathf.Max(0, k0 + 1); k <= k1; k++) fn(k, start + k * every);
        }
        public void paint(float bt0, float bt1)
        {
            if (G.paint == null) return;
            foreach (var m in moves)
            {
                if (!_live(m, bt1)) continue;
                float u0 = bt0 - m.t0, u1 = bt1 - m.t0, tele = m.d[0], act = m.d[1];
                var p = m.p; var mm = m;
                switch (m.id)
                {
                    case "slam":
                        if (u0 < tele && u1 >= tele) { splat(p.x, p.y, p.z, 2.8f); for (int i = 0; i < 7; i++) { float a = i * 0.9f; splat(p.x + Mathf.Cos(a) * 2.6f, p.y, p.z + Mathf.Sin(a) * 2.6f, 1.3f); } }
                        for (int k = 0; k < p.rings.Length; k++)
                        {
                            int kk = k;
                            steps(u0, u1, ringStart(m, k), 2.2f / HZ.ringSpeed, (j, _) =>
                            {
                                float r = HZ.ringR0 + 2.2f * (j + 1);
                                if (r > HZ.ringMax - 1) return;
                                int n = Mathf.RoundToInt(r * 1.4f);
                                for (int i = 0; i < n; i++)
                                {
                                    float a = (float)i / n * TAU + kk * 0.4f + j;
                                    float x = p.x + Mathf.Cos(a) * r, z = p.z + Mathf.Sin(a) * r;
                                    if (r < reachAt(mm, p.x, p.z, x, z, HZ.ringMax)) splat(x, p.y, z, 0.75f);
                                }
                            });
                        }
                        break;
                    case "barrage":
                        foreach (var b in p.b)
                        {
                            float land = b.w + HZ.barrelFlight;
                            if (u0 < land && u1 >= land) { splat(b.x, b.y, b.z, 2.2f); for (int i = 0; i < 4; i++) { float a = i * 1.6f + b.x; splat(b.x + Mathf.Cos(a) * 1.8f, b.y, b.z + Mathf.Sin(a) * 1.8f, 1.0f); } }
                        }
                        break;
                    case "sweep":
                        steps(u0, Mathf.Min(u1, tele + act), tele, 0.06f, (k, t) =>
                        {
                            float ang = beamAngle(mm, t), L = beamLen(mm, ang);
                            splat(p.ox + Mathf.Sin(ang) * L, p.y, p.oz + Mathf.Cos(ang) * L, 1.05f);
                            if (k % 2 == 1) { float f = 0.45f + 0.4f * ((k * 0.37f) % 1); splat(p.ox + Mathf.Sin(ang) * L * f, p.y, p.oz + Mathf.Cos(ang) * L * f, 0.8f); }
                        });
                        break;
                    case "charge":
                        steps(u0, Mathf.Min(u1, tele + act), tele, 0.09f, (k, t) =>
                        {
                            float s = chargeDist(p, t, tele), sx = Mathf.Sin(p.yaw), sz = Mathf.Cos(p.yaw), side = k % 2 == 1 ? 1.3f : -1.3f;
                            splat(p.x + sx * (s - 1) + sz * side, p.y, p.z + sz * (s - 1) - sx * side, 1.0f);
                        });
                        break;
                    case "frenzy":
                        steps(u0, Mathf.Min(u1, tele + act), tele, 0.07f, (k, _) =>
                        {
                            for (int j = 0; j < 2; j++)
                            {
                                float a = p.rot0 + k * 0.07f * 2.6f + j * Mathf.PI + (k % 3) * 0.7f, r = HZ.frenzyR * (0.35f + 0.6f * ((k * 0.618f + j * 0.3f) % 1));
                                splat(p.x + Mathf.Sin(a) * r, p.y, p.z + Mathf.Cos(a) * r, 0.9f);
                            }
                        });
                        break;
                }
            }
        }

        // ------------------------------------------------------------------------------- bots: what's coming for (x, z)?
        // → level 0..1, (ax, az) unit escape direction, ringIn (s until a slam ring reaches here, or −1), cover (a beam /
        //   spray that cover beats), beam (the sweep: diving under your own ink beats it too), lane (a charge is coming).
        // The result object is reused: copy what must outlive the next call.
        public BossThreat threat(float x, float y, float z, float horizon = 1.2f)
        {
            float bt = boss.bt; var o = _thr;
            o.level = 0; o.ax = 0; o.az = 0; o.ringIn = -1; o.cover = false; o.lane = false; o.beam = false;
            void push(float lvl, float dx, float dz)
            {
                float l = Mathf.Sqrt(dx * dx + dz * dz); if (l == 0) l = 1;
                o.ax += dx / l * lvl; o.az += dz / l * lvl;
                o.level = Mathf.Max(o.level, lvl);
            }
            if (boss.nav.inPad(x, z, SAFE_PAD)) return o;
            foreach (var m in moves)
            {
                if (!_live(m, bt)) continue;
                float u = bt - m.t0, tele = m.d[0], act = m.d[1]; var p = m.p;
                switch (m.id)
                {
                    case "slam":
                        {
                            if (u < tele + 0.1f && hDist3(x, z, p.x, p.z) < HZ.slamR + 1.2f) push(1, x - p.x, z - p.z);
                            float d = hDist3(x, z, p.x, p.z);
                            for (int k = 0; k < p.rings.Length; k++)
                            {
                                float r = ringRadius(m, k, u), tIn = (d - HZ.ringW - r) / HZ.ringSpeed;
                                if (d > reachAt(m, p.x, p.z, x, z, HZ.ringMax) + 0.3f || Mathf.Abs(y - p.y) > 0.8f) continue;
                                if (r < HZ.ringMax && tIn > -0.1f && tIn < horizon && (o.ringIn < 0 || tIn < o.ringIn)) o.ringIn = Mathf.Max(0, tIn);
                            }
                            break;
                        }
                    case "barrage":
                        foreach (var b in p.b)
                        {
                            float land = b.w + HZ.barrelFlight;
                            if (u < land + 0.05f && u > b.w - 0.6f && hDist3(x, z, b.x, b.z) < HZ.barrelR + 1.0f) push(0.9f, x - b.x, z - b.z);
                        }
                        break;
                    case "sweep":
                        {
                            if (u > tele + act) break;
                            float d = hDist3(x, z, p.ox, p.oz);
                            if (d > HZ.beamLen + 1.5f) break;
                            // inside the part of the fan the beam has still to cross
                            float ang = Mathf.Atan2(x - p.ox, z - p.oz), from = u < tele ? p.a0 : beamAngle(m, u);
                            float lo = Mathf.Min(from, p.a1) - 0.2f, hi = Mathf.Max(from, p.a1) + 0.2f;
                            float a = ang; while (a < lo - Mathf.PI) a += TAU; while (a > hi + Mathf.PI) a -= TAU;
                            if (a >= lo && a <= hi) { o.cover = true; o.beam = true; push(0.8f, -Mathf.Sin(boss.yaw), -Mathf.Cos(boss.yaw)); }
                            break;
                        }
                    case "charge":
                        {
                            if (u > tele + act) break;
                            float s = chargeDist(p, Mathf.Max(u, tele), tele), sx = Mathf.Sin(p.yaw), sz = Mathf.Cos(p.yaw);
                            float dx = x - p.x, dz = z - p.z, along = dx * sx + dz * sz, lat = dx * sz - dz * sx;
                            float sg = lat == 0 ? 1 : Mathf.Sign(lat);
                            if (along > s - 3 && along < p.L + 5 && Mathf.Abs(lat) < 3.6f) { o.lane = true; push(1, sz * sg, -sx * sg); }
                            break;
                        }
                    case "frenzy":
                        if (u < tele + act && hDist3(x, z, p.x, p.z) < HZ.frenzyR + 2) { o.cover = true; push(0.9f, x - p.x, z - p.z); }
                        break;
                }
            }
            float ll = Mathf.Sqrt(o.ax * o.ax + o.az * o.az);
            if (ll > 1e-3f) { o.ax /= ll; o.az /= ll; }
            return o;
        }

        public void dispose() => fx.dispose();
    }

    // =========================================================================================== visuals
    // Ground telegraphs and the hazards themselves, in the boss's ink. Everything that lies on the floor is clipped to
    // the floor it covers (reach()): a ring runs out at a wall or a drop instead of floating across the trench or the sea.
    // Pooled / per-move meshes; nothing is allocated per frame.
    public class HazardFX
    {
        const int REACH_N = BossHazards.REACH_N;
        const float TAU = Mathf.PI * 2;
        public Color color = new Color(1, 0.3f, 0.3f);   // sRGB
        readonly Material laneMat, beamMat, barrelMat, ringMat, fanMat;
        readonly Mesh laneMesh, beamMesh, barrelMesh;
        readonly GameObject group;
        class Pooled { public GameObject go; public MeshRenderer mr; public MaterialPropertyBlock mpb; }
        class Pool { public readonly List<Pooled> list = new List<Pooled>(); public int n; }
        readonly Dictionary<string, Pool> pools = new Dictionary<string, Pool>();
        class PerMove { public GameObject go; public Mesh mesh; public MeshRenderer mr; public MaterialPropertyBlock mpb; public float t0; public bool used; }
        readonly Dictionary<string, PerMove> _per = new Dictionary<string, PerMove>();
        readonly List<string> _drop = new List<string>();
        float t;
        static readonly int ID_COL = Shader.PropertyToID("_HColor"), ID_A = Shader.PropertyToID("_HAlpha"), ID_T = Shader.PropertyToID("_HTime"), ID_K = Shader.PropertyToID("_HK"),
            ID_C = Shader.PropertyToID("_HC"), ID_R = Shader.PropertyToID("_HR"), ID_W = Shader.PropertyToID("_HW");
        static readonly FxOpts DROP_RING = new FxOpts { size = 0.12f, life = 0.6f, paint = false }, BURST_BEAM = new FxOpts { count = 5, speed = 5, size = 0.12f }, DROP_JET = new FxOpts { size = 0.16f, life = 1.0f, paint = false };
        static readonly int[] RING_IDX;
        static HazardFX()
        {
            RING_IDX = new int[REACH_N * 6];
            for (int k = 0; k < REACH_N; k++) { int o = k * 4, j = k * 6; RING_IDX[j] = o; RING_IDX[j + 1] = o + 1; RING_IDX[j + 2] = o + 2; RING_IDX[j + 3] = o + 2; RING_IDX[j + 4] = o + 1; RING_IDX[j + 5] = o + 3; }
        }

        public HazardFX()
        {
            group = ThreeSpace.create("BossHazards");
            var sh = Shader.Find("Inkwave/Boss/Hazard");
            Material mk(string kw, int queue) { var m = new Material(sh) { name = "bossHazard" + (kw ?? ""), renderQueue = queue }; if (kw != null) m.EnableKeyword(kw); return m; }
            laneMat = mk(null, 3007); ringMat = mk("HZ_RING", 3007); fanMat = mk("HZ_FAN", 3007); beamMat = mk("HZ_BEAM", 3009);
            barrelMat = mk("HZ_BARREL", 2450); barrelMat.SetFloat("_ZW", 1); barrelMat.SetFloat("_OF", 0);
            // lane: PlaneGeometry(1, 1).rotateX(−π/2).translate(0, 0, 0.5) — x −0.5..0.5, z 0..1, v = 1 at z 0
            laneMesh = new Mesh { name = "hzLane" };
            laneMesh.SetVertices(new List<Vector3> { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 0, 1), new Vector3(0.5f, 0, 1) });
            laneMesh.SetNormals(new List<Vector3> { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            laneMesh.SetUVs(0, new List<Vector2> { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) });
            laneMesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            laneMesh.bounds = new Bounds(new Vector3(0, 0, 0.5f), new Vector3(1, 0.2f, 1));
            beamMesh = Geo.cylinder(1, 1, 1, 12, 1, true).rotateX(Mathf.PI / 2).translate(0, 0, 0.5f).toMesh("hzBeam");
            barrelMesh = Geo.cylinder(0.42f, 0.42f, 0.95f, 16, 1).toMesh("hzBarrel");
            t = 0;
        }
        public void setColor(Color c) { color = c; }
        Vector4 linCol => (Vector4)color.linear;

        Pooled _take(string name)
        {
            if (!pools.TryGetValue(name, out var P)) pools[name] = P = new Pool();
            Pooled m = P.n < P.list.Count ? P.list[P.n] : null;
            if (m == null)
            {
                var go = ThreeSpace.create("hz_" + name, group.transform);
                go.AddComponent<MeshFilter>().sharedMesh = name == "beam" ? beamMesh : name == "barrel" ? barrelMesh : laneMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = name == "beam" ? beamMat : name == "barrel" ? barrelMat : laneMat;
                mr.shadowCastingMode = name == "barrel" ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                m = new Pooled { go = go, mr = mr, mpb = new MaterialPropertyBlock() };
                P.list.Add(m);
            }
            P.n++; if (!m.go.activeSelf) m.go.SetActive(true);
            return m;
        }
        PerMove _perMove(string key, float t0, Func<Mesh> make, Material mat)
        {
            if (!_per.TryGetValue(key, out var o))
            {
                var go = ThreeSpace.create("hz_" + key, group.transform);
                var mesh = make();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                o = new PerMove { go = go, mesh = mesh, mr = mr, mpb = new MaterialPropertyBlock(), t0 = t0 };
                _per[key] = o;
            }
            if (!o.go.activeSelf) o.go.SetActive(true);
            o.used = true;
            return o;
        }
        // a shockwave band, with this move's reach per segment (aA, aSide, aReach in uv0)
        PerMove _ring(string key, float t0, float[] reach)
        {
            return _perMove(key, t0, () =>
            {
                var mesh = new Mesh { name = "hzRing" };
                var pos = new Vector3[REACH_N * 4]; var uv = new List<Vector4>(REACH_N * 4);
                for (int k = 0; k < REACH_N; k++)
                {
                    float a0 = (float)k / REACH_N * TAU, a1 = (float)(k + 1) / REACH_N * TAU, r = reach[k];
                    uv.Add(new Vector4(a0, -1, r, 0)); uv.Add(new Vector4(a0, 1, r, 0)); uv.Add(new Vector4(a1, -1, r, 0)); uv.Add(new Vector4(a1, 1, r, 0));
                }
                mesh.vertices = pos; mesh.SetUVs(0, uv); mesh.triangles = RING_IDX;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4000);   // positions come from the vertex shader
                return mesh;
            }, ringMat);
        }
        // a fan on the floor at (x, y, z) from heading a0 to a1 (full circle when a1 − a0 = 2π) out to radius(angle)
        PerMove _fan(string key, float t0, float x, float y, float z, float a0, float a1, Func<float, float> radius)
        {
            return _perMove(key, t0, () =>
            {
                int n = Mathf.Max(8, Mathf.CeilToInt(Mathf.Abs(a1 - a0) / TAU * REACH_N));
                var pos = new List<Vector3> { new Vector3(x, y, z) }; var aR = new List<Vector2> { Vector2.zero }; var idx = new List<int>();
                for (int i = 0; i <= n; i++)
                {
                    float a = a0 + (a1 - a0) * ((float)i / n), r = radius(a);
                    pos.Add(new Vector3(x + Mathf.Sin(a) * r, y, z + Mathf.Cos(a) * r)); aR.Add(new Vector2(1, 0));
                    if (i > 0) { idx.Add(0); idx.Add(i); idx.Add(i + 1); }
                }
                var mesh = new Mesh { name = "hzFan" };
                mesh.SetVertices(pos); mesh.SetUVs(0, aR); mesh.SetTriangles(idx, 0); mesh.RecalculateBounds();
                return mesh;
            }, fanMat);
        }
        void apply(MeshRenderer mr, MaterialPropertyBlock b, float alpha, float time, float k)
        {
            b.SetVector(ID_COL, linCol); b.SetFloat(ID_A, alpha); b.SetFloat(ID_T, time); b.SetFloat(ID_K, k);
            mr.SetPropertyBlock(b);
        }

        public void draw(BossHazards hz, float bt, float dt, bool live)
        {
            t += dt;
            foreach (var P in pools.Values) P.n = 0;
            foreach (var o in _per.Values) o.used = false;
            var fx = G.fx; var col = color; float T = t;
            foreach (var m in hz.moves)
            {
                if (!hz._live(m, bt)) continue;
                float u = bt - m.t0, tele = m.d[0], act = m.d[1]; var p = m.p;
                switch (m.id)
                {
                    case "slam":
                        {
                            if (u < tele + 0.15f) fx?.mark(new Vector3(p.x, p.y + 0.04f, p.z), Vector3.up, col, HZ.slamR, 3, 1, clamp(u / tele, 0, 1), 1.4f, 0.3f);
                            var reach = hz.reach(m, p.x, p.z, HZ.ringMax);
                            for (int k = 0; k < p.rings.Length; k++)
                            {
                                float r = HZ.ringR0 + HZ.ringSpeed * (u - (tele + p.rings[k]));
                                if (u < tele + p.rings[k] || r > HZ.ringMax) continue;
                                var ring = _ring(m.t0 + ":ring" + k, m.t0, reach);
                                ring.mpb.SetVector(ID_C, new Vector4(p.x, p.y + 0.06f, p.z, 0)); ring.mpb.SetFloat(ID_R, r); ring.mpb.SetFloat(ID_W, HZ.ringW + 0.1f);
                                apply(ring.mr, ring.mpb, 1 - smoothstep(HZ.ringMax - 4, HZ.ringMax, r), T, 0);
                                // spray thrown up off the wave front (it reads as something to hop)
                                if (live && fx != null) for (int j = 0; j < 5; j++)
                                    {
                                        int kk = (int)(random() * REACH_N); float a = (kk + 0.5f) / REACH_N * TAU;
                                        if (r + HZ.ringW > reach[kk]) continue;
                                        var v = new Vector3(p.x + Mathf.Sin(a) * (r + HZ.ringW * 0.6f), p.y + 0.1f, p.z + Mathf.Cos(a) * (r + HZ.ringW * 0.6f));
                                        fx.drop(v, new Vector3(Mathf.Sin(a) * 2.5f, 2.4f + random() * 1.6f, Mathf.Cos(a) * 2.5f), col, DROP_RING);
                                    }
                            }
                            break;
                        }
                    case "barrage":
                        foreach (var b in p.b)
                        {
                            float land = b.w + HZ.barrelFlight;
                            if (u > land + 0.05f) continue;
                            // circle from the wind-up on (≥ 1.3 s before it lands), pulsing faster as the barrel drops
                            if (u > Mathf.Min(tele * 0.4f, b.w - 0.5f)) fx?.mark(new Vector3(b.x, b.y + 0.04f, b.z), Vector3.up, col, HZ.barrelR, 3, 1, clamp(1 - (land - u) / (HZ.barrelFlight + 0.5f), 0, 1), 1.2f, 0.6f);
                            if (u >= b.w)
                            {
                                float k = (u - b.w) / HZ.barrelFlight; var br = _take("barrel");
                                br.go.transform.localPosition = BossHazards.barrelPos(p, b, k);
                                br.go.transform.localRotation = ThreeSpace.eulerXYZ(k * 9 + b.x, 0, k * 6);
                                apply(br.mr, br.mpb, 1, T, 0);
                            }
                        }
                        break;
                    case "sweep":
                        {
                            if (u > tele + act) break;
                            // the fan the beam will cross, out to where it hits a wall (or the floor runs out)
                            var reach = hz.reach(m, p.ox, p.oz, HZ.beamLen); float lo = Mathf.Min(p.a0, p.a1), hi = Mathf.Max(p.a0, p.a1);
                            var mm = m;
                            var fan = _fan(m.t0 + ":fan", m.t0, p.ox, p.y + 0.05f, p.oz, lo, hi, a =>
                            {
                                int kk = Mathf.FloorToInt((((a % TAU) + TAU) % TAU) / TAU * REACH_N) % REACH_N;
                                return Mathf.Max(2, Mathf.Min(hz.beamLen(mm, a), reach[kk]));
                            });
                            float k = u < tele ? u / tele : 1 - (u - tele) / act;
                            apply(fan.mr, fan.mpb, 0.55f + 0.45f * Mathf.Min(1, k * 1.5f), T, clamp(k, 0, 1));
                            if (u >= tele)
                            {
                                float ang = BossHazards.beamAngle(m, u), L = hz.beamLen(m, ang); var beam = _take("beam");
                                float ex = p.ox + Mathf.Sin(ang) * L, ez = p.oz + Mathf.Cos(ang) * L;
                                var o = new Vector3(p.ox, p.oy, p.oz); var e = new Vector3(ex, p.y + 0.3f, ez);
                                beam.go.transform.localPosition = o;
                                beam.go.transform.localRotation = ThreeSpace.lookAtRotation(o, e, Vector3.up, false);
                                float w = 0.32f + 0.06f * Mathf.Sin(T * 40);
                                beam.go.transform.localScale = new Vector3(w, w, (e - o).magnitude);
                                apply(beam.mr, beam.mpb, 0.92f, T, 0);
                                if (live && random() < 0.6f) fx?.burst(new Vector3(ex, p.y + 0.15f, ez), Vector3.up, col, BURST_BEAM);
                            }
                            break;
                        }
                    case "charge":
                        {
                            if (u > tele + act) break;
                            var lane = _take("lane"); float k = clamp(u / tele, 0, 1);
                            float s = BossHazards.chargeDist(p, u, tele), len = Mathf.Max(0.5f, p.L + 4.2f - s);
                            lane.go.transform.localPosition = new Vector3(p.x + Mathf.Sin(p.yaw) * s, p.y + 0.05f, p.z + Mathf.Cos(p.yaw) * s);
                            lane.go.transform.localRotation = Quaternion.AngleAxis(p.yaw * Mathf.Rad2Deg, Vector3.up);
                            lane.go.transform.localScale = new Vector3(5.0f, 1, len);
                            apply(lane.mr, lane.mpb, u < tele ? 0.35f + 0.65f * k : 0.9f, T, k);
                            break;
                        }
                    case "frenzy":
                        if (u < tele + act)
                        {
                            var reach = hz.reach(m, p.x, p.z, HZ.frenzyR);
                            var zone = _fan(m.t0 + ":zone", m.t0, p.x, p.y + 0.05f, p.z, 0, TAU, a => reach[Mathf.FloorToInt((a % TAU) / TAU * REACH_N) % REACH_N]);
                            float k = u < tele ? clamp(u / tele, 0, 1) : 1;
                            apply(zone.mr, zone.mpb, 0.5f + 0.5f * k, T * (u < tele ? 1 : 2.5f), k);
                        }
                        if (u >= tele && u < tele + act && live && fx != null)
                        {
                            // six rotating jets of ink out of the spinning shell
                            for (int j = 0; j < 6; j++)
                            {
                                float a = p.rot0 + (u - tele) * 2.6f + j / 6f * TAU, sp = 10 + random() * 5;
                                fx.drop(new Vector3(p.x + Mathf.Sin(a) * 2.2f, p.y + 2.2f, p.z + Mathf.Cos(a) * 2.2f), new Vector3(Mathf.Sin(a) * sp, 3 + random() * 2, Mathf.Cos(a) * sp), col, DROP_JET);
                            }
                        }
                        break;
                }
            }
            foreach (var P in pools.Values) for (int i = P.n; i < P.list.Count; i++) if (P.list[i].go.activeSelf) P.list[i].go.SetActive(false);
            // per-move meshes: hidden when unused this frame, dropped once their move has gone
            _drop.Clear();
            foreach (var kv in _per)
            {
                var o = kv.Value;
                if (!o.used && o.go.activeSelf) o.go.SetActive(false);
                bool gone = true; foreach (var m in hz.moves) if (m.t0 == o.t0) { gone = false; break; }
                if (gone) _drop.Add(kv.Key);
            }
            foreach (var k in _drop) { var o = _per[k]; destroy(o.go); destroy(o.mesh); _per.Remove(k); }
        }

        public void dispose()
        {
            foreach (var o in _per.Values) destroy(o.mesh);
            _per.Clear();
            destroy(group);
            destroy(laneMesh); destroy(beamMesh); destroy(barrelMesh);
            destroy(laneMat); destroy(beamMat); destroy(barrelMat); destroy(ringMat); destroy(fanMat);
        }
    }
}
