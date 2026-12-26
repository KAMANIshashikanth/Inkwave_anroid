// Port of src/boss/bossAnim.js, part 1: the pose channels and the clips. Each clip phase adds onto the locomotion pose
// P (t = seconds into the phase, D = its length); shared key poses are functions so tele → act → rec stay continuous.
using UnityEngine;

namespace Inkwave.Boss
{
    /** the live move's parameters as the animator reads them (bossHazards' move.p): slam rings (act-relative times),
     *  barrage throw times (b[i][3], move-relative), crablet count, charge wall (0 = no wall) */
    public class BossMoveParams { public float[] rings; public float[] bT; public int n; public int wall = -1; public float spin; }

    public partial class BossAnimator
    {
        // pose channels (bossAnim.js NAMES)
        public const int bx = 0, by_ = 1, bz = 2, bp = 3, br = 4, byaw = 5, sp_ = 6, sr = 7, sy = 8, hp = 9, hy = 10, hr = 11,
            lx = 12, ly = 13, lz = 14, lp = 15, lyw = 16, lr = 17, lo = 18, rx = 19, ry = 20, rz = 21, rp = 22, ryw = 23, rr = 24, ro = 25,
            ey = 26, ep = 27, es = 28, ed = 29, mouth = 30, sipP = 31, sipY = 32, cannon = 33, glowL = 34, hA = 35, hB = 36, hC = 37,
            splay = 38, curl = 39, belly = 40, steam = 41, paw = 42, slide = 43, mand = 44, tuck = 45, bellyOut = 46, NC = 47;
        static readonly int[][] ARM_CH = { new[] { lx, ly, lz, lp, lyw, lr, lo }, new[] { rx, ry, rz, rp, ryw, rr, ro } };
        // default phase lengths (the sim passes phaseDur; these are the fallbacks = bossHazards MOVES)
        static float DUR(string move, int ph)
        {
            switch (move)
            {
                case "slam": return new[] { 1.15f, 1.2f, 1.0f }[ph];
                case "barrage": return new[] { 0.85f, 2.0f, 0.8f }[ph];
                case "sweep": return new[] { 1.15f, 2.1f, 0.9f }[ph];
                case "charge": return new[] { 1.15f, 1.5f, 0.9f }[ph];
                case "crablets": return new[] { 0.9f, 0.8f, 0.6f }[ph];
                case "frenzy": return new[] { 1.2f, 3.0f, 1.7f }[ph];
            }
            return 1;
        }

        const float PI = Mathf.PI, TAU = PI * 2;
        static float cl(float x) => x < 0 ? 0 : x > 1 ? 1 : x;
        static float k01(float t, float a, float b) => cl((t - a) / (b - a));
        static float sm(float x) => x * x * (3 - 2 * x);
        static float eo(float x) => 1 - (1 - x) * (1 - x) * (1 - x);
        static float ei(float x) => x * x * x;
        static float eob(float x) { const float c1 = 1.9f, c3 = c1 + 1; return 1 + c3 * Mathf.Pow(x - 1, 3) + c1 * (x - 1) * (x - 1); }
        static float bump(float t, float a, float b) => t <= a || t >= b ? 0 : Mathf.Sin((t - a) / (b - a) * PI);
        static float mix(float a, float b, float t) => a + (b - a) * t;
        static float dampK(float l, float dt) => 1 - Mathf.Exp(-l * dt);
        static float hashN(float i) { float s = Mathf.Sin(i * 127.1f + 311.7f) * 43758.5453f; return s - Mathf.Floor(s); }
        static float vnoise(float t, float seed = 0) { float i = Mathf.Floor(t), f = t - i, u = f * f * (3 - 2 * f); return mix(hashN(i + seed * 57), hashN(i + 1 + seed * 57), u) * 2 - 1; }

        delegate void Clip(float[] P, float t, float D, BossAnimator A);

