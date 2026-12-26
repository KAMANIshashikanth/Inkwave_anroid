// Port of src/fx/screenfx.js's shaders. Pass 0 "Composite" = FRAG: the full-screen screen-FX pass that runs after the
// grade (linear HDR, before tone mapping; the grade itself is folded in: see grade()) — punch zoom, lens stretch, swim wobble, blast ripple, radial blurs + chromatic
// split, saturation / desaturation, charger focus tunnel + full-charge ring, speed streaks, swim tint + caustics, low-HP
// heartbeat vignette, final-seconds urgency, special aura, kill flash, spawn shimmer, blast glow, enemy-ink edge goo,
// lens ink (the metaball field from pass 1), splatted ink flood with drips + respawn iris, whiteout flash — then three's
// OutputPass tone mapping (Khronos PBR Neutral × exposure), which the grade skips while this pass runs.
// Pass 1 "Lens" = LENS_VERT / LENS_FRAG: additive metaball sprites into the half-float lens field (r enemy, g own, b water).
// Driven by Fx/ScreenFx.cs; inserted by World/StageGrade.cs.
Shader "Hidden/Inkwave/ScreenFx"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Composite"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D(_LensTex); SAMPLER(sampler_LensTex);
            float2 uRes; float uAspect, uTime, uSpeed, uStretch, uPunch, uBlast, uBlastRing, uChroma, uLensOn, uHurt, uFocus;
            float uFloodDrip, uFloodClear, uHole, uDesat, uSat, uTaps, uToneExposure;
            float3 uSpeedTint, uBlastColor, uLensColA, uLensColB, uHoleRim;
            float2 uPunchPos, uBlastPos, uLensTexel;
            float4 uEdgeInk, uAura, uHeart, uUrgency, uSwim, uShimmer, uFlood, uFlash, uKill, uCharge;

            // the theme grade (Grade.shader, World/StageGrade.cs) folded into this pass: while the screen FX run, StageGrade
            // skips its own pass and copies the grade values here, and every scene tap is graded on read — one full-screen
            // pass instead of two and no half-float intermediate (the phone pays for every full-screen write + read back).
            // Blur / chroma taps are averaged raw and graded once at the tap centre (the grade is nearly linear over a tap).
            float _Sat, _Vib, _Contrast, _Lift, _Exposure, _Vignette;
            float4 _ShadowTint, _HighTint;
            float3 grade(float3 c, float2 uv)
            {
                c *= _Exposure;
                float l = dot(c, float3(0.2126, 0.7152, 0.0722));
                float mx = max(c.r, max(c.g, c.b)), mn = min(c.r, min(c.g, c.b));
                float chroma = (mx - mn) / max(mx, 1e-4);
                c = max(lerp(l.xxx, c, _Sat + _Vib * (1.0 - smoothstep(0.1, 0.7, chroma))), 0.0);
                c = 0.18 * pow(max(c, 1e-6) / 0.18, _Contrast) + _Lift;
                float lt = smoothstep(0.015, 0.55, l);
                c *= lerp(1.0, lerp(_ShadowTint.rgb, _HighTint.rgb, lt), 1.0 - 0.85 * smoothstep(0.35, 0.8, chroma));
                float2 q = (uv - 0.5) * float2(uAspect, 1.0);
                c *= 1.0 - _Vignette * smoothstep(0.55, 1.25, length(q));
                return c;   // (the grade's hurt / flash terms are always 0 in the port: the HUD draws the low-health edge)
            }

            float luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
            float hash12(float2 p) { float3 p3 = frac(p.xyx * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash12(i), hash12(i + float2(1.0, 0.0)), u.x), lerp(hash12(i + float2(0.0, 1.0)), hash12(i + float2(1.0, 1.0)), u.x), u.y);
            }
            float fbm(float2 p) { float a = 0.5, s = 0.0; [unroll] for (int i = 0; i < 3; i++) { s += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; } return s; }

            // distance (in screen-height units) to the nearest screen edge, with rounded inner corners
            float edgeD(float2 uv)
            {
                float2 p = uv * float2(uAspect, 1.0);
                float dx = min(p.x, uAspect - p.x), dy = min(p.y, 1.0 - p.y);
                const float k = 16.0;
                return -log(exp(-k * dx) + exp(-k * dy)) / k;
            }
            // gooey ink band hugging the screen edges: > 0 inside the ink
            float gooBand(float2 uv, float width, float wob, float seed)
            {
                float2 p = uv * float2(uAspect, 1.0);
                float n = fbm(p * 3.2 + float2(seed, uTime * 0.12)) - 0.44;
                float n2 = vnoise(p * 10.0 + float2(uTime * 0.25, seed * 1.7)) - 0.5;
                return width * (1.0 + n * wob * 2.2 + n2 * wob * 0.7) - edgeD(uv);
            }
            // ink drips hanging from the top edge: > 0 inside
            float drips(float2 uv, float len, float seed, float top)
            {
                const float N = 19.0;
                float x = uv.x * N;
                float id = floor(x);
                float h = hash12(float2(id, seed));
                float h2 = hash12(float2(id, seed + 7.3));
                float fx = (frac(x) - 0.5 - (h2 - 0.5) * 0.5) / N * uAspect;   // horizontal distance, height units
                float L = len * (0.12 + 0.88 * h * h) * (0.9 + 0.1 * sin(uTime * (0.7 + h) + h * 6.28));
                float y = 1.0 - uv.y - top;
                if (y < -0.02) return -1.0;
                float w = (0.005 + 0.011 * h2) * (0.55 + 0.45 * step(0.35, h));
                float bulb = w * 1.55;
                float inTail = saturate(y / max(L, 1e-4));
                float rad = lerp(w * 1.2, w, smoothstep(0.0, 0.3, inTail));
                rad = lerp(rad, bulb, smoothstep(0.8, 1.0, inTail));
                float d = length(float2(fx, max(y - L, 0.0))) - rad;
                return -d;
            }
            // glossy wet-ink shading for a surface with normal n
            float3 inkShade(float3 inkCol, float3 behind, float3 n, float thick)
            {
                float3 L = normalize(float3(-0.42, 0.62, 0.66));
                float ndl = saturate(dot(n, L));
                float3 H = normalize(L + float3(0.0, 0.0, 1.0));
                float spec = pow(saturate(dot(n, H)), 64.0);
                float spec2 = pow(saturate(dot(n, normalize(float3(0.5, -0.3, 0.8)))), 18.0);
                float fres = pow(1.0 - saturate(n.z), 2.0);
                float3 base = inkCol * (0.42 + 0.62 * ndl);
                base = lerp(base, behind * (0.35 + inkCol * 1.1), (1.0 - thick) * 0.28);
                return base * (1.0 - fres * 0.45) + spec * 2.4 + spec2 * inkCol * 0.25;
            }
            float3 sceneRaw(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb; }
            float3 scene(float2 uv) { return grade(sceneRaw(uv), uv); }   // one graded tap (the refractions)
            float3 sceneTap(float2 uv, float2 ca)                          // raw: graded by the caller
            {
                if (uChroma > 0.0005) return float3(sceneRaw(uv + ca).r, sceneRaw(uv).g, sceneRaw(uv - ca).b);
                return sceneRaw(uv);
            }
            float4 lens(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_LensTex, sampler_LensTex, uv, 0); }

            float3 neutralToneMapping(float3 color)
            {
                const float StartCompression = 0.8 - 0.04;
                const float Desaturation = 0.15;
                color *= uToneExposure;
                float x = min(color.r, min(color.g, color.b));
                float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
                color -= offset;
                float peak = max(color.r, max(color.g, color.b));
                if (peak < StartCompression) return color;
                float d = 1.0 - StartCompression;
                float newPeak = 1.0 - d * d / (peak + d - StartCompression);
                color *= newPeak / peak;
                float g = 1.0 - 1.0 / (Desaturation * (peak - newPeak) + 1.0);
                return lerp(color, newPeak.xxx, g);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 vUv = input.texcoord;
                float2 uv = vUv;
                float2 c0 = vUv - 0.5;
                float2 q = c0 * float2(uAspect, 1.0);
                float r = length(q);

                // ------------------------------------------------ geometric distortion
                uv = uPunchPos + (uv - uPunchPos) * (1.0 - uPunch);
                if (uStretch > 0.0001) { float2 d = uv - 0.5; float2 da = d * float2(uAspect, 1.0); uv = 0.5 + d * (1.0 - uStretch * dot(da, da)); }
                if (uSwim.a > 0.001) uv += float2(sin(uv.y * 37.0 + uTime * 2.6) + 0.5 * sin(uv.y * 71.0 - uTime * 3.3), cos(uv.x * 29.0 + uTime * 2.1)) * 0.0011 * uSwim.a;
                if (uBlast > 0.001)
                {
                    float2 bd = (uv - uBlastPos) * float2(uAspect, 1.0);
                    float bl = length(bd);
                    float ring = exp(-pow((bl - uBlastRing) * 18.0, 2.0));
                    uv -= (bd / max(bl, 1e-4)) / float2(uAspect, 1.0) * ring * 0.028 * uBlast;
                }

                // ------------------------------------------------ sampling: radial blurs + chromatic split
                float edgeW = smoothstep(0.22, 0.95, r);
                float2 blurDir = (float2(0.5, 0.5) - uv) * (uSpeed * 0.055 * edgeW) + (uBlastPos - uv) * (uBlast * 0.05);
                float2 ca = c0 * uChroma * 0.011 * (0.35 + r);
                float3 col;
                if (dot(blurDir, blurDir) > 1e-7)
                {
                    col = 0;
                    [loop] for (int i = 0; i < 8; i++)
                    {
                        if (i >= (int)uTaps) break;
                        float t = (float)i / (uTaps - 1.0);
                        col += sceneTap(uv + blurDir * t, ca);
                    }
                    col /= uTaps;
                }
                else col = sceneTap(uv, ca);
                col = grade(col, uv);

                // ------------------------------------------------ grading-type adjustments
                float l0 = luma(col);
                col = max(lerp(l0.xxx, col, uSat * (1.0 - uDesat)), 0.0);
                if (uFocus > 0.001)
                {
                    float v = smoothstep(0.3, 0.92, r);
                    col *= 1.0 - v * uFocus * 0.5;
                    col += uCharge.rgb * exp(-abs(r - lerp(0.95, 0.3, uCharge.a)) * 40.0) * uCharge.a * 0.35 * step(0.01, uCharge.a);
                }

                // ------------------------------------------------ speed streaks
                if (uSpeed > 0.001)
                {
                    float ang = atan2(q.y, q.x);
                    float a = ang / 6.28318 * 96.0;
                    float id = floor(a);
                    float h = hash12(float2(id, 7.0));
                    float lane = abs(frac(a) - 0.5);
                    float lw = 0.05 + 0.1 * h;
                    float streak = smoothstep(lw, lw * 0.25, lane);
                    float mv = frac(r * (1.2 + h) - uTime * (2.2 + 2.4 * h) + h * 10.0);
                    float dash = smoothstep(0.0, 0.08, mv) * smoothstep(0.55, 0.25, mv);
                    float s = streak * dash * smoothstep(0.42, 1.0, r) * step(0.5, h) * uSpeed;
                    col += uSpeedTint * s * 1.3;
                }

                // ------------------------------------------------ swim: submerged tint + caustic glints
                if (uSwim.a > 0.001)
                {
                    float v = smoothstep(0.35, 1.05, r);
                    col = lerp(col, col * (0.55 + uSwim.rgb * 0.9), v * 0.45 * uSwim.a);
                    float cst = vnoise(q * 16.0 + float2(uTime * 0.7, -uTime * 0.4)) * vnoise(q * 21.0 - float2(uTime * 0.5, uTime * 0.6));
                    col += uSwim.rgb * pow(cst, 3.0) * 1.6 * uSwim.a * v;
                }

                // ------------------------------------------------ low HP heartbeat vignette
                if (uHeart.a > 0.001 || uHurt > 0.001)
                {
                    float v = smoothstep(0.42, 1.08, r + (fbm(q * 2.6 + uTime * 0.08) - 0.44) * 0.18);
                    float k = clamp(v * (uHurt * 0.5 + uHeart.a * 0.65), 0.0, 0.9);
                    col = lerp(col, col * 0.3 + uHeart.rgb * (0.12 + 0.22 * uHeart.a), k);
                }

                // ------------------------------------------------ final-seconds urgency
                if (uUrgency.a > 0.001)
                {
                    float v = smoothstep(0.5, 1.12, r);
                    col = lerp(col, col * float3(1.1, 0.78, 0.72) + uUrgency.rgb * 0.2, v * uUrgency.a);
                }

                // ------------------------------------------------ special aura / super-jump charge / kill flash / spawn shimmer
                if (uAura.a > 0.001)
                {
                    float e = edgeD(vUv);
                    float ang = atan2(q.y, q.x);
                    float flow = vnoise(float2(ang * 4.0 - uTime * 1.2, e * 10.0 - uTime * 2.6));
                    float rim = exp(-e * 55.0) * (0.55 + 0.6 * flow);
                    float lane = 0.5 + 0.5 * sin(ang * 26.0 - uTime * 7.0 + flow * 3.0);
                    float dashes = smoothstep(0.82, 0.97, lane) * exp(-e * 22.0) * 0.9;
                    float tint = smoothstep(0.16, 0.0, e) * 0.22;
                    col = lerp(col, col * (0.7 + uAura.rgb * 0.45), tint * uAura.a);
                    col += uAura.rgb * (rim + dashes) * uAura.a;
                }
                if (uKill.a > 0.001) col += uKill.rgb * smoothstep(0.5, 1.15, r) * uKill.a;
                if (uShimmer.a > 0.001)
                {
                    float s = 0.5 + 0.5 * sin(uTime * 9.0 + r * 24.0 - atan2(q.y, q.x) * 3.0);
                    col += uShimmer.rgb * smoothstep(0.62, 1.12, r) * s * uShimmer.a * 0.35;
                }

                // ------------------------------------------------ blast glow
                if (uBlast > 0.001)
                {
                    float bd = length((vUv - uBlastPos) * float2(uAspect, 1.0));
                    col += uBlastColor * exp(-bd * 6.0) * uBlast * 0.2;
                }

                // ------------------------------------------------ enemy ink underfoot: gooey edge band
                if (uEdgeInk.a > 0.001)
                {
                    float bottom = smoothstep(0.6, 0.0, vUv.y);
                    float w = uEdgeInk.a * (0.002 + 0.08 * bottom * bottom + 0.012 * bottom);
                    float f = gooBand(vUv, w, 0.85, 11.0);
                    float aa = fwidth(f) + 0.0015;
                    float m = smoothstep(-aa, aa, f);
                    float hgt = smoothstep(0.0, 0.028, f);
                    float3 n = normalize(float3(-float2(ddx(hgt), ddy(hgt)) * 0.028 * uRes.y * 0.9, 1.0));
                    if (m > 0.0) col = lerp(col, inkShade(uEdgeInk.rgb, col, n, hgt), m * 0.94);
                }

                // ------------------------------------------------ lens ink (metaball field rendered by pass 1)
                if (uLensOn > 0.5)
                {
                    float4 Lc = lens(vUv);
                    float fs = Lc.r + Lc.g;
                    float2 tx = uLensTexel * 1.5;
                    float4 Lx1 = lens(vUv + float2(tx.x, 0.0)), Lx0 = lens(vUv - float2(tx.x, 0.0));
                    float4 Ly1 = lens(vUv + float2(0.0, tx.y)), Ly0 = lens(vUv - float2(0.0, tx.y));
                    float aaS = fwidth(fs) * 1.1 + 0.012;
                    if (fs > 0.03)
                    {
                        float2 gi = float2((Lx1.r + Lx1.g) - (Lx0.r + Lx0.g), (Ly1.r + Ly1.g) - (Ly0.r + Ly0.g));
                        float3 n = normalize(float3(-gi * 1.35, 1.0));
                        float cov = smoothstep(0.5 - aaS, 0.5 + aaS, fs);
                        float film = smoothstep(0.08, 0.5, fs) * (1.0 - cov);
                        float thick = saturate((fs - 0.5) * 1.3);
                        float3 inkCol = (Lc.r * uLensColA + Lc.g * uLensColB) / max(fs, 1e-4);
                        float3 behind = scene(vUv + n.xy * 0.03);
                        float3 body = inkShade(inkCol, behind, n, thick);
                        float rim = smoothstep(0.5, 0.56, fs) * (1.0 - smoothstep(0.56, 0.75, fs));
                        body *= 1.0 - rim * 0.3;
                        col = lerp(col, behind * lerp(float3(1.0, 1.0, 1.0), inkCol * 1.5 + 0.1, 0.55), film * 0.42);
                        col = lerp(col, body, cov);
                    }
                    float fw = Lc.b;
                    float aaW = fwidth(fw) * 1.1 + 0.012;
                    if (fw > 0.03)
                    {
                        float wx = Lx1.b - Lx0.b, wy = Ly1.b - Ly0.b;
                        float3 n = normalize(float3(-float2(wx, wy) * 1.6, 1.0));
                        float cov = smoothstep(0.5 - aaW, 0.5 + aaW, fw);
                        float3 refr = scene(vUv - n.xy * 0.07);
                        float3 L = normalize(float3(-0.42, 0.62, 0.66));
                        float spec = pow(saturate(dot(n, normalize(L + float3(0.0, 0.0, 1.0)))), 80.0);
                        float fres = pow(1.0 - n.z, 1.6);
                        float3 wcol = refr * (1.02 - fres * 0.55) * float3(0.93, 0.98, 1.04) + spec * 2.6;
                        col = lerp(col, wcol, cov);
                        col = lerp(col, col * 0.92, smoothstep(0.1, 0.5, fw) * (1.0 - cov) * 0.4);
                    }
                }

                // ------------------------------------------------ splatted ink flood + respawn iris reveal
                if (uFlood.a > 0.001)
                {
                    float width = uFlood.a * 1.05;
                    float f = gooBand(vUv, width, 0.3 * (1.0 - 0.5 * smoothstep(0.7, 1.0, uFlood.a)), 3.7);
                    f = max(f, drips(vUv, uFloodDrip, 1.3, width * 0.8));
                    if (uHole > 0.0)
                    {
                        float hn = (fbm(q * 4.5 + float2(uTime * 0.4, 0.0)) - 0.44) * 0.16;
                        f = min(f, r + hn - uHole);
                    }
                    float aa = fwidth(f) + 0.0015;
                    float m = smoothstep(-aa, aa, f);
                    // thickness: bevelled rim + slow glossy undulations inside the sheet
                    float und = fbm(q * 2.2 + float2(uTime * 0.05, -uTime * 0.03)) - 0.44;
                    float hgt = smoothstep(0.0, 0.05, f) + und * 1.6 * smoothstep(0.01, 0.16, f);
                    float3 n = normalize(float3(-float2(ddx(hgt), ddy(hgt)) * 0.05 * uRes.y * 0.8, 1.0));
                    if (m > 0.0)
                    {
                        if (uFloodClear > 0.5)
                        {
                            // sea water sheet: refract + tint instead of opaque ink
                            float3 refr = scene(vUv - n.xy * 0.09);
                            float3 L = normalize(float3(-0.42, 0.62, 0.66));
                            float spec = pow(saturate(dot(n, normalize(L + float3(0.0, 0.0, 1.0)))), 70.0);
                            float3 w = lerp(refr, refr * uFlood.rgb * 2.2 + uFlood.rgb * 0.12, 0.55 + 0.3 * saturate(hgt)) + spec * 2.2;
                            col = lerp(col, w, m);
                        }
                        else
                        {
                            float grain = vnoise(q * 60.0) * 0.05;
                            col = lerp(col, inkShade(uFlood.rgb * (0.94 + grain), col, n, saturate(hgt)), m);
                        }
                    }
                    if (uHole > 0.0)
                    {
                        float rd = abs(r + (fbm(q * 4.5 + float2(uTime * 0.4, 0.0)) - 0.44) * 0.16 - uHole);
                        col += uHoleRim * exp(-rd * 26.0) * 0.9 * (1.0 - smoothstep(0.9, 1.25, uHole));
                    }
                }

                // ------------------------------------------------ whiteout flash
                if (uFlash.a > 0.001)
                {
                    col = lerp(col, luma(col).xxx, clamp(uFlash.a * 0.35, 0.0, 0.5));
                    col += uFlash.rgb * uFlash.a * (0.2 + 0.8 * smoothstep(0.12, 0.95, r));   // edge-weighted: the centre (the action) stays readable
                }
                return half4(neutralToneMapping(col), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Lens"
            ZTest Always ZWrite Off Cull Off
            Blend One One, One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float uAspect;
            // POSITION = quad corner (−1..1); TEXCOORD0 iA = x, y (uv, y up), rx, ry (screen-height units);
            // TEXCOORD1 iB = rotation, intensity, channel (0 enemy, 1 own, 2 water)
            struct A { float3 corner : POSITION; float4 iA : TEXCOORD0; float4 iB : TEXCOORD1; };
            struct V { float4 pos : SV_POSITION; float2 p : TEXCOORD0; float I : TEXCOORD1; float3 ch : TEXCOORD2; };
            V vert(A i)
            {
                V o;
                float2 corner = i.corner.xy;
                float c = cos(i.iB.x), s = sin(i.iB.x);
                float2 lp = float2(corner.x * i.iA.z, corner.y * i.iA.w);
                float2 rp = float2(c * lp.x - s * lp.y, s * lp.x + c * lp.y);
                float2 p = i.iA.xy + float2(rp.x / uAspect, rp.y);
                o.p = corner; o.I = i.iB.y;
                o.ch = i.iB.z < 0.5 ? float3(1.0, 0.0, 0.0) : i.iB.z < 1.5 ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0);
                float2 cp = p * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                cp.y = -cp.y;   // raw clip coordinates into a render texture
                #endif
                o.pos = float4(cp, 0.5, 1.0);
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float d2 = dot(i.p, i.p);
                if (d2 >= 1.0) discard;
                float k = 1.0 - d2; k = k * k;
                return float4(i.ch * k * i.I, 0.0);
            }
            ENDHLSL
        }
    }
}
