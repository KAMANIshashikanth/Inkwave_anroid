// Port of src/boss/boss.js (class Boss) — HULLBREAKER, the boss entity. Owns the state (pos, yaw, hp, phase, current
// move, stun, crablets …), the model, the hazards and the damage the squad deals it; BossBrain simulates it. (Named
// BossEntity: `Boss` is this namespace.) Offline port: the online snapshot / follow / host-migration paths are not
// ported — this client is always the sim.
//
// The boss clock (bt, seconds since the match began, advanced by the sim's frame time) is the timeline every move is
// keyed to. Three space.
using System;
using System.Collections.Generic;
using UnityEngine;
using Inkwave.World;
using static Inkwave.Ctx;

namespace Inkwave
{
    public static partial class G
    {
        public static Boss.BossEntity boss;   // the Boss Battle's boss (null in every other mode)
    }
}

namespace Inkwave.Boss
{
    public static class BOSS
    {
        public const string name = "HULLBREAKER";
        public const float hpPerUnit = 18000;                                   // × squad units (human 1.0, bot 0.6) × difficulty
        public static float hpDiff(string d) => d == "easy" ? 0.75f : d == "hard" ? 1.3f : 1;
        public static float dmgDiff(string d) => d == "easy" ? 0.7f : d == "hard" ? 1.2f : 1;      // what its attacks deal
        public static float paceDiff(string d) => d == "easy" ? 1.25f : d == "hard" ? 0.85f : 1;   // gaps between its moves
        public const float weak = 2.5f, stunned = 1.25f;                        // damage multipliers (weak point · while stunned)
        // area weapons against a target this big
        public static readonly Dictionary<string, float> weapon = new Dictionary<string, float>
        { ["roller"] = 0.3f, ["slam"] = 0.6f, ["bomb"] = 0.75f, ["sticky"] = 0.75f, ["seeker"] = 0.75f, ["burst"] = 0.75f, ["shaker"] = 0.75f, ["waddle"] = 0.75f, ["torpedo"] = 0.75f };
        public static readonly float[] phases = { 0.66f, 0.33f };
        public const float introAt = 1.8f, introLen = 3.4f, roarLen = 1.9f;
    }

    // a crablet (phase 2+): small, fast, bursts on contact
    public class BossCrab
    {
        public int id; public float x, y, z, yaw, hp, age, speed, retgt, popT; public int tgt = -1; public bool dead, popped;
        public BossModel.Crablet model;
    }

    // what a hit test found: a hit sphere (weak or not) or a crablet
    public class BossHitInfo { public float t, dist; public BossModel.HitShape shape; public BossCrab crab; public bool weak; public Vector3 point; public bool boss; public object target => (object)crab ?? shape; }

    public class BossEntity
    {
        public readonly Match match;
        public readonly string name = BOSS.name, difficulty;
        public readonly float dmgMul;
        public readonly BossNav nav;
        static BossNav _navCache; static Level _navLevel;
        // state
        public float bt;
        public Vector3 pos, vel; public float yaw, turn;
        public float maxHp, hp; public int phase = 1;
        public bool dead, stunned, invuln, visible; public int killer = -1;
        public int anim; public float animT0;                                  // set pieces: 1 intro, 2 roar
        public BossMove move;                                                   // the move record being played (null between moves)
        public int target = -1;                                                 // slot it's focused on
        public int flashN, weakN; public float hurt;
        public readonly Dictionary<int, BossCrab> crabs = new Dictionary<int, BossCrab>();
        public (float x, float z) home;
        public readonly Actor attacker;                                         // pseudo attacker for squidkid damage
        public readonly BossHazards hz;
        public readonly BossModel model;
        public readonly BossState st = new BossState();
        public readonly BossBrain brain;
        public BossMode bossMode;
        float _paintBt, _modelDt, _crabDt;
        readonly Dictionary<Actor, float> _rain = new Dictionary<Actor, float>(); float _rainT;
        readonly List<Action> unsubs = new List<Action>();
        readonly List<Actor> _rainKeys = new List<Actor>();
        readonly List<int> _crabDrop = new List<int>();
        static readonly FxOpts BURST_HIT = new FxOpts { count = 5, speed = 3, size = 0.08f }, BURST_WEAK = new FxOpts { count = 10, speed = 5, size = 0.08f }, BURST_CRAB = new FxOpts { count = 6, speed = 3, size = 0.08f };

