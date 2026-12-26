// The bots' Boss Battle layer — port of bots.js _bossTick / _bossPerceive / _bossGoal / _bossEvade.
// One squad vs HULLBREAKER (docs/BOSS.md): spread round its flanks at weapon range, shoot what it exposes (eyes; the
// belly while it's stunned — everyone piles in), step out of every telegraph, hop the shockwave rings, duck under the
// sweep in own ink, pop the crablets that come for the squad, and clean boss ink off the routes (rollers most of all).
using System.Collections.Generic;
using Inkwave.Boss;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class BotBrain
    {
        // what to shoot (a hit sphere or a crablet)
        class BossTgt { public BossModel.HitShape shape; public BossCrab crab; public Vector3 pos; public float rad, dist; public bool weak, los; }
        BossTgt bTgt;
        float evadeT, shapeT; float? thSeen; bool hopMiss, _wasEvading, _rushing, _pump;
        readonly BossThreat _th = new BossThreat();
        readonly List<Actor> _mates = new List<Actor>();
        readonly List<BossModel.HitShape> _shapes = new List<BossModel.HitShape>();

        void bossTick(float dt)
        {
            var it = a.intent; var w = a.weapon; var boss = G.boss;
            float inkFrac = a.ink / PLAYER.inkMax;
            it.fire = false; it.sub = false; it.special = false; it.squid = false; it.jump = false;
            target = null;
            if (think <= 0) { think = 0.12f + random() * 0.1f; bossPerceive(boss); }
            react -= dt; evadeT -= dt;
            { var t0 = boss.hz.threat(a.pos.x, a.pos.y, a.pos.z, 1.4f); _th.level = t0.level; _th.ax = t0.ax; _th.az = t0.az; _th.ringIn = t0.ringIn; _th.cover = t0.cover; _th.lane = t0.lane; _th.beam = t0.beam; }
            var th = _th;
            // human-ish: a new telegraph takes a reaction time to register, and now and then a ring hop is simply missed
            if (th.level > 0 || th.ringIn >= 0)
            {
                if (thSeen == null) { thSeen = t + diff.reaction * (0.5f + random() * 0.9f); hopMiss = random() < 0.45f - diff.fireDiscipline * 0.4f; }
                if (t < thSeen.Value) { th.level = 0; th.ringIn = -1; th.beam = false; th.cover = false; }
            }
            else thSeen = null;
            // ---- mode: refill when dry (unless a crablet is right on us), else fight
            if (mode == "refill" && inkFrac >= refillUntil) { mode = "boss"; path = null; goalTimer = 0; }
            if (mode != "refill" && inkFrac < 0.1f && !(bTgt != null && bTgt.crab != null && bTgt.dist < 4 && inkFrac > 0.03f)) { mode = "refill"; refillUntil = 0.8f + random() * 0.15f; path = null; }
            if (mode != "refill") mode = "boss";
            // ---- where to go
            goalTimer -= dt; repath -= dt;
            bool evading = th.level > 0.2f && !(th.beam && a.groundTeam == 1);   // in own ink under a sweep: just dive
            if (evading && (evadeT <= 0 || path == null)) { bossEvade(boss, th); evadeT = 0.45f; }
            else if (!evading && _wasEvading) { path = null; goalTimer = 0; }
            _wasEvading = evading;
            if (!evading)
            {
                if (mode == "refill") { if (repath <= 0 || path == null) pickRefill(); }
                else if (goalTimer <= 0 || path == null || pi >= path.Count || (boss.stunned && !_rushing)) bossGoal(boss);
            }
            Vector3 move = steer(dt);
            bool wantMove = move.sqrMagnitude > 0.01f;
            // ---- aim + fire
            float wantYaw = wantMove ? Mathf.Atan2(move.x, move.z) : a.yaw, wantPitch = -0.1f, aimDist = 6;
            var T = bTgt;
            bool dive = th.beam && a.groundTeam == 1;   // submerged in own ink: the beam passes over
            if (T != null && mode == "boss" && !dive)
            {
                Vector3 tp = T.shape != null ? T.shape.pos : T.pos;
                Vector3 d2 = new Vector3(tp.x - a.pos.x, tp.y - (a.pos.y + 1.1f), tp.z - a.pos.z);
                float dist = Mathf.Sqrt(d2.x * d2.x + d2.z * d2.z);
                T.dist = dist;
                float idealYaw = Mathf.Atan2(d2.x, d2.z), idealPitch = Mathf.Atan2(d2.y, dist);
                aimDist = d2.magnitude;
                float e = diff.aimError * 0.8f;
                float acq = Mathf.Exp(-acqT / Mathf.Max(0.12f, diff.reaction * 0.9f));
                float wander(float x) => Mathf.Sin(x) * 0.6f + Mathf.Sin(x * 2.27f + 1.3f) * 0.4f;
                wantYaw = idealYaw + e * (0.75f * wander(t * 1.7f + ph1) + 2.4f * acq * acqSignY);
                wantPitch = idealPitch + e * 0.6f * (0.75f * wander(t * 2.1f + ph2) + 1.6f * acq * acqSignP);
                float range = rangeOf() + (T.crab != null ? 0 : T.rad * 0.6f);
                bool inRange = dist < range * (w.kind == "charger" ? 1.0f : 1.05f);
                // circle-strafe a little while holding position (a squad that stands still gets slammed)
                if (!wantMove && th.level == 0 && w.kind != "charger")
                {
                    if (strafeT <= 0) { strafeT = 0.8f + random() * 1.4f; strafe = random() < 0.5f ? -1 : 1; strafeAmp = 0.35f + random() * 0.4f; }
                    strafeS += (strafe * strafeAmp - strafeS) * (1 - Mathf.Exp(-4 * dt));
                    float nx = d2.x / Mathf.Max(dist, 0.01f), nz = d2.z / Mathf.Max(dist, 0.01f);
                    move = new Vector3(-nz * strafeS, 0, nx * strafeS);
                    if (dist < 4) { move.x -= nx * 0.6f; move.z -= nz * 0.6f; }   // not right under its claws
                    wantMove = move.sqrMagnitude > 0.01f;
                }
                float off = Mathf.Sqrt(Sq(angleDiff(aimYaw, idealYaw)) + Sq(aimPitch - idealPitch));
                float tol = Mathf.Max(0.05f, Mathf.Atan2(T.rad, Mathf.Max(dist, 0.5f))) * (_firing ? 2.4f : 1.5f);
                _firing = false;
                var wr = a.weaponRunner;
                if (inRange && T.los && off < tol && react <= 0 && inkFrac > 0.02f)
                {
                    if (w.kind == "charger") { it.fire = !(wr.charging && wr.charge >= chargeRelease); if (wr.charging) move *= 0.3f; }
                    else if (w.kind == "spinner") { it.fire = wr.burstT <= 0 && !(wr.charging && wr.charge >= chargeRelease); if (wr.charging) move *= 0.6f; }
                    // hold-to-charge kits: the bow draws to the release point; the Cutlass charges its heavy cut to full and lets go
                    else if (w.kind == "bow") it.fire = !(wr.charging && wr.charge >= Mathf.Max(0.5f, chargeRelease));
                    else if (w.kind == "blade") it.fire = !(wr.charge >= 0.98f);
                    // Brolly: pump the trigger (holding it would unfold the canopy, then launch it)
                    else if (w.kind == "brolly") { it.fire = !_pump; _pump = it.fire; }
                    else if (w.kind == "roller") it.fire = dist < 5.5f || (wr.rolling && dist < 8);
                    else it.fire = true;
                    _firing = it.fire;
                    mode = "fight";   // (the aim spring's combat stiffness while shooting; reset each frame)
                    if (bombCd <= 0 && T.crab == null && a.ink > Config.SUBS["bomb"].inkCost + 10 && dist > 5 && dist < 13 && random() < 0.025f) { it.sub = true; bombCd = 6 + random() * 6; _bombAim = true; }
                }
                else if ((w.kind == "charger" || w.kind == "spinner" || w.kind == "bow") && wr.charging && T.los) it.fire = true;   // hold a charge through a blink
                // specials: slam from under its claws, the storm cloud onto it
                if (a.specialReady() && th.level == 0 && T.crab == null)
                {
                    if (w.special == "slam" && dist < 5.5f) it.special = true;
                    if (w.special == "storm" && dist < 13 && T.los) it.special = true;
                }
            }
            // ---- not shooting it: clean boss ink off the way (and rollers roll it up)
            if (!it.fire && mode != "refill" && !dive && inkFrac > 0.15f)
            {
                float aheadYaw = wantMove ? Mathf.Atan2(move.x, move.z) : a.yaw;
                var st = G.paint.regionStats(a.pos.x + Mathf.Sin(aheadYaw) * 3, a.pos.y, a.pos.z + Mathf.Cos(aheadYaw) * 3, 2.5f, a.team, _stats);
                if (a.groundTeam == 2 || (st.n > 0 && st.enemy > 0.2f))
                {
                    sweep += dt * 2.1f;
                    if (mode != "fight") { wantYaw = aheadYaw + (w.kind == "roller" ? 0 : Mathf.Sin(sweep) * 0.5f); wantPitch = w.kind == "charger" ? -0.12f : w.kind == "blaster" ? -0.28f : -0.42f; }
                    it.fire = w.kind == "roller" ? wantMove : w.kind != "charger" ? true : !a.weaponRunner.charging || a.weaponRunner.charge < 0.6f;
                }
            }
            if (mode == "refill")
            {
                it.squid = a.groundTeam == 1 || pathRemaining() > 2;
                if (a.groundTeam != 1 && pathRemaining() < 1.5f && inkFrac > 0.03f) { it.squid = false; it.fire = true; wantPitch = -1.0f; }
            }
            // ---- dodges: hop the shockwave, dive under the sweep, swim when travelling through own ink
            if (th.ringIn >= 0 && th.ringIn < 0.2f && a.grounded && jumpCd <= 0 && !hopMiss) { it.jump = true; jumpCd = 0.5f; }
            if (dive) { it.squid = true; it.fire = false; }
            else if (!it.fire && !a.weaponRunner.charging && a.groundTeam == 1 && (pathRemaining() > 4 || evading)) it.squid = true;
            if (!wantMove && !it.fire && a.groundTeam != 1) it.squid = false;
            tail(dt, move, wantYaw, wantPitch, aimDist, wantMove, null, false);
            if (mode == "fight") mode = "boss";
        }

        // what to shoot: a crablet that's closing in, else the part of the boss worth hitting that it can see
        void bossPerceive(BossEntity boss)
        {
            Vector3 eye = a.pos + Vector3.up * 1.2f;
            BossTgt T = null;
            foreach (var c in boss.crabs.Values)
            {
                if (c.dead) continue;
                float d = Mathf.Sqrt(Sq(c.x - a.pos.x) + Sq(c.z - a.pos.z));
                if (d > 9 || (T != null && d >= T.dist)) continue;
                if (!G.physics.los(eye, new Vector3(c.x, c.y + 0.35f, c.z))) continue;
                T = new BossTgt { crab = c, pos = new Vector3(c.x, c.y + 0.35f, c.z), rad = 0.5f, dist = d, los = true };
            }
            if (T != null) { if (bTgt != null && bTgt.crab == T.crab) { bTgt.pos = T.pos; bTgt.dist = T.dist; bTgt.los = true; T = bTgt; } }
            else if (boss.visible && !boss.dead)
            {
                // keep a chosen spot for a while; the belly (when open) and the eyes are worth 2.5×
                shapeT -= 0.2f;
                _shapes.Clear(); foreach (var h in boss.model.hitShapes) if (h.active) _shapes.Add(h);
                BossModel.HitShape belly = null; foreach (var h in _shapes) if (h.weak && h.socket == "belly") { belly = h; break; }
                var pick = bTgt != null && bTgt.crab == null && shapeT > 0 && bTgt.shape != null && bTgt.shape.active ? bTgt.shape : null;
                if (belly != null && pick != belly) pick = null;
                if (pick == null)
                {
                    shapeT = 1.2f + random() * 1.5f;
                    bool eyes = a.weapon.kind == "charger" || random() < 0.25f + diff.fireDiscipline * 0.3f;
                    float score(BossModel.HitShape h) => (h == belly ? -100 : h.weak && eyes ? -50 : h.weak ? 10 : 0) + Vector3.Distance(h.pos, eye);
                    _shapes.Sort((h1, h2) => score(h1).CompareTo(score(h2)));
                    foreach (var h in _shapes) if (G.physics.los(eye, h.pos)) { pick = h; break; }
                    if (pick == null) foreach (var h in _shapes) if (!h.weak) { pick = h; break; }
                }
                if (pick != null)
                {
                    bool los = G.physics.los(eye, pick.pos);
                    T = bTgt != null && bTgt.shape == pick ? bTgt : new BossTgt { shape = pick, rad = pick.r * 0.85f, weak = pick.weak, dist = Vector3.Distance(pick.pos, a.pos) };
                    T.los = los;
                }
            }
            var prev = bTgt;
            if (T != null && (prev == null || ((object)prev.shape ?? prev.crab) != ((object)T.shape ?? T.crab)))
            {
                react = diff.reaction * (0.6f + random() * 0.5f);
                acqT = 0; acqSignY = (random() < 0.5f ? -1 : 1) * (0.5f + random() * 0.5f); acqSignP = (random() - 0.5f) * 1.2f;
            }
            bTgt = T;
        }

        // a spot to fight from: weapon range off its flank (not in front of it — slams, sweeps and charges go that way),
        // clear of the other bots, seeing it. When it's stunned everyone rushes the belly.
        void bossGoal(BossEntity boss)
        {
            var w = a.weapon; var nav = G.nav;
            goalTimer = 2.4f + random() * 2;
            bool stunned = boss.stunned || (boss.phase >= 3 && random() < 0.3f);
            _rushing = boss.stunned;
            float fwd = boss.yaw, bx = boss.pos.x, bz = boss.pos.z;
            // rollers keep the squad's routes clean while the boss isn't open
            if (w.kind == "roller" && !boss.stunned)
            {
                Vector3? bestP = null; float bs0 = 0.25f;
                for (int i = 0; i < 12; i++)
                {
                    float ang = random() * Mathf.PI * 2, r = 3 + random() * 12;
                    var v = new Vector3(a.pos.x + Mathf.Cos(ang) * r, a.pos.y, a.pos.z + Mathf.Sin(ang) * r);
                    var st = G.paint.regionStats(v.x, v.y, v.z, 2.2f, a.team, _stats);
                    if (st.n == 0 || boss.hz.threat(v.x, v.y, v.z, 1.5f).level > 0) continue;
                    float sc = st.enemy - r * 0.02f;
                    if (sc > bs0) { bs0 = sc; bestP = v; }
                }
                if (bestP.HasValue && random() < 0.7f) { pathTo(bestP.Value, 0.4f); return; }
            }
            float reach = w.kind == "charger" ? 15 : w.kind == "roller" ? 3.2f : clamp(rangeOf() * 0.7f, 4.5f, 11);
            float R = 3.4f + (boss.stunned ? Mathf.Min(reach, 6) : reach);
            _mates.Clear(); foreach (var o in G.actors) if (o != a && o.bot != null && o.alive && o.bot.goal >= 0) _mates.Add(o);
            int best = -1; float bs = float.NegativeInfinity;
            for (int i = 0; i < 12; i++)
            {
                // bearing: its front when it's open (belly), else a flank or the rear
                float off = stunned ? (random() - 0.5f) * 1.3f : (random() < 0.5f ? 1 : -1) * (0.95f + random() * 1.9f);
                float ang = fwd + off, r = R * (0.85f + random() * 0.3f);
                var v = new Vector3(bx + Mathf.Sin(ang) * r, boss.pos.y + 0.5f, bz + Mathf.Cos(ang) * r);
                int id = nav.nearest(v, 2.5f);
                if (id < 0) continue;
                var n = nav.nodes[id];
                if (Mathf.Sqrt(Sq(n.x - v.x) + Sq(n.z - v.z)) > 2.5f) continue;
                float s = -Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) * 0.08f + random();
                if (boss.hz.threat(n.x, n.y, n.z, 1.5f).level > 0) s -= 6;
                if (G.physics.los(new Vector3(n.x, n.y + 1.3f, n.z), new Vector3(bx, boss.pos.y + 2.5f, bz))) s += 3;
                foreach (var m in _mates) { var g = nav.nodes[m.bot.goal]; if (Mathf.Sqrt(Sq(g.x - n.x) + Sq(g.z - n.z)) < 4) s -= 2.5f; }
                if (s > bs) { bs = s; best = id; }
            }
            if (best < 0) { path = null; return; }
            var nb = nav.nodes[best];
            pathTo(new Vector3(nb.x, nb.y, nb.z), 1.0f);
        }

        // out of a telegraph: the reachable spot nearby with the least danger, biased along the escape direction
        void bossEvade(BossEntity boss, BossThreat th)
        {
            var nav = G.nav;
            float tax = th.ax, taz = th.az;   // (threat() below reuses its result object)
            int best = -1; float bs = float.NegativeInfinity;
            for (int i = 0; i < 12; i++)
            {
                float ang = Mathf.Atan2(tax, taz) + (random() - 0.5f) * 2.4f, r = 3 + random() * 5;
                var v = new Vector3(a.pos.x + Mathf.Sin(ang) * r, a.pos.y, a.pos.z + Mathf.Cos(ang) * r);
                int id = nav.nearest(v, 1.2f);
                if (id < 0) continue;
                var n = nav.nodes[id];
                var tt = boss.hz.threat(n.x, n.y, n.z, 1.6f);
                float s = -tt.level * 8 - Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) * 0.25f + (Mathf.Sin(ang) * tax + Mathf.Cos(ang) * taz) * 1.5f + random() * 0.5f;
                if (s > bs) { bs = s; best = id; }
            }
            if (best < 0) return;
            var nb = nav.nodes[best];
            pathTo(new Vector3(nb.x, nb.y, nb.z), 1.0f);
            goalTimer = 0.8f;
        }
    }
}
