// Port of src/boss/bossAnim.js, part 2: the animator. Everything is driven from the sim state + the root transform the sim
// writes, so the boss animates the same way every frame. Per frame:
//   1. pick the active clip (dead > intro > stun > roar > move:phase > recover > locomotion) + its clock
//   2. locomotion base pose → the clip layers on top → cross-fade on changes
//   3. additive springs (hurt flinch, shell rattle, eye jiggle, door swing)
//   4. gait: world-planted feet, tripod stepping phase-locked to measured root speed / yaw rate, predictive landing
//   5. apply: body / shell / head FK, 3-segment leg IK to the planted feet, 2-bone claw IK, eyes, hatches, flaps
//   6. verlet secondary (kelp, chains, tyre, buoy, anchor, flag, antennae) in world space
// All in three space (the model's root is a child of ThreeSpace.root; BossModel.W gives three-world matrices).
using System.Collections.Generic;
using UnityEngine;
using static Inkwave.Boss.BossGeo;

namespace Inkwave.Boss
{
    public class BossState
    {
        public float speed, turn, moveT, phaseDur, hurt; public string move, movePhase; public int phase = 1; public bool stunned, dead;
        public Vector3? aim; public BossMoveParams prm;
    }

    public partial class BossAnimator
    {
        class Spring
        {
            public float k, d, x, v;
            public Spring(float k, float d) { this.k = k; this.d = d; }
            public float step(float dt, float target = 0) { int n = dt > 1 / 90f ? 2 : 1; float h = dt / n; for (int i = 0; i < n; i++) { v += (k * (target - x) - d * v) * h; x += v * h; } return x; }
        }
        class LegSt { public int i; public Leg L; public Vector3 foot, from, to, home; public bool swing; public float s, off, err; public Vector2 restXZ; }
        class LegRest { public Vector3 n, dm, dt, dd, coxOff, hipOff; public float maxYaw; }
        class ArmRest { public Vector3 n, du, df, sOff, wOff, side, D, U; }
        class Chain { public BossModel.ChainDef ch; public int n; public float[] P, Q, L; public Transform[] bones; public Transform parent; public Vector3[] restLocal, restDir; public bool init; }

        readonly BossModel m;
        readonly Dictionary<string, Transform> bone; readonly Dictionary<string, Vector3> rest;
        readonly Transform[][] legBones, armBones, eyeBones;
        public readonly float[] P = new float[NC];
        readonly float[] Pb = new float[NC], Px = new float[NC], Pn = new float[NC];
        public string key = ""; public float clipT; float prevT = -1, curT, xf = 1, xfDur = 0.2f;
        public float time; public BossMoveParams prm; public int phaseNow = 1; public float teleDur; public string stunKind = "daze"; string lastMoveKey = "";
        float recoverT = 99; bool wasStunned; string oneShot; public float deadT; public int prevPhase; float autoRoarT = 99; public float prevHurt;
        Spring shP = new Spring(260, 11), shR = new Spring(260, 11), shY = new Spring(320, 12), lagP = new Spring(40, 9), lagR = new Spring(40, 9),
            flP = new Spring(90, 10), flR = new Spring(90, 10), flE = new Spring(70, 9), door = new Spring(14, 1.3f),
            eLY = new Spring(110, 5), eLP = new Spring(110, 5), eRY = new Spring(110, 5), eRP = new Spring(110, 5);
        public readonly BossSpringTear tear = new BossSpringTear();
        public class BossSpringTear { public float x, v; public void step(float dt, float target) { int n = dt > 1 / 90f ? 2 : 1; float h = dt / n; for (int i = 0; i < n; i++) { v += (60 * (target - x) - 7 * v) * h; x += v * h; } } }
        // root motion
        Vector3 rootPos, rootPrev, vel; float yawPrev; public float yawRate; bool first = true;
        Matrix4x4 rootInv; Quaternion rootQ, rootQi; float lvx, lvz;
        Vector3 bodyPos; Quaternion bodyQ;
        readonly Vector3[] headW = new Vector3[3];
        // gait
        float phi; bool gaitOn; float cad; public bool resetFeet = true;
        readonly LegSt[] legs = new LegSt[6];
        // aim
        float aimYaw, aimPitch; bool hasAim; Vector3 aimLocal;
        readonly LegRest[] legRest = new LegRest[6];
        readonly ArmRest[] armRest = new ArmRest[2];
        readonly List<Chain> chains = new List<Chain>();
        readonly Quaternion contRot;
        float acc;

