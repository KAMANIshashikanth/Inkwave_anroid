// fx.js beams (BEAM_VERT / BEAM_FRAG): mode 0 an ink geyser column (spawn flash, slam, super-jump launch), mode 1 an
// immediate light pillar (the super-jump landing marker). An open cylinder (24 × 7 segments, y 0..1) drawn with
// Graphics.RenderMeshInstanced; per-instance arrays aPosR (three-space base, radius), aColA, aMisc (x t, y height,
// z seed, w mode).
Shader "Inkwave/Fx/FxBeam"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+18" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "FxCommon.hlsl"

            UNITY_INSTANCING_BUFFER_START(Beam)
                UNITY_DEFINE_INSTANCED_PROP(float4, aPosR)
                UNITY_DEFINE_INSTANCED_PROP(float4, aColA)
                UNITY_DEFINE_INSTANCED_PROP(float4, aMisc)
            UNITY_INSTANCING_BUFFER_END(Beam)

            struct A { float3 position : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; float h : TEXCOORD2; float4 col : TEXCOORD3; float4 misc : TEXCOORD4; };

            V vert(A i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 posR = UNITY_ACCESS_INSTANCED_PROP(Beam, aPosR);
                float4 colA = UNITY_ACCESS_INSTANCED_PROP(Beam, aColA);
                float4 misc = UNITY_ACCESS_INSTANCED_PROP(Beam, aMisc);
                V o;
                float h = i.position.y;   // 0..1
                float bulge = misc.w > 0.5 ? 1.0 : 1.0 + 0.25 * sin(h * 9.0 + misc.z * 10.0 - misc.x * 30.0) * (1.0 - h);
                float taper = misc.w > 0.5 ? lerp(1.0, 0.8, h) : lerp(1.0, 0.55, h);
                float3 wp = posR.xyz + float3(i.position.x * posR.w * bulge * taper, h * misc.y, i.position.z * posR.w * bulge * taper);
                o.n = normalize(float3(i.position.x, 0.0, i.position.z));
                o.w = wp; o.h = h; o.col = colA; o.misc = misc;
                o.pos = iwClip3(wp);
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float3 V3 = normalize(iwCamPos3() - i.w);
                float3 n = normalize(i.n);
                float facing = abs(dot(n, V3));
                float ang = atan2(n.z, n.x);
                float rim = pow(max(1.0 - facing, 0.0), 1.5);
                float a; float3 col;
                if (i.misc.w > 0.5)
                {
                    float streak = fxNoise(float2(ang * 3.0 + i.misc.z * 13.0, i.h * 7.0 - _FxTime * 2.6));
                    a = (0.12 + 0.55 * rim) * (0.45 + 0.75 * streak) * smoothstep(1.0, 0.25, i.h) * smoothstep(0.0, 0.04, i.h);
                    col = i.col.rgb * (1.1 + 0.8 * streak) + 1.2 * pow(streak, 4.0) * (1.0 - i.h);
                }
                else
                {
                    float streak = fxNoise(float2(ang * 3.0 + i.misc.z * 13.0, i.h * 5.0 - i.misc.x * 9.0));
                    a = (0.3 + 0.7 * rim) * (0.45 + 0.8 * streak);
                    a *= smoothstep(1.0, 0.4, i.h) * smoothstep(0.0, 0.05, i.h);
                    col = i.col.rgb * (1.0 + 0.9 * streak) + 3.2 * pow(streak, 5.0) * (1.0 - i.h) * (1.0 - i.misc.x);
                }
                return float4(col, saturate(a * i.col.a));
            }
            ENDHLSL
        }
    }
}
