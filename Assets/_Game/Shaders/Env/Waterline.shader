// Port of environment.js STRIP_VERT / STRIP_FRAG — the marina waterline strips (Lockgate, Halyard): thin quads 1.2 cm
// proud of every level face standing in / just over the water, drawn with blend (ONE, SRC_ALPHA): out = src.rgb + dst × src.a.
//   rgb = reflected-sun caustics: the moving filament network at the water spot whose mirrored sunlight lands on this
//         point (looked up in the shadow map there: no light from shaded water), weighted by how squarely the face meets
//         the reflected light, softened with height, tinted by the face albedo
//   a   = wet band on hulls: darker just above the bobbing waterline, freshest right at the line
// The strip mesh comes from the stage bake (object "WaterlineStrips", aInfo in TEXCOORD1: rgb face albedo (linear),
// a kind 0 slab fascia / underside, 1 hull in the water). Three space throughout; uSunDir / uSunLight / uStripK are
// globals (World/StageEnvironment.cs), uTime = _StageTime.
Shader "Inkwave/Env/Waterline"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One SrcAlpha, Zero One
            ZWrite Off
            Offset -1, -4
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EnvCommon.hlsl"
            float4 uSunLight, uStripK;   // uStripK: x caustic strength, y wet-band darkening

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 info : TEXCOORD1; };
            struct V { float4 positionCS : SV_POSITION; float3 P : TEXCOORD0; float3 Pw : TEXCOORD1; float3 N : TEXCOORD2; float4 info : TEXCOORD3; };

            V vert(A i)
            {
                V o;
                float3 wu = TransformObjectToWorld(i.positionOS.xyz);
                float3 wp = wu * MIR;   // three space
                o.P = wp;
                o.N = normalize(TransformObjectToWorldNormal(i.normalOS) * MIR);
                o.info = i.info;
                float h = max(wp.y - WATER_Y, 0.0);
                float2 k = uSunDir.xz / max(uSunDir.y, 0.08);
                o.Pw = float3(wp.x + k.x * h, WATER_Y, wp.z + k.y * h);
                o.positionCS = TransformWorldToHClip(wu);
                return o;
            }

            float2 hash22s(float2 p) { float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973)); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.xx + p3.yz) * p3.zy); }
            // distance to the nearest cell border of a jittered grid whose points wander (F2 − F1): 0 on the borders
            float cellEdge(float2 p, float t)
            {
                float2 i = floor(p), f = frac(p);
                float d1 = 8.0, d2 = 8.0;
                for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
                {
                    float2 g = float2(x, y);
                    float2 h = hash22s(i + g);
                    float2 o = 0.5 + 0.4 * sin(t * (0.7 + 0.6 * h) + 6.2831 * h.yx);
                    float d = length(g + o - f);
                    if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) { d2 = d; }
                }
                return d2 - d1;
            }
            // focused-light network of a rippled surface (mean ≈ 1)
            float caustic(float2 p, float t, float blur)
            {
                float2 w = p + 0.3 * float2(sin(p.y * 1.1 + t * 0.8), sin(p.x * 0.9 - t * 0.7));
                float c1 = 1.0 - smoothstep(0.0, 0.08 + blur, cellEdge(w * 2.2, t * 1.2));
                float c2 = 1.0 - smoothstep(0.0, 0.08 + blur * 1.4, cellEdge(w * 3.3 + 7.3, t * 1.5));
                return (c1 * 0.8 + c2 * 0.5 + c1 * c2 * 1.4) * 2.4;
            }
            float swellH(float2 p, float t)
            {
                return 0.45 * sin(dot(p, float2(0.110, 0.047)) + t * 0.95) + 0.35 * sin(dot(p, float2(-0.052, 0.097)) + t * 1.13 + 1.7) + 0.20 * sin(dot(p, float2(0.173, -0.141)) + t * 1.61 + 4.1);
            }

            half4 frag(V i) : SV_Target
            {
                float uTime = _StageTime;
                float3 n = normalize(i.N);
                float h = i.P.y - WATER_Y;
                // cosine between the face and the light bouncing up off the water (away from the sun)
                float facing = max(dot(n, float3(uSunDir.x, -uSunDir.y, uSunDir.z)), 0.0);
                float3 add = 0.0;
                if (facing > 0.002)
                {
                    float lit = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.Pw * MIR));   // the shadow map at the water spot
                    if (lit > 0.002)
                    {
                        float c = caustic(i.Pw.xz, uTime, 0.02 + max(h, 0.0) * 0.1);
                        float fall = exp(-max(h, 0.0) * 0.8) * smoothstep(-0.02, 0.05, h);
                        float3 alb = max(i.info.rgb, 0.12);
                        add = uSunLight.rgb * alb * (c * 0.06) * facing * lit * fall * uStripK.x;
                    }
                }
                float mulK = 1.0;
                if (i.info.a > 0.5)
                {
                    // hull in the water: the line bobs with the swell; a dark wet band above it, freshest right at the line
                    float wl = WATER_Y + 0.035 * swellH(i.P.xz, uTime) + 0.018 * sin(uTime * 1.7 + (i.P.x + i.P.z) * 1.3);
                    float top = 0.22 + 0.07 * sin(i.P.x * 1.7 + i.P.z * 1.3) + 0.04 * sin(i.P.x * 5.1 - i.P.z * 4.3);
                    float band = smoothstep(wl + top, wl + top - 0.14, i.P.y);
                    float fresh = smoothstep(wl + 0.05, wl + 0.004, i.P.y);
                    mulK = 1.0 - uStripK.y * (0.75 * band + 0.25 * fresh);
                    add *= 1.0 - 0.5 * band;
                }
                return half4(add, mulK);
            }
            ENDHLSL
        }
    }
}