        public BossAnimator(BossModel model)
        {
            m = model; bone = model.bone; rest = model.rest;
            legBones = new Transform[6][]; for (int i = 0; i < 6; i++) legBones[i] = new[] { bone["leg" + i + "c"], bone["leg" + i + "m"], bone["leg" + i + "t"], bone["leg" + i + "d"] };
            armBones = new[] { new[] { bone["armL0"], bone["armL1"], bone["clawL"], bone["dactL"] }, new[] { bone["armR0"], bone["armR1"], bone["clawR"], bone["dactR"] } };
            eyeBones = new[] { new[] { bone["stalkL0"], bone["stalkL1"], bone["eyeL"], bone["mandL"] }, new[] { bone["stalkR0"], bone["stalkR1"], bone["eyeR"], bone["mandR"] } };
            for (int i = 0; i < 6; i++)
            {
                var L = LEGS[i];
                legs[i] = new LegSt { i = i, L = L, off = (new[] { 0f, 0.5f, 0f }[i % 3] + (i < 3 ? 0 : 0.5f)) % 1, restXZ = new Vector2(L.foot.x - BODY_PIVOT.x, L.foot.z - BODY_PIVOT.z) };
                legRest[i] = new LegRest
                {
                    n = Vector3.Cross(L.ankle - L.cox, legPole(L.outDir)).normalized, dm = (L.knee - L.cox).normalized, dt = (L.ankle - L.knee).normalized, dd = (L.foot - L.ankle).normalized,
                    coxOff = L.cox - L.hip, hipOff = L.hip - BODY_PIVOT, maxYaw = i % 3 != 0 ? 0.45f : 0.8f,
                };
            }
            for (int a = 0; a < 2; a++)
            {
                var A = ARMS[a];
                var side = Vector3.Cross(A.U, A.D).normalized;
                armRest[a] = new ArmRest { n = Vector3.Cross(A.W - A.S, A.pole).normalized, du = (A.E - A.S).normalized, df = (A.W - A.E).normalized, sOff = A.S - BODY_PIVOT, wOff = A.W - BODY_PIVOT, side = side, D = A.D, U = (A.U - A.D * Vector3.Dot(A.U, A.D)).normalized };
            }
            foreach (var ch in model.chains) chains.Add(initChain(ch));
            contRot = MC.rotation;
        }

        // ---------------------------------------------------------------- hooks used by clips
        public bool cross(float t) => prevT < t && curT >= t;
        public void impact(string socket, float s) => m.emitImpact(socket, s);
        public void evt(string name, string socket, int data) => m.emitEvent(name, socket, data);
        public void kickShell(float a) { shY.v += -1.6f * a; shP.v += (Mathf.Sin(time * 13.1f) > 0 ? 1 : -1) * 1.1f * a; shR.v += (Mathf.Sin(time * 7.7f) > 0 ? 1 : -1) * 1.3f * a; door.v += 2.5f * a; }
        public void flinch(float a) { flP.v += -3.6f * a; flR.v += (Mathf.Sin(time * 91.7f) > 0 ? 1 : -1) * 1.6f * a; flE.v += 6 * a; shY.v += -0.8f * a; }
        public void trigger(string name) { if (name == "hurt") flinch(0.8f); else { oneShot = name; } }
        // sweep aim → body twist + head yaw + nozzle yaw / pitch
        public void aimBlend(float[] Pp, float w)
        {
            if (!hasAim) return;
            float y = aimYaw, p = aimPitch;
            float byv = Mathf.Clamp(y * 0.22f, -0.28f, 0.28f);
            float hyv = Mathf.Clamp((y - byv) * 0.45f, -0.45f, 0.45f);
            float syv = Mathf.Clamp(y - byv - hyv, -0.6f, 0.6f);
            Pp[byaw] += byv * w; Pp[hy] += hyv * w; Pp[sipY] += syv * w; Pp[sipP] += Mathf.Clamp(p, -0.5f, 0.35f) * w;
            Pp[ey] += y * 0.3f * w;
        }