        public BossEntity(Match match, float maxHp, string difficulty = "normal")
        {
            this.match = match;
            this.difficulty = difficulty ?? "normal";
            dmgMul = BOSS.dmgDiff(this.difficulty);
            if (_navLevel != G.level || _navCache == null) { _navCache = new BossNav(G.level); _navLevel = G.level; }   // (G.level._bossNav)
            nav = _navCache;
            this.maxHp = maxHp; hp = maxHp;
            _spawnPoint();
            attacker = new Actor(1, BOSS.name, true) { pos = pos };
            hz = new BossHazards(this);
            hz.fx.setColor(G.teamColors[1]);
            model = new BossModel(G.teamColors[1], G.teamColors[0], G.settings?.quality ?? "high");
            model.root.gameObject.SetActive(false);
            model.root.localPosition = pos; model.root.localRotation = Quaternion.AngleAxis(yaw * Mathf.Rad2Deg, Vector3.up);
            model.onFoot = (i, p, s) => { emit("boss:foot", new Ev { pos = p, amount = s, n = i }); if (s > 0.5f) emit("shake", new Ev { amount = 0.12f * s, pos = p }); };
            model.onImpact = (socket, p, s) => { emit("boss:impact", new Ev { id = socket, pos = p, amount = s }); emit("shake", new Ev { amount = 0.5f * s, pos = p }); };
            model.onEvent = (n, socket, p, data) => emit("boss:fx", new Ev { id = n, kind = socket, pos = p, n = data });
            brain = new BossBrain(this);
            unsubs.Add(on("special:slam", e =>
            {
                // Tidal Slam is actor.js's; the slammer deals it to the boss
                if (e.actor is Actor a && !a.remote && a.team == 0) splash(a, e.pos, e.radius, 180, 55, "slam");
            }));
        }

        // spawn: the roomiest floor near the middle of its home ground, facing down the stage toward the squad
        void _spawnPoint()
        {
            float sx = 0, sz = 0;
            foreach (int i in nav.planIds) { var (x, z) = nav.xz(i); sx += x; sz += z; }
            int n = Mathf.Max(1, nav.planIds.Count); float cx = sx / n, cz = sz / n;
            int best = -1; float bs = float.NegativeInfinity;
            foreach (int i in nav.planIds)
            {
                var (x, z) = nav.xz(i);
                float s = Mathf.Min(nav.Dw[i], 6) * 1.5f + Mathf.Min(nav.Dv[i], 5) - Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) * 0.25f;
                if (s > bs) { bs = s; best = i; }
            }
            var (px, pz) = best >= 0 ? nav.xz(best) : (0f, 0f);
            var pad = nav.pads[0];
            pos = new Vector3(px, nav.floorAt(px, pz), pz);
            yaw = Mathf.Atan2(pad.x - px, pad.z - pz);
            // the facing may not fit here (a pier): take the nearest heading that does
            for (int k = 0; k < 24 && !nav.turnOk(px, pz, yaw); k++) yaw += (k % 2 == 1 ? 1 : -1) * k * 0.13f;
            home = (px, pz);
        }

        public float hpFrac() => maxHp > 0 ? hp / maxHp : 0;
        public string movePhase => st.movePhase;   // the displayed move's phase ('tele' | 'act' | 'rec' | null)
        public bool live() => match.state == "playing" && !dead;

