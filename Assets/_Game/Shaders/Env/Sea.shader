// Port of environment.js SEA_VERT / SEA_FRAG for a baked stage: the open sea, and (keyword MARINA, the stages with
// layout.water = 'marina': Lockgate, Halyard) GLSL_SEA_MARINA. Vertex: the long swell (three sines, calmer near the deck via the baked deck distance field). Fragment: wave
// texture normals at four scales, turquoise shallows by the pier, lit crests, sky-gradient reflection with Fresnel,
// sun glints, the real sun shadow + the analytic deck-slab shadow, lapping foam along the deck edge and rings round
// pilings / boats (foam field), aerial haze. All in three space (the env uniforms are three-space values; vWorld =
// Unity world with z negated). Globals (uZenith, uSeaDeep, … uWaveTex, uFoamTex, uDeckField) come from
// World/StageEnvironment.cs, uTime = _StageTime (World/StageAnimator.cs). Linear HDR out, no fog (three: fog off).
// MARINA: sheltered harbour water — no sea inside hulls (the deck field's G channel), deep shade under floating slabs,
// calm channels with ripples bounced off the faces, sky + baked clouds + the far-reflection cube (+ the planar
// reflection, uReflOn, on the tiers that render it), froth where something stands in the water.
Shader "Inkwave/Env/Sea"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "EnvCommon.hlsl"
        float4 uSeaDeep, uSeaShallow, uSeaCrest, uFoamColor, uSunLight, uSeaAmbient, uFoamRect, uDeckFieldRect, uDeckFieldK, uDeckBox;
        float uSunSpec, uWaveStrength;
        TEXTURE2D(uWaveTex); SAMPLER(sampler_uWaveTex);
        TEXTURE2D(uFoamTex); SAMPLER(sampler_uFoamTex);
        TEXTURE2D(uDeckField); SAMPLER(sampler_uDeckField);
        float4 uWetBox, uArena;

        // ---- GLSL_DECK (DECK_FIELD)
        float sdRect(float2 p, float4 r)
        {
            float2 c = (r.xy + r.zw) * 0.5, h = (r.zw - r.xy) * 0.5;
            float2 q = abs(p - c) - h;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
        }
        float2 deckField2(float2 p) { return SAMPLE_TEXTURE2D_LOD(uDeckField, sampler_uDeckField, saturate((p - uDeckFieldRect.xy) * uDeckFieldRect.zw), 0).rg; }
        float deckField(float2 p) { return deckField2(p).r; }
        float sdDeck(float2 p) { return max(deckField(p), sdRect(p, uDeckBox)); }
        // MARINA: the hull union (G) and the sheltered basin around the arena
        float sdWet(float2 p) { return max(deckField2(p).g, sdRect(p, uWetBox)); }
        float basinK(float2 p) { return smoothstep(60.0, 210.0, sdRect(p, uArena)); }   // 0 in the basin → 1 open sea
        // ---- GLSL_SWELL
        float swell(float2 p, float t, out float2 g)
        {
            float h = 0.0; g = 0.0;
            float2 k; float ph;
            k = float2(0.110, 0.047); ph = dot(p, k) + t * 0.95;        h += 0.45 * sin(ph); g += 0.45 * k * cos(ph);
            k = float2(-0.052, 0.097); ph = dot(p, k) + t * 1.13 + 1.7; h += 0.35 * sin(ph); g += 0.35 * k * cos(ph);
            k = float2(0.173, -0.141); ph = dot(p, k) + t * 1.61 + 4.1; h += 0.20 * sin(ph); g += 0.20 * k * cos(ph);
            return h;
        }
        float swellAmp(float dDeck) { return lerp(0.035, 0.16, smoothstep(3.0, 70.0, dDeck)); }

        struct A { float4 positionOS : POSITION; };
        struct V { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; float2 swellGrad : TEXCOORD1; float deckD : TEXCOORD2; float3 positionWS : TEXCOORD3; };
        V seaVert(A i)
        {
            V o;
            float3 w = TransformObjectToWorld(i.positionOS.xyz) * MIR;   // three space
            float dd = sdDeck(w.xz);
        #if MARINA
            dd = min(dd, sdWet(w.xz));
        #endif
            float amp = swellAmp(dd);
        #if MARINA
            amp *= lerp(0.45, 1.0, basinK(w.xz));
        #endif
            float2 g;
            float h = swell(w.xz, _StageTime, g);
            w.y += h * amp;
            o.world = w; o.swellGrad = g * amp; o.deckD = dd;
            o.positionWS = w * MIR;
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex seaVert
            #pragma fragment frag
            #pragma multi_compile_local _ MARINA
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        #if MARINA
            // ---- GLSL_SEA_MARINA
            TEXTURE2D(uReflTex); SAMPLER(sampler_uReflTex);
            float4x4 uReflMat;   // three-space world → reflection texture (clip → uv), set with the reflection render
            float uReflOn;
            TEXTURECUBE(uFarCube); SAMPLER(sampler_uFarCube);
            float uFarOn;
            TEXTURE2D(uCloudTex); SAMPLER(sampler_uCloudTex);
            float4 uCloudParams, uChannelCol, uShadeCol, uMarinaK;
            // distance (m) + outward unit gradient (world xz) of the deck (R) and hull (G) unions: five taps of the field
            void deckWetG(float2 p, out float3 gd, out float3 gw)
            {
                float h = uDeckFieldK.x;
                float2 c = deckField2(p);
                float2 dx = deckField2(p + float2(h, 0.0)) - deckField2(p - float2(h, 0.0));
                float2 dz = deckField2(p + float2(0.0, h)) - deckField2(p - float2(0.0, h));
                float2 nd = float2(dx.x, dz.x), nw = float2(dx.y, dz.y);
                float ld = length(nd), lw = length(nw);
                gd = float3(max(c.x, sdRect(p, uDeckBox)), ld > 1e-5 ? nd / ld : float2(0.0, 1.0));
                gw = float3(max(c.y, sdRect(p, uWetBox)), lw > 1e-5 ? nw / lw : float2(0.0, 1.0));
            }
            float3 skyRefl(float3 R, float uTime)
            {
                float3 c = skyGradient(normalize(R + float3(0.0, 0.015, 0.0)));
                float u = atan2(R.z, R.x) / 6.28318531 + 0.5 + uTime * 0.00035 * uCloudParams.z;
                float v = pow(saturate(R.y), 1.0 / 1.6);
                float4 cl = SAMPLE_TEXTURE2D_LOD(uCloudTex, sampler_uCloudTex, float2(u, v), 0) * smoothstep(-0.002, 0.012, R.y);
                return c * (1.0 - cl.a) + cl.rgb;
            }
            half4 frag(V i) : SV_Target
            {
                float uTime = _StageTime;
                float3 P = i.world;
                float3 toCam = threeCameraPos() - P;
                float dist = length(toCam);
                float3 Vd = toCam / dist;
                float2 p = P.xz;
                float detail = 1.0 - smoothstep(35.0, 380.0, dist);

                // the per-rect work only matters near the stage: past 24 m from the arena every face is out of reach
                float dA = sdRect(p, uArena);
                float3 gw = float3(dA, 0.0, 1.0), gd = gw;
                if (dA < 24.0)
                {
                    deckWetG(p, gd, gw);
                    clip(gw.x + 0.03);   // inside a hull / over a sunken floor: no sea
                }
                float3 gs = gd.x < gw.x ? gd : gw;   // nearest face: distance + outward normal
                float dS = gs.x;
                float shelter = smoothstep(0.3, 9.0, max(dS, 0.0));

                float4 w1 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.041 + uTime * float2(0.012, 0.007));
                float4 w2 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.097 + float2(0.37, 0.61) + uTime * float2(-0.019, 0.013));
                float4 w3 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.0083 + uTime * float2(0.0034, -0.0022));
                float nearF = 1.0 - smoothstep(6.0, 40.0, dist);
                float4 w4 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.29 + float2(0.71, 0.13) + uTime * float2(0.031, -0.026));
                float2 g = (w3.xy - 0.5) * 0.9 + ((w1.xy - 0.5) * 0.85 + (w2.xy - 0.5) * 0.55) * lerp(0.3, 1.0, detail);
                float basin = smoothstep(60.0, 210.0, dA);   // = basinK(p)
                g *= uWaveStrength * 0.42 * lerp(uMarinaK.x, 1.0, shelter) * lerp(0.62, 1.0, basin);
                // fine cat's-paw ripples close to the camera are not damped: glassy, never dead flat
                g += (w4.xy - 0.5) * 0.45 * nearF * uWaveStrength * 0.42 * 0.85;
                // ripples bounced off the faces: crests parallel to the nearest face, running outward, gone within ~3 m
                float along = dot(p, float2(-gs.z, gs.y));
                float ph1 = dS * 4.4 - uTime * 1.8 + sin(along * 0.62 + uTime * 0.55) * 0.9 + w2.z * 3.0;
                float ph2 = dS * 7.1 - uTime * 2.6 + sin(along * 1.25 - uTime * 0.45) * 0.8 + w1.z * 2.2;
                float lapA = uMarinaK.y * exp(-max(dS, 0.0) * 0.85) * smoothstep(-0.25, 0.1, dS) * (0.4 + 0.9 * w3.z);
                g += gs.yz * lapA * (0.055 * sin(ph1) + 0.03 * sin(ph2)) * detail;
                float2 gRip = g;
                g += i.swellGrad;
                float3 N = normalize(float3(-g.x, 1.0, -g.y));
                float crest = (w1.z * 0.9 + w2.z * 0.5 + w3.z * 0.9) / 2.3;

                float2 fuv = (p - uFoamRect.xy) * uFoamRect.zw;
                float inField = step(0.0, fuv.x) * step(fuv.x, 1.0) * step(0.0, fuv.y) * step(fuv.y, 1.0);
                float dObj = lerp(uMarinaK.w, SAMPLE_TEXTURE2D(uFoamTex, sampler_uFoamTex, saturate(fuv)).r * uMarinaK.w, inField);

                // light: the shadow map (it covers every slab and hull here); no sky / sun under the floating slabs
                float shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS));
                float under = smoothstep(0.0, -0.8, gd.x);
                float skyVis = lerp(0.55, 1.0, smoothstep(-0.2, 3.0, dS)) * (1.0 - 0.9 * under);

                float3 body = lerp(uSeaDeep.rgb, uSeaShallow.rgb, saturate(0.4 + 0.5 * (w3.z - 0.5)));
                body = lerp(uChannelCol.rgb, body, 0.3 + 0.7 * shelter);
                body += uSeaCrest.rgb * smoothstep(0.55, 0.95, crest) * (0.3 + 0.7 * shadow) * 0.3 * lerp(0.25, 1.0, detail) * shelter;
                float NdL = max(dot(N, uSunDir.xyz), 0.0);
                float3 lit = body * (uSeaAmbient.rgb * skyVis + uSunLight.rgb * (0.35 + 0.65 * NdL) * shadow * 0.5);

                // reflection: sky + clouds, then the planar reflection of everything standing above the water
                float3 R = reflect(-Vd, N);
                R.y = abs(R.y);
                float3 refl = skyRefl(R, uTime);
                float occl = 0.0;
                if (uFarOn > 0.5)
                {
                    // DEVIATION: the baked far cube is 256² (the web's is 512²), so its mip level is one lower
                    float lod = clamp(log2(1.0 + dist * 0.008) + length(gRip) * 4.0, 0.0, 5.0) - 1.0;
                    float4 fc = SAMPLE_TEXTURECUBE_LOD(uFarCube, sampler_uFarCube, R * MIR, max(lod, 0.0));   // (the cube is stored for Unity's mirrored world)
                    float fa = saturate(fc.a);
                    refl = refl * (1.0 - fa) + fc.rgb;
                    occl = fa;
                }
                refl *= skyVis;
                if (uReflOn > 0.5)
                {
                    float2 off = (N.xz - i.swellGrad * 0.5) * uMarinaK.z;
                    float4 rp = mul(uReflMat, float4(P.x + off.x, WATER_Y, P.z + off.y, 1.0));
                    float2 ruv = rp.xy / max(rp.w, 1e-4);
                    float lod = clamp(log2(1.0 + dist * 0.035) + length(gRip) * 5.0, 0.0, 4.5);
                    float4 rc = SAMPLE_TEXTURE2D_LOD(uReflTex, sampler_uReflTex, clamp(ruv, 0.001, 0.999), lod);
                    float ra = saturate(rc.a);   // coverage: anything additive in the mirror must never push it past 1
                    refl = refl * (1.0 - ra) + rc.rgb;
                    occl = max(occl, ra);
                }
                float NdV = saturate(dot(N, Vd));
                float fres = min((0.025 + 0.975 * pow(1.0 - NdV, 5.0)) * 1.1, 1.0);
                float3 col = lerp(lit, refl, fres);
                col = lerp(col, uShadeCol.rgb * (uSeaAmbient.rgb + 0.02), under * 0.85);

                // sun glints (blocked by shadows and by anything reflected in front of the sky)
                float rs = saturate(dot(R, uSunDir.xyz));
                float spec = pow(rs, 1600.0) * 9.0 + pow(rs, 200.0) * 0.38 + pow(rs, 24.0) * 0.04;
                col += uSunLight.rgb * spec * uSunSpec * shadow * (1.0 - under) * (1.0 - occl);

                // foam — a thin, broken froth line where the water laps a hull or anything standing in it, a few drifting
                // clumps, faint rings pushed off by the lapping
                float dC = min(gw.x, dObj);
                if (dC < 1.2)
                {
                    float fn = w2.z * 0.6 + w1.z * 0.4;
                    float nA = vnoise2(p * 3.3 + uTime * float2(0.13, -0.09));
                    float nB = vnoise2(p * 0.8 + float2(17.0, 3.0) - uTime * float2(0.05, 0.03));
                    float froth = nA * 0.55 + nB * 0.45;
                    float contact = smoothstep(0.03 + 0.07 * nA, 0.0, dC) * (0.35 + 0.65 * smoothstep(0.3, 0.7, nB)) * smoothstep(-0.04, 0.0, gw.x);
                    float clump = smoothstep(0.66, 0.86, froth) * smoothstep(0.7, 0.05, dC) * smoothstep(0.35, 0.8, nB);
                    float lapF = smoothstep(0.05, 0.0, abs(frac(dC * 1.5 - uTime * 0.2 + fn * 0.4) - 0.5) - 0.46)
                        * smoothstep(1.1, 0.1, dC) * smoothstep(0.4, 0.75, nB);
                    float foam = saturate(contact * 0.7 + clump * 0.35 + lapF * 0.15) * (1.0 - 0.8 * under);
                    float3 foamCol = uFoamColor.rgb * (uSeaAmbient.rgb * 1.2 * skyVis + uSunLight.rgb * (0.3 + 0.7 * shadow) * 0.55);
                    col = lerp(col, foamCol, foam * detail);
                }

                col = applyHaze(col, P);
                return half4(col, 1.0);
            }
        #else
            half4 frag(V i) : SV_Target
            {
                float uTime = _StageTime;
                float3 P = i.world;
                float3 camPos = threeCameraPos();
                float3 toCam = camPos - P;
                float dist = length(toCam);
                float3 Vd = toCam / dist;
                float2 p = P.xz;
                float detail = 1.0 - smoothstep(35.0, 380.0, dist);

                float4 w1 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.041 + uTime * float2(0.012, 0.007));
                float4 w2 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.097 + float2(0.37, 0.61) + uTime * float2(-0.019, 0.013));
                float4 w3 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.0083 + uTime * float2(0.0034, -0.0022));
                float nearF = 1.0 - smoothstep(6.0, 40.0, dist);
                float4 w4 = SAMPLE_TEXTURE2D(uWaveTex, sampler_uWaveTex, p * 0.29 + float2(0.71, 0.13) + uTime * float2(0.031, -0.026));
                float2 g = (w3.xy - 0.5) * 0.9 + ((w1.xy - 0.5) * 0.85 + (w2.xy - 0.5) * 0.55) * lerp(0.3, 1.0, detail) + (w4.xy - 0.5) * 0.45 * nearF;
                g = g * uWaveStrength * 0.42 + i.swellGrad;
                float3 N = normalize(float3(-g.x, 1.0, -g.y));
                float crest = (w1.z * 0.9 + w2.z * 0.5 + w3.z * 0.9) / 2.3;

                float dEdge = sdDeck(p);
                // the sea never shows through inside the arena footprint (e.g. dry-dock trenches below sea level)
                clip(dEdge + 0.05);
                float2 fuv = (p - uFoamRect.xy) * uFoamRect.zw;
                float inField = step(0.0, fuv.x) * step(fuv.x, 1.0) * step(0.0, fuv.y) * step(fuv.y, 1.0);
                float dObj = lerp(8.0, SAMPLE_TEXTURE2D(uFoamTex, sampler_uFoamTex, saturate(fuv)).r * 8.0, inField);

                // shadows: real shadow map + the analytic deck-slab shadow outside the shadow camera
                float sm = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS));
                float2 q = p + uSunDir.xz * ((-0.6 - P.y) / max(uSunDir.y, 0.06));
                float ash = smoothstep(-0.2, 0.45, sdDeck(q));
                float shadow = min(sm, ash);
                float under = smoothstep(0.3, -2.4, dEdge);

                // body colour: turquoise shallows near the pier, deep blue further out; crests catch light
                float shallow = smoothstep(8.0, 0.5, dEdge) * (0.7 + 0.6 * (w3.z - 0.5));
                float3 body = lerp(uSeaDeep.rgb, uSeaShallow.rgb, saturate(shallow) * 0.6);
                body += uSeaCrest.rgb * smoothstep(0.55, 0.95, crest) * (0.3 + 0.7 * shadow) * 0.4 * lerp(0.25, 1.0, detail);
                float NdL = max(dot(N, uSunDir.xyz), 0.0);
                float3 lit = body * (uSeaAmbient.rgb + uSunLight.rgb * (0.4 + 0.6 * NdL) * shadow * 0.55);

                // reflection of the sky
                float3 R = reflect(-Vd, N);
                R.y = abs(R.y);
                float3 refl = skyGradient(normalize(R + float3(0.0, 0.015, 0.0)));
                float NdV = saturate(dot(N, Vd));
                float fres = 0.035 + 0.965 * pow(1.0 - NdV, 5.0);
                fres = min(fres * 1.1, 1.0);
                float3 col = lerp(lit, refl, fres * lerp(1.0, 0.45, under));
                col *= lerp(1.0, 0.2, under);

                // sun glint: broad sheen + tight sparkles from the fine normals
                float rs = saturate(dot(R, uSunDir.xyz));
                float spec = pow(rs, 1600.0) * 9.0 + pow(rs, 200.0) * 0.38 + pow(rs, 24.0) * 0.04;
                col += uSunLight.rgb * spec * uSunSpec * shadow * (1.0 - under);

                // foam: lapping band along the deck edge, rings around pilings / boats / buoys
                float fn = w2.z * 0.6 + w1.z * 0.4;
                float edgeF = smoothstep(0.75, 0.0, dEdge + (fn - 0.5) * 0.9) * smoothstep(-1.0, -0.2, dEdge);
                float lapPhase = frac(dEdge * 0.7 - uTime * 0.3);
                float lap = smoothstep(0.1, 0.0, abs(lapPhase - 0.5) - 0.4) * smoothstep(3.4, 0.5, dEdge) * step(0.0, dEdge);
                lap *= smoothstep(0.35, 0.7, fn + 0.15);
                float objF = smoothstep(0.55, 0.0, dObj + (fn - 0.5) * 0.45);
                objF += 0.45 * smoothstep(0.1, 0.0, abs(frac(dObj * 0.9 - uTime * 0.35) - 0.5) - 0.42) * smoothstep(2.2, 0.4, dObj) * smoothstep(0.35, 0.7, fn + 0.1);
                float foam = saturate(edgeF + lap * 0.5 + objF) * lerp(1.0, 0.35, under);
                float3 foamCol = uFoamColor.rgb * (uSeaAmbient.rgb * 1.3 + uSunLight.rgb * (0.35 + 0.65 * shadow) * 0.6);
                col = lerp(col, foamCol, foam * detail);

                col = applyHaze(col, P);
                return half4(col, 1.0);
            }
        #endif
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex seaVert
            #pragma fragment frag
            #pragma multi_compile_local _ MARINA
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
