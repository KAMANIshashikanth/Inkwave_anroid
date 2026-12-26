// fx.js motes (MOTE_VERT / MOTE_FRAG): sunlit dust / sea-salt specks drifting around the camera, fully GPU-animated (no
// CPU cost). A static quad mesh: POSITION = corner (−0.5..0.5), TEXCOORD0 = aSeed (4 randoms). Additive.
Shader "Inkwave/Fx/Mote"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+21" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite Off
            Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "FxCommon.hlsl"

            float uBox;
            float4 uWind, uMoteCol;

            struct A { float3 corner : POSITION; float4 seed : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float a : TEXCOORD1; };

            V vert(A i)
            {
                V o;
                float uTime = _FxTime;
                float3 cam = iwCamPos3();
                float4 s = i.seed;
                float3 base = s.xyz * uBox + uWind.xyz * uTime * (0.55 + s.w * 0.9);
                base += float3(sin(uTime * 0.71 + s.w * 40.0), sin(uTime * 0.53 + s.x * 30.0) * 0.6, cos(uTime * 0.61 + s.y * 25.0)) * 0.3;
                float3 rel = iwMod3(base - cam + 0.5 * uBox, uBox) - 0.5 * uBox;
                float3 wp = cam + rel;
                float d = length(rel);
                float a = smoothstep(0.35, 1.3, d) * (1.0 - smoothstep(uBox * 0.28, uBox * 0.5, d));
                float3 Vd = rel / max(d, 1e-3);
                float fwd = pow(max(dot(Vd, normalize(_FxSunDir.xyz)), 0.0), 4.0);
                a *= 0.16 + 1.5 * fwd;
                a *= 0.55 + 0.45 * sin(uTime * (1.3 + s.w * 3.0) + s.x * 50.0);
                a *= smoothstep(-0.2, 0.4, wp.y);
                float size = lerp(0.011, 0.03, s.w * s.w);
                wp += (iwCamRight3() * i.corner.x + iwCamUp3() * i.corner.y) * size * 2.0;
                o.uv = i.corner.xy * 2.0;
                o.a = a;
                o.pos = iwClip3(wp);
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float r = length(i.uv);
                float g = pow(max(1.0 - r, 0.0), 2.4);
                if (g * i.a < 0.002) discard;
                return float4(uMoteCol.rgb * g * i.a, 1.0);
            }
            ENDHLSL
        }
    }
}