        // ---------------------------------------------------------------- main
        public void update(float dt, BossState st)
        {
            dt = Mathf.Min(dt, 1 / 15f);
            time += dt;
            var RW = m.W(m.root);
            rootInv = RW.inverse; rootQ = RW.rotation; rootQi = Quaternion.Inverse(rootQ);
            rootPos = RW.GetColumn(3);
            var f0 = rootQ * Vector3.forward; float yaw = Mathf.Atan2(f0.x, f0.z);
            if (first) { rootPrev = rootPos; yawPrev = yaw; }
            // measured root motion (what the sim actually did) drives the gait
            var v2 = (rootPos - rootPrev) / Mathf.Max(dt, 1e-4f); v2.y = 0;
            if (v2.sqrMagnitude > 30 * 30) v2 = Vector3.zero;   // teleport / snap
            vel = Vector3.Lerp(vel, v2, dampK(14, dt));
            float dy = yaw - yawPrev; while (dy > PI) dy -= TAU; while (dy < -PI) dy += TAU;
            yawRate = mix(yawRate, Mathf.Abs(dy) > 1.5f ? 0 : dy / Mathf.Max(dt, 1e-4f), dampK(12, dt));
            rootPrev = rootPos; yawPrev = yaw;

            // aim (model space) for the cannon / eyes
            hasAim = st.aim.HasValue && !st.dead;
            if (hasAim)
            {
                aimLocal = rootInv.MultiplyPoint3x4(st.aim.Value);
                float ddx = aimLocal.x - HEAD_NOZZLE_TIP.x, ddy = aimLocal.y - HEAD_NOZZLE_TIP.y, ddz = aimLocal.z - HEAD_NOZZLE.z;
                float ty = Mathf.Atan2(ddx, Mathf.Max(0.5f, ddz)), tp = Mathf.Atan2(ddy, Mathf.Max(1, Mathf.Sqrt(ddx * ddx + ddz * ddz)));
                aimYaw = mix(aimYaw, Mathf.Clamp(ty, -1.4f, 1.4f), dampK(10, dt)); aimPitch = mix(aimPitch, tp, dampK(10, dt));
            }
            prm = st.prm;

            // hurt → additive flinch
            float h = st.hurt;
            if (h > 0 && (h != prevHurt || prevHurt == 0)) flinch(Mathf.Min(1.2f, 0.35f + h));
            prevHurt = h;
            // phase change → roar (unless the sim plays one explicitly or something bigger is on)
            int phase = st.phase > 0 ? st.phase : 1; phaseNow = phase;
            if (prevPhase == 0) prevPhase = phase;
            if (phase > prevPhase && !st.dead) autoRoarT = 0;
            prevPhase = phase;
            autoRoarT += dt;

            // ---------- 1. clip selection
            string k; Clip fn = null; float t = 0, D = 0; bool own = false;
            if (st.dead) { deadT = key == "dead" ? deadT + dt : 0; k = "dead"; fn = deadClip; t = deadT; D = 6; }
            else if (st.move == "intro" || oneShot == "intro") { k = "intro"; fn = introClip; D = st.move == "intro" ? (st.phaseDur > 0 ? st.phaseDur : 3.4f) : 3.4f; if (st.move == "intro") t = st.moveT; else own = true; }
            else if (st.stunned) { k = "stun"; fn = stunClip; own = true; D = st.phaseDur > 0 ? st.phaseDur : 3; }
            else if (st.move == "roar" || oneShot == "roar" || (autoRoarT < 1.9f && st.move == null))
            {
                k = "roar"; fn = roarClip; D = st.move == "roar" ? (st.phaseDur > 0 ? st.phaseDur : 1.9f) : 1.9f;
                if (st.move == "roar") t = st.moveT; else if (oneShot == "roar") own = true; else t = autoRoarT;
            }
            else if (st.move != null && st.movePhase != null && clipFor(st.move, st.movePhase) != null)
            {
                k = st.move + ":" + st.movePhase; fn = clipFor(st.move, st.movePhase);
                int ph = st.movePhase == "tele" ? 0 : st.movePhase == "act" ? 1 : 2;
                D = st.phaseDur > 0 ? st.phaseDur : DUR(st.move, ph);
                t = st.moveT;
                if (st.movePhase == "tele") teleDur = D;
            }
            else if (recoverT < 1.0f) { k = "recover"; fn = recoverClip; t = recoverT; D = 1.0f; }
            else k = "loco";
            // stun bookkeeping
            if (st.stunned && !wasStunned) stunKind = lastMoveKey == "charge:act" && (prm == null || prm.wall != 0) ? "bonk" : "daze";
            if (!st.stunned && wasStunned && !st.dead) recoverT = 0;
            wasStunned = st.stunned; recoverT += dt;
            if (k != "stun" && k != "loco") lastMoveKey = k;
            if (k != key)
            {
                // cross-fade from whatever was on screen
                System.Array.Copy(P, Px, NC); xf = 0;
                xfDur = k == "intro" ? 0.0001f : k == "dead" ? 0.12f : k == "stun" ? 0.08f : k.EndsWith(":act") ? 0.07f : 0.2f;
                key = k; clipT = 0; prevT = -1e-6f;
            }
            else prevT = curT;
            if (own) t = clipT;
            clipT += dt;
            if (oneShot != null && (k != oneShot || clipT > D + 0.05f)) { if (k != oneShot || clipT > D) oneShot = null; }
            curT = t;

            // ---------- 2. locomotion base + clip + cross-fade
            loco(Pb, dt, st);
            System.Array.Copy(Pb, Pn, NC);
            fn?.Invoke(Pn, t, D, this);
            xf = Mathf.Min(1, xf + dt / xfDur);
            float w = sm(xf);
            for (int i = 0; i < NC; i++) P[i] = Px[i] + (Pn[i] - Px[i]) * w;

            // ---------- 3. additive springs
            shP.step(dt); shR.step(dt); shY.step(dt); flP.step(dt); flR.step(dt); flE.step(dt);
            // the shell lags the body's acceleration (heavy container)
            var v3 = rootQi * vel;
            float ax = (v3.x - lvx) / Mathf.Max(dt, 1e-3f), az = (v3.z - lvz) / Mathf.Max(dt, 1e-3f); lvx = v3.x; lvz = v3.z;
            lagP.step(dt, Mathf.Clamp(-az * 0.012f, -0.12f, 0.12f)); lagR.step(dt, Mathf.Clamp(ax * 0.01f, -0.1f, 0.1f));
            P[sp_] += shP.x * 0.03f + lagP.x; P[sr] += shR.x * 0.025f + lagR.x; P[sy] += shY.x * 0.03f;
            P[bp] += flP.x * 0.08f; P[br] += flR.x * 0.05f; P[ed] += flE.x * 0.07f; P[by_] += flP.x * 0.04f; P[hp] += flP.x * 0.06f;
            door.step(dt, 0); door.v += (-az * 0.02f + ax * 0.03f) * dt * 6;
            tear.step(dt, phase >= 3 || (st.dead && deadT > 1.9f) ? 1 : 0);

            // ---------- 4. body transform + gait
            bodyQ = euler(P[bp], P[byaw], -P[br]);
            bodyPos = new Vector3(BODY_PIVOT.x + P[bx], BODY_PIVOT.y + P[by_], BODY_PIVOT.z + P[bz]);
            gait(dt, st);
            // ---------- 5. apply to the rig
            apply(dt, st);
            // ---------- 6. secondary chains (world space)
            updateChains(dt);
        }