        // ------------------------------------------------------------------------------------------ per frame
        public void update(float dt)
        {
            if (match.state == "init") { if (model.root.gameObject.activeSelf) model.root.gameObject.SetActive(false); return; }   // loading
            float bt0 = bt;
            brain.update(dt);
            attacker.pos = pos; attacker.vel = vel;
            bool lv = live() && visible;
            if (!lv && hz.dead < 0 && (dead || match.state == "finish" || match.state == "judge" || match.state == "results")) hz.fizzle(bt);
            // paint the slice of boss time just simulated
            using (Perf.BossHz.Auto())
            {
                if (lv && bt > bt0) hz.paint(Mathf.Max(bt0, _paintBt), bt);
                _paintBt = bt;
                hz.update(dt, bt, lv);
            }
            _events();
            _crabVisuals(dt);
            if (lv) _pushActors();
            _modelUpdate(dt);
            _flushRain(dt);
        }

        // what the model plays: the current move and its phase (or a set piece), from state alone
        void _modelUpdate(float dt)
        {
            var m = move; var root = model.root;
            if (root.gameObject.activeSelf != visible) root.gameObject.SetActive(visible);
            root.localPosition = pos; root.localRotation = Quaternion.AngleAxis(yaw * Mathf.Rad2Deg, Vector3.up);
            st.speed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z); st.turn = turn; st.phase = phase; st.stunned = stunned; st.dead = dead;
            st.hurt = hurt;   // (cleared once the model has seen it)
            st.aim = null;
            if (anim != 0)
            {
                st.move = anim == 1 ? "intro" : "roar"; st.movePhase = "act"; st.moveT = bt - animT0; st.phaseDur = anim == 1 ? BOSS.introLen : BOSS.roarLen;
            }
            else if (m != null && !dead)
            {
                float u = bt - m.t0; string ph = BossHazards.movePhaseAt(m, u); var T = BossHazards.moveTimes(m);
                st.move = ph != null ? m.id : null; st.movePhase = ph;
                float start = ph == "tele" ? 0 : ph == "act" ? T.tele : T.tele + T.act;
                st.moveT = u - start; st.phaseDur = ph == "tele" ? T.tele : ph == "act" ? T.act : T.rec;
                st.aim = _moveAim(m, u);
            }
            else { st.move = null; st.movePhase = null; st.moveT = 0; st.phaseDur = 0; }
            if (st.aim == null && !dead)
            {
                var t = targetActor();
                if (t != null) st.aim = new Vector3(t.pos.x, t.pos.y + 1, t.pos.z);
            }
            // the model poses once per rendered frame (an earlier physics substep is never drawn: Character.deferPose)
            _modelDt += dt;
            if (Character.deferPose) return;
            using (Perf.BossModel.Auto()) model.update(_modelDt, st);
            _modelDt = 0; hurt = 0;
        }

        Vector3? _moveAim(BossMove m, float u)
        {
            var p = m.p;
            switch (m.id)
            {
                case "slam": return new Vector3(p.x, p.y, p.z);
                case "sweep": { float a = u < m.d[0] ? p.a0 : BossHazards.beamAngle(m, u); return new Vector3(p.ox + Mathf.Sin(a) * 12, p.y, p.oz + Mathf.Cos(a) * 12); }
                case "charge": return new Vector3(p.x + Mathf.Sin(p.yaw) * (p.L + 3), p.y + 1, p.z + Mathf.Cos(p.yaw) * (p.L + 3));
                case "barrage":
                    {
                        Vector4 b = p.b[p.b.Count - 1];
                        foreach (var x in p.b) if (x.w + 0.2f > u) { b = x; break; }
                        return new Vector3(b.x, b.y, b.z);
                    }
                default: return null;
            }
        }

        public Actor targetActor()
        {
            if (target < 0) return null;
            foreach (var a in G.actors) if (a.slot == target && a.alive && a.team == 0) return a;
            return null;
        }

        // UI / audio events, raised from the displayed state
        int _eAnim; string _eKey = ""; bool _eStun, _eDead, _eIntro; int _ePhase = 1; float _eHp = -1;
        void _events()
        {
            if (anim != _eAnim)
            {
                _eAnim = anim;
                if (anim == 1 && !_eIntro) { _eIntro = true; emit("boss:intro", new Ev { boss = this, len = BOSS.introLen }); }
            }
            var m = move; string ph = m != null && !dead ? BossHazards.movePhaseAt(m, bt - m.t0) : null;
            string key = ph != null ? m.t0 + ph : "";
            if (key != _eKey)
            {
                _eKey = key;
                if (ph != null)
                {
                    var T = BossHazards.moveTimes(m);
                    emit("boss:move", new Ev { id = m.id, phase = ph, len = ph == "tele" ? T.tele : ph == "act" ? T.act : T.rec, boss = this });
                }
            }
            if (stunned != _eStun)
            {
                _eStun = stunned;
                if (stunned) { float dur = m != null ? Mathf.Max(0.5f, m.t0 + BossHazards.moveTimes(m).end - bt) : 1.5f; emit("boss:stun", new Ev { len = dur, boss = this }); }
            }
            if (phase != _ePhase) { _ePhase = phase; model.phase = phase; emit("boss:phase", new Ev { n = phase, boss = this }); }
            if (Mathf.Abs(hp - _eHp) > 0.01f) { _eHp = hp; emit("boss:hp", new Ev { amount = hp, max = Mathf.RoundToInt(maxHp), boss = this }); }
            if (dead && !_eDead)
            {
                _eDead = true;
                Actor by = null; foreach (var a in G.actors) if (a.slot == killer) { by = a; break; }
                foreach (var c in crabs.Values) { if (!c.dead) G.fx?.burst(new Vector3(c.x, c.y + 0.3f, c.z), Vector3.up, G.teamColors[1], BURST_CRAB); c.dead = true; _crabPopFx(c, true); }
                emit("boss:defeat", new Ev { actor = by, attacker = by, boss = this });
                emit("shake", new Ev { amount = 0.9f, pos = pos });
            }
        }

        // squidkids can't walk through the boss: they are pushed out of its body
        void _pushActors()
        {
            float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
            foreach (var a in G.actors)
            {
                if (a.remote || !a.alive || a.pos.y > pos.y + 4.2f) continue;
                foreach (var b in BossNav.FLOOR_BODY)
                {
                    float cx = pos.x + s * b.z, cz = pos.z + c * b.z, R = b.r + 0.75f;
                    float dx = a.pos.x - cx, dz = a.pos.z - cz, d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (d >= R) continue;
                    float nx = d > 1e-3f ? dx / d : s, nz = d > 1e-3f ? dz / d : c;
                    a.pos.x = cx + nx * R; a.pos.z = cz + nz * R;
                    float vn = a.vel.x * nx + a.vel.z * nz;
                    if (vn < 0) { a.vel.x -= vn * nx; a.vel.z -= vn * nz; }
                }
            }
        }

        // ------------------------------------------------------------------------------------------ damage intake
        readonly BossHitInfo _hs = new BossHitInfo();
        // Nearest hit shape (or crablet) along the segment a→b, within `pad` of its surface → the shared result or null.
        public BossHitInfo segHit(Vector3 a, Vector3 b, float pad = 0)
        {
            if (!visible || dead) return _segCrabs(a, b, pad, false, 0);
            BossModel.HitShape best = null; float bestKey = 0, bestT = 0;
            float abx = b.x - a.x, aby = b.y - a.y, abz = b.z - a.z, L2 = abx * abx + aby * aby + abz * abz; if (L2 == 0) L2 = 1e-9f;
            foreach (var h in model.hitShapes)
            {
                if (!h.active) continue;
                var c = h.pos;
                float t = ((c.x - a.x) * abx + (c.y - a.y) * aby + (c.z - a.z) * abz) / L2;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                float px = a.x + abx * t - c.x, py = a.y + aby * t - c.y, pz = a.z + abz * t - c.z;
                float R = h.r + pad, d2 = px * px + py * py + pz * pz;
                if (d2 > R * R) continue;
                // entry point along the segment (back off from the closest point)
                float back = Mathf.Sqrt(Mathf.Max(0, R * R - d2) / L2);
                float te = Mathf.Max(0, t - back);
                // weak spheres sit on the shell: when both are hit, the weak one wins only if it is (nearly) in front
                float key = te - (h.weak ? 0.02f : 0);
                if (best == null || key < bestKey) { bestKey = key; bestT = te; best = h; }
            }
            var crab = _segCrabs(a, b, pad, best != null, bestT);
            if (crab != null) return crab;
            if (best == null) return null;
            _hs.t = bestT; _hs.shape = best; _hs.crab = null; _hs.weak = best.weak; _hs.boss = true;
            _hs.point = new Vector3(a.x + abx * bestT, a.y + aby * bestT, a.z + abz * bestT);
            _hs.dist = Mathf.Sqrt(L2) * bestT;
            return _hs;
        }
        BossHitInfo _segCrabs(Vector3 a, Vector3 b, float pad, bool hasBest, float bestT)
        {
            BossCrab hit = null; float hitT = 0;
            float abx = b.x - a.x, aby = b.y - a.y, abz = b.z - a.z, L2 = abx * abx + aby * aby + abz * abz; if (L2 == 0) L2 = 1e-9f;
            foreach (var c in crabs.Values)
            {
                if (c.dead) continue;
                float cy = c.y + 0.35f;
                float t = ((c.x - a.x) * abx + (cy - a.y) * aby + (c.z - a.z) * abz) / L2;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                float px = a.x + abx * t - c.x, py = a.y + aby * t - cy, pz = a.z + abz * t - c.z, R = 0.55f + pad;
                if (px * px + py * py + pz * pz > R * R) continue;
                if ((hasBest && t >= bestT) || (hit != null && t >= hitT)) continue;
                hit = c; hitT = t;
            }
            if (hit == null) return null;
            _hs.t = hitT; _hs.crab = hit; _hs.shape = null; _hs.weak = false; _hs.boss = false;
            _hs.point = new Vector3(a.x + abx * hitT, a.y + aby * hitT, a.z + abz * hitT);
            _hs.dist = Mathf.Sqrt(L2) * hitT;
            return _hs;
        }
        // a roller's drum (pos + forward): the lowest shapes it can reach — claws, belly — or a crablet
        readonly BossHitInfo _roll = new BossHitInfo();
        public BossHitInfo rollHit(Vector3 p, float fx, float fz, float width)
        {
            float cx = p.x + fx * 0.8f, cz = p.z + fz * 0.8f, cy = p.y + 0.45f, R = width / 2 + 0.35f;
            foreach (var c in crabs.Values)
            {
                if (c.dead || Mathf.Abs(c.y - p.y) > 1 || Mathf.Sqrt((c.x - cx) * (c.x - cx) + (c.z - cz) * (c.z - cz)) > R + 0.4f) continue;
                _roll.crab = c; _roll.shape = null; _roll.boss = false; _roll.weak = false; _roll.point = new Vector3(c.x, c.y + 0.35f, c.z); return _roll;
            }
            if (!visible || dead) return null;
            BossModel.HitShape best = null; float bd = float.PositiveInfinity;
            foreach (var h in model.hitShapes)
            {
                if (!h.active || h.pos.y - h.r > cy + 0.7f) continue;
                float d = Mathf.Sqrt((h.pos.x - cx) * (h.pos.x - cx) + (h.pos.z - cz) * (h.pos.z - cz)) - h.r;
                if (d < R && d < bd) { bd = d; best = h; }
            }
            if (best == null) return null;
            _roll.shape = best; _roll.crab = null; _roll.boss = true; _roll.weak = best.weak; _roll.point = new Vector3(cx, Mathf.Max(cy, best.pos.y - best.r * 0.5f), cz);
            return _roll;
        }

        // exact ray vs the hit spheres (the local player's crosshair) → distance or −1
        public float rayDist(Vector3 o, Vector3 d, float max)
        {
            if (!visible || dead) return -1;
            float best = -1;
            foreach (var h in model.hitShapes)
            {
                if (!h.active) continue;
                float ox = o.x - h.pos.x, oy = o.y - h.pos.y, oz = o.z - h.pos.z;
                float bq = ox * d.x + oy * d.y + oz * d.z, cq = ox * ox + oy * oy + oz * oz - h.r * h.r, disc = bq * bq - cq;
                if (disc < 0) continue;
                float t = -bq - Mathf.Sqrt(disc);
                if (t > 0 && t < max && (best < 0 || t < best)) best = t;
            }
            return best;
        }

        // A shot / blob / beam connected (target from segHit / rollHit: a hit sphere, a crablet, or null for the body).
        public void hit(Actor attacker, float dmg, object target, string wid, Vector3? point)
        {
            if (attacker == null || attacker.remote || dmg <= 0 || dead) return;
            if (target is BossCrab cr) { _hitCrab(attacker, cr, dmg); return; }
            bool weak = target is BossModel.HitShape hs && hs.weak;
            float d = dmg * (weak ? BOSS.weak : 1) * (stunned ? BOSS.stunned : 1) * (wid != null && BOSS.weapon.TryGetValue(wid, out var wm) ? wm : 1);
            if (point.HasValue)
            {
                var n = point.Value - pos; n.y = 0.4f;
                G.fx?.burst(point.Value, n.normalized, attacker.color, weak ? BURST_WEAK : BURST_HIT);
            }
            if (invuln || !visible) { if (attacker.isLocal) emit("boss:hit", new Ev { damage = 0, weak = weak, attacker = attacker, local = true, blocked = true, pos = point ?? Vector3.zero, boss = this }); return; }
            applyDamage(attacker, d, weak, point);
        }
        // splash damage (blaster burst, slosh splash, bombs, Tidal Slam): falloff from the nearest body sphere, cover blocks
        public void splash(Actor attacker, Vector3 c, float R, float dmax, float dmin, string wid)
        {
            if (attacker == null || attacker.remote || dead) return;
            foreach (var cr in crabs.Values)
            {
                if (cr.dead) continue;
                float d = Mathf.Sqrt((cr.x - c.x) * (cr.x - c.x) + (cr.y + 0.3f - c.y) * (cr.y + 0.3f - c.y) + (cr.z - c.z) * (cr.z - c.z));
                if (d < R + 0.4f) _hitCrab(attacker, cr, dmax);
            }
            if (!visible) return;
            BossModel.HitShape best = null; float bd = float.PositiveInfinity;
            foreach (var h in model.hitShapes)
            {
                if (!h.active || h.weak) continue;
                float d = Mathf.Max(0, Vector3.Distance(h.pos, c) - h.r);
                if (d < bd) { bd = d; best = h; }
            }
            if (best == null || bd > R) return;
            float dist = Vector3.Distance(best.pos, c);
            if (!G.physics.los(new Vector3(c.x, c.y + 0.3f, c.z), Vector3.Lerp(best.pos, c, Mathf.Min(0.9f, best.r / Mathf.Max(best.r, dist))))) return;
            hit(attacker, dmax + (dmin - dmax) * clamp(bd / R, 0, 1), best, wid, null);
        }
        // Ink Tempest rain: small per-frame amounts, batched
        public void rain(Actor owner, float cx, float cz, float R, float dmg)
        {
            if (owner == null || owner.remote || dead || !visible) return;
            if (Mathf.Sqrt((pos.x - cx) * (pos.x - cx) + (pos.z - cz) * (pos.z - cz)) > R + 2.4f) return;
            _rain.TryGetValue(owner, out float v); _rain[owner] = v + dmg;
        }
        void _flushRain(float dt)
        {
            _rainT -= dt;
            if (_rainT > 0 || _rain.Count == 0) return;
            _rainT = 0.3f;
            _rainKeys.Clear(); _rainKeys.AddRange(_rain.Keys);
            foreach (var o in _rainKeys) hit(o, _rain[o], null, "storm", null);
            _rain.Clear();
        }

        // the damage lands
        public float applyDamage(Actor attacker, float d, bool weak, Vector3? point)
        {
            if (dead || invuln || !visible || match.state != "playing") return 0;
            d = Mathf.Min(d, hp);
            hp -= d;
            if (attacker != null) { attacker.stats.bossDmg += d; if (weak) attacker.stats.weakHits++; }
            brain?.noteDamage(attacker, d);
            flashN++; if (weak) weakN++;
            model.flash(clamp(d / 90, 0.25f, 1), weak);
            if (d >= 60) hurt = clamp(d / 160, 0.3f, 1);
            emit("boss:hit", new Ev { damage = d, weak = weak, attacker = attacker, local = attacker != null && attacker.isLocal, pos = point ?? Vector3.zero, boss = this });
            if (hp <= 0.001f) { hp = 0; _defeat(attacker); }
            else brain?.checkPhase();
            return d;
        }

        void _defeat(Actor attacker)
        {
            if (dead) return;
            dead = true; stunned = false; anim = 0;
            killer = attacker != null ? attacker.slot : -1;
            hz.fizzle(bt);
            brain?.onDefeat();
            bossMode?.onDefeat(attacker);
        }

        // ------------------------------------------------------------------------------------------ crablets
        void _hitCrab(Actor attacker, BossCrab c, float dmg)
        {
            if (c.dead) return;
            c.hp -= dmg;
            c.model?.hit();
            emit("boss:hit", new Ev { damage = dmg, weak = false, attacker = attacker, local = attacker.isLocal, crab = true, pos = new Vector3(c.x, c.y + 0.4f, c.z), boss = this });
            if (c.hp <= 0) { attacker.stats.splats++; crabPop(c, true); }
        }
        // a crablet bursts (killed: harmless, into the squad's ink · otherwise: a boss-ink burst that hurts)
        public void crabPop(BossCrab c, bool killed)
        {
            if (c.dead) return;
            c.dead = true;
            _crabBurst(c.id, c.x, c.y, c.z, killed);
        }
        void _crabBurst(int id, float x, float y, float z, bool killed)
        {
            if (crabs.TryGetValue(id, out var c)) { c.dead = true; _crabPopFx(c, killed); }
            var v = new Vector3(x, y + 0.3f, z);
            G.fx?.explosion(v, killed ? G.teamColors[0] : G.teamColors[1], killed ? 1.2f : HZ.crabR);
            emit("boss:crablet", new Ev { phase = "pop", pos = v, killed = killed, boss = this });
            if (!killed && live()) hz.crabBurst(x, y, z, id);
            // painted once
            float g = G.level.groundHeight(x, z, y + 0.8f);
            if (g > -5 && !nav.inPad(x, z, 0.3f)) G.paint?.splat(new Vector3(x, g + 0.1f, z), killed ? 1.3f : 1.7f, killed ? 0 : 1, new SplatOpts { seed = random() });
        }
        void _crabPopFx(BossCrab c, bool killed)
        {
            if (c.model != null && !c.popped) { c.popped = true; c.model.pop(); c.popT = 0; }
        }
        // crablet model per live crablet
        void _crabVisuals(float dt)
        {
            _crabDt += dt;
            if (Character.deferPose) return;
            dt = _crabDt; _crabDt = 0;
            _crabDrop.Clear();
            foreach (var kv in crabs)
            {
                var c = kv.Value;
                if (c.model == null)
                {
                    emit("boss:crablet", new Ev { phase = "spawn", pos = new Vector3(c.x, c.y + 0.3f, c.z), boss = this });
                    try { c.model = BossModel.makeCrablet(G.teamColors[1], G.teamColors[0], G.settings?.quality ?? "high"); }
                    catch (Exception e) { Debug.LogWarning("[boss] crablet " + e.Message); }
                    if (c.dead && c.model != null) { c.popped = true; c.model.pop(); }
                }
                if (c.model != null)
                {
                    var r = c.model.root;
                    r.localPosition = new Vector3(c.x, c.y, c.z); r.localRotation = Quaternion.AngleAxis(c.yaw * Mathf.Rad2Deg, Vector3.up);
                    c.model.update(dt, c.speed, c.dead);
                }
                if (c.dead) { c.popT += dt; if (c.popT > 1.2f) { c.model?.dispose(); _crabDrop.Add(kv.Key); } }
            }
            foreach (int id in _crabDrop) crabs.Remove(id);
        }

        public void dispose()
        {
            foreach (var u in unsubs) u();
            unsubs.Clear();
            foreach (var c in crabs.Values) c.model?.dispose();
            crabs.Clear();
            hz.dispose();
            model.dispose();
            if (G.boss == this) G.boss = null;
        }
    }

    // Port of src/boss/bossMode.js — Boss Battle rules: the whole room is one squad (team 0) against HULLBREAKER. Win: its
    // HP hits 0. Lose: the clock runs out (turf is shown, but secondary). The boss's HP scales with the squad (humans
    // 1.0, bots 0.6) and difficulty. Match owns the lifecycle; this owns the boss, the finish conditions and the results.
    public static class BOSS_MODE
    {
        public const float duration = 240;      // default match length (s)
        public const float intro = 7.2f;        // the intro state: sweep over the arena, the burst + roar, then back to the squad
        public const float finishWin = 5.2f;    // time on the dying boss before the results
        public const float finishLose = 3.2f;
        public const int squad = 8;
        public static float squadUnits(IEnumerable<Actor> actors) { float s = 0; foreach (var a in actors) s += a.isBot && !a.isLocal ? 0.6f : 1; return s; }
    }

    public class BossResult { public string name; public bool win; public float time, hp, maxHp; public int phase; }

    public class BossMode
    {
        public readonly Match match;
        public readonly BossEntity boss;
        public bool won;
        public float killT = -1;

        public BossMode(Match match)
        {
            this.match = match;
            var o = match.opts;
            var squad = new List<Actor>(); foreach (var a in match.actors) if (a.team == 0) squad.Add(a);
            float units = BOSS_MODE.squadUnits(squad);
            float maxHp = Mathf.Round(BOSS.hpPerUnit * units * BOSS.hpDiff(o.difficulty));
            boss = new BossEntity(match, maxHp, o.difficulty ?? "normal") { bossMode = this };
            G.boss = boss;
            emit("boss:spawn", new Ev { boss = boss });
        }

        public void update(float dt)
        {
            boss.update(dt);
            if (boss.dead && match.state == "playing") match.setState("finish");
        }

        public void onDefeat(Actor by)
        {
            won = true;
            killT = match.duration - match.time;
            if (by != null) by.stats.bossKill = 1;
        }

        // the judge: the boss fight's result
        public BossResult result()
        {
            bool win = boss.dead;
            return new BossResult
            {
                name = BOSS.name, win = win, time = Mathf.Round((win && killT >= 0 ? killT : match.duration - match.time) * 10) / 10,
                hp = Mathf.Round(boss.hp), maxHp = boss.maxHp, phase = boss.phase,
            };
        }

        public void dispose() { boss.dispose(); if (G.boss == boss) G.boss = null; }
    }
}