        static void slamUp(float[] P, float u)
        {   // crusher raised high over its shoulder (clear of the face), pincer braced, body leaning back
            P[lx] += 0.55f * u; P[ly] += 2.45f * u; P[lz] += -1.25f * u; P[lp] += 1.65f * u; P[lyw] += 0.35f * u; P[lr] += -0.5f * u; P[lo] = mix(P[lo], 0.95f, u);
            P[bp] += -0.13f * u; P[br] += 0.07f * u; P[by_] += 0.2f * u; P[bz] += -0.28f * u; P[byaw] += -0.14f * u; P[hp] += -0.08f * u;
            P[rx] += -0.5f * u; P[ry] += 0.35f * u; P[rz] += -0.4f * u; P[ro] = mix(P[ro], 0.55f, u); P[rp] += 0.3f * u;
            P[splay] += 0.06f * u; P[ep] += 0.12f * u; P[ey] += 0.1f * u;
        }
        static void slamHit(float[] P, float f)
        {   // claw on the ground in front, body lunged into it
            P[lx] += -0.95f * f; P[ly] += -0.62f * f; P[lz] += 0.35f * f; P[lp] += -0.32f * f; P[lyw] += -0.42f * f; P[lo] = mix(P[lo], 0.08f, f);
            P[bp] += 0.15f * f; P[br] += -0.06f * f; P[by_] += -0.3f * f; P[bz] += 0.32f * f; P[byaw] += 0.16f * f; P[hp] += 0.1f * f;
            P[rx] += -0.2f * f; P[ry] += -0.35f * f; P[rz] += 0.25f * f; P[splay] += 0.1f * f;
        }
        // fallbacks mirror bossBrain's tuning when params aren't passed
        static readonly float[][] RINGS = { new[] { 0f }, new[] { 0f }, new[] { 0f, 0.9f }, new[] { 0f, 0.6f } };
        static readonly int[] BARRELS = { 0, 3, 4, 6 };
        static float[] slamRings(BossAnimator A) { var r = A.prm?.rings; return r != null && r.Length > 0 ? r : RINGS[Mathf.Min(3, A.phaseNow)]; }

