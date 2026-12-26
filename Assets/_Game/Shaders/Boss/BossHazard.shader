// Port of src/boss/bossHazards.js's HazardFX materials: HULLBREAKER's ground telegraphs and hazards in its ink, one
// shader, a variant per piece (lane: the charge lane's racing chevrons · ring: a slam shockwave band clipped per heading
// to the floor it covers · fan: the sweep fan / frenzy danger zone · beam: the cannon beam · barrel: a lobbed barrel,
// lit). Meshes are built in three space under ThreeSpace.root; linear HDR out (the grade pass tone maps the frame).
// Per-renderer uniforms come from a MaterialPropertyBlock (Scripts/Boss/BossHazards.cs).
Shader "Inkwave/Boss/Hazard"
{
    Properties
    {
        _HColor ("Color (linear)", Color) = (1, 0.3, 0.3, 1)
        _HAlpha ("Alpha", Float) = 1
        _HTime ("Time", Float) = 0
        _HK ("K", Float) = 0
        _HC ("Ring centre (three space)", Vector) = (0, 0, 0, 0)
        _HR ("Ring radius", Float) = 0
        _HW ("Ring half width", Float) = 0
        [HideInInspector] _ZW ("ZWrite", Float) = 0
        [HideInInspector] _OF ("Offset", Float) = -4
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "Hazard"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_ZW]
            Cull Off
            Offset [_OF], [_OF]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ HZ_RING HZ_FAN HZ_BEAM HZ_BARREL
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _HColor; float _HAlpha, _HTime, _HK; float4 _HC; float _HR, _HW;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 uv : TEXCOORD0; float3 nW : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.uv = i.uv;
                o.nW = TransformObjectToWorldNormal(i.normalOS);
            #if defined(HZ_RING)
                // aA (uv.x) heading · aSide (uv.y) −1 trailing / +1 front · aReach (uv.z) where the floor ends on this heading
                float r = max(0.0, _HR + i.uv.y * _HW);
                float3 p = float3(_HC.x + sin(i.uv.x) * r, _HC.y, _HC.z + cos(i.uv.x) * r);
                o.uv = float4(i.uv.y, i.uv.z - _HR, i.uv.x, 0);   // vSide, vCut, vA
                o.positionCS = TransformObjectToHClip(p);         // the ring object sits at the root's origin: object = three space
            #else
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
            #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 col = _HColor.rgb;
            #if defined(HZ_RING)
                float vSide = i.uv.x, vCut = i.uv.y, vA = i.uv.z;
                clip(vCut);
                float x = vSide * 0.5 + 0.5;                       // 0 trailing edge → 1 wave front
                float band = smoothstep(0.0, 0.35, x) * smoothstep(1.0, 0.8, x);
                float crest = smoothstep(0.55, 0.9, x) * smoothstep(1.0, 0.9, x);
                float a = max(band * (0.75 + 0.25 * sin(vA * 70.0 + _HTime * 10.0)), crest);
                return half4(lerp(col, 1.0, crest * 0.45) * 1.4, a * _HAlpha * smoothstep(0.0, 0.7, vCut));
            #elif defined(HZ_FAN)
                float vR = i.uv.x;
                float rim = smoothstep(0.86, 0.99, vR);
                float stripes = step(0.6, frac(vR * 7.0 - _HTime * 2.2));
                float a = max(rim * 0.9, stripes * 0.35 * _HK) + 0.08 + 0.12 * _HK;
                return half4(lerp(col, 1.0, rim * 0.2) * 1.35, a * _HAlpha);
            #elif defined(HZ_BEAM)
                return half4(col, 0.92);
            #elif defined(HZ_BARREL)
                // MeshStandardMaterial 0x8a4a32, roughness 0.55, metalness 0.35, emissive ink × 0.18 — a plain lit read
                float3 base = float3(0.254, 0.0685, 0.0319);
                float3 n = normalize(i.nW);
                Light L = GetMainLight();
                float nl = saturate(dot(n, L.direction));
                float3 amb = SampleSH(n);
                return half4(base * (amb + L.color * nl * 0.85) + col * 0.18, 1);
            #else
                // charge lane: chevrons racing down it, hard edges
                float2 vUv = i.uv.xy;
                float edge = smoothstep(0.08, 0.0, min(vUv.x, 1.0 - vUv.x));
                float chev = step(0.55, frac((vUv.y * 9.0 - abs(vUv.x - 0.5) * 2.2) - _HTime * 1.8));
                float fill = 0.16 + 0.22 * _HK;
                float a = max(edge * 0.95, max(chev * (0.3 + 0.35 * _HK), fill)) * smoothstep(1.0, 0.92, vUv.y);
                return half4(lerp(col, 1.0, edge * 0.25) * 1.35, a * _HAlpha);
            #endif
            }
            ENDHLSL
        }
    }
}
