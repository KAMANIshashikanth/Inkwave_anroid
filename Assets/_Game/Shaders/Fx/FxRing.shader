// fx.js rings (RING_VERT / RING_FRAG): decal quads aligned to a surface normal. Styles: 0 ink shockwave, 1 water / swim
// ripple, 2 splash disc, 3 bomb danger zone, 4 super-jump target, 5 dust ring, 6 glossy splat blot, 7 thin shockwave.
// POSITION = quad corner (−1..1), TEXCOORD0 aPosR (three-space xyz, radius), TEXCOORD1 aNrmT (normal, t 0..1),
// TEXCOORD2 aColA (linear rgb, alpha), TEXCOORD3 aMisc (x seed, y style, z thickness).
Shader "Inkwave/Fx/Ring"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+8" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite Off
            Offset -4, -4
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "FxCommon.hlsl"

            struct A { float3 corner : POSITION; float4 posR : TEXCOORD0; float4 nrmT : TEXCOORD1; float4 colA : TEXCOORD2; float4 misc : TEXCOORD3; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 col : TEXCOORD1; float4 misc : TEXCOORD2; float t : TEXCOORD3; };

            V vert(A i)
            {
                V o;
                float3 n = normalize(i.nrmT.xyz);
                float3 refv = abs(n.y) < 0.95 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
                float3 t = normalize(cross(refv, n));
                float3 b = cross(n, t);
                float3 wp = i.posR.xyz + (t * i.corner.x + b * i.corner.y) * i.posR.w + n * 0.025;
                o.uv = i.corner.xy;
                o.col = i.colA; o.misc = i.misc; o.t = i.nrmT.w;
                o.pos = iwClip3(wp);
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float2 uv = i.uv;
                float r = length(uv);
                if (r > 1.0) discard;
                float vT = i.t;
                float ang = atan2(uv.y, uv.x);
                float seed = i.misc.x * 53.0;
                float wob = fxNoise(float2(cos(ang), sin(ang)) * 3.0 + seed) - 0.5;
                float a = 0.0;
                float3 col = i.col.rgb;
                float st = i.misc.y;
                float3 W = float3(1.0, 1.0, 1.0), DK = float3(0.04, 0.04, 0.04);
                if (st < 0.5)
                {
                    // ink shockwave: thick wobbly band that thins as it expands, plus droplet beads on the rim
                    float outer = 0.93 + wob * 0.1;
                    float w = lerp(0.34, 0.07, vT) * i.misc.z;
                    float band = smoothstep(outer + 0.02, outer - 0.02, r) * smoothstep(outer - w - 0.03, outer - w + 0.02, r);
                    float beads = smoothstep(0.35, 0.0, length(float2(frac(ang / 6.2831 * 18.0 + seed) - 0.5, (r - outer) * 7.0))) * step(0.45, fxHash(float2(floor(ang / 6.2831 * 18.0 + seed), seed)));
                    float fill = pow(max(1.0 - vT, 0.0), 4.0) * 0.45 * smoothstep(outer, outer * 0.3, r);
                    a = max(max(band, beads * (1.0 - vT)), fill);
                    col *= 0.9 + 0.35 * smoothstep(outer - w, outer, r);
                    a *= pow(max(1.0 - vT, 0.0), 1.3);
                }
                else if (st < 1.5)
                {
                    // water / swim ripple: thin soft outline
                    float outer = 0.9 + wob * 0.06;
                    a = smoothstep(outer + 0.06, outer, r) * smoothstep(outer - 0.16, outer - 0.03, r) * (1.0 - vT) * (1.0 - vT);
                    col = lerp(col, W, 0.35);
                }
                else if (st < 2.5)
                {
                    // splash disc: quick filled blot
                    a = smoothstep(0.95 + wob * 0.2, 0.7 + wob * 0.2, r) * pow(max(1.0 - vT, 0.0), 2.0);
                }
                else if (st < 3.5)
                {
                    // bomb danger zone: bold rim, rotating dashes, pulses that quicken with the fuse (vT), tinted fill, dark outline
                    float spin = _FxTime * (0.5 + vT * 1.8);
                    float rim = smoothstep(0.045, 0.012, abs(r - 0.955));
                    float dashes = step(0.45, frac(ang / 6.2831853 * 16.0 - spin)) * smoothstep(0.04, 0.012, abs(r - 0.87));
                    float ph = frac(_FxTime * (1.0 + vT * 4.0));
                    float wave = smoothstep(0.07, 0.0, abs(r - ph * 0.95)) * (1.0 - ph) * 0.85;
                    float fill = (0.1 + 0.24 * vT) * (0.55 + 0.45 * smoothstep(0.0, 0.95, r)) * step(r, 0.955);
                    float dark = smoothstep(0.03, 0.0, abs(r - 0.99));
                    a = max(max(rim, dashes * 0.9), max(wave, fill));
                    col = lerp(col, W, rim * 0.3 + wave * 0.25);
                    col = lerp(col, DK, dark * 0.7); a = max(a, dark * 0.5);
                }
                else if (st < 4.5)
                {
                    // super-jump target: rim, inner ring, four rotating inward chevrons, contracting pulse, blinking core
                    float spin = _FxTime * 1.2;
                    float outerR = smoothstep(0.045, 0.012, abs(r - 0.94));
                    float dark = smoothstep(0.035, 0.0, abs(r - 0.99));
                    float inner = smoothstep(0.03, 0.008, abs(r - 0.56)) * 0.85;
                    float sa = ang - spin;
                    float seg = iwMod(sa + 0.3927, 1.5707963) - 0.7853981;
                    float2 pl = float2(r - 0.76, seg * 0.76);
                    float chev = smoothstep(0.04, 0.0, abs(pl.x + abs(pl.y) * 0.9 - 0.02)) * step(abs(pl.y), 0.14);
                    float ph = frac(_FxTime * 1.1);
                    float wave = smoothstep(0.05, 0.0, abs(r - (1.0 - ph) * 0.9)) * ph * 0.85;
                    float core = smoothstep(0.2, 0.14, r) * (0.7 + 0.3 * sin(_FxTime * 9.0));
                    float fill = 0.14 * step(r, 0.94);
                    a = max(max(outerR, inner), max(max(chev, wave), max(core, fill)));
                    col = lerp(col, W, outerR * 0.25 + core * 0.45 + chev * 0.25);
                    col = lerp(col, DK, dark * 0.7); a = max(a, dark * 0.55);
                }
                else if (st < 5.5)
                {
                    // dust ring: soft noisy band
                    float nn = fxNoise(uv * 5.0 + seed);
                    float outer = 0.86 + wob * 0.16;
                    float band = smoothstep(outer, outer - 0.3, r) * smoothstep(outer - 0.78, outer - 0.25, r);
                    a = band * (0.55 + 0.45 * nn) * pow(max(1.0 - vT, 0.0), 1.6);
                    col *= 0.9 + 0.2 * nn;
                }
                else if (st < 6.5)
                {
                    // glossy splat blot with spiky rim + highlight
                    float spikes = fxNoise(float2(ang * 2.6 + seed, seed));
                    float edge = 0.55 + 0.38 * spikes + wob * 0.2;
                    a = smoothstep(edge, edge - 0.14, r) * pow(max(1.0 - vT, 0.0), 1.5);
                    float hl = smoothstep(0.35, 0.0, length(uv - float2(-0.22, 0.26)));
                    col = col * (0.82 + 0.3 * (1.0 - r)) + 0.3 * hl;
                }
                else
                {
                    // thin shockwave (air bursts / pulses)
                    float w = lerp(0.14, 0.035, vT) * max(i.misc.z, 0.3);
                    float d = (r - 0.93) / w;
                    a = exp(-d * d) * pow(max(1.0 - vT, 0.0), 1.1);
                    col = lerp(col, W, 0.4);
                }
                float4 o = float4(col, a * i.col.a);
                if (o.a < 0.004) discard;
                return o;
            }
            ENDHLSL
        }
    }
}