        // ---- slam
        static void slamTele(float[] P, float t, float D, BossAnimator A)
        {
            // raise (ease out), hold with a tremble while the claw glows, then the downswing lands exactly at act start
            float down0 = Mathf.Max(0.35f, D - 0.13f);
            float u = eo(k01(t, 0, Mathf.Min(0.62f, down0 * 0.85f)));
            float d = ei(k01(t, down0, D));
            slamUp(P, u * (1 - d)); slamHit(P, d);
            float tr = u * (1 - d) * k01(t, 0.5f, down0);
            P[lx] += Mathf.Sin(t * 47) * 0.03f * tr; P[ly] += Mathf.Sin(t * 41 + 1) * 0.03f * tr; P[sy] += Mathf.Sin(t * 33) * 0.012f * tr;
            P[glowL] = Mathf.Max(P[glowL], sm(k01(t, 0.1f, down0)) * (0.85f + 0.15f * Mathf.Sin(t * 20)));
            P[ed] += 0.25f * d;
        }
        static void slamAct(float[] P, float t, float D, BossAnimator A)
        {
            var R = slamRings(A);
            // which slam are we in: each ring k lands at R[k]; between slams the claw re-raises
            int k = 0; while (k + 1 < R.Length && t >= R[k + 1] - 0.4f) k++;
            for (int i = 0; i < R.Length; i++) if (A.cross(R[i])) { A.impact("clawL", 1.0f); A.kickShell(1.0f); }
            float t0 = R[k], dt0 = t - t0;
            float f;
            if (dt0 >= 0) f = 1 - 0.3f * sm(k01(dt0, 0.05f, 0.45f));                                   // after impact: settle a little
            else { float up = eo(k01(dt0, -0.4f, -0.16f)) * (1 - ei(k01(dt0, -0.13f, 0))); f = 0.7f * (1 - up); slamUp(P, up * 0.75f); }   // quick re-raise
            float ov = bump(dt0, 0, 0.35f) * 0.08f;
            slamHit(P, f);
            P[bp] += ov; P[sy] += -bump(dt0, 0, 0.18f) * 0.06f;
            P[glowL] = dt0 < 0 ? sm(k01(dt0, -0.4f, 0)) : Mathf.Max(0, 1.6f * (1 - k01(dt0, 0, 0.45f)));
            P[ed] += 0.5f * bump(dt0, -0.02f, 0.4f);
            P[mouth] += 0.5f * bump(dt0, 0, 0.5f);
        }
        static void slamRec(float[] P, float t, float D, BossAnimator A)
        {
            float u = sm(k01(t, 0.05f, Mathf.Min(0.8f, D * 0.85f)));
            slamHit(P, 0.7f * (1 - u));
            // drag the claw back out of the crater, a shake to fling off the ink
            P[lz] += -0.25f * bump(t, 0, 0.6f); P[ly] += 0.35f * bump(t, 0.1f, 0.7f);
            P[lr] += Mathf.Sin(t * 26) * 0.18f * bump(t, 0.3f, 0.8f); P[lo] += 0.3f * bump(t, 0.3f, 0.8f);
            P[glowL] = 0;
        }
        // ---- barrage
        static void barrageTele(float[] P, float t, float D, BossAnimator A)
        {
            float u = eo(k01(t, 0, 0.5f));
            P[by_] += -0.22f * u; P[sp_] += -0.12f * u; P[bp] += -0.06f * u; P[bz] += -0.1f * u;
            // lids rattle with the pressure building inside
            float rat = u * k01(t, 0.15f, D);
            P[hA] += 0.07f * Mathf.Abs(Mathf.Sin(t * 31)) * rat; P[hB] += 0.07f * Mathf.Abs(Mathf.Sin(t * 29 + 1)) * rat;
            P[sy] += Mathf.Sin(t * 37) * 0.012f * rat;
            // pincer winds down and back (the lob), crusher plants
            P[rx] += 0.1f * u; P[ry] += -0.35f * u; P[rz] += -0.9f * u; P[rp] += -0.4f * u; P[ro] = mix(P[ro], 0.7f, u);
            P[lx] += -0.1f * u; P[ly] += -0.35f * u; P[lz] += 0.2f * u; P[lp] += -0.2f * u;
            P[ep] += 0.3f * u; P[splay] += 0.1f * u;
        }
        static void barrageAct(float[] P, float t, float D, BossAnimator A)
        {
            float tele = A.teleDur > 0 ? A.teleDur : 0.85f;
            var B = A.prm?.bT; bool hasB = B != null && B.Length > 0;
            int n = 0; float last = -1;
            int nt = hasB ? B.Length : (BARRELS[Mathf.Min(3, A.phaseNow)] > 0 ? BARRELS[Mathf.Min(3, A.phaseNow)] : 3);
            for (int i = 0; i < nt; i++)
            {
                float ti = hasB ? B[i] - tele : i * 0.26f;
                if (A.cross(ti)) A.evt("hatch", i % 2 == 1 ? "hatchB" : "hatchA", i);
                if (t >= ti - 0.05f) { n = i + 1; last = ti; }
            }
            float endT = hasB ? B[nt - 1] - tele : (nt - 1) * 0.26f;
            float tl = last < 0 ? 0 : t - last;
            float pump = bump(tl, 0, 0.24f) * (n > 0 && t < endT + 0.3f ? 1 : 0);
            float hold = 1 - sm(k01(t, endT + 0.2f, endT + 0.9f));
            P[by_] += -0.22f * hold + 0.18f * pump; P[sp_] += -0.12f * hold - 0.05f * pump; P[bp] += -0.06f * hold - 0.05f * pump; P[bz] += -0.1f * hold;
            P[sy] += 0.03f * pump;
            // each lid pops open on its barrel then falls back
            float lidA = 0, lidB = 0;
            for (int i = 0; i < nt; i++)
            {
                float ti = hasB ? B[i] - tele : i * 0.26f, dt0 = t - ti;
                if (dt0 < -0.02f || dt0 > 0.7f) continue;
                float o = dt0 < 0.05f ? eo(k01(dt0, -0.02f, 0.05f)) : 1 - sm(k01(dt0, 0.1f, 0.55f));
                if (i % 2 == 1) lidB = Mathf.Max(lidB, o); else lidA = Mathf.Max(lidA, o);
            }
            P[hA] += lidA; P[hB] += lidB;
            // pincer: one big overhead lob that "conducts" the volley, then waves with each pop
            float lob = sm(k01(t, 0, 0.28f)) * hold;
            P[rx] += mix(0.1f, 0.35f, lob) * hold; P[ry] += mix(-0.35f, 1.9f, lob) * hold; P[rz] += mix(-0.9f, 0.5f, lob) * hold; P[rp] += mix(-0.4f, 1.0f, lob) * hold; P[ro] = mix(P[ro], 0.8f - 0.5f * pump, hold);
            P[ry] += -0.35f * pump; P[rz] += 0.55f * pump; P[rp] += -0.75f * pump; P[ryw] += -0.2f * pump;
            P[lx] += -0.1f * hold; P[ly] += -0.35f * hold + 0.1f * pump; P[lz] += 0.2f * hold; P[lp] += -0.2f * hold;
            P[ep] += 0.35f * hold; P[splay] += 0.1f * hold; P[mouth] += 0.3f * pump;
        }
        static void barrageRec(float[] P, float t, float D, BossAnimator A)
        {
            float u = 1 - sm(k01(t, 0, Mathf.Min(0.6f, D)));
            P[by_] += -0.05f * u; P[sy] += -0.04f * bump(t, 0, 0.2f);
            if (A.cross(0.02f)) A.kickShell(0.4f);
        }
        // ---- sweep
        static void sweepTele(float[] P, float t, float D, BossAnimator A)
        {
            float u = eo(k01(t, 0, 0.6f));
            P[by_] += -0.28f * u; P[bz] += -0.35f * u; P[bp] += 0.05f * u; P[hp] += 0.1f * u;
            // claws spread wide to brace, siphon swells and glows
            P[lx] += 0.55f * u; P[lz] += -0.55f * u; P[lyw] += 0.4f * u; P[lo] = mix(P[lo], 0.4f, u);
            P[rx] += -0.55f * u; P[rz] += -0.5f * u; P[ryw] += -0.4f * u; P[ro] = mix(P[ro], 0.4f, u);
            float c = sm(k01(t, 0.05f, D)); P[cannon] = Mathf.Max(P[cannon], c * (0.8f + 0.2f * Mathf.Sin(t * 40)));
            P[sipP] += -0.08f * u + Mathf.Sin(t * 50) * 0.02f * c;
            A.aimBlend(P, 0.7f * u);
            P[splay] += 0.16f * u; P[ed] += 0.2f * u; P[steam] = Mathf.Max(P[steam], 0.3f * c);
        }
        static void sweepAct(float[] P, float t, float D, BossAnimator A)
        {
            P[by_] += -0.28f; P[bz] += -0.35f + 0.25f * eo(k01(t, 0, 0.2f)); P[bp] += 0.05f; P[hp] += 0.1f;
            P[lx] += 0.55f; P[lz] += -0.55f; P[lyw] += 0.4f; P[rx] += -0.55f; P[rz] += -0.5f; P[ryw] += -0.4f; P[lo] = 0.4f; P[ro] = 0.4f;
            P[cannon] = 1;
            // recoil buzz
            P[hp] += Mathf.Sin(t * 61) * 0.012f; P[hy] += Mathf.Sin(t * 53) * 0.01f; P[sy] += Mathf.Sin(t * 47) * 0.006f;
            A.aimBlend(P, 1);
            P[splay] += 0.16f; P[ed] += 0.25f; P[mouth] += 0.35f;
        }
        static void sweepRec(float[] P, float t, float D, BossAnimator A)
        {
            float u = 1 - sm(k01(t, 0, Mathf.Min(0.55f, D)));
            P[by_] += -0.28f * u; P[bz] += -0.1f * u; P[lx] += 0.55f * u; P[lz] += -0.55f * u; P[rx] += -0.55f * u; P[rz] += -0.5f * u;
            P[cannon] = Mathf.Max(0, 1 - k01(t, 0, 0.35f));
            A.aimBlend(P, u);
            // head shake: cough the nozzle clear
            P[hy] += Mathf.Sin(t * 22) * 0.14f * bump(t, 0.15f, 0.75f); P[sipP] += 0.25f * bump(t, 0.1f, 0.7f);
            P[steam] = Mathf.Max(P[steam], bump(t, 0, 0.8f));
        }
        // ---- charge
        static void chargeTele(float[] P, float t, float D, BossAnimator A)
        {
            float u = eo(k01(t, 0, 0.5f));
            // low crouch, nose down, claws locked forward like a ram, eyes narrowed; front-left leg paws the ground
            P[by_] += -0.55f * u; P[bp] += 0.2f * u; P[bz] += -0.3f * u; P[hp] += 0.1f * u;
            P[lx] += -1.0f * u; P[ly] += -0.2f * u; P[lz] += 0.2f * u; P[lyw] += -0.5f * u; P[lp] += -0.1f * u; P[lo] = mix(P[lo], 0.05f, u);
            P[rx] += 0.7f * u; P[ry] += -0.2f * u; P[ryw] += 0.45f * u; P[ro] = mix(P[ro], 0.05f, u);
            P[ed] += 0.35f * u; P[es] += -0.15f * u;
            P[paw] = sm(k01(t, 0.25f, 0.45f)) * (1 - sm(k01(t, D - 0.25f, D)));
            P[sy] += Mathf.Sin(t * 45) * 0.01f * k01(t, 0.4f, D); P[sr] += Mathf.Sin(t * 17) * 0.015f * k01(t, 0.4f, D);
            P[splay] += 0.15f * u;
        }
        static void chargeAct(float[] P, float t, float D, BossAnimator A)
        {
            P[by_] += -0.35f; P[bp] += 0.2f; P[hp] += 0.12f;
            P[lx] += -1.0f; P[ly] += -0.1f; P[lz] += 0.35f; P[lyw] += -0.5f; P[lo] = 0.05f;
            P[rx] += 0.7f; P[ry] += -0.1f; P[rz] += 0.2f; P[ryw] += 0.45f; P[ro] = 0.05f;
            P[ed] += 0.3f; P[mouth] += 0.4f;
        }
        static void chargeRec(float[] P, float t, float D, BossAnimator A)
        {
            // (no wall) skid to a stop and straighten up
            float s = bump(t, 0, 0.5f), u = 1 - sm(k01(t, 0.1f, Mathf.Min(0.8f, D)));
            P[by_] += -0.35f * u; P[bp] += 0.2f * u - 0.22f * s; P[bz] += -0.35f * s;
            P[lx] += -1.0f * u; P[lz] += 0.35f * u; P[lyw] += -0.5f * u; P[rx] += 0.7f * u; P[rz] += 0.2f * u; P[ryw] += 0.45f * u;
            P[splay] += 0.2f * s; P[slide] = Mathf.Max(P[slide], s * 0.5f);
            if (A.cross(0.02f)) A.kickShell(0.6f);
        }
        // ---- crablets
        static void crabletsTele(float[] P, float t, float D, BossAnimator A)
        {
            float u = eo(k01(t, 0, 0.5f));
            // rear squats (nose up), brood hatch strains
            P[bp] += -0.2f * u; P[by_] += -0.1f * u; P[bz] += 0.1f * u; P[sp_] += 0.06f * u;
            float r = u * k01(t, 0.2f, D);
            P[hC] += 0.09f * Mathf.Abs(Mathf.Sin(t * 27)) * r; P[sy] += Mathf.Sin(t * 39) * 0.015f * r; P[sr] += Mathf.Sin(t * 23) * 0.02f * r;
            P[ly] += 0.35f * u; P[ry] += 0.35f * u; P[lo] = mix(P[lo], 0.6f, u); P[ro] = mix(P[ro], 0.6f, u);
            P[ep] += -0.1f * u; P[ey] += Mathf.Sin(t * 5) * 0.2f * u;
        }
        static void crabletsAct(float[] P, float t, float D, BossAnimator A)
        {
            if (A.cross(0.02f)) { A.evt("crablets", "hatch", A.prm != null && A.prm.n > 0 ? A.prm.n : 3); A.kickShell(0.8f); }
            float o = eob(k01(t, 0, 0.14f));
            P[hC] += o * (1 - 0.1f * bump(t, 0.2f, 0.5f));
            // shake them out
            float sh = bump(t, 0.08f, D);
            P[sr] += Mathf.Sin(t * 34) * 0.1f * sh; P[br] += Mathf.Sin(t * 34 + 0.6f) * 0.05f * sh; P[sp_] += 0.1f + Mathf.Sin(t * 29) * 0.04f * sh;
            P[bp] += -0.28f; P[by_] += -0.12f + 0.08f * sh; P[bz] += 0.1f;
            P[ly] += 0.35f; P[ry] += 0.35f; P[lo] = 0.6f; P[ro] = 0.6f; P[mouth] += 0.4f * sh;
        }
        static void crabletsRec(float[] P, float t, float D, BossAnimator A)
        {
            float c = ei(k01(t, 0, 0.18f));
            P[hC] += 1 - c;
            if (A.cross(0.18f)) A.kickShell(0.6f);
            float u = 1 - sm(k01(t, 0.1f, Mathf.Min(0.6f, D)));
            P[bp] += -0.28f * u; P[by_] += -0.12f * u; P[ly] += 0.35f * u; P[ry] += 0.35f * u;
        }
        // ---- frenzy
        static void frenzyTele(float[] P, float t, float D, BossAnimator A)
        {
            float u = eo(k01(t, 0, 0.7f));
            // coil: twist against the spin, claws flung wide and open, cannon glowing
            P[byaw] += -0.55f * u; P[by_] += -0.35f * u; P[br] += 0.05f * u; P[bp] += 0.05f * u;
            P[lx] += 1.0f * u; P[ly] += 0.5f * u; P[lz] += -0.9f * u; P[lyw] += 0.9f * u; P[lo] = mix(P[lo], 1, u);
            P[rx] += -1.0f * u; P[ry] += 0.5f * u; P[rz] += -0.9f * u; P[ryw] += -0.9f * u; P[ro] = mix(P[ro], 1, u);
            P[cannon] = Mathf.Max(P[cannon], sm(k01(t, 0.2f, D)) * 0.7f);
            P[sy] += Mathf.Sin(t * 40) * 0.015f * k01(t, 0.3f, D); P[ed] += 0.2f * u;
        }
        static void frenzyAct(float[] P, float t, float D, BossAnimator A)
        {
            float u = 1 - sm(k01(t, D - 0.3f, D)) * 0.5f;
            // the sim spins the root (params.spin); otherwise the body thrashes back and forth on its own
            bool rootSpin = Mathf.Abs(A.yawRate) > 1.2f;
            float unwind = 1 - eo(k01(t, 0, 0.25f));
            P[byaw] += -0.55f * unwind + (rootSpin ? 0 : Mathf.Sin(t * 7.5f) * 0.9f * k01(t, 0, 0.3f));
            P[by_] += -0.3f + Mathf.Abs(Mathf.Sin(t * 9)) * 0.08f; P[br] += (rootSpin ? -0.09f * Mathf.Sign(A.yawRate) : 0) + Mathf.Sin(t * 9) * 0.03f;
            P[lx] += 1.1f * u; P[ly] += 0.4f * u + Mathf.Sin(t * 13) * 0.2f; P[lz] += -0.8f * u; P[lyw] += 0.9f * u; P[lo] = 0.7f + 0.3f * Mathf.Sin(t * 17);
            P[rx] += -1.1f * u; P[ry] += 0.4f * u + Mathf.Sin(t * 13 + 2) * 0.2f; P[rz] += -0.8f * u; P[ryw] += -0.9f * u; P[ro] = 0.7f + 0.3f * Mathf.Sin(t * 15);
            P[cannon] = 1; P[mouth] += 0.6f; P[sipY] += Mathf.Sin(t * 11) * 0.3f;
            P[sy] += Mathf.Sin(t * 43) * 0.012f;
        }
        static void frenzyRec(float[] P, float t, float D, BossAnimator A)
        {
            float u = 1 - sm(k01(t, 0, 0.6f));
            P[by_] += -0.3f * u; P[lx] += 1.1f * u; P[lz] += -0.8f * u; P[rx] += -1.1f * u; P[rz] += -0.8f * u;
            P[cannon] = Mathf.Max(0, 1 - k01(t, 0, 0.3f));
        }