        // ---------------------------------------------------------------- locomotion base pose
        void loco(float[] p, float dt, BossState st)
        {
            System.Array.Clear(p, 0, NC);
            float t = time;
            float v = new Vector2(vel.x, vel.z).magnitude, yr = yawRate;
            float wv = cl(v / 3), gal = cl((v - 5) / 6);
            float brt = t * (1.55f + 0.4f * (st.phase >= 3 ? 1 : 0));
            // breathing: body rises, shell lifts a hair after it, belly swells (bone scale in apply)
            p[by_] += Mathf.Sin(brt) * 0.04f * (1 - wv * 0.5f); p[sp_] += Mathf.Sin(brt - 0.7f) * 0.012f; p[hp] += Mathf.Sin(brt - 0.3f) * 0.015f;
            // gait bob: two dips per cycle (tripods landing), sway, lean into travel
            float ph = phi * TAU, gw = gaitOn ? 1 : 0;
            float bobA = (0.05f + 0.05f * wv + 0.2f * gal) * cl(cad / 0.8f) * gw;
            p[by_] += -bobA * (0.5f - 0.5f * Mathf.Cos(ph * 2)) + 0.015f * wv;
            p[br] += Mathf.Sin(ph) * (0.025f + 0.02f * gal) * wv;
            p[bp] += 0.05f * wv + 0.1f * gal + Mathf.Sin(ph * 2 + 0.6f) * 0.02f * wv;
            p[sp_] += -Mathf.Sin(ph * 2 + 1.2f) * 0.012f * wv;
            // turn: lean into it, head + eyes lead
            p[br] += Mathf.Clamp(-yr * 0.035f, -0.08f, 0.08f);
            p[hy] += Mathf.Clamp(yr * 0.12f, -0.25f, 0.25f); p[ey] += Mathf.Clamp(yr * 0.18f, -0.4f, 0.4f);
            // claws: carried forward, bob out of phase with the steps
            p[lz] += -0.55f + Mathf.Sin(ph + 1.1f) * 0.08f * wv; p[ly] += 0.12f + Mathf.Cos(ph * 2 + 0.5f) * 0.04f * wv; p[lx] += -0.15f; p[lp] += 0.12f; p[lyw] += -0.12f;
            p[rz] += -0.5f + Mathf.Sin(ph + 4.2f) * 0.08f * wv; p[ry] += 0.08f + Mathf.Cos(ph * 2 + 2.0f) * 0.04f * wv; p[rx] += 0.12f; p[rp] += 0.05f; p[ryw] += 0.1f;
            // idle life: claws open / close, an occasional clack, eye stalks look around, mouthparts flutter
            float idle = 1 - wv;
            p[lo] = 0.14f + 0.06f * Mathf.Sin(t * 0.9f) + 0.35f * bump(t % 5.3f, 0.0f, 0.35f) * idle;
            p[ro] = 0.18f + 0.08f * Mathf.Sin(t * 1.3f + 1) + 0.4f * bump((t + 2.1f) % 3.7f, 0.0f, 0.25f) * idle;
            p[lr] += Mathf.Sin(t * 0.7f) * 0.05f; p[rr] += Mathf.Sin(t * 0.9f + 1) * 0.06f;
            p[ey] += vnoise(t * 0.45f, 1) * 0.3f; p[ep] += vnoise(t * 0.4f, 2) * 0.12f; p[es] += vnoise(t * 0.3f, 3) * 0.1f;
            p[mand] += (Mathf.Sin(t * 7) * 0.5f + 0.5f) * 0.15f;
            // look at the target (eyes + a little head)
            if (hasAim) { p[ey] += Mathf.Clamp(aimYaw * 0.5f, -0.5f, 0.5f); p[hy] += Mathf.Clamp(aimYaw * 0.12f, -0.12f, 0.12f); p[ep] += Mathf.Clamp(aimPitch * 0.5f, -0.3f, 0.3f); }
            // phase 3 = enraged: faster breathing, steam
            if (st.phase >= 3) { p[steam] = 0.55f; p[belly] = 1; }
        }

