// Port of the constants + small math of src/boss/bossModelGeo.js that the animator and the simulation use (the geometry
// itself is baked: Tools/bake/boss.mjs → Resources/Boss). Everything is in the boss model's three space (feet at y = 0,
// facing +Z). three ↔ Unity: quaternion products and v.applyQuaternion(q) match (q * v); three's Euler 'YXZ' is
// Quaternion.Euler(x°, y°, z°); setFromAxisAngle → AngleAxis; makeBasis → matrix columns.
using UnityEngine;

namespace Inkwave.Boss
{
    public static class BossGeo
    {
        public static readonly Vector3 UP = Vector3.up;
        public static Quaternion euler(float x, float y, float z) => Quaternion.Euler(x * Mathf.Rad2Deg, y * Mathf.Rad2Deg, z * Mathf.Rad2Deg);   // three 'YXZ'
        public static Quaternion axis(Vector3 a, float ang) => Quaternion.AngleAxis(ang * Mathf.Rad2Deg, a);

        // container: centre, pitch, half length / width / height; MC = container local → model
        public static readonly Vector3 CONT_POS = new Vector3(0, 3.0f, -1.3f);
        public const float CONT_PITCH = 0.12f, CONT_HL = 3.03f, CONT_HW = 1.22f, CONT_HH = 1.3f;
        public static readonly Matrix4x4 MC = Matrix4x4.TRS(CONT_POS, euler(CONT_PITCH, 0, 0), Vector3.one);
        public static Vector3 cont(float x, float y, float z) => MC.MultiplyPoint3x4(new Vector3(x, y, z));

        public const float DACTYL = 0.74f;
        public class Leg { public float side, l1, l2, ld; public Vector3 hip, cox, foot, outDir, ankle, knee, side0; }
        public class Arm { public string name; public bool crusher; public Vector3 S, E, W, D, U, pole, side0; public float lu, lf; }
        public static readonly Leg[] LEGS = new Leg[6];
        public static readonly Arm[] ARMS = new Arm[2];

        // HEAD
        public static readonly Vector3 HEAD_PIVOT = new Vector3(0, 2.25f, 1.55f), HEAD_CARA = new Vector3(0, 2.3f, 2.3f);
        public static readonly Vector3[] HEAD_STALK = { new Vector3(0.38f, 2.82f, 2.9f), new Vector3(0.52f, 3.24f, 3.02f), new Vector3(0.64f, 3.64f, 3.1f) };
        public static readonly Vector3 HEAD_SIPHON = new Vector3(0, 1.98f, 3.0f), HEAD_NOZZLE = new Vector3(0, 2.0f, 3.36f), HEAD_NOZZLE_TIP = new Vector3(0, 2.0f, 4.2f), HEAD_MOUTH = new Vector3(0, 1.66f, 3.14f);
        // BODY
        public static readonly Vector3 BODY_PIVOT = new Vector3(0, 2.1f, 0.7f);

        /** the ankle point for a foot: the dactyl stands steep, tip slightly outboard */
        public static Vector3 ankleFor(Vector3 foot, Vector3 outDir, float ld) => foot - outDir * (ld * 0.3f) + UP * (ld * 0.954f);
        public static Vector3 legPole(Vector3 outDir) => UP + outDir * 0.35f;

