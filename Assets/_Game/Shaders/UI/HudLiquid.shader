// hud.js liquid gauges as one uGUI shader (the web draws them with canvas 2D / SVG):
//   _Mode 0 — the ink tank beside the crosshair (_drawTank): a glass capsule with a sloshing wavy surface, a horizontal
//             team gradient, depth shading, rising bubbles, the sub-weapon cost line, gloss and a rim that flashes red
//             while the ink is low.
//   _Mode 1 — the special gauge orb (the iw-sp__orb SVG): a blob (mask = _MainTex alpha, hud_blob.png) with two
//             scrolling waves filling to the charge, three rising bubbles, a soft highlight, the white rim (or the dashed
//             light rim spinning while the special runs) and the gain flash.
// Geometry: uv over the Image rect; _Size = that rect in px (the stroke widths are in the JS's px / viewBox units).
// Colours come in through Material.SetColor (sRGB → linear), like any uGUI colour.
Shader "Inkwave/UI/HudLiquid"
{
    Properties
    {
        [PerRendererData] _MainTex ("Mask", 2D) = "white" {}
        _Mode ("Mode", Float) = 0
        _Size ("Rect px", Vector) = (18, 76, 0, 0)
        _Level ("Level", Float) = 1
        _Slosh ("Slosh tilt", Float) = 0
        _Amp ("Wave amp px", Float) = 1.2
        _T ("Clock", Float) = 0
        _ColLight ("Light", Color) = (1, 0.8, 0.5, 1)
        _ColMid ("Mid", Color) = (1, 0.54, 0.08, 1)
        _ColDark ("Dark", Color) = (0.7, 0.35, 0.05, 1)
        _ColDeep ("Deep", Color) = (0.45, 0.2, 0.02, 1)
        _Sub ("Sub cost", Float) = 0
        _NoSub ("Short of the sub", Float) = 0
        _Low ("Low ink", Float) = 0
        _Active ("Special running", Float) = 0
        _Gain ("Gain flash", Float) = 0
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }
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
            sampler2D _MainTex;
            float _Mode, _Level, _Slosh, _Amp, _T, _Sub, _NoSub, _Low, _Active, _Gain;
            float4 _Size, _ColLight, _ColMid, _ColDark, _ColDeep;
            float4 _Bub[14];   // tank bubbles: x (0..1 across), y (px above the floor), r (px), on
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; o.color = v.color; return o; }

            // premultiplied "over"
            float4 over(float4 dst, float3 rgb, float a) { a = saturate(a); return float4(rgb * a + dst.rgb * (1 - a), a + dst.a * (1 - a)); }
            float sdRoundBox(float2 p, float2 b, float r) { float2 q = abs(p) - b + r; return length(max(q, 0)) + min(max(q.x, q.y), 0) - r; }
            float cover(float d) { return saturate(0.5 - d); }   // signed distance in px → coverage

            float4 tank(float2 uv)
            {
                float W = _Size.x, H = _Size.y;
                float2 p = float2(uv.x * W, (1 - uv.y) * H);          // px, y down (the canvas convention)
                float pad = 3, bw = W - pad * 2, bh = H - pad * 2, rr = bw / 2;
                float d = sdRoundBox(p - float2(W, H) * 0.5, float2(bw, bh) * 0.5, rr);
                float4 c = 0;
                float inside = cover(d);
                c = over(c, float3(14, 11, 22) / 255, 0.62 * inside);
                // liquid with a sloshing wavy surface
                float u = saturate((p.x - pad) / bw);
                float lvl = pad + bh * (1 - _Level);
                float tilt = _Slosh * bw * 0.9;
                float surf = lvl + (u - 0.5) * tilt + sin(u * 6.5 + _T * 7) * _Amp * 0.5 + sin(u * 11 - _T * 9.5) * _Amp * 0.25;
                float liq = saturate(p.y - surf + 0.5) * inside;
                float3 g = u < 0.45 ? lerp(_ColDark.rgb, _ColMid.rgb, u / 0.45) : lerp(_ColMid.rgb, _ColLight.rgb, (u - 0.45) / 0.55);
                c = over(c, g, liq);
                // depth shading toward the bottom
                float k = saturate((p.y - lvl) / max(1, H - lvl));
                float3 sh = k < 0.15 ? float3(1, 1, 1) : _ColDeep.rgb;
                float sa = k < 0.15 ? 0.18 * (1 - k / 0.15) : 0.4 * (k - 0.15) / 0.85;
                c = over(c, sh, sa * liq);
                // bubbles
                [unroll] for (int i = 0; i < 14; i++)
                {
                    float4 b = _Bub[i];
                    if (b.w < 0.5) continue;
                    float by = H - pad - b.y * bh;
                    float2 bc = float2(pad + b.x * bw + sin(b.y * 20), by);
                    c = over(c, float3(1, 1, 1), 0.6 * cover(length(p - bc) - b.z) * inside);
                }
                // sub-weapon cost line
                if (_Sub > 0)
                {
                    float sy = pad + bh * (1 - _Sub);
                    float onX = step(pad - 1, p.x) * step(p.x, pad + bw + 1);
                    c = over(c, _NoSub > 0.5 ? float3(1, 0.30, 0.37) : float3(1, 1, 1), onX * saturate(1.2 - abs(p.y - sy) + 0.5));
                    c = over(c, float3(0, 0, 0), 0.55 * onX * saturate(0.5 - abs(p.y - (sy + 1.7)) + 0.5));
                }
                // gloss
                float gd = sdRoundBox(p - float2(pad + bw * 0.28, pad + bh * 0.27), float2(bw * 0.08, bh * 0.2), bw * 0.08);
                c = over(c, float3(1, 1, 1), 0.5 * cover(gd));
                // rim: dark 3.4 px, then white 1.8 px (red / white flashing while low)
                c = over(c, float3(12, 9, 20) / 255, 0.8 * cover(abs(d) - 1.7));
                float3 rim = _Low > 0.5 ? (sin(_T * 14) > 0 ? float3(1, 0.24, 0.37) : float3(1, 1, 1)) : float3(1, 1, 1);
                c = over(c, rim, cover(abs(d) - 0.9));
                return c;
            }

            float waveY(float x, float t, float spd)   // the JS wave path: q6.25 -5 12.5 0 — a 25 px period, ~2.5 px swell
            {
                float ph = frac((x + t * spd) / 12.5);
                float s = fmod(floor((x + t * spd) / 12.5), 2) == 0 ? 1 : -1;
                return -s * 2.5 * 4 * ph * (1 - ph);
            }
            float4 orb(float2 uv)
            {
                float2 p = float2(uv.x * 100, (1 - uv.y) * 100);   // viewBox units, y down
                float m = tex2D(_MainTex, uv).a;
                float4 c = 0;
                c = over(c, float3(14, 11, 22) / 255, 0.84 * m);
                float y0 = 100 - _Level * 92 - 4;                  // the liquid group's translateY
                // back wave (light, offset −12, −4, reverse at 2.3 s), front wave (team, 1.6 s)
                float w2 = y0 - 4 + waveY(p.x + 12, -_T, 25 / 2.3);
                float w1 = y0 + waveY(p.x, _T, 25 / 1.6);
                c = over(c, _ColLight.rgb, 0.55 * m * saturate(p.y - w2 + 0.5));
                float liq = m * saturate(p.y - w1 + 0.5);
                c = over(c, _ColMid.rgb, liq);
                // bubbles rising through the liquid
                float3 B[3] = { float3(30, 80, 3), float3(62, 88, 2.2), float3(46, 92, 1.6) };
                float D[3] = { 2.4, 3.1, 1.9 }, O[3] = { 0, -1.2, -0.6 };
                [unroll] for (int i = 0; i < 3; i++)
                {
                    float k = frac((_T - O[i]) / D[i]);
                    float op = k < 0.15 ? k / 0.15 * 0.6 : 0.6 * (1 - (k - 0.15) / 0.85);
                    float2 bc = B[i].xy + float2(4 * k, -70 * k);
                    c = over(c, float3(1, 1, 1), op * 0.55 / 0.6 * cover((length(p - bc) - B[i].z) * 1.6) * liq);
                }
                // highlight: radial at (.35, .3) r .8 (white .35 → 0 at .6) + the soft ellipse
                float rg = length(uv * float2(1, 1) - float2(0.35, 0.7)) / 0.8;
                c = over(c, float3(1, 1, 1), m * 0.35 * saturate(1 - rg / 0.6));
                float2 e = (p - float2(34, 26)) / float2(15, 8);
                c = over(c, float3(1, 1, 1), m * 0.2 * cover((length(e) - 1) * 8));
                // rim: the mask's edge band (≈ the 4.5 stroke); the gain flash widens it in the light ink; while the
                // special runs, a dashed light rim spins round
                float rr = (2.25 + _Gain * 1.8) / 100;
                float mn = 1, mx = 0;
                [unroll] for (int j = 0; j < 8; j++)
                {
                    float a = j * 0.7853982;
                    float s = tex2D(_MainTex, uv + float2(cos(a), sin(a)) * rr).a;
                    mn = min(mn, s); mx = max(mx, s);
                }
                float rim = saturate((mx - mn) * 1.4);
                float3 rc = lerp(float3(1, 1, 1), _ColLight.rgb, saturate(_Gain));
                if (_Active > 0.5)
                {
                    float ang = atan2(p.y - 50, p.x - 50);
                    float dash = frac((ang / 6.2831853 * 300 - _T * 23) / 14) < 8.0 / 14 ? 1 : 0;
                    rc = lerp(float3(1, 1, 1), _ColLight.rgb, dash);
                }
                c = over(c, rc, rim);
                return c;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 c = _Mode < 0.5 ? tank(i.uv) : orb(i.uv);
                return c * i.color.a;
            }
            ENDCG
        }
    }
}
