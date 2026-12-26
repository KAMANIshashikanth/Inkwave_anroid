// The bots' Zone Control layer (bots.js ZonePlan + _zone* — condensed). One plan per ZoneControl, shared by every bot:
// each zone's nav nodes (the spots you stand on to ink it), built once. Roles per team, re-dealt ~1×/s:
//   paint — ink the live zone's neediest spots (everyone while the objective isn't ours; rollers / brushes / buckets
//           always), going for the zone we hold least on a two-zone centre
//   guard — while we hold it: stand on its enemy-facing edge and touch up any enemy ink
//   push  — while we hold it: one bot presses on past the zone (a Turf War paint goal toward the enemy)
// After respawning, or when the objective rotates a long way off, a bot super jumps to the teammate closest to the zone.
// Not ported from bots.js: the "watch" perches with sightlines, the staged regroup-and-push wave while locked out, the
// special chaining and the zone-aimed bombs (they paint / fight as in Turf War instead).
using System.Collections.Generic;
using UnityEngine;
using static Inkwave.Ctx;

namespace Inkwave
{
    public partial class BotBrain
    {
        class ZonePlan
        {
            public ZoneControl Z;
            public List<int>[] nodes;                 // per zone: nav node ids on it (or within 1 m of it)
            public readonly Dictionary<Actor, (string role, int zone)> roles = new Dictionary<Actor, (string, int)>();
            public float dealT;
        }
        static ZonePlan _zplan;

        static ZonePlan zonePlan()
        {
            var Z = G.match?.zones;
            if (Z == null) return null;
            if (_zplan != null && _zplan.Z == Z) return _zplan;
            var P = new ZonePlan { Z = Z, nodes = new List<int>[Z.zones.Count] };
            var nav = G.nav;
            for (int i = 0; i < Z.zones.Count; i++)
            {
                var l = new List<int>();
                var def = Z.zones[i].def;
                foreach (int id in nav.validIds)
                {
                    var n = nav.nodes[id];
                    if (ZoneControl.inZone(def, n.pos) || near(def, n.pos, 1)) l.Add(id);
                }
                P.nodes[i] = l;
            }
            _zplan = P;
            return P;
        }
        static bool near(World.ZoneDef def, Vector3 p, float r)
        {
            for (int k = 0; k < 4; k++) { float a = k * Mathf.PI / 2; if (ZoneControl.inZone(def, p + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r))) return true; }
            return false;
        }

        // re-deal the roles of both teams (~1×/s, or at once on a rotation / a change of hands)
        static void dealRoles(ZonePlan P)
        {
            P.roles.Clear();
            var Z = P.Z;
            for (int t = 0; t < 2; t++)
            {
                var bots = new List<Actor>();
                foreach (var a in G.actors) if (a.team == t && a.bot != null) bots.Add(a);
                if (bots.Count == 0) continue;
                var act = Z.active.zones;
                bool holdAll = Z.owner == t;
                // the zone to go for: the one we hold least (two-zone centre)
                var weak = act[0];
                foreach (var z in act) if (z.owner != t && (weak.owner == t || z.share[t] < weak.share[t])) weak = z;
                Actor pusher = null;
                if (holdAll && bots.Count >= 3)
                {
                    float bd = float.PositiveInfinity; var ep = G.level.spawnPads[1 - t];
                    foreach (var a in bots) { if (!a.alive) continue; float d = (a.pos - ep).sqrMagnitude; if (d < bd) { bd = d; pusher = a; } }
                }
                for (int i = 0; i < bots.Count; i++)
                {
                    var a = bots[i];
                    string kind = a.weapon.kind;
                    bool painter = kind == "roller" || kind == "brush" || kind == "bucket";
                    string role = a == pusher ? "push" : holdAll && !painter ? "guard" : "paint";
                    // two-zone centre while we hold one: one bot keeps it, the rest go for the other
                    int zone = act.Length > 1 && !holdAll && i == 0 && act[0].owner == t ? act[0].id : act.Length > 1 && !holdAll && i == 0 && act[1].owner == t ? act[1].id : weak.id;
                    P.roles[a] = (role, zone);
                }
            }
        }

