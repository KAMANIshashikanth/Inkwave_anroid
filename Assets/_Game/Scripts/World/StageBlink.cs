// props.js blinking lamps (crane warning lights, buoy lamps, LEDs): PropKit.update's `ud.blink` branch — per instance
// s = 0.5 + 0.5 sin(time × rate × 2π + phase), k = smoothstep, on = k > 0.6 ? 1 : k / 0.6 × 0.25, colour × (lo + (hi − lo) × on).
// StageLoader keeps "props:blink" one object per instance; this drives each one's _InstColor (Inkwave/Prop, unlit).
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave.World
{
    public class StageBlink : MonoBehaviour
    {
        readonly List<MeshRenderer> lamps = new List<MeshRenderer>();
        float[] recs;   // per lamp: r, g, b (linear), rate, phase, lo, hi
        MaterialPropertyBlock mpb;
        static readonly int InstColor = Shader.PropertyToID("_InstColor");

        public void init(float[] blink, IEnumerable<MeshRenderer> renderers)
        {
            recs = blink;
            lamps.AddRange(renderers);
            mpb = new MaterialPropertyBlock();
            apply(Time.time);
        }

        void Update() => apply(Time.time);

        void apply(float time)
        {
            const float TAU = Mathf.PI * 2;
            for (int i = 0; i < lamps.Count && (i + 1) * 7 <= recs.Length; i++)
            {
                int q = i * 7;
                float s = 0.5f + 0.5f * Mathf.Sin(time * recs[q + 3] * TAU + recs[q + 4]);
                float k = s * s * (3 - 2 * s), on = k > 0.6f ? 1 : k / 0.6f * 0.25f;
                float m = recs[q + 5] + (recs[q + 6] - recs[q + 5]) * on;
                mpb.SetVector(InstColor, new Vector4(recs[q] * m, recs[q + 1] * m, recs[q + 2] * m, 1));
                lamps[i].SetPropertyBlock(mpb);
            }
        }
    }
}
