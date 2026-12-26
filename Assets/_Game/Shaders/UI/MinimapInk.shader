// The minimap's ink layer on the GPU (minimap.js _drawInk does it on the CPU from the gameplay grid at ≤ 6 Hz; on a
// phone that raster + its texture upload was the HUD's largest cost). Each map pixel carries the paint-atlas uv of the
// turf face on top there (_Lookup: RGBA32, u and v as 16-bit fixed point, alpha byte pair 0 = no turf; built once per
// layout and viewer side by Minimap.cs), so this samples the live paint atlas (_Paint: a = ink amount, r / a = team)
// and draws the same thing: smooth anti-aliased blobs in the team colours with the glossy emboss (light on the
// top-left rim, shade on the far rim). Always live: no refresh rate, no upload.
Shader "Inkwave/UI/MinimapInk"
{
    Properties
    {
        [PerRendererData] _MainTex ("Lookup", 2D) = "black" {}
        _Paint ("Paint atlas", 2D) = "black" {}
        _TeamA ("Team A", Color) = (1, 0.54, 0.08, 1)
        _TeamB ("Team B", Color) = (0.18, 0.36, 1, 1)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_TexelSize;
            sampler2D _Paint;
            float4 _TeamA, _TeamB;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; o.color = v.color; return o; }

            // the map pixel's ink: x = alpha (smooth blob edge), y = team (0 / 1)
            float2 inkAt(float2 uv)
            {
                // R,G = u (16 bit); B = v's high 8 of 15 bits, A = (v's low 7 bits << 1) | 1 — A = 0: no turf here
                float4 l = round(tex2Dlod(_MainTex, float4(uv, 0, 0)) * 255.0);
                if (l.a < 0.5) return float2(0, 0);
                float2 puv = float2((l.r * 256.0 + l.g) / 65535.0, (l.b * 128.0 + floor(l.a * 0.5)) / 32767.0);
                float4 p = tex2Dlod(_Paint, float4(puv, 0, 0));
                float amt = p.a;
                float a = smoothstep(0.34, 0.62, amt);
                float tm = step(0.5, saturate(p.r / max(amt, 0.02)));
                return float2(a, tm);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 px = _MainTex_TexelSize.xy;
                // (texel centres: the lookup is point-filtered)
                float2 uv = (floor(i.uv / px) + 0.5) * px;
                float2 c = inkAt(uv);
                if (c.x <= 0.003) return 0;
                // emboss: the up-left neighbour (y down in canvas space = +v in the texture) lights the rim, down-right shades it
                float up = inkAt(uv + float2(-px.x, px.y)).x, dn = inkAt(uv + float2(px.x, -px.y)).x;
                float lit = max(0, c.x - up), dark = max(0, c.x - dn);
                float3 col = lerp(_TeamA.rgb, _TeamB.rgb, c.y);
                col = saturate(col * (0.94 - dark * 0.32) + lit * (150.0 / 255.0));
                return float4(col * c.x, c.x) * i.color.a;
            }
            ENDCG
        }
    }
}