        // ---------------------------------------------------------------- gait
        float groundY(float x, float z, float fallback)
        {
            var ph = G.physics;
            if (ph == null) return fallback;
            var hit = ph.raycast(new Vector3(x, fallback + 2.5f, z), Vector3.down, 5, _ray);
            return hit.hit ? hit.point.y : fallback;
        }
        readonly Hit _ray = new Hit();
        Vector3 homeOf(LegSt l, float tAhead = 0)
        {
            // home = rest foot rotated with the body's yaw, splayed; world space (optionally predicted tAhead seconds)
            float swv = new[] { 1f, 0.75f, 0.55f }[l.i % 3], spv = 1 + P[splay] * swv, yw = P[byaw] + yawRate * tAhead;
            float x = l.restXZ.x * spv, z = l.restXZ.y * (1 + P[splay] * 0.3f * swv);
            float c = Mathf.Cos(yw), s = Mathf.Sin(yw);
            var o = new Vector3(BODY_PIVOT.x + P[bx] + x * c + z * s, 0, BODY_PIVOT.z + P[bz] - x * s + z * c);
            o = m.W(m.root).MultiplyPoint3x4(o);
            if (tAhead != 0) o += vel * tAhead;
            return o;
        }
        void gait(float dt, BossState st)
        {
            float gy = rootPos.y;
            float v = new Vector2(vel.x, vel.z).magnitude, yr = Mathf.Abs(yawRate);
            float vEff = v + yr * 2.8f;
            bool gallop = st.move == "charge" && st.movePhase == "act";
            float maxErr = 0;
            foreach (var l in legs) { l.home = homeOf(l); l.home.y = gy; if (!l.swing) { l.err = new Vector2(l.foot.x - l.home.x, l.foot.z - l.home.z).magnitude; maxErr = Mathf.Max(maxErr, l.err); } }
            if (first || resetFeet) { foreach (var l in legs) { l.foot = l.home; l.swing = false; } first = false; resetFeet = false; maxErr = 0; }
            float sl = P[slide];
            if (sl > 0.001f) foreach (var l in legs) if (!l.swing) l.foot = Vector3.Lerp(l.foot, l.home, cl(sl * dt * 8));
            bool moving = vEff > 0.3f;
            bool anySwing = false; foreach (var l in legs) if (l.swing) anySwing = true;
            bool settle = maxErr > 0.32f || anySwing;
            gaitOn = moving || settle;
            float duty = gallop ? 0.52f : 0.42f;
            float Ls = gallop ? mix(2.6f, 4.6f, cl((v - 6) / 8)) : mix(1.5f, 2.8f, cl(v / 5));
            float f = moving ? Mathf.Clamp(vEff / Ls, 0.9f, gallop ? 3.4f : 2.4f) : Mathf.Min(2.6f, 1.5f + maxErr * 1.2f);
            cad = gaitOn ? f : 0;
            float Tst = (1 - duty) / f;
            float arc = gallop ? 0.7f : 0.32f + 0.08f * Mathf.Min(v, 4);
            if (gaitOn) phi = (phi + f * dt) % 1;
            foreach (var l in legs)
            {
                float lp = (phi + l.off) % 1;
                bool inSwing = gaitOn && lp < duty;
                if (inSwing && !l.swing && (moving || l.err > 0.2f)) { l.swing = true; l.from = l.foot; }   // lift off
                if (l.swing)
                {
                    float s = lp / duty;
                    if (!inSwing || s < l.s - 0.5f)
                    {
                        // land
                        l.swing = false; l.s = 0; l.foot = l.to;
                        m.emitFoot(l.i, l.foot, Mathf.Min(1.5f, 0.35f + v * 0.1f + (gallop ? 0.5f : 0)));
                        kickShell(0.05f + 0.02f * Mathf.Min(v, 6));
                    }
                    else
                    {
                        l.s = s;
                        l.to = homeOf(l, Tst * 0.5f + (1 - s) * duty / f);
                        // don't overreach
                        var d4 = l.to - l.home; float dl = d4.magnitude, mx = 1.25f + (gallop ? 0.8f : 0); if (dl > mx) l.to = l.home + d4 * (mx / dl);
                        l.to.y = groundY(l.to.x, l.to.z, gy);
                        float e = sm(s);
                        l.foot = Vector3.Lerp(l.from, l.to, e);
                        l.foot.y = mix(l.from.y, l.to.y, e) + Mathf.Sin(s * PI) * arc * (1 - 0.3f * s * s * s);
                    }
                }
                // skitter fallback: a planted foot never gets left more than ~2.6 m behind (frenzy spin, snaps)
                if (!l.swing) { var d4 = l.foot - l.home; d4.y = 0; float d = d4.magnitude; const float mx = 2.6f; if (d > mx) { l.foot.x = l.home.x + d4.x * mx / d; l.foot.z = l.home.z + d4.z * mx / d; } }
            }
            // charge tele: the front-left leg paws the ground
            float pw = P[paw];
            if (pw > 0.001f)
            {
                var l = legs[0]; float cyc = (time * 2.3f) % 1;
                var d4 = rootQ * new Vector3(0, Mathf.Max(0, Mathf.Sin(cyc * TAU)) * 0.35f, 0.55f - cyc * 1.1f);
                l.foot = Vector3.Lerp(l.foot, l.home + d4, pw);
                if (cyc < 0.5f && ((time - dt) * 2.3f) % 1 > 0.5f) m.emitFoot(0, l.foot, 0.3f);
            }
        }