        static Clip clipFor(string move, string ph)
        {
            switch (move + ":" + ph)
            {
                case "slam:tele": return slamTele; case "slam:act": return slamAct; case "slam:rec": return slamRec;
                case "barrage:tele": return barrageTele; case "barrage:act": return barrageAct; case "barrage:rec": return barrageRec;
                case "sweep:tele": return sweepTele; case "sweep:act": return sweepAct; case "sweep:rec": return sweepRec;
                case "charge:tele": return chargeTele; case "charge:act": return chargeAct; case "charge:rec": return chargeRec;
                case "crablets:tele": return crabletsTele; case "crablets:act": return crabletsAct; case "crablets:rec": return crabletsRec;
                case "frenzy:tele": return frenzyTele; case "frenzy:act": return frenzyAct; case "frenzy:rec": return frenzyRec;
            }
            return null;
        }

        // stun: optional wall bonk, collapse nose-up with the belly out, legs splayed, eyes spiralling
        static void stunClip(float[] P, float t, float D, BossAnimator A)
        {
            bool bonk = A.stunKind == "bonk";
            float t0 = bonk ? 0.34f : 0.12f;
            if (bonk)
            {
                if (A.cross(0)) { A.impact("mouth", 1.2f); A.kickShell(1.4f); A.evt("bonk", "mouth", 1); }
                float j = bump(t, 0, 0.42f);
                P[bz] += -0.75f * j; P[bp] += -0.3f * j; P[by_] += 0.25f * j; P[ed] += 0.8f * j; P[mouth] += 0.6f * j;
            }
            float c = eo(k01(t, t0, t0 + 0.55f));
            if (A.cross(t0 + 0.5f)) { A.impact("belly", 0.7f); A.kickShell(0.7f); }
            P[by_] += -1.05f * c; P[bp] += -0.28f * c; P[bz] += -0.25f * c;
            P[splay] += 0.45f * c; P[slide] = Mathf.Max(P[slide], c < 1 ? 1 : 0.2f);
            // limp claws resting on the floor
            P[lx] += 0.35f * c; P[ly] += -0.2f * c; P[lz] += -0.25f * c; P[lp] += -0.3f * c; P[lo] = mix(P[lo], 0.45f, c);
            P[rx] += -0.35f * c; P[ry] += -0.35f * c; P[rz] += -0.3f * c; P[rp] += -0.25f * c; P[ro] = mix(P[ro], 0.5f, c);
            // dazed sway + eye stalks circling
            float w = k01(t, t0 + 0.3f, t0 + 0.9f), s = t * 2.6f;
            P[br] += Mathf.Sin(s) * 0.05f * w; P[bp] += Mathf.Cos(s) * 0.035f * w; P[hr] += Mathf.Sin(s + 1) * 0.08f * w;
            P[ey] += Mathf.Sin(s * 1.3f) * 0.35f * w; P[ep] += Mathf.Cos(s * 1.3f) * 0.25f * w - 0.1f * c; P[es] += 0.25f * c; P[ed] += 0.35f * c;
            P[mouth] += 0.45f * c + 0.1f * Mathf.Sin(t * 3); P[belly] = Mathf.Max(P[belly], c); P[bellyOut] += c;
            P[sipP] += 0.3f * c;
        }
        // after a stun: shake it off and stand
        static void recoverClip(float[] P, float t, float D, BossAnimator A)
        {
            float u = 1 - eo(k01(t, 0, 0.7f));
            P[by_] += -0.7f * u; P[bp] += -0.15f * u; P[splay] += 0.3f * u; P[slide] = Mathf.Max(P[slide], u);
            float sh = bump(t, 0.35f, 1.0f);
            P[hy] += Mathf.Sin(t * 24) * 0.2f * sh; P[br] += Mathf.Sin(t * 24 + 0.8f) * 0.06f * sh; P[sr] += Mathf.Sin(t * 24 + 1.6f) * 0.06f * sh;
            P[ey] += Mathf.Sin(t * 24 + 0.4f) * 0.25f * sh; P[belly] = Mathf.Max(P[belly], u);
        }
        static void roarClip(float[] P, float t, float D, BossAnimator A)
        {
            float k = D > 0 ? D / 1.9f : 1, T = t / k;
            float an = eo(k01(T, 0, 0.32f)) * (1 - k01(T, 0.32f, 0.5f));
            float up = eob(k01(T, 0.35f, 0.72f)) * (1 - sm(k01(T, 1.45f, 1.9f)));
            if (A.cross(0.38f * k)) { A.evt("roar", "mouth", 1); A.kickShell(0.8f); }
            P[by_] += -0.3f * an + 0.38f * up; P[bp] += 0.08f * an - 0.36f * up; P[bz] += -0.15f * up; P[hp] += 0.15f * an - 0.25f * up;
            P[lx] += 0.6f * up - 0.3f * an; P[ly] += 1.9f * up - 0.3f * an; P[lz] += -1.0f * up; P[lp] += 1.2f * up; P[lyw] += 0.6f * up; P[lo] = mix(P[lo], 1, up);
            P[rx] += -0.6f * up + 0.3f * an; P[ry] += 1.8f * up - 0.3f * an; P[rz] += -0.9f * up; P[rp] += 1.2f * up; P[ryw] += -0.6f * up; P[ro] = mix(P[ro], 1, up);
            P[mouth] += up; P[mand] += up; P[ep] += 0.45f * up; P[es] += 0.35f * up;
            float vib = up * k01(T, 0.45f, 0.6f);
            P[sy] += Mathf.Sin(t * 57) * 0.02f * vib; P[sr] += Mathf.Sin(t * 43) * 0.02f * vib; P[lr] += Mathf.Sin(t * 31) * 0.1f * vib; P[rr] += Mathf.Sin(t * 29) * 0.1f * vib;
            P[splay] += 0.1f * up; P[steam] = Mathf.Max(P[steam], bump(T, 0.4f, 1.6f));
            P[cannon] = Mathf.Max(P[cannon], 0.2f * up);
        }
        static void introClip(float[] P, float t, float D, BossAnimator A)
        {
            float k = D > 0 ? D / 3.4f : 1, T = t / k;
            // underground → burst → airborne → land → shake off → roar → settle
            if (A.cross(0.5f * k)) A.evt("burst", "shellTop", 1);
            if (A.cross(1.08f * k)) { A.impact("body", 1.2f); A.kickShell(1.2f); A.resetFeet = true; }
            if (A.cross(2.15f * k)) { A.evt("roar", "mouth", 1); A.kickShell(0.6f); }
            float byv;
            if (T < 0.5f) byv = -6.5f;
            else if (T < 0.86f) { float u = k01(T, 0.5f, 0.86f); byv = mix(-6.5f, 0.7f, eo(u)); }
            else if (T < 1.08f) { float u = k01(T, 0.86f, 1.08f); byv = mix(0.7f, -0.5f, ei(u)); }
            else byv = -0.5f * (1 - eo(k01(T, 1.08f, 1.6f)));
            P[by_] += byv;
            float air = k01(T, 0.5f, 0.6f) * (1 - k01(T, 1.0f, 1.12f));
            P[bp] += -0.45f * air + 0.12f * bump(T, 1.05f, 1.5f);
            P[curl] = Mathf.Max(P[curl], T < 1.0f ? 1 : 1 - k01(T, 1.0f, 1.1f));
            P[lo] = mix(P[lo], 1, air); P[ro] = mix(P[ro], 1, air); P[ly] += 0.8f * air; P[ry] += 0.8f * air; P[lx] += 0.4f * air; P[rx] += -0.4f * air;
            // dog-shake
            float sh = bump(T, 1.2f, 2.05f), s = T * 30;
            P[br] += Mathf.Sin(s) * 0.11f * sh; P[sr] += Mathf.Sin(s - 0.9f) * 0.13f * sh; P[byaw] += Mathf.Sin(s + 0.5f) * 0.06f * sh; P[hy] += Mathf.Sin(s + 1.3f) * 0.15f * sh;
            P[ey] += Mathf.Sin(s + 2) * 0.3f * sh; P[ed] += 0.4f * sh;
            // roar pose
            float up = eob(k01(T, 2.05f, 2.35f)) * (1 - sm(k01(T, 2.95f, 3.4f)));
            P[by_] += 0.3f * up; P[bp] += -0.3f * up; P[hp] += -0.2f * up;
            P[lx] += 0.6f * up; P[ly] += 1.8f * up; P[lz] += -1.0f * up; P[lp] += 1.2f * up; P[lyw] += 0.6f * up; P[lo] = mix(P[lo], 1, up);
            P[rx] += -0.6f * up; P[ry] += 1.7f * up; P[rz] += -0.9f * up; P[rp] += 1.2f * up; P[ryw] += -0.6f * up; P[ro] = mix(P[ro], 1, up);
            P[mouth] += up; P[mand] += up; P[ep] += 0.4f * up; P[es] += 0.3f * up;
            P[sy] += Mathf.Sin(t * 57) * 0.02f * up;
            P[slide] = Mathf.Max(P[slide], T < 1.2f ? 1 : 0);
        }
        static void deadClip(float[] P, float t, float D, BossAnimator A)
        {
            // stagger → collapse → shell bursts (ink geyser) → X eyes, twitching legs
            float st = bump(t, 0, 0.9f);
            P[bz] += -0.35f * st; P[bp] += -0.2f * st; P[br] += 0.1f * Mathf.Sin(t * 7) * st; P[by_] += 0.1f * st;
            P[ly] += 1.2f * st; P[lz] += -0.6f * st; P[lp] += 0.8f * st; P[lo] = mix(P[lo], 1, st); P[ry] += 1.0f * st; P[rp] += 0.6f * st; P[ro] = mix(P[ro], 1, st);
            P[mouth] += st; P[ed] += 0.4f * st;
            float c = eo(k01(t, 0.75f, 1.45f));
            if (A.cross(1.4f)) { A.impact("body", 1.4f); A.kickShell(1.2f); }
            if (A.cross(1.9f)) { A.evt("geyser", "shellTop", 1); A.kickShell(1.6f); }
            P[by_] += -1.55f * c; P[bp] += 0.12f * c; P[br] += 0.14f * c; P[bz] += -0.2f * c;
            P[splay] += 0.6f * c; P[slide] = Mathf.Max(P[slide], t > 0.7f ? 1 : 0);
            P[lx] += 0.5f * c; P[ly] += -0.55f * c; P[lp] += -0.4f * c; P[lyw] += 0.3f * c; P[lo] = mix(P[lo], 0.6f, c);
            P[rx] += -0.5f * c; P[ry] += -0.6f * c; P[rp] += -0.4f * c; P[ryw] += -0.3f * c; P[ro] = mix(P[ro], 0.6f, c);
            P[ed] += 0.9f * c; P[es] += 0.5f * c; P[ep] += -0.5f * c; P[hp] += 0.2f * c;
            float b = k01(t, 1.9f, 2.1f);
            P[hA] += eob(b) * 1.1f; P[hB] += eob(k01(t, 1.95f, 2.15f)) * 1.05f; P[hC] += eob(k01(t, 1.92f, 2.12f)) * 1.1f;
            P[curl] = Mathf.Max(P[curl], 0.5f * k01(t, 2.2f, 4.0f));
            // last twitches
            float tw = k01(t, 2.2f, 3.0f) * (1 - k01(t, 4.5f, 6));
            P[lo] += Mathf.Max(0, Mathf.Sin(t * 9) - 0.7f) * 0.8f * tw; P[curl] += Mathf.Max(0, Mathf.Sin(t * 5.3f + 1) - 0.8f) * 0.6f * tw;
            P[belly] = Mathf.Max(P[belly], c * (1 - k01(t, 2.0f, 4.0f)));
        }
    }
}
