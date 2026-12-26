// Port of src/fx/zoneMarks.js's VS / FS: Zone Control's floor markings in one transparent draw. Per vertex aInfo =
// (zone index, kind 0 floor | 1 curtain, d = metres from the outline | curtain height 0..1, s = metres along the
// outline). The active objective: dark keyline · band (neutral: yellow striped with dark; held: the holder's ink) ·
// white pinline · dark hairline, an inner glow, a tinted fill and a light curtain rising off the edge; inactive zones a
// faint dashed ghost. The reveal sweep, capture flash, flood crest, contested pulse, the map-view widening and the
// distance boldening as in the JS. Evaluated in three space (the mesh is built there under ThreeSpace.root); linear HDR
// out (the grade pass tone maps the frame). Driven by Fx/ZoneMarks.cs.
Shader "Inkwave/Fx/ZoneMarks"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-1" }
        Pass
        {
            Name "ZoneMarks"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -1, -2

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define MAXZ 8
            #define CURTAIN 1.7
            float4 _ZCol[MAXZ];   // current ink of each zone (neutral / holder), linear
            float4 _ZSt[MAXZ];    // x active 0..1 · y reveal sweep radius (m) · z capture flash 0..1 · w visible 0..1
            float4 _ZCen[MAXZ];   // xz centre, sweep reach (m), held 0..1
            float4 _ZFl[MAXZ];    // x capture-flood front radius (m) · y its strength 0..1 · z contested 0..1 · w contester
            float4 _ZTeamC[2];    // team inks (linear)
            float _ZTime, _ZWide, _ZFarK;

            struct Attributes { float4 positionOS : POSITION; float4 info : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 info : TEXCOORD0; float3 w3 : TEXCOORD1; };

            // the camera in three space (the world root mirrors z)
            float3 camThree() { return _WorldSpaceCameraPos * float3(1, 1, -1); }
            // distance boldening: today's look within ~11 m of the camera, easing up to full strength by ~44 m
            float farK(float3 p) { return smoothstep(11.0, 44.0, length(p - camThree())) * _ZFarK; }

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 p = i.positionOS.xyz;   // three space (ThreeSpace.root is the only transform)
                // far away the light curtain rises taller (its top edge), so a zone reads across the stage
                if (i.info.y > 0.5 && i.info.z > 0.5) p.y += CURTAIN * 0.85 * farK(p);
                o.w3 = p;
                o.info = i.info;
                o.positionCS = TransformObjectToHClip(p);
                // an inactive zone draws only its ghost line: the inner band, the core fill and the curtain fold to a point
                // (their fragments would all discard); a hidden zone draws nothing
                float4 st = _ZSt[(int)(i.info.x + 0.5)];
                if (st.w < 0.001 || (st.x < 0.001 && i.info.y > 0.1)) o.positionCS = float4(0, 0, 2, 1);
                return o;
            }

            static const float3 K = float3(0.0075, 0.0065, 0.012);
            float band(float d, float a, float b, float aa) { return smoothstep(a - aa, a + aa, d) * (1.0 - smoothstep(b - aa, b + aa, d)); }

            half4 frag(Varyings i) : SV_Target
            {
                float4 vInfo = i.info; float3 vW = i.w3;
                int zi = (int)(vInfo.x + 0.5);
                float3 col = _ZCol[zi].rgb; float4 st = _ZSt[zi]; float4 cen = _ZCen[zi];
                float act = st.x, flash = st.z;
                float r = length(vW.xz - cen.xy);
                float reveal = 1.0 - smoothstep(st.y - 0.9, st.y, r);
                float front = smoothstep(st.y - 1.4, st.y - 0.15, r) * reveal * step(st.y, cen.z + 1.0);   // bright leading edge of the sweep
                float s = vInfo.w;
                float3 bright = lerp(col, float3(1, 1, 1), 0.16 + 0.5 * flash);
                float4 fl = _ZFl[zi];
                float far = farK(vW);
                float4 A = 0, Gh = 0;
                // (derivatives up front: the floor / curtain split below is per primitive, but keep them out of branches)
                float d = vInfo.z;
                float px = fwidth(d);
                float held = cen.w;
                float wq0 = clamp(max(max(lerp(1.0, 2.2, _ZWide), lerp(1.0, 3.5, far)), px * 9.0), 1.0, 3.6);
                float q = (s - d) * 1.35 / lerp(1.0, wq0, 0.8) - _ZTime * 0.45, fq = min(fwidth(q), 0.5);
                if (vInfo.y < 0.5)
                {
                    float aa = max(px * 0.75, 0.003);
                    // band scale: bolder far away, wider in the map view, and never thinner than ~2.5 px at grazing angles
                    float w = wq0;
                    // active, outside in: a dark keyline | the band | a white pinline | a dark hairline, then an inner glow and a
                    // core tint. Neutral, the band is Splat-Zones yellow striped with dark; held, it is the holder's ink.
                    float rim = 1.0 - smoothstep(0.09 * w - aa, 0.09 * w + aa, d);
                    float ink = band(d, 0.09 * w, 0.4 * w, aa);
                    float pin = band(d, 0.4 * w, 0.46 * w, aa);
                    float hair = band(d, 0.46 * w, 0.52 * w, aa);
                    float stripe = smoothstep(0.3 - fq, 0.3 + fq, abs(frac(q) - 0.5));   // 1 on the dark stripes (40 %)
                    float3 inkC = lerp(lerp(bright, K * 1.5, stripe), bright * (1.0 + 0.12 * stripe), held);
                    // contested: the band pulses in the contesting team's ink
                    inkC = lerp(inkC, _ZTeamC[(int)(fl.w + 0.5)].rgb * 1.15, fl.z * (0.35 + 0.35 * sin(_ZTime * 10.0)));
                    float g = 1.0 - smoothstep(0.52 * w, 0.52 * w + 1.6 + 0.3 * _ZWide, d);
                    float3 c = K * rim + inkC * ink + float3(1, 1, 1) * pin + K * hair;
                    float a = rim * 0.95 + ink * 0.97 + pin * 0.95 + hair * 0.7;
                    float ga = (lerp(0.46, 0.34, held) + 0.35 * flash + 0.3 * front) * g * g + lerp(0.13, 0.08, held) + 0.1 * _ZWide;
                    A.rgb = c + col * ga * (1.0 - a);
                    A.a = a + ga * (1.0 - a);
                    A.rgb /= max(A.a, 1e-4);
                    A.rgb = lerp(A.rgb, float3(1, 1, 1), front * 0.55);
                    // capture flood: a bright crest riding the ink front out across the zone, a wet sheen just behind it
                    if (fl.y > 0.001)
                    {
                        float x = r - fl.x;
                        float crest = exp(-x * x * 4.0) * fl.y;
                        float wake = (1.0 - smoothstep(0.0, 2.2, -x)) * step(x, 0.0) * fl.y;
                        float ca = clamp(crest * 0.85 + wake * 0.3, 0.0, 0.92);
                        float3 cc = lerp(bright, float3(1, 1, 1), 0.55 * crest / max(crest + wake, 1e-3));
                        float na = ca + A.a * (1.0 - ca);
                        A.rgb = (cc * ca + A.rgb * A.a * (1.0 - ca)) / max(na, 1e-4);
                        A.a = na;
                    }
                    // ghost: a thin dashed line
                    float gw = clamp(max(max(lerp(0.12, 0.3, _ZWide), lerp(0.12, 0.26, far)), px * 2.2), 0.12, 0.6);
                    float dash = step(0.42, frac(s / 1.15));
                    float gl = 1.0 - smoothstep(gw - aa, gw + aa, d);
                    float grim = 1.0 - smoothstep(0.035 - aa, 0.035 + aa, d);
                    Gh.rgb = lerp(float3(0.96, 0.96, 0.96), K, grim);
                    Gh.a = gl * dash * lerp(0.42, 0.8, _ZWide);
                }
                else
                {
                    // light curtain: a bright foot, a gradient fading upward and thin scan lines drifting up it
                    float hgt = vInfo.z;
                    float fade = pow(saturate(1.0 - hgt), 1.5);
                    float foot = 1.0 - smoothstep(0.025, 0.07, hgt);
                    float scan = smoothstep(0.4, 0.49, abs(frac(hgt * 4.0 - _ZTime * 0.45) - 0.5));
                    A.rgb = lerp(bright, float3(1, 1, 1), lerp(0.08, 0.2, held) + 0.3 * scan + 0.3 * flash);
                    A.a = ((lerp(0.46, 0.36, held) + 0.36 * scan + 0.3 * flash) * fade + 0.6 * foot) * (1.0 - _ZWide * 0.75) * (1.0 + 0.4 * far);
                }
                float ka = act * reveal;
                float4 o;
                o.a = A.a * ka + Gh.a * (1.0 - ka);
                o.rgb = (A.rgb * A.a * ka + Gh.rgb * Gh.a * (1.0 - ka)) / max(o.a, 1e-4);
                o.a *= st.w;
                if (o.a < 0.004) discard;
                return half4(o.rgb, saturate(o.a));
            }
            ENDHLSL
        }
    }
}