        string zRole; int zZone = -1; ZoneObjective _zAct; float zJumpAt;

        // per frame (zones matches only): a rotation or a changed role / zone re-targets at once
        void zoneSync()
        {
            var P = zonePlan();
            if (P == null) return;
            P.dealT -= Time.deltaTime / Mathf.Max(1, G.actors.Count);
            bool rotated = P.Z.active != _zAct && _zAct != null;
            if (P.dealT <= 0 || rotated || P.roles.Count == 0) { P.dealT = 1; dealRoles(P); }
            var r = P.roles.TryGetValue(a, out var rr) ? rr : ("paint", P.Z.active.zones[0].id);
            if (P.Z.active != _zAct || r.Item1 != zRole || r.Item2 != zZone)
            {
                _zAct = P.Z.active; zRole = r.Item1; zZone = r.Item2;
                goalTimer = 0;
                if (rotated && mode == "paint") path = null;
                if (rotated) zJumpAt = t + 0.4f + random() * 2;   // the objective moved a long way off: maybe jump there
            }
            if (zJumpAt > 0 && t >= zJumpAt)
            {
                zJumpAt = 0;
                if (mode == "paint" && target == null && a.alive && a.specialActive == null) zoneJump(34, 0.5f);
            }
        }

        // super jump to the teammate (or beacon) closest to our zone when it's a long way off; true when a jump started
        bool zoneJump(float minD = 24, float chance = 0.8f)
        {
            var P = zonePlan();
            if (P == null || zZone < 0 || zRole == "push") return false;
            var c = P.Z.zones[zZone].center;
            float dSelf = Mathf.Sqrt(Sq(a.pos.x - c.x) + Sq(a.pos.z - c.z));
            if (dSelf < minD || random() > chance) return false;
            Actor best = null; SubItem bestB = null; float bd = Mathf.Min(dSelf - 12, P.Z.zones[zZone].reach + 14);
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
            return ok;
        }
        static float Sq(float x) => x * x;

        // the paint goal in a zones match: the live zone's neediest reachable spot (paint), its enemy-facing edge (guard);
        // false = use the Turf War goal (push, or nothing to do on it)
        bool zonePaintGoal()
        {
            var P = zonePlan();
            if (P == null || zZone < 0 || zRole == "push") return false;
            var nodes = P.nodes[zZone];
            if (nodes.Count == 0) return false;
            var nav = G.nav; var zone = P.Z.zones[zZone];
            var ep = G.level.spawnPads[1 - a.team];
            Vector3 eDir = new Vector3(ep.x - zone.center.x, 0, ep.z - zone.center.z).normalized;
            int best = -1; float bs = float.NegativeInfinity;
            int tries = Mathf.Min(24, nodes.Count);
            for (int k = 0; k < tries; k++)
            {
                int id = nodes[(int)(random() * nodes.Count)];
                var n = nav.nodes[id];
                var st = G.paint.regionStats(n.x, n.y, n.z, 2.5f, a.team, _stats);
                float need = st.n > 0 ? st.empty + st.enemy * 1.5f : 0;
                float d = Mathf.Sqrt(Sq(n.x - a.pos.x) + Sq(n.z - a.pos.z)) + Mathf.Abs(n.y - a.pos.y) * 1.5f;
                float score = need * 14 - d * 0.16f + random() * 2;
                if (zRole == "guard") score += Vector3.Dot(new Vector3(n.x - zone.center.x, 0, n.z - zone.center.z).normalized, eDir) * 3;   // the enemy-facing edge
                foreach (var o in G.actors) if (o != a && o.team == a.team && o.bot != null && o.bot.goal >= 0) { var g = nav.nodes[o.bot.goal]; if (Mathf.Sqrt(Sq(g.x - n.x) + Sq(g.z - n.z)) < 3.5f) score -= 4; }
                if (score > bs) { bs = score; best = id; }
            }
            if (best < 0) return false;
            goalTimer = zRole == "guard" ? 3 + random() * 2 : 3.5f + random() * 2;
            return pathTo(nav.nodes[best].pos, 0.3f);
        }
    }
}
