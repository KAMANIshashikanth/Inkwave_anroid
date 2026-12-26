// Port of paint.js FLOOD_VS / FLOOD_FS (Zone Control region floods): one quad per face the region's cells lie on
// (their cell bounds + a cell, in atlas space), carrying the world position (three space). A texel is flooded when it
// passes the region's own cell test — inside one of its outlines and within [y0, y1] — and the front (r0 < r ≤ r1 from
// the centre) is crossing it this frame. Pass 0 inks (blends like a splat: RGB over, A max), pass 1 wipes to bare floor.
Shader "Hidden/Inkwave/PaintFlood"
{
    SubShader
    {
        ZTest Always ZWrite Off Cull Off
        HLSLINCLUDE
        #include "UnityCG.cginc"
        #define MAXV 64
        #define MAXP 6
        float4 _Poly[MAXV];      // xy = outline vertex (x, z)
        float _Part[MAXP + 1];   // part starts (vertex index), part[parts] = end
        float _Parts;
        float4 _FY;              // x y0, y y1 (floor heights that count)
        float4 _FC;              // xy front centre (x, z), zw this frame's band r0 < r <= r1
        float _Team;             // 0 | 1, or -1 = wipe
        struct A { float3 pos : POSITION; float3 w : TEXCOORD0; };
        struct V { float4 pos : SV_POSITION; float3 w : TEXCOORD0; };
        V vert(A i)
        {
            V o;
            o.pos = float4(i.pos.xy, 0.5, 1.0);
        #if UNITY_UV_STARTS_AT_TOP
            o.pos.y = -o.pos.y;   // atlas rows are addressed bottom-up (GL convention) on every platform
        #endif
            o.w = i.w;
            return o;
        }
        float hsh(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        float vnoise(float2 p)
        {
            float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(hsh(i), hsh(i + float2(1, 0)), f.x), lerp(hsh(i + float2(0, 1)), hsh(i + float2(1, 1)), f.x), f.y);
        }
        bool inRegion(float3 w)
        {
            if (w.y < _FY.x || w.y > _FY.y) return false;
            float r = length(w.xz - _FC.xy);
            if (r <= _FC.z || r > _FC.w) return false;
            bool inside = false;
            [loop] for (int p = 0; p < MAXP; p++)
            {
                if (p >= (int)_Parts) break;
                int a = (int)_Part[p], b = min((int)_Part[p + 1], MAXV);
                bool c = false;
                int j = b - 1;
                [loop] for (int k = 0; k < MAXV; k++)
                {
                    int i = a + k;
                    if (i >= b) break;
                    float2 P = _Poly[i].xy, Q = _Poly[j].xy;
                    if ((P.y > w.z) != (Q.y > w.z) && w.x < (Q.x - P.x) * (w.z - P.y) / (Q.y - P.y) + P.x) c = !c;
                    j = i;
                }
                if (c) { inside = true; break; }
            }
            return inside;
        }
        ENDHLSL

        // 0: ink — fresh (wet) ink with a soft, blotchy tone field so the flood isn't one flat sheet
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One One
            BlendOp Add, Max
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            float4 frag(V i) : SV_Target
            {
                if (!inRegion(i.w)) discard;
                float tone = saturate(0.5 + 0.6 * (vnoise(i.w.xz * 0.6) - 0.5) + 0.3 * (vnoise(i.w.xz * 1.9 + 7.0) - 0.5));
                return float4(_Team, 1.0, tone, 1.0);
            }
            ENDHLSL
        }
        // 1: wipe — bare floor, written straight
        Pass
        {
            Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            float4 frag(V i) : SV_Target
            {
                if (!inRegion(i.w)) discard;
                return 0;
            }
            ENDHLSL
        }
    }
}