        static BossGeo()
        {
            Vector3 hipM = cont(0.92f, -0.55f, 0.9f), hipR = cont(0.92f, -0.5f, -1.4f);
            var LL = new (Vector3 hip, Vector3 cox, Vector3 foot, float l1, float l2)[]
            {
                (new Vector3(0.92f, 1.75f, 1.7f), new Vector3(1.26f, 1.75f, 1.88f), new Vector3(3.05f, 0, 3.55f), 1.8f, 1.85f),
                (hipM, new Vector3(1.48f, hipM.y, hipM.z), new Vector3(4.0f, 0, 0.3f), 2.1f, 2.1f),
                (hipR, new Vector3(1.48f, hipR.y, hipR.z), new Vector3(3.8f, 0, -3.45f), 2.15f, 2.2f),
            };
            int k = 0;
            foreach (float s in new[] { 1f, -1f })
                foreach (var L in LL)
                {
                    Vector3 m(Vector3 v) => new Vector3(v.x * s, v.y, v.z);
                    var leg = new Leg { side = s, hip = m(L.hip), cox = m(L.cox), foot = m(L.foot), l1 = L.l1, l2 = L.l2, ld = DACTYL };
                    leg.outDir = new Vector3(leg.foot.x - leg.cox.x, 0, leg.foot.z - leg.cox.z).normalized;
                    leg.ankle = ankleFor(leg.foot, leg.outDir, leg.ld);
                    ik2(leg.cox, leg.ankle, leg.l1, leg.l2, legPole(leg.outDir), out leg.knee, out _);
                    leg.side0 = Vector3.Cross(UP, leg.outDir).normalized;
                    LEGS[k++] = leg;
                }
            ARMS[0] = new Arm { name = "L", crusher = true, S = new Vector3(0.84f, 1.81f, 2.62f), E = new Vector3(1.9f, 1.25f, 3.3f), W = new Vector3(2.02f, 1.05f, 4.3f), D = new Vector3(0.06f, -0.2f, 1).normalized, U = new Vector3(-0.04f, 1, 0.2f).normalized, pole = new Vector3(1, -0.6f, 0.1f).normalized };
            ARMS[1] = new Arm { name = "R", crusher = false, S = new Vector3(-0.84f, 1.85f, 2.62f), E = new Vector3(-1.75f, 1.7f, 3.35f), W = new Vector3(-1.8f, 1.6f, 4.3f), D = new Vector3(-0.03f, -0.06f, 1).normalized, U = new Vector3(0.02f, 1, 0.06f).normalized, pole = new Vector3(-1, -0.5f, 0.1f).normalized };
            foreach (var A in ARMS) { A.lu = Vector3.Distance(A.S, A.E); A.lf = Vector3.Distance(A.E, A.W); A.side0 = Vector3.Cross(A.W - A.S, A.pole).normalized; }
        }

        /** rotation q with q·a0 = a1 and q·(s0 ⟂ a0) = (s1 ⟂ a1) — maps a rest frame (dir, side) onto a posed one */
        public static Quaternion frameQuat(Vector3 a0, Vector3 s0, Vector3 a1, Vector3 s1)
        {
            Vector3 e1 = a0.normalized, e2 = s0 - e1 * Vector3.Dot(s0, e1);
            if (e2.sqrMagnitude < 1e-10f) e2 = new Vector3(0, 1, 0) - e1 * e1.y;
            e2.Normalize(); var e3 = Vector3.Cross(e1, e2);
            Vector3 f1 = a1.normalized, f2 = s1 - f1 * Vector3.Dot(s1, f1);
            if (f2.sqrMagnitude < 1e-10f) f2 = new Vector3(0, 1, 0) - f1 * f1.y;
            f2.Normalize(); var f3 = Vector3.Cross(f1, f2);
            var R0 = Matrix4x4.identity; R0.SetColumn(0, e1); R0.SetColumn(1, e2); R0.SetColumn(2, e3);
            var R1 = Matrix4x4.identity; R1.SetColumn(0, f1); R1.SetColumn(1, f2); R1.SetColumn(2, f3);
            return (R1 * R0.transpose).rotation;
        }

        /** two-bone IK: joint K from root H toward target A with segment lengths l1, l2 bending toward `pole`; reachA = the
         *  reachable target. Returns reach 0…1+ */
        public static float ik2(Vector3 H, Vector3 A, float l1, float l2, Vector3 pole, out Vector3 K, out Vector3 reachA)
        {
            var d = A - H; float dist = d.magnitude;
            float reach = dist / (l1 + l2);
            float mx = (l1 + l2) * 0.9995f, mn = Mathf.Abs(l1 - l2) + 1e-3f;
            if (dist < 1e-6f) { d = new Vector3(0, -1, 0); dist = mn; }
            d /= dist; float dc = Mathf.Min(mx, Mathf.Max(mn, dist));
            reachA = H + d * dc;
            float a = (l1 * l1 - l2 * l2 + dc * dc) / (2 * dc), h = Mathf.Sqrt(Mathf.Max(0, l1 * l1 - a * a));
            var c = pole - d * Vector3.Dot(pole, d);
            if (c.sqrMagnitude < 1e-8f) c = new Vector3(0, 1, 0) - d * d.y;
            c.Normalize();
            K = H + d * a + c * h;
            return reach;
        }
    }
}
