// props.js spinners (AC condenser fans, turbine vents, Saltpan's wind-pump wheel): PropKit.update's `ud.axis` branch —
// per instance, matrix = base × makeRotation{Y|Z}(time × speed + phase). StageLoader keeps "props:spin:*" one object
// per instance at its base pose (under the three-space root, so the rotation is three's own matrix); this turns each one.
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave.World
{
    public class StageSpin : MonoBehaviour
    {
        readonly List<Transform> parts = new List<Transform>();
        readonly List<Quaternion> baseRot = new List<Quaternion>();
        float[] recs;   // per instance: speed (rad/s), phase (rad)
        Vector3 axis;

        public void init(float[] spin, string axisName, IEnumerable<Transform> instances)
        {
            recs = spin;
            axis = axisName == "z" ? Vector3.forward : Vector3.up;
            foreach (var t in instances) { parts.Add(t); baseRot.Add(t.localRotation); }
            apply(Time.time);
        }

        void Update() => apply(Time.time);

        void apply(float time)
        {
            for (int i = 0; i < parts.Count && (i + 1) * 2 <= recs.Length; i++)
            {
                float a = time * recs[i * 2] + recs[i * 2 + 1];
                parts[i].localRotation = baseRot[i] * Quaternion.AngleAxis(a * Mathf.Rad2Deg, axis);
            }
        }
    }
}
