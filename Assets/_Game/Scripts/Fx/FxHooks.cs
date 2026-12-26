// Port of src/fx/fxHooks.js — gameplay → VFX glue. GameMain creates it once next to G.fx and calls update(dt) every
// unpaused frame. Discrete moments come from the event bus (docs/EVENTS.md); continuous effects poll actor / projectile
// state. Every event has a state-polling fallback that switches itself off the first time the real event is seen, so
// the effects work whether or not a given event is emitted (the C# port emits no actor:dive / actor:emerge — those
// always run from polling, as upstream did before character.js emitted them). The recipes live in FxSystem.cs.
//
// Systems: footsteps (own ink / enemy ink / dry dust), landings, jump-off, kid⇄squid pops, dive/emerge splashes, swim
// bubbles, wall-climb drips + ledge pops, enemy-ink sizzle, damage drips, hit splashes, splat ghosts + sea splashes,
// shot mist trails, blaster / charger / roller-flick muzzle extras, charger charge glow + full-charge sparkle + laser dot
// + beam trail/impact, roller spray, bomb trails / bounces / danger zones / beep pulses, Tidal Slam launch / charge /
// fall streaks / shockwaves, Ink Tempest start / puddles / flashes, super-jump charge / launch / trail / landing marker /
// landing splash, spawn-pad pulses, special-ready sparkles + ring, dry-fire wisps, shots plopping into the sea; ambient sea
// spray on the deck edges and drifting gull feathers (+ the GPU dust motes inside FxSystem).
// Ink stays ink: flying droplets that land leave a speck in the paint atlas (fx.onSpeck → paint.speck) and every
// splash / footstep / dive ripples the ink surface itself (fx.onRipple → paint.ripple) instead of drawing decals.
//
// Not ported (their weapons are not in the port: WEAPON_SUCCESSOR maps them away): the splatling spin-up tells, the
// legacy dualies' skid / plant and the slosher's wave-head slap (the bucket's globs have no head: they get the trail only).
using System;
using System.Collections.Generic;
using Inkwave.World;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class FxHooks
    {
        const float TAU = Mathf.PI * 2;
        static readonly Vector3 UP = new Vector3(0, 1, 0), DOWN = new Vector3(0, -1, 0);

        class St
        {
            public bool init, grounded = true, sub, climb, alive, full, slamPending;
            public float born = -9, vy, stepAcc, dripT, sparkT, sizzleT, climbT, bubbleT, sjLand = -9, hitT = -9, dryT = -9, climbEnd = -9, carveT, emergeT = -9, wetT;
            public int foot;
            public string form = "kid", sj, sp;
            public float? swimYaw;
        }
        class BombRec { public Vector3 gp, gn = UP; public float beepT, vy; public int stamp; public bool armed; }
        class CloudRec { public int stamp; public float puddleT, flashT = 0.5f; }
        struct Edge { public float x, z, nx, nz; }

        readonly FxSystem fx;
        readonly HashSet<string> seen = new HashSet<string>();   // events that actually fired → their polling fallbacks switch off
        readonly Dictionary<Actor, St> st = new Dictionary<Actor, St>();
        readonly Dictionary<Bomb, BombRec> bombs = new Dictionary<Bomb, BombRec>();
        readonly Dictionary<Projectiles.Cloud, CloudRec> clouds = new Dictionary<Projectiles.Cloud, CloudRec>();
        readonly Dictionary<Actor, float> flickT = new Dictionary<Actor, float>();
        readonly List<Bomb> _gcB = new List<Bomb>(); readonly List<Projectiles.Cloud> _gcC = new List<Projectiles.Cloud>();
        readonly Hit hit = new Hit(), hit2 = new Hit();
        readonly List<Action> unsub = new List<Action>();
        readonly Dictionary<string, int> count = new Dictionary<string, int>();   // per-system trigger counters (stats())
        readonly List<Edge> edges = new List<Edge>(); object edgeLevel;
        float time, sprayT, featherT;
        int stamp;
        public bool enabled = true;
        // own random stream (gameplay random() is left untouched)
        uint _rs = 0x2545F491u;
        float rand() { _rs ^= _rs << 13; _rs ^= _rs >> 17; _rs ^= _rs << 5; return (_rs >> 8) * (1f / 16777216f); }

        public static FxHooks instance;

        public FxHooks(FxSystem fx)
        {
            this.fx = fx;
            instance = this;
            featherT = 4 + rand() * 6;
            fx.onSpeck = (p, n, col, size) =>
            {
                var P = G.paint; int t = teamOf(col);
                if (P == null || t < 0 || size < 0.014f) return;
                P.speck(p + n * 0.04f, Mathf.Min(0.11f, size * 1.7f), t);
            };
            fx.onRipple = (p, amp, wl, speed, life) => G.paint?.ripple(p, amp, wl, speed, life);
            // main.js: painting droplets (explosions, splats, flicks) leave real splats where they land
            fx.onDropletLand = (point, normal, col, size) =>
            {
                int team = teamOf(col);
                if (team < 0 || G.paint == null) return;
                _splatOpts.seed = rand();
                G.paint.splat(point + normal * 0.05f, clamp(size * 2.4f, 0.12f, 0.45f), team, _splatOpts);
            };
            sub("actor:footstep", e => footstep(e.actor as Actor, e.pos, e.surface, e.speed));
            sub("actor:land", e => land(e.actor as Actor, e.pos, e.speed, e.surface));
            sub("actor:jump", e => jump(e.actor as Actor, e.surface, e.swim));
            sub("actor:form", e => form(e.actor as Actor, e.form, e.surface));
            sub("actor:dive", e => { var a = e.actor as Actor; if (a != null) dive(a, a.pos, e.speed); });
            sub("actor:emerge", e => { var a = e.actor as Actor; if (a != null) emerge(a, a.pos, e.speed); });
            sub("actor:climb", e => climb(e.actor as Actor, e.on));
            sub("actor:enemyInk", e => enemyInk(e.actor as Actor, e.on));
            sub("hit", e => onHit(e.attacker as Actor, e.victim as Actor, e.damage, e.killed));
            sub("splatted", e => splatted(e.victim as Actor, e.cause));
            sub("respawn", e => respawn(e.actor as Actor));
            sub("special:ready", e => specialReady(e.actor as Actor));
            sub("special:use", e => specialUse(e.actor as Actor, e.id));
            sub("special:slam", e => slam(e.actor as Actor, e.pos, e.radius));
            sub("superjump", e => superjump(e.actor as Actor, e.phase));
            sub("superjump:land", e => sjLand(e.actor as Actor, e.pos));
            sub("lowink", e => dryFire(e.actor as Actor));
            sub("weapon:fire", e => weaponFire(e));
            sub("weapon:impact", e => impact(e));
            sub("weapon:dodge", e => dodge(e));
            sub("storm:start", e => stormStart(e.pos, e.team));
            sub("bomb:explode", e => { });   // explosion() is drawn by Weapons.cs; polling handles danger rings + beeps
        }
        static readonly SplatOpts _splatOpts = new SplatOpts();

        void sub(string name, Action<Ev> fn)
        {
            unsub.Add(on(name, e =>
            {
                seen.Add(name);
                if (!enabled || e == null) return;
                try { fn(e); } catch (Exception err) { Debug.LogWarning("[fxHooks] " + name + " " + err); }
            }));
        }
        public void dispose() { foreach (var u in unsub) u(); unsub.Clear(); }

        // a new match / stage: per-actor and per-object state goes (the objects it pointed at are gone)
        public void reset()
        {
            st.Clear(); bombs.Clear(); clouds.Clear(); flickT.Clear();
            edgeLevel = null;
        }

        // ------------------------------------------------------------------ helpers
        void bump(string k) { count.TryGetValue(k, out int n); count[k] = n + 1; }
        static bool near(Vector3 p, float d) => (G.camPos - p).sqrMagnitude < d * d;
        St state(Actor a)
        {
            if (!st.TryGetValue(a, out var s)) { s = new St { alive = a.alive }; st[a] = s; }
            return s;
        }
        static Vector3 heading(Actor a)
        {
            float hs = Mathf.Sqrt(a.vel.x * a.vel.x + a.vel.z * a.vel.z);
            if (hs > 0.2f) return new Vector3(a.vel.x / hs, 0, a.vel.z / hs);
            return new Vector3(Mathf.Sin(a.yaw), 0, Mathf.Cos(a.yaw));
        }
        static Color inkColor(Actor a, int surface) => surface == 2 ? G.teamColors[a.enemyTeam] : a.color;
        static Color teamColor(int team) => team >= 0 && team < 2 ? G.teamColors[team] : Color.white;
        // which team's ink a (LINEAR) droplet colour is
        static int teamOf(Color c)
        {
            for (int t = 0; t < 2; t++)
            {
                var k = G.teamColors[t].linear;
                if (Mathf.Abs(k.r - c.r) + Mathf.Abs(k.g - c.g) + Mathf.Abs(k.b - c.b) < 0.05f) return t;
            }
            return -1;
        }
        bool fresh(Actor a) { var s = state(a); return time - s.born < 0.35f || !s.init; }

        // ------------------------------------------------------------------ discrete moments
        void footstep(Actor a, Vector3 pos, int surface, float speed)
        {
            if (a == null || !a.alive || !near(pos, surface != 0 ? 28 : 18)) return;
            float hs = speed > 0 ? speed : Mathf.Sqrt(a.vel.x * a.vel.x + a.vel.z * a.vel.z);
            fx.footstep(pos, inkColor(a, surface), surface, heading(a), hs);
            bump("footstep");
        }
        void land(Actor a, Vector3 pos, float speed, int surface)
        {
            if (a == null || !a.alive || speed < 3.5f) return;
            var s = state(a);
            if (a.specialActive != null || a.superJumpState != null || time - s.sjLand < 0.3f || !near(pos, 38)) return;
            if (a.form == "squid" && surface == 1) return;          // squid landing in own ink = a dive
            fx.land(pos, inkColor(a, surface), surface, speed);
            bump("land");
        }
        void jump(Actor a, int surface, bool swim)
        {
            if (a == null || swim || a.superJumpState != null || !near(a.pos, 30)) return;   // swim jumps: the emerge splash
            fx.jumpOff(a.visualPos(), inkColor(a, surface), surface, false);
            bump("jump");
        }
        void form(Actor a, string f, int surface)
        {
            if (a == null || !a.alive || fresh(a) || a.superJumpState != null || a.specialActive != null) return;
            if (surface == 1) return;                                 // in own ink the dive / emerge splash covers it
            if (!near(a.pos, 26)) return;
            fx.formPop(a.visualPos(), a.color, f == "squid", false);
            bump("form");
        }
        void dive(Actor a, Vector3 pos, float speed)
        {
            if (a == null || !a.alive || fresh(a) || !near(pos, 30)) return;
            if (a.climbing) { climb(a, true); return; }
            fx.dive(pos, a.color, speed);
            bump("dive");
        }
        void emerge(Actor a, Vector3 pos, float speed)
        {
            if (a == null || !a.alive || fresh(a) || a.superJumpState != null || !near(pos, 30)) return;
            var s = state(a);
            if (s.climb || time - s.climbEnd < 0.25f) { fx.climbPop(pos, heading(a), a.color); bump("climbPop"); return; }
            fx.emerge(pos, a.color, speed);
            s.emergeT = time;   // the kid comes up wet: a few drips run off for half a second
            bump("emerge");
        }
        void climb(Actor a, bool onWall)
        {
            if (a == null) return;
            var s = state(a);
            if (!onWall && s.climb) s.climbEnd = time;
            s.climb = onWall;
            if (!onWall || !a.alive || !near(a.pos, 26)) return;
            var n = a.anim.wallNormal;
            if (n.sqrMagnitude < 0.5f) return;
            var v = new Vector3(a.pos.x, a.pos.y + 0.35f, a.pos.z);
            for (int i = 0; i < 3; i++) fx.climbDrip(v, n, a.color);
            fx.ring(v + n * 0.03f, n, a.color, new FxOpts { radius = 0.55f, life = 0.3f, style = 0, alpha = 0.9f });
            bump("climbStart");
        }
        void enemyInk(Actor a, bool onInk)
        {
            if (a == null) return;
            if (!onInk || !a.alive || fresh(a) || !near(a.pos, 22)) return;
            fx.footstep(a.pos, G.teamColors[a.enemyTeam], 2, heading(a), 4);
            bump("enemyInk");
        }
        void onHit(Actor attacker, Actor victim, float damage, bool killed)
        {
            if (attacker == null || victim == null || killed || damage <= 0 || !victim.alive) return;
            var s = state(victim);
            if (time - s.hitT < 0.05f || !near(victim.pos, 40)) return;
            s.hitT = time;
            var v = new Vector3(victim.pos.x, victim.pos.y + (victim.form == "squid" ? 0.3f : 0.95f), victim.pos.z);
            var dir = victim.pos - attacker.pos; dir.y = 0;
            if (dir.sqrMagnitude < 1e-4f) dir = new Vector3(0, 0, 1);
            fx.hitSplash(v, dir.normalized, attacker.color, damage, false);
            bump("hit");
        }
        void splatted(Actor victim, string cause)
        {
            if (victim == null) return;
            if (cause == "water") { fx.waterSplash(victim.pos, 1.1f); bump("seaSplat"); }
            fx.ghost(new Vector3(victim.pos.x, Mathf.Max(victim.pos.y, PLAYER.waterY + 0.2f), victim.pos.z), victim.color);
            bump("ghost");
        }
        void respawn(Actor a)
        {
            if (a == null) return;
            var s = state(a);
            s.born = time; s.init = true; s.full = false; s.sj = null; s.sp = null;
            StageDecor.instance?.pulse(a.team, 1);
            bump("respawn");
        }
        // the special gauge just filled: a burst of sparkles round the kid and a thin ring snapping out at their feet
        void specialReady(Actor a)
        {
            if (a == null || !a.alive || !near(a.pos, 40)) return;
            var v = a.visualPos();
            for (int i = 0; i < 10; i++) fx.specialSparkle(v, a.color, a.form == "squid" ? 0.6f : 1.6f);
            fx.ring(new Vector3(v.x, v.y + 0.03f, v.z), UP, a.color, new FxOpts { radius = 1.3f, life = 0.45f, style = 7, alpha = 0.8f });
            bump("specialReady");
        }
        void specialUse(Actor a, string id)
        {
            if (a == null) return;
            var s = state(a);
            s.sp = id;
            if (id == "slam") { fx.slamLaunch(a.pos, a.color); bump("slamLaunch"); }
        }
        void slam(Actor a, Vector3 pos, float radius)
        {
            if (a == null) return;
            var s = state(a);
            s.sp = null; s.slamPending = false;
            fx.slamWave(pos, a.color, radius > 0 ? radius : Config.SPECIALS["slam"].radius);
            bump("slamWave");
        }
        void superjump(Actor a, string phase)
        {
            if (a == null) return;
            var s = state(a);
            s.sj = phase;
            if (phase == "flight") { fx.superJumpLaunch(a.pos, a.color); bump("sjLaunch"); }
        }
        void sjLand(Actor a, Vector3 pos)
        {
            if (a == null) return;
            var s = state(a);
            s.sj = null; s.sjLand = time;
            fx.superJumpLand(pos, a.color);
            var pads = G.level?.spawnPads;
            if (pads != null && a.team < pads.Length)
            {
                var pad = pads[a.team];
                float dx = pos.x - pad.x, dz = pos.z - pad.z;
                if (dx * dx + dz * dz < 3.5f * 3.5f) StageDecor.instance?.pulse(a.team, 0.8f);
            }
            bump("sjLand");
        }
        void dryFire(Actor a)
        {
            if (a == null || !a.alive || a.form == "squid") return;
            var s = state(a);
            if (time - s.dryT < 0.4f) return;
            s.dryT = time;
            var m = a.character.getMuzzle();
            if (!float.IsFinite(m.x)) return;
            fx.dryFire(m, a.aimDir);
            bump("dryFire");
        }
        void weaponFire(Ev e)
        {
            var a = e.actor as Actor;
            if (a == null || e.muzzle == default) return;
            string kind = a.weapon?.kind;
            var dir = e.dir.sqrMagnitude > 0 ? e.dir : a.aimDir;
            if (kind == "blaster") fx.muzzle(e.muzzle, dir, a.color, "blaster");
            else if (kind == "charger") fx.muzzle(e.muzzle, dir, a.color, "charger");
            else if (kind == "roller" || kind == "bucket" || kind == "brush") flick(a);
            bump("fire:" + (kind ?? "other"));
        }
        void impact(Ev e)
        {
            if (!near(e.pos, 32)) return;
            // shots / flick drops: Weapons.cs already bursts the splash (fx.burst) and the paint system ripples the ink —
            // nothing is stacked on top here (no decal blots)
            if (e.kind == "charger") fx.beamImpact(e.pos, e.normal.sqrMagnitude > 0 ? e.normal : UP, teamColor(e.team), 1);
            bump("impact:" + (e.kind ?? "other"));
        }
        void stormStart(Vector3 pos, int team)
        {
            fx.stormStart(pos, teamColor(team), Config.SPECIALS["storm"].radius);
            bump("stormStart");
        }
        void flick(Actor a)
        {
            flickT.TryGetValue(a, out float last); if (!flickT.ContainsKey(a)) last = -9;
            if (time - last < 0.25f) return;
            flickT[a] = time;
            if (!near(a.pos, 34)) return;
            var v = new Vector3(a.pos.x, a.pos.y + 1.05f, a.pos.z);
            var dir = new Vector3(Mathf.Sin(a.yaw), 0, Mathf.Cos(a.yaw));
            float spread = a.weapon != null && a.weapon.flickSpreadDeg > 0 ? a.weapon.flickSpreadDeg : 50;
            fx.flickCurtain(v, dir, a.color, spread);
            bump("flick");
        }
        // twins' dodge roll: push-off splash
        void dodge(Ev e)
        {
            var a = e.actor as Actor;
            if (a == null || !a.alive || e.dir.sqrMagnitude == 0) return;
            var d = new Vector3(e.dir.x, 0, e.dir.z);
            if (d.sqrMagnitude < 1e-4f) d = new Vector3(Mathf.Sin(a.yaw), 0, Mathf.Cos(a.yaw));
            if (!near(e.pos, 34)) return;
            fx.dodgeSplash(e.pos, d.normalized, a.color);
            bump("dodge");
        }

        // ------------------------------------------------------------------ per frame
        public void update(float dt)
        {
            if (!enabled || !(dt > 0)) return;
            if (G.match != null && G.match.paused) return;
            time += dt; stamp++;
            var acts = G.actors;
            for (int i = 0; i < acts.Count; i++) actor(acts[i], dt);
            var P = G.projectiles;
            if (P != null)
            {
                projectiles(P, dt);
                bombsUpdate(P, dt);
                cloudsUpdate(P, dt);
                beams(P);
            }
            ambient(dt);
        }

        void actor(Actor a, float dt)
        {
            var s = state(a);
            var an = a.anim;
            if (!a.alive) { s.alive = false; s.stepAcc = 0; s.full = false; return; }
            if (!s.alive) { s.alive = true; s.born = time; }
            var pos = a.visualPos();
            bool isNear = near(pos, 36);
            float hs = Mathf.Sqrt(a.vel.x * a.vel.x + a.vel.z * a.vel.z);
            string f = an.form ?? "kid";
            if (!s.init) { s.init = true; s.grounded = a.grounded; s.vy = a.vel.y; s.form = f; s.sub = f == "swim" || f == "climb"; s.born = time; return; }

            // ---- polling fallbacks for events that may not be emitted (each disables itself once the event is seen)
            if (!seen.Contains("actor:land") && a.grounded && !s.grounded && s.vy < -3.5f) land(a, a.pos, -s.vy, a.groundTeam);
            if (!seen.Contains("actor:jump") && !a.grounded && s.grounded && a.vel.y > 4 && a.superJumpState == null) jump(a, a.groundTeam, s.form == "swim");
            bool subNow = f == "swim" || f == "climb";
            if (!seen.Contains("actor:dive") && subNow && !s.sub) dive(a, a.pos, hs);
            if (!seen.Contains("actor:emerge") && !subNow && s.sub) emerge(a, a.pos, hs);
            if (!seen.Contains("actor:climb") && (f == "climb") != s.climb) climb(a, f == "climb");
            string kidForm = f == "kid" ? "kid" : "squid", prevKid = s.form == "kid" ? "kid" : "squid";
            if (!seen.Contains("actor:form") && kidForm != prevKid) form(a, kidForm, a.groundTeam);
            // footsteps from stride distance until the character emits real foot plants
            if (!seen.Contains("actor:footstep") && f == "kid" && a.grounded && hs > 1.2f && a.superJumpState == null && a.specialActive == null && isNear)
            {
                s.stepAcc += hs * dt;
                float stride = 0.45f + 0.12f * hs;
                if (s.stepAcc >= stride) { s.stepAcc -= stride; s.foot ^= 1; footstep(a, pos, a.groundTeam, hs); }
            }
            else if (hs <= 1.2f) s.stepAcc = 0.3f;

            // ---- continuous effects
            if (isNear)
            {
                var col = a.color;
                // wall climb drips
                if (f == "climb" && an.wallNormal.sqrMagnitude > 0)
                {
                    s.climbT += dt;
                    if (s.climbT > 0.07f) { s.climbT = 0; fx.climbDrip(new Vector3(pos.x, pos.y + 0.3f, pos.z), an.wallNormal, col); }
                }
                // carving a hard turn in the ink: throw a fan off the outside of the turn
                if (f == "swim" && hs > 4.5f)
                {
                    float yaw = Mathf.Atan2(a.vel.x, a.vel.z);
                    if (s.swimYaw.HasValue)
                    {
                        float dy = yaw - s.swimYaw.Value; dy -= Mathf.Round(dy / TAU) * TAU;
                        float rate = dy / dt;
                        s.carveT += dt * clamp((Mathf.Abs(rate) - 3.2f) / 5, 0, 1) * 22;
                        if (s.carveT >= 1)
                        {
                            s.carveT = 0;
                            var d = new Vector3(a.vel.x / hs, 0, a.vel.z / hs);
                            float sg = rate > 0 ? -1 : 1;   // positive yaw rate turns toward the right vector: spray flies left
                            fx.swimCarve(pos, d, new Vector3(d.z * sg, 0, -d.x * sg), col, clamp(hs / 11.8f, 0, 1));
                        }
                    }
                    s.swimYaw = yaw;
                }
                else { s.swimYaw = null; s.carveT = 0; }
                // just emerged: drips run off the body
                if (f == "kid" && time - s.emergeT < 0.5f)
                {
                    s.wetT += dt * 26 * (1 - (time - s.emergeT) / 0.5f);
                    while (s.wetT >= 1)
                    {
                        s.wetT -= 1;
                        float ang = rand() * TAU, r = 0.14f + rand() * 0.08f;
                        fx.hurtDrip(new Vector3(pos.x + Mathf.Cos(ang) * r, pos.y + 0.35f + rand() * 0.8f, pos.z + Mathf.Sin(ang) * r), col, 0.03f);
                    }
                }
                else s.wetT = 0;
                // idle swimming: bubbles
                if (f == "swim" && hs < 2)
                {
                    s.bubbleT += dt;
                    if (s.bubbleT > 0.35f) { s.bubbleT = 0; fx.bubbles(pos, col, 1); }
                }
                // enemy ink under a kid: sticky sizzle
                if (a.onEnemy && near(pos, 22))
                {
                    s.sizzleT += dt;
                    if (s.sizzleT > 0.11f) { s.sizzleT = 0; fx.enemyInkSizzle(pos, G.teamColors[a.enemyTeam]); }
                }
                // damage: enemy-ink drips off the body
                float hurt = 1 - a.hp / PLAYER.hp;
                if (hurt > 0.08f && a.superJumpState == null)
                {
                    s.dripT += dt * hurt * 7;
                    while (s.dripT >= 1)
                    {
                        s.dripT -= 1;
                        bool sq = f != "kid";
                        float ang = rand() * TAU, r = sq ? 0.12f : 0.16f + rand() * 0.06f;
                        fx.hurtDrip(new Vector3(pos.x + Mathf.Cos(ang) * r, pos.y + (sq ? 0.15f + rand() * 0.2f : 0.55f + rand() * 0.75f), pos.z + Mathf.Sin(ang) * r), G.teamColors[a.enemyTeam], 0.026f + hurt * 0.02f);
                    }
                }
                else s.dripT = 0;
                // special gauge full: sparkles swirl around the character
                if (a.specialReady() && a.superJumpState == null)
                {
                    s.sparkT += dt * (a.isLocal ? 12 : 9);
                    while (s.sparkT >= 1) { s.sparkT -= 1; fx.specialSparkle(pos, col, f == "kid" ? 1.55f : 0.55f); }
                }
                // weapons: charger glow / roller spray
                var wr = a.weaponRunner;
                if (wr != null)
                {
                    string wk = a.weapon?.kind ?? "charger";
                    // charger + spinner (the splatling is not ported)
                    if (wr.charging && f == "kid" && (wk == "charger" || wk == "spinner"))
                    {
                        var m = a.character.getMuzzle();
                        if (float.IsFinite(m.x))
                        {
                            fx.chargeGlow(m, col, wr.charge);
                            if (wr.charge >= 0.999f && !s.full) { s.full = true; fx.chargeFull(m, col); bump("chargeFull"); }
                        }
                    }
                    else s.full = false;
                    if (wr.rolling && a.grounded && hs > 0.8f)
                    {
                        var w = a.weapon ?? Config.WEAPONS["roller"];
                        var d = new Vector3(Mathf.Sin(a.yaw), 0, Mathf.Cos(a.yaw));
                        fx.rollerSpray(new Vector3(pos.x + d.x * 0.85f, pos.y, pos.z + d.z * 0.85f), d, w.rollWidth > 0 ? w.rollWidth : 1.1f, col, clamp(hs / (w.rollSpeed > 0 ? w.rollSpeed : 5), 0, 1));
                    }
                }
            }
            // ---- specials (drawn at any distance: they are big readable moments)
            var sa = a.specialActive;
            if (sa != null && sa.id == "slam")
            {
                var sp = Config.SPECIALS["slam"];
                if (sa.phase == "hang") fx.slamCharge(new Vector3(pos.x, pos.y + 0.8f, pos.z), a.color, clamp(sa.t / (sp.hang > 0 ? sp.hang : 0.25f), 0, 1));
                else if (sa.phase == "fall") fx.slamFall(pos, a.color);
                else if (sa.phase == "rise") fx.superJumpTrail(new Vector3(pos.x, pos.y + 0.5f, pos.z), a.vel, a.color);
                if (!seen.Contains("special:slam")) s.slamPending = true;
            }
            else if (s.slamPending)
            {
                s.slamPending = false;
                slam(a, a.pos, Config.SPECIALS["slam"].radius);
            }
            // ---- super jump
            var sj = a.superJumpState;
            if (sj != null)
            {
                if (sj.phase == "charge")
                {
                    fx.superJumpCharge(pos, a.color, clamp(sj.t / 0.75f, 0, 1));
                    Vector3? tp = sj.target is Actor ta ? ta.jumpAnchor() : sj.target is Vector3 tv ? tv : (Vector3?)null;
                    if (tp.HasValue && !sj.home) fx.jumpMarker(tp.Value, a.color, sj.t);   // (home jumps: the return beacon marks it)
                }
                else if (sj.phase == "flight")
                {
                    fx.superJumpTrail(pos, a.vel, a.color);
                    if (!sj.home) fx.jumpMarker(sj.to, a.color, sj.t);
                }
                if (!seen.Contains("superjump") && s.sj != sj.phase) { if (sj.phase == "flight") superjump(a, "flight"); else s.sj = sj.phase; }
            }
            else if (s.sj == "flight" && !seen.Contains("superjump:land")) sjLand(a, a.pos);
            s.grounded = a.grounded; s.vy = a.vel.y; s.form = f; s.sub = subNow;
        }

        // shots: mist trails, plops into the sea (muzzle extras come from weapon:fire)
        void projectiles(Projectiles P, float dt)
        {
            var list = P.list;
            float wy = PLAYER.waterY;
            int budget = 48;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p.owner == null) continue;
                if (p._fxAge < 0 || p.age < p._fxAge) { p._fxD = 0; p._fxY = p.pos.y; }   // new (or recycled) projectile
                p._fxAge = p.age;
                float sp = p.vel.magnitude;
                p._fxD += sp * dt;
                bool slosh = p.type == "slosh";
                float step = p.type == "blast" ? 0.55f : p.type == "drop" ? 1.1f : slosh ? 1.0f : 0.8f;
                if (p._fxD >= step)
                {
                    p._fxD = 0;
                    if (budget > 0 && p.age > 0.03f && p.age > p.delay && near(p.pos, 30))
                    {
                        budget--;
                        if (slosh) fx.sloshTrail(p.pos, p.vel, p.owner.color, false);
                        else fx.shotTrail(p.pos, p.vel, p.owner.color, p.type == "blast");
                    }
                }
                if (p._fxY >= wy + 0.05f && p.pos.y < wy + 0.05f && G.level != null && float.IsNegativeInfinity(G.level.groundHeight(p.pos.x, p.pos.z, p.pos.y + 3)))
                {
                    if (near(p.pos, 45)) { fx.waterPlop(p.pos, p.type == "blast" ? 0.6f : 0.3f); bump("plop"); }
                }
                p._fxY = p.pos.y;
            }
        }

        // bombs: flight drips, bounce splashes, danger zone under an armed bomb, a pulse on every beep
        void bombsUpdate(Projectiles P, float dt)
        {
            var list = P.bombs;
            int stp = stamp;
            var bd = Config.SUBS["bomb"];
            float R = bd.radius, fuse0 = bd.fuse;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                var col = teamColor(b.team);
                if (!bombs.TryGetValue(b, out var r)) { r = new BombRec { beepT = b.beepT, vy = b.vel.y, stamp = stp }; bombs[b] = r; }
                r.stamp = stp;
                bool isNear = near(b.pos, 40);
                if (b.fuse < 0)
                {
                    if (isNear) fx.bombTrail(b.pos, b.vel, col);
                    if (r.vy < -1.5f && b.vel.y > 0.3f && isNear) { fx.bounceSplash(new Vector3(b.pos.x, b.pos.y - 0.2f, b.pos.z), UP, col); bump("bombBounce"); }
                }
                else if (b.kind == "bomb")
                {
                    if (!r.armed)
                    {
                        r.armed = true;
                        var o = new Vector3(b.pos.x, b.pos.y + 0.3f, b.pos.z);
                        var h = G.physics?.raycast(o, DOWN, 2.5f, hit, true);
                        if (h != null && h.hit) { r.gp = h.point; r.gn = h.normal; } else { r.gp = new Vector3(b.pos.x, b.pos.y - 0.2f, b.pos.z); r.gn = UP; }
                        fx.bounceSplash(r.gp, r.gn, col);
                        bump("bombArm");
                    }
                    float k = clamp(1 - b.fuse / fuse0, 0, 1);
                    fx.dangerRing(r.gp + r.gn * 0.02f, r.gn, col, R, k);
                    // the beep clock counts down to the next beep and is reset upward on each beep
                    if (b.beepT > r.beepT + 1e-4f) { fx.beepPulse(b.pos, r.gp, r.gn, col, R, k); bump("bombBeep"); }
                }
                r.beepT = b.beepT; r.vy = b.vel.y;
            }
            if (bombs.Count > 0)
            {
                _gcB.Clear();
                foreach (var kv in bombs) if (kv.Value.stamp != stamp) _gcB.Add(kv.Key);
                foreach (var b in _gcB) bombs.Remove(b);
            }
        }

        // Ink Tempest clouds: start puff, puddle ripples + splash crowns under the rain, flickers inside
        void cloudsUpdate(Projectiles P, float dt)
        {
            var list = P.cloudList;
            float R = Config.SPECIALS["storm"].radius;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c.group == null) continue;
                var pos = c.group.localPosition;
                var col = teamColor(c.team);
                if (!clouds.TryGetValue(c, out var r))
                {
                    r = new CloudRec { stamp = stamp };
                    clouds[c] = r;
                    if (!seen.Contains("storm:start")) stormStart(pos, c.team);
                }
                r.stamp = stamp;
                if (!near(pos, 45)) continue;
                float fade = c.dur > 0 ? clamp((c.dur - c.t) / 0.6f, 0, 1) : 1;
                if (c.t > 0.35f && fade > 0.3f) fx.rainSheet(pos, R * clamp(c.group.localScale.x, 0.3f, 1), col, dt);
                r.puddleT += dt * 16 * fade;
                while (r.puddleT >= 1)
                {
                    r.puddleT -= 1;
                    float a = rand() * TAU, rr = Mathf.Sqrt(rand()) * R * 0.95f;
                    var h = G.physics?.raycast(new Vector3(pos.x + Mathf.Cos(a) * rr, pos.y - 0.6f, pos.z + Mathf.Sin(a) * rr), DOWN, 14, hit, true);
                    if (h != null && h.hit) fx.stormPuddle(h.point, h.normal, col);
                }
                r.flashT -= dt;
                if (r.flashT <= 0) { r.flashT = 0.5f + rand() * 1.2f; fx.stormFlash(pos, col, R); }
            }
            if (clouds.Count > 0)
            {
                _gcC.Clear();
                foreach (var kv in clouds) if (kv.Value.stamp != stamp) _gcC.Add(kv.Key);
                foreach (var c in _gcC) clouds.Remove(c);
            }
        }

        // charger: laser-sight dot on surfaces while charging, beam trail when a shot is fired (the impact comes from
        // weapon:impact kind 'charger')
        void beams(Projectiles P)
        {
            foreach (var kv in P.sightRays)
            {
                var sr = kv.Value; var a = kv.Key;
                if (sr.frame != Time.frameCount || !a.alive) continue;
                var tip = sr.m + sr.dir * Mathf.Max(0, sr.len - 0.25f);
                if (!near(tip, 50)) continue;
                var h = G.physics?.raycast(tip, sr.dir, 0.6f, hit2, true);
                if (h != null && h.hit) fx.laserDot(h.point, h.normal, a.color, sr.charge);
            }
            var list = P.beamList;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b.fxSeen) continue;
                b.fxSeen = true;
                var from = b.m; var to = b.m + b.dir * b.len;
                if (!near(from, 60) && !near(to, 40)) continue;
                fx.beamTrail(from, to, b.col, b.charge);
                bump("beam");
            }
        }

        // ------------------------------------------------------------------ ambient life
        void ambient(float dt)
        {
            if (G.level == null) return;
            if (!ReferenceEquals(G.level, edgeLevel)) buildEdges();
            var camPos = G.camPos;
            var cam = fx.cam != null ? fx.cam : Camera.main;
            if (cam == null) return;
            var fwd = ThreeSpace.toThree(cam.transform.forward);
            // sea spray bursting against the deck edges: waves slap the edge somewhere in view every ~0.3–0.8 s on the open
            // sea; scaled by the sea state (sheltered marina water ≈ 0.15 → no spray at all)
            float sea = clamp(StageEnvironment.marina ? 0.15f : 1, 0, 2);
            sprayT -= dt;
            if (sea < 0.3f) sprayT = Mathf.Max(sprayT, 0.3f);
            else if (sprayT <= 0 && edges.Count > 0)
            {
                sprayT = (0.3f + rand() * 0.5f) / sea;
                int best = -1; float bestS = -1;
                for (int tries = 0; tries < 14; tries++)
                {
                    int ei = Mathf.Min(edges.Count - 1, (int)(rand() * edges.Count));
                    var e = edges[ei];
                    float dx = e.x - camPos.x, dz = e.z - camPos.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (d > 48 || d < 2) continue;
                    float facing = (dx * fwd.x + dz * fwd.z) / d;
                    if (facing < 0.35f) continue;
                    float score = facing * (1 - d / 60) + rand() * 0.3f;
                    if (score > bestS) { bestS = score; best = ei; }
                }
                if (best >= 0)
                {
                    var e = edges[best];
                    fx.seaSpray(new Vector3(e.x, PLAYER.waterY + 0.05f, e.z), new Vector3(e.nx, 0, e.nz), (rand() < 0.18f ? 1.3f + rand() * 0.3f : 0.55f + rand() * 0.55f) * Mathf.Min(1, sea));
                    bump("seaSpray");
                }
            }
            // a gull feather now and then, drifting down through the view
            featherT -= dt;
            if (featherT <= 0)
            {
                featherT = 7 + rand() * 9;
                fx.feather(new Vector3(camPos.x + fwd.x * (6 + rand() * 8) + (rand() - 0.5f) * 8, camPos.y + 5 + rand() * 4, camPos.z + fwd.z * (6 + rand() * 8) + (rand() - 0.5f) * 8));
                bump("feather");
            }
        }

        // deck-edge candidates for sea spray. The web reads the environment's real deck outline (env.deckEdges); the
        // port has no exported outline, so it takes the fallback upstream uses without one: the arena bounds' edges.
        void buildEdges()
        {
            edgeLevel = G.level;
            edges.Clear();
            var r = G.level.bounds;
            if (r == null) return;
            float[][] sides =
            {
                new[] { r.minX, r.minZ, r.maxX, r.minZ, 0f, -1f }, new[] { r.maxX, r.minZ, r.maxX, r.maxZ, 1f, 0f },
                new[] { r.maxX, r.maxZ, r.minX, r.maxZ, 0f, 1f }, new[] { r.minX, r.maxZ, r.minX, r.minZ, -1f, 0f },
            };
            foreach (var s in sides)
            {
                float x0 = s[0], z0 = s[1], x1 = s[2], z1 = s[3], nx = s[4], nz = s[5];
                float len = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                int n = Mathf.Max(1, Mathf.FloorToInt(len / 1.6f));
                for (int i = 0; i < n; i++)
                {
                    float t = (i + 0.5f) / n;
                    edges.Add(new Edge { x = x0 + (x1 - x0) * t + nx * 0.05f, z = z0 + (z1 - z0) * t + nz * 0.05f, nx = nx, nz = nz });
                }
            }
        }

        public string stats()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in count) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            return sb.ToString();
        }
    }
}