        // ---------------------------------------------------------------- apply pose to bones
        void apply(float dt, BossState st)
        {
            var R = rest;
            var bQ = bodyQ; var bP = bodyPos;
            // body (relative to base: base rest = origin)
            bone["body"].localPosition = bP; bone["body"].localRotation = bQ;
            // shell (relative to body)
            bone["shell"].localRotation = euler(P[sp_], 0, -P[sr]);
            bone["shell"].localPosition = R["shell"] - R["body"] + new Vector3(0, P[sy], 0);
            // head
            bone["head"].localRotation = euler(P[hp], P[hy], -P[hr]);
            // belly: breathing + push out when exposed
            float bs = 1 + Mathf.Sin(time * 1.55f) * 0.03f + P[bellyOut] * 0.08f;
            bone["belly0"].localScale = Vector3.one * bs; bone["belly1"].localScale = Vector3.one * (1 + Mathf.Sin(time * 1.55f - 0.5f) * 0.025f);
            bone["belly0"].localRotation = axis(Vector3.right, -0.25f * P[bellyOut]);
            bone["abdomen"].localScale = Vector3.one * (1 + Mathf.Sin(time * 1.55f - 1.0f) * 0.02f + 0.03f * tear.x);

            // ---- legs
            var bodyUp = bQ * Vector3.up;
            float cu = cl(P[curl]);
            var bQi = Quaternion.Inverse(bQ);
            for (int i = 0; i < 6; i++)
            {
                var L = LEGS[i]; var LR = legRest[i]; var leg = legs[i]; var LB = legBones[i];
                var H = bQ * LR.hipOff + bP;
                var F = rootInv.MultiplyPoint3x4(leg.foot);
                if (cu > 0.001f)
                {
                    // tucked: foot pulled up under the body
                    var tuckP = bQ * (new Vector3(L.foot.x * 0.55f, L.foot.y + 1.3f, (L.foot.z - BODY_PIVOT.z) * 0.7f + BODY_PIVOT.z) - BODY_PIVOT) + bP;
                    F = Vector3.Lerp(F, tuckP, cu);
                }
                // coxa yaw toward the foot (about the body's up axis), clamped
                var o = F - H; o -= bodyUp * Vector3.Dot(o, bodyUp); if (o.sqrMagnitude < 1e-6f) o = L.outDir; o.Normalize();
                var v1 = bQ * L.outDir; v1 = (v1 - bodyUp * Vector3.Dot(v1, bodyUp)).normalized;
                float ang = Mathf.Atan2(Vector3.Dot(Vector3.Cross(v1, o), bodyUp), Vector3.Dot(v1, o));
                ang = Mathf.Clamp(ang, -LR.maxYaw, LR.maxYaw);
                var q1 = axis(bodyUp, ang) * bQ;                    // coxa model quat
                LB[0].localRotation = bQi * q1;
                var X = q1 * LR.coxOff + H;                          // coxa end
                // ankle + knee
                o = F - X; o.y = 0; if (o.sqrMagnitude < 1e-6f) o = L.outDir; o.Normalize();
                var Aa = ankleFor(F, o, L.ld);
                var pole = legPole(o);
                ik2(X, Aa, L.l1, L.l2, pole, out var K, out var reachA);
                F += reachA - Aa; Aa = reachA;                      // overreach → the whole foot follows
                var n0 = Vector3.Cross(Aa - X, pole).normalized;
                // merus / tibia / dactyl
                var q2 = frameQuat(LR.dm, LR.n, K - X, n0);
                LB[1].localRotation = Quaternion.Inverse(q1) * q2;
                var q3 = frameQuat(LR.dt, LR.n, Aa - K, n0);
                LB[2].localRotation = Quaternion.Inverse(q2) * q3;
                var q4 = frameQuat(LR.dd, LR.n, F - Aa, n0);
                LB[3].localRotation = Quaternion.Inverse(q3) * q4;
            }

            // ---- claws (2-bone IK to a body-space wrist target, explicit claw orientation)
            for (int a = 0; a < 2; a++)
            {
                var A = ARMS[a]; var AR = armRest[a]; var AB = armBones[a]; var o = ARM_CH[a];
                var H = bQ * AR.sOff + bP;                           // shoulder
                var w1 = new Vector3(AR.wOff.x + P[o[0]], AR.wOff.y + P[o[1]], AR.wOff.z + P[o[2]]);
                // keep claws off the floor (model y) — the palm is ~0.55 tall under the wrist
                var Aw = bQ * w1 + bP;
                float floorY = a == 0 ? 0.62f : 0.4f;
                if (Aw.y < floorY) Aw.y = floorY + (Aw.y - floorY) * 0.15f;
                // pole: out + down, swinging forward as the claw goes overhead
                float raise = cl((Aw.y - H.y) / 1.6f);
                var pole = (bQ * A.pole + (bQ * Vector3.forward) * (raise * 1.2f) + bodyUp * (raise * 0.6f)).normalized;
                ik2(H, Aw, A.lu, A.lf, pole, out var K, out var wr);
                var n0 = Vector3.Cross(wr - H, pole).normalized;
                var q1 = frameQuat(AR.du, AR.n, K - H, n0);
                AB[0].localRotation = bQi * q1;
                var q2 = frameQuat(AR.df, AR.n, wr - K, n0);
                AB[1].localRotation = Quaternion.Inverse(q1) * q2;
                // claw: rest frame → yaw (about up) · pitch (about side) · roll (about the claw axis), then the body
                var q3 = axis(AR.D, P[o[5]]);
                var q4 = axis(AR.side, -P[o[3]]) * q3;
                q3 = axis(UP, P[o[4]]) * q4;
                q4 = bQ * q3;                                        // claw model quat
                AB[2].localRotation = Quaternion.Inverse(q2) * q4;
                float open = cl(P[o[6]]) * (a == 0 ? 0.62f : 0.55f);
                AB[3].localRotation = axis(AR.side, -open);
            }

            // ---- eyes on stalks: look + spread + droop, jiggle springs from head acceleration
            headW[2] = headW[1]; headW[1] = headW[0]; headW[0] = m.W(bone["head"]).GetColumn(3);
            if (time > 0.2f)
            {
                var acc3 = rootQi * ((headW[0] - 2 * headW[1] + headW[2]) / Mathf.Max(dt * dt, 1e-5f));
                float axx = Mathf.Clamp(acc3.x, -40, 40), ayy = Mathf.Clamp(acc3.y, -40, 40), azz = Mathf.Clamp(acc3.z, -40, 40);
                eLY.v += -axx * 0.004f; eRY.v += -axx * 0.004f; eLP.v += azz * 0.004f + ayy * 0.003f; eRP.v += azz * 0.004f + ayy * 0.0035f;
            }
            eLY.step(dt); eLP.step(dt); eRY.step(dt); eRP.step(dt);
            for (int e = 0; e < 2; e++)
            {
                float k = e == 0 ? 1 : -1; var EB = eyeBones[e];
                float yawJ = e == 0 ? eLY.x : eRY.x, pitJ = e == 0 ? eLP.x : eRP.x;
                float look = P[ey], pit = P[ep], spread = P[es], droop = cl(P[ed]);
                EB[0].localRotation = euler(-0.25f * droop + pitJ * 0.5f - pit * 0.25f, look * 0.35f + yawJ * 0.4f, -k * (spread * 0.35f + droop * 0.18f));
                EB[1].localRotation = euler(-0.35f * droop + pitJ - pit * 0.4f, look * 0.4f + yawJ * 0.6f, -k * spread * 0.2f);
                EB[2].localRotation = euler(-pit * 0.35f + 0.15f * droop, look * 0.3f, 0);
                EB[2].localScale = new Vector3(1, 1 - 0.25f * droop, 1);
                // mandibles
                EB[3].localRotation = axis(Vector3.right, -0.25f * P[mouth]) * axis(Vector3.forward, k * (0.1f * P[mand] + 0.35f * P[mouth]));
            }
            // siphon / nozzle
            bone["siphon"].localRotation = euler(P[sipP] * 0.5f, P[sipY] * 0.5f, 0);
            bone["nozzle"].localRotation = euler(P[sipP] * 0.5f, P[sipY] * 0.5f, 0);
            bone["nozzle"].localScale = Vector3.one * (1 + 0.12f * P[cannon] + 0.04f * Mathf.Sin(time * 40) * P[cannon]);
            // hatches: A hinges on its +x edge (lifts with −angle about the container z), B mirrored, C on its rear edge
            Vector3 cz = contRot * Vector3.forward, cx = contRot * Vector3.right, cy = contRot * Vector3.up;
            bone["hatchA"].localRotation = axis(cz, -1.95f * Mathf.Max(0, P[hA]));
            bone["hatchB"].localRotation = axis(cz, 1.95f * Mathf.Max(0, P[hB]));
            bone["hatchC"].localRotation = axis(cx, -2.0f * Mathf.Max(0, P[hC]));
            bone["doorR"].localRotation = axis(cy, Mathf.Clamp(door.x * 0.4f, -0.5f, 0.9f));
            // phase-3 tear flaps (blow open, overshoot, settle hanging)
            float to = tear.x;
            bone["tearL"].localRotation = axis(cz, -1.9f * to);
            bone["tearR"].localRotation = axis(cz, 1.9f * to);
        }

