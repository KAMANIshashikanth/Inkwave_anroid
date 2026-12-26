// fx.js ink shells (SHELL_VERT / SHELL_FRAG): a burst of ink — an opaque glossy sheet that balloons out and tears open
// into holes and ribbons (3-D noise over the sphere vs a threshold rising with age), with rolled, brighter rims at the
// tears. Double-sided so the inside of the sheet shows through the holes (darker — it is in its own shadow); alpha =
// coverage for alpha-to-coverage. A unit icosphere (three's IcosahedronGeometry(1, 3), 320 triangles) drawn with
// Graphics.RenderMeshInstanced; per-instance arrays: aPosR (three-space centre, radius), aColA, aMisc (x t, y seed,
// z kind, w wobble), aAxis (crown axis = the surface normal, crown amount: 0 free burst, 1 crown splash).
Shader "Inkwave/Fx/Shell"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest+5" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite On AlphaToMask On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "FxCommon.hlsl"

            UNITY_INSTANCING_BUFFER_START(Shell)
                UNITY_DEFINE_INSTANCED_PROP(float4, aPosR)
                UNITY_DEFINE_INSTANCED_PROP(float4, aColA)
                UNITY_DEFINE_INSTANCED_PROP(float4, aMisc)
                UNITY_DEFINE_INSTANCED_PROP(float4, aAxis)
            UNITY_INSTANCING_BUFFER_END(Shell)

            struct A { float3 position : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V
            {
                float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; float4 col : TEXCOORD2;
                float4 misc : TEXCOORD3; float4 axis : TEXCOORD4; float nearK : TEXCOORD5;
            };

            V vert(A i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 posR = UNITY_ACCESS_INSTANCED_PROP(Shell, aPosR);
                float4 colA = UNITY_ACCESS_INSTANCED_PROP(Shell, aColA);
                float4 misc = UNITY_ACCESS_INSTANCED_PROP(Shell, aMisc);
                float4 axis = UNITY_ACCESS_INSTANCED_PROP(Shell, aAxis);
                V o;
                float3 n = normalize(i.position);
                o.nearK = 1.0 - smoothstep(posR.w * 1.3, posR.w * 3.2 + 0.6, distance(iwCamPos3(), posR.xyz));
                float s = misc.y * 17.0;
                float w = sin(n.x * 5.1 + s + _FxTime * 7.0) * sin(n.y * 4.3 + s * 1.7 + _FxTime * 5.3) * sin(n.z * 4.7 + s * 0.6 - _FxTime * 6.1);
                w += 0.5 * sin(n.x * 11.0 - n.z * 9.0 + s * 2.1 + _FxTime * 9.0);
                // jets: the sheet is pushed out into a few blunt spikes where the ink was thrown hardest
                float jet = max(fxN3(n * 3.3 + s) - 0.52, 0.0) * 2.1;
                float rad = posR.w * (1.0 + w * misc.w + jet * jet * 0.55 * (1.0 - axis.w));
                float3 ax = axis.xyz; float cr = axis.w;
                float up = dot(n, ax);
                // crown splash: a squat bowl whose wall flares out toward the (torn-open) rim
                float3 off = lerp(n, (n - ax * up) * (1.0 + 0.4 * smoothstep(0.0, 0.9, up)) + ax * up * 0.62, cr) * rad;
                float3 wp = posR.xyz + off;
                o.n = n; o.w = wp; o.col = colA; o.misc = misc; o.axis = axis;
                o.pos = iwClip3(wp);
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float3 N = normalize(i.n);
                float t = i.misc.x;
                float s = i.misc.y * 17.0;
                float nz = fxN3(N * 2.4 + s) * 0.6 + fxN3(N * 6.1 + s * 1.9) * 0.4;
                float thr = lerp(0.3, 1.04, smoothstep(0.0, 0.78, t)) + (1.0 - i.col.a) * 0.6;
                thr += i.axis.w * 1.3 * smoothstep(0.3, 0.78, dot(N, i.axis.xyz));   // a crown is open at the top from the start
                thr += i.nearK * (0.35 + 0.5 * t);                                    // right in front of the camera: mostly holes
                float m = nz - thr;
                float fw = max(fwidth(m), 1e-4);
                float cov = smoothstep(-fw, fw, m);
                if (cov <= 0.0) discard;
                if (_FxA2C < 0.5) clip(cov - 0.5);
                float3 V3 = normalize(iwCamPos3() - i.w);
                float facing = dot(N, V3);
                float inner = step(facing, 0.0);
                float3 Nf = facing >= 0.0 ? N : -N;
                float rim = 1.0 - smoothstep(0.0, 0.09, m);
                float3 sunDir = normalize(_FxSunDir.xyz);
                float ndl = dot(Nf, sunDir);
                float3 col = i.col.rgb * (0.5 + 0.6 * saturate(ndl * 0.65 + 0.35));
                col *= lerp(1.0, 0.58, inner);
                col *= 1.0 + 0.3 * rim;
                float3 R = reflect(-V3, Nf);
                float fres = pow(1.0 - abs(facing), 3.0) * (1.0 - inner);
                col = lerp(col, _FxSky.rgb * 1.25, fres * 0.32);
                col += _FxSunCol.rgb * (pow(saturate(dot(R, sunDir)), 70.0) * 3.2 + rim * 0.12) * (1.0 - inner);
                return float4(col, cov);
            }
            ENDHLSL
        }
    }
}