        // ---------------------------------------------------------------- verlet chains
        Chain initChain(BossModel.ChainDef ch)
        {
            int n = ch.points.Length;
            var c = new Chain { ch = ch, n = n, P = new float[n * 3], Q = new float[n * 3], L = new float[n], parent = bone[ch.parent] };
            for (int i = 1; i < n; i++) c.L[i] = Vector3.Distance(ch.points[i], ch.points[i - 1]);
            var pr = rest[ch.parent];
            c.bones = new Transform[ch.bones.Length]; for (int i = 0; i < ch.bones.Length; i++) c.bones[i] = bone[ch.bones[i]];
            c.restLocal = new Vector3[n]; for (int i = 0; i < n; i++) c.restLocal[i] = ch.points[i] - pr;
            c.restDir = new Vector3[n - 1]; for (int i = 0; i < n - 1; i++) c.restDir[i] = (ch.points[i + 1] - ch.points[i]).normalized;
            return c;
        }
        void updateChains(float dt)
        {
            acc = Mathf.Min(acc + dt, 4 / 60f);
            const float h = 1 / 60f;
            int steps = 0; while (acc >= h) { acc -= h; steps++; }
            float t = time;
            foreach (var c in chains)
            {
                var ch = c.ch; int n = c.n; var Pp = c.P; var Q = c.Q; var L = c.L;
                // (the parent's matrix in three world; the parent bone's local frame = its rest frame moved: rest-local offsets
                // map through its world matrix after removing its rest translation — bind poses are pure translations)
                var pm = m.W(c.parent) * Matrix4x4.Translate(-rest[ch.parent]);
                if (!c.init) { for (int i = 0; i < n; i++) { var p0 = pm.MultiplyPoint3x4(ch.points[i]); Pp[i * 3] = Q[i * 3] = p0.x; Pp[i * 3 + 1] = Q[i * 3 + 1] = p0.y; Pp[i * 3 + 2] = Q[i * 3 + 2] = p0.z; } c.init = true; }
                // plane constraint (container space) → world
                bool hasPlane = ch.plane != null && ch.plane.Length >= 4;
                Vector3 pn = Vector3.zero, pp = Vector3.zero;
                if (hasPlane)
                {
                    var m1 = m.W(bone["shell"]) * Matrix4x4.Translate(-rest["shell"]) * MC;   // container local → world
                    pn = m1.MultiplyVector(new Vector3(ch.plane[0], ch.plane[1], ch.plane[2])).normalized;
                    pp = m1.MultiplyPoint3x4(new Vector3(ch.plane[0] * ch.plane[3], ch.plane[1] * ch.plane[3], ch.plane[2] * ch.plane[3]));
                }
                float grav = -9.8f * ch.grav * h * h, damp = ch.damp, stiff = ch.stiff;
                for (int s = 0; s < steps; s++)
                {
                    var a0 = pm.MultiplyPoint3x4(ch.points[0]);
                    Pp[0] = a0.x; Pp[1] = a0.y; Pp[2] = a0.z;
                    for (int i = 1; i < n; i++)
                    {
                        int j = i * 3;
                        float x = Pp[j], y = Pp[j + 1], z = Pp[j + 2];
                        float fx = 0, fz = 0;
                        if (ch.flag) { float g = 0.5f + 0.5f * Mathf.Sin(t * 1.7f + i) * Mathf.Sin(t * 0.63f); fx = (0.6f + g) * 0.00035f * (0.6f + Mathf.Sin(t * 9.1f + i * 1.7f) * 0.4f); fz = Mathf.Sin(t * 5.3f + i * 2.1f) * 0.00018f; }
                        // verlet with a speed cap (≈ 6 m/s) so a violent body snap can't fling the junk over the roof
                        float vx = (x - Q[j]) * damp, vy = (y - Q[j + 1]) * damp, vz = (z - Q[j + 2]) * damp;
                        float vl = Mathf.Sqrt(vx * vx + vy * vy + vz * vz); if (vl > 0.1f) { float kk = 0.1f / vl; vx *= kk; vy *= kk; vz *= kk; }
                        Pp[j] += vx + fx; Pp[j + 1] += vy + grav; Pp[j + 2] += vz + fz;
                        Q[j] = x; Q[j + 1] = y; Q[j + 2] = z;
                        if (stiff > 0) { var r0 = pm.MultiplyPoint3x4(ch.points[i]); Pp[j] += (r0.x - Pp[j]) * stiff; Pp[j + 1] += (r0.y - Pp[j + 1]) * stiff; Pp[j + 2] += (r0.z - Pp[j + 2]) * stiff; }
                    }
                    for (int it = 0; it < 3; it++)
                    {
                        for (int i = 1; i < n; i++)
                        {
                            int a = (i - 1) * 3, b = i * 3;
                            float dx = Pp[b] - Pp[a], dy = Pp[b + 1] - Pp[a + 1], dz = Pp[b + 2] - Pp[a + 2];
                            float d = Mathf.Sqrt(dx * dx + dy * dy + dz * dz); if (d == 0) d = 1e-6f; float kk = (d - L[i]) / d;
                            if (i == 1) { Pp[b] -= dx * kk; Pp[b + 1] -= dy * kk; Pp[b + 2] -= dz * kk; }
                            else { Pp[a] += dx * kk * 0.5f; Pp[a + 1] += dy * kk * 0.5f; Pp[a + 2] += dz * kk * 0.5f; Pp[b] -= dx * kk * 0.5f; Pp[b + 1] -= dy * kk * 0.5f; Pp[b + 2] -= dz * kk * 0.5f; }
                        }
                        if (hasPlane) for (int i = 1; i < n; i++) { int j = i * 3; var r = new Vector3(Pp[j] - pp.x, Pp[j + 1] - pp.y, Pp[j + 2] - pp.z); float d = Vector3.Dot(r, pn); if (d < 0) { Pp[j] -= pn.x * d; Pp[j + 1] -= pn.y * d; Pp[j + 2] -= pn.z * d; } }
                        // the ground
                        float gy = rootPos.y + 0.03f;
                        for (int i = 1; i < n; i++) { int j = i * 3; if (Pp[j + 1] < gy) Pp[j + 1] = gy; }
                    }
                }
                // bones follow the particles
                var q1 = m.W(c.parent).rotation;   // parent world quat
                for (int i = 0; i < c.bones.Length; i++)
                {
                    int a = i * 3, b = a + 3;
                    var d3 = new Vector3(Pp[b] - Pp[a], Pp[b + 1] - Pp[a + 1], Pp[b + 2] - Pp[a + 2]).normalized;
                    var d4 = rootQ * c.restDir[i];
                    var q2 = Quaternion.FromToRotation(d4, d3) * rootQ;   // bone world quat
                    c.bones[i].localRotation = Quaternion.Inverse(q1) * q2;
                    q1 = q2;
                }
            }
        }
    }
}
