// HULLBREAKER's materials (port of src/boss/bossMats.js): five patched physical materials (steel · cara · flesh · eye · junk)
// + the crablet's, all reading the per-vertex aM = (class, param, ao, extra) (TEXCOORD4) and the bind position (TEXCOORD5,
// three's vB), one shared uniform block (Boss/BossModel.cs writes it through a property block). GLSL bodies ported line by
// line; three's sheen is approximated by a soft rim lobe, the rest is URP PBR with clearcoat. One variant per material.
Shader "Inkwave/Boss/Body"
{
    Properties
    {
        _Cull ("Cull", Float) = 2
        _BStencil ("Stencil atlas", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_local_fragment BOSS_STEEL BOSS_CARA BOSS_FLESH BOSS_EYE BOSS_JUNK BOSS_CRAB
            #define _CLEARCOAT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "BossCommon.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 aM : TEXCOORD4; float3 bind : TEXCOORD5; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float4 vM : TEXCOORD2; float3 vB : TEXCOORD3; float3 uvFog : TEXCOORD4; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.vM = i.aM; o.vB = i.bind; o.uvFog = float3(i.uv, ComputeFogFactor(p.positionCS.z));
                return o;
            }
            
            float bHash(float3 p){ p = frac(p * 0.3183099 + float3(0.1, 0.2, 0.3)); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float bNoise(float3 x){ float3 i = floor(x); float3 f = frac(x); f = f * f * (3.0 - 2.0 * f);
              return lerp(lerp(lerp(bHash(i), bHash(i + float3(1,0,0)), f.x), lerp(bHash(i + float3(0,1,0)), bHash(i + float3(1,1,0)), f.x), f.y),
                         lerp(lerp(bHash(i + float3(0,0,1)), bHash(i + float3(1,0,1)), f.x), lerp(bHash(i + float3(0,1,1)), bHash(i + float3(1,1,1)), f.x), f.y), f.z); }
            float bFbm(float3 p){ return 0.52 * bNoise(p) + 0.3 * bNoise(p * 2.13 + 7.1) + 0.18 * bNoise(p * 4.37 + 3.7); }
            float bH2(float2 p){ return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123); }
            float bN2(float2 p){ float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f); return lerp(lerp(bH2(i), bH2(i + float2(1, 0)), f.x), lerp(bH2(i + float2(0, 1)), bH2(i + float2(1, 1)), f.x), f.y); }
            // voronoi border distance (F2 − F1), 2D
            float bVoro(float2 p){ float2 n = floor(p), f = frac(p); float d1 = 8.0, d2 = 8.0;
              for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) { float2 g = float2(float(i), float(j)); float2 o = float2(bH2(n + g), bH2(n + g + 17.3)); float2 r = g + o - f; float d = dot(r, r);
                if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) d2 = d; }
              return sqrt(d2) - sqrt(d1); }
            float bVoro3(float3 p){ return bVoro(p.xy * 0.8 + p.z * 0.6) ; }
            float bAA(float x){ return max(fwidth(x), 1e-4); }
            float bLine(float d, float w){ float a = bAA(d); return 1.0 - smoothstep(w - a, w + a, d); }
            float3 bBumpN(float3 n, float h, float3 pos){
              float3 dpx = ddx(pos), dpy = ddy(pos); float3 r1 = cross(dpy, n), r2 = cross(n, dpx); float det = dot(dpx, r1);
              float3 g = sign(det) * (ddx(h) * r1 + ddy(h) * r2); return abs(det) > 1e-14 ? normalize(abs(det) * n - g) : n; }
            float3 bLin(float3 c){ return pow(c, ((float3)(2.2))); }
            // bind-space occlusion from the big masses: under the container floor, inside it, under the crab's head
            float bMassAO(float3 p){
              float3 q = mul(_BContInv, float4(p, 1.0)).xyz;
              float fx = 1.0 - smoothstep(1.0, 1.9, abs(q.x)), fz = 1.0 - smoothstep(2.8, 3.7, abs(q.z));
              float below = max(0.0, -1.3 - q.y);
              float under = fx * fz * (q.y < -1.25 ? exp(-below * 0.55) : 0.0);
              float inside = step(abs(q.x), 1.2) * step(abs(q.z), 2.98) * step(abs(q.y), 1.28) * (1.0 - smoothstep(2.3, 3.05, q.z));
              float head = (1.0 - smoothstep(0.9, 1.6, abs(p.x))) * smoothstep(1.9, 1.3, p.y) * smoothstep(0.6, 1.6, p.z) * (1.0 - smoothstep(3.2, 4.2, p.z));
              return clamp(1.0 - 0.62 * under - 0.6 * inside - 0.35 * head, 0.12, 1.0);
            }
            

            half4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                float4 vM = i.vM; float3 vB = i.vB; float2 vU = i.uvFog.xy;
                float3 n = normalize(i.normalWS); if (!frontFace) n = -n;
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 albedo = 1;
                
                  float bRough = 0.5, bMetal = 0.0, bBumpH = 0.0, bCC = 0.0, bCCR = 0.2, bSheen = 0.0; float3 bEmis = ((float3)(0.0)); float3 bSheenC = ((float3)(1.0));
                  float bAO = lerp(1.0, bMassAO(vB) * lerp(1.0, vM.z, 0.85), _BAO);
                  float3 bRimC = ((float3)(0.0)); float bRimP = 3.0;
                
            #if defined(BOSS_STEEL)
                
                  float cls = floor(vM.x + 0.5), pid = floor(vM.y + 0.5), ao = vM.z, ex = floor(vM.w + 0.5);
                  float3 P = vB; float2 uv = vU;
                  float n1 = bFbm(P * 0.9 + 1.7), n2 = bFbm(P * 5.5 + 3.1), n3 = bNoise(P * 29.0);
                  bool inner = !frontFace && cls < 1.5 && (pid < 4.5 || cls > 0.5);
                  bool backLeaf = !frontFace && cls < 0.5 && pid > 4.5;
                  float3 c = ((float3)(0.5));
                  float3 RUST = float3(0.24, 0.066, 0.02), RUSTD = float3(0.065, 0.02, 0.008), PRIMER = float3(0.25, 0.24, 0.215), BARE = float3(0.3, 0.32, 0.34);
                  if (cls < 1.5) {
                    // ---------------- painted panels / frame
                    float3 paint = cls < 0.5 ? float3(0.04, 0.26, 0.23) : float3(0.022, 0.1, 0.095);
                    float3 faded = cls < 0.5 ? float3(0.2, 0.46, 0.41) : float3(0.07, 0.2, 0.19);
                    float fade = smoothstep(0.35, 0.8, n1) * 0.55 + smoothstep(-0.2, 1.6, P.y - 3.3) * 0.35;
                    c = lerp(paint, faded, clamp(fade, 0.0, 1.0));
                    c *= 0.9 + 0.2 * bNoise(P * 3.0);
                    bool wall = cls < 0.5 && (pid < 4.5 || pid > 4.5 && pid < 8.5);
                    float H = 2.36;
                    // wear: bottom, top rail line, edges of panels, torn petals, flaps' rim
                    float edgeW = 0.0;
                    if (wall) edgeW = max(smoothstep(0.55, 0.0, uv.y), smoothstep(H - 0.25, H, uv.y) * 0.7);
                    if (cls > 0.5) edgeW = 0.55;
                    if (ex > 1.5) edgeW = 1.0;
                    // stencils (paint on top of paint: chipped with it)
                    float st = 0.0; float3 stC = float3(0.8, 0.77, 0.66);
                    if (wall) {
                      float2 a = ((float2)(-1.0));
                      if (pid < 1.5) a = float2((uv.x - 1.2) / 4.0, (uv.y - 1.24) / 1.0);                 // left wall logo
                      else if (pid < 2.5) a = float2((uv.x - 0.65) / 4.0, (uv.y - 1.24) / 1.0);            // right wall logo
                      if (a.x > 0.0 && a.x < 1.0 && a.y > 0.0 && a.y < 1.0) st = SAMPLE_TEXTURE2D(_BStencil, sampler_BStencil, float2(a.x, 0.5 + a.y * 0.5)).a;
                      if (pid > 2.5 && pid < 3.5) {                                                      // rear wall: code + placard
                        float2 b = float2((uv.x - 0.12) / 1.2, (uv.y - 1.72) / 0.6);
                        if (b.x > 0.0 && b.x < 1.0 && b.y > 0.0 && b.y < 1.0) st = SAMPLE_TEXTURE2D(_BStencil, sampler_BStencil, float2(b.x * 0.5, b.y * 0.5)).a;
                        float2 d = float2((uv.x - 1.42) / 0.62, (uv.y - 0.92) / 0.62);
                        if (d.x > 0.0 && d.x < 1.0 && d.y > 0.0 && d.y < 1.0) { float4 pl = SAMPLE_TEXTURE2D(_BStencil, sampler_BStencil, float2(0.5 + d.x * 0.25, d.y * 0.5)); st = pl.a; stC = lerp(float3(0.85, 0.62, 0.05), ((float3)(0.03)), pl.r); }
                      }
                      if (pid > 4.5 && pid < 6.5) {                                                      // door leaves: code
                        float2 b = float2((uv.x - 0.08) / 1.05, (uv.y - 1.62) / 0.52);
                        if (b.x > 0.0 && b.x < 1.0 && b.y > 0.0 && b.y < 1.0) st = SAMPLE_TEXTURE2D(_BStencil, sampler_BStencil, float2(b.x * 0.5, b.y * 0.5)).a;
                      }
                      if (pid > 1.5 && pid < 2.5) {                                                      // right wall: sprayed warning
                        float2 d = float2((uv.x - 2.2) / 1.35, (uv.y - 0.3) / 0.68);
                        if (d.x > 0.0 && d.x < 1.0 && d.y > 0.0 && d.y < 1.0) { float sp = SAMPLE_TEXTURE2D(_BStencil, sampler_BStencil, float2(0.75 + d.x * 0.25, d.y * 0.5)).a; if (sp > 0.02) { st = sp; stC = float3(0.62, 0.03, 0.02); } }
                      }
                    }
                    if (!backLeaf) c = lerp(c, stC, st * 0.92);
                    // chips: concentrated where it's worn (bottom, top rail, frame edges, torn metal, big damage patches);
                    // primer ring → bare steel → rust core
                    float macro = bFbm(P * 0.5 + 4.0);
                    float wear = clamp(edgeW * 0.85 + smoothstep(0.58, 0.8, macro) * 0.75 + (ex > 1.5 ? 0.6 : 0.0), 0.0, 1.0);
                    float chipN = bFbm(P * 3.6 + 3.1) * 0.62 + bNoise(P * 12.0 + 1.3) * 0.38;
                    float th = lerp(0.82, 0.47, wear);
                    float chip = smoothstep(th, th + 0.015, chipN), primer = smoothstep(th - 0.035, th - 0.02, chipN) - chip;
                    float rustCore = smoothstep(th + 0.05, th + 0.1, chipN + 0.05 * n1);
                    c = lerp(c, PRIMER, primer * 0.85);
                    c = lerp(c, lerp(BARE, RUST, 0.55 + 0.45 * n3), chip);
                    c = lerp(c, lerp(RUST, RUSTD, n3), rustCore);
                    // rust streaks running down from the top rail / seams
                    if (wall && pid < 3.5) {
                      float col = floor(uv.x * 6.0 + 0.5 * bN2(float2(uv.y * 0.7, pid)));
                      float len = 0.35 + 1.7 * bH2(float2(col, pid * 3.1));
                      float fromTop = H - uv.y;
                      float streak = bN2(float2(uv.x * 22.0, uv.y * 0.9 + pid)) * bN2(float2(uv.x * 7.0, uv.y * 0.4));
                      float sm = smoothstep(0.25, 0.55, streak) * smoothstep(len, len * 0.15, fromTop);
                      c = lerp(c, lerp(RUST, float3(0.34, 0.12, 0.04), n3), sm * 0.75);
                      bRough = lerp(bRough, 0.8, sm);
                    }
                    // grime + algae along the bottom
                    float grime = wall ? smoothstep(0.85, 0.0, uv.y) * (0.55 + 0.45 * n1) : 0.0;
                    c = lerp(c, float3(0.045, 0.05, 0.025), grime * 0.7);
                    c = lerp(c, float3(0.05, 0.1, 0.03), smoothstep(0.35, 0.0, uv.y) * step(0.5, n2) * (wall ? 0.6 : 0.0));
                    bRough = lerp(0.5, 0.85, max(max(chip * 0.4, rustCore), grime));
                    bMetal = chip * (1.0 - rustCore) * 0.65;
                    bBumpH = (chip * 0.0012 + rustCore * 0.0015 * n3 + n3 * 0.0006) ;
                    // ink drips down the walls from the roof hatches + pooled along the top rail
                    if (wall && pid < 2.5) {
                      float cw = uv.x * 3.2; float ci = floor(cw); float cf = frac(cw);
                      float h0 = bH2(float2(ci, pid + 9.0));
                      float L = (0.25 + 1.4 * h0 * h0) * _BDrip * (0.92 + 0.08 * sin(_BTime * 0.7 + h0 * 20.0));
                      float fromTop = H - uv.y;
                      float w = 0.06 + 0.05 * h0;
                      float xc = 0.3 + 0.4 * bH2(float2(ci, pid + 3.0));
                      float drip = step(0.35, h0) * (1.0 - smoothstep(w * 0.8, w, abs(cf - xc) * 3.2 / (1.0 + 0.8 * smoothstep(L - 0.12, L, fromTop)))) * step(fromTop, L);
                      float pool = smoothstep(0.16, 0.05, fromTop) * _BDrip * smoothstep(0.3, 0.6, bN2(float2(uv.x * 2.0, pid)));
                      float ink = max(drip, pool);
                      c = lerp(c, _BInk * 0.55, ink);
                      bRough = lerp(bRough, 0.08, ink); bMetal = lerp(bMetal, 0.0, ink); bCC = max(bCC, ink); bCCR = 0.04;
                    }
                    // phase-2+ glowing fracture around the tear flap outline (light from the abdomen leaks through)
                    if (wall && pid < 2.5) {
                      float uc = pid < 1.5 ? 3.145 : 2.715;
                      float2 d = float2((uv.x - uc) / 0.535, (uv.y - 1.68) / 0.55);
                      float r = pow(pow(abs(d.x), 4.0) + pow(abs(d.y), 4.0), 0.25);
                      float ang = atan2(d.y, d.x);
                      float jag = 1.0 + 0.1 * sin(ang * 7.0 + (pid < 1.5 ? 1.0 : -1.0)) + 0.06 * sin(ang * 13.0 + 2.0) + 0.05 * sin(ang * 23.0);
                      float edge = abs(r - jag) * 0.5;
                      float near = exp(-max(0.0, r - jag) * 2.2);
                      float vor = bVoro(uv * 2.6 + 11.0);
                      float cracks = bLine(vor, 0.035) * near * smoothstep(0.2, 0.9, bN2(uv * 1.7)) * step(jag, r);
                      float rim = bLine(edge, 0.018);
                      float pulse = 0.75 + 0.25 * sin(_BTime * 3.0 + uv.x * 2.0);
                      float g = (rim + cracks) * _BCrack * pulse;
                      c = lerp(c, ((float3)(0.01)), g * 0.8);
                      bEmis += _BWeak * g * (2.5 + 3.0 * _BOpen);
                    }
                    if (backLeaf) c *= 0.55;
                    if (inner) { c = float3(0.05, 0.04, 0.032) * (0.7 + 0.6 * n1); bRough = 0.9; bMetal = 0.0; bCC = 0.0; bEmis += _BWeak * 0.12 * _BOpen; }
                    c *= lerp(1.0, ao, 0.8);
                  } else if (cls < 2.5) {
                    // bare rusty steel (bars, chain, castings)
                    float r = smoothstep(0.35, 0.7, n2 + 0.15 * n3);
                    c = lerp(BARE * (0.8 + 0.3 * n3), lerp(RUST, RUSTD, n3), r);
                    if (pid > 0.5 && pid < 1.5) c = lerp(c, float3(0.03, 0.09, 0.085), 0.6);     // castings: painted-over
                    bRough = lerp(0.38, 0.85, r); bMetal = lerp(0.85, 0.1, r); bBumpH = r * n3 * 0.002;
                  } else if (cls < 3.5) {
                    // brass nozzle with verdigris; bore glows while the cannon charges
                    float3 brass = float3(0.5, 0.29, 0.06);
                    float vg = smoothstep(0.55, 0.75, n2 + 0.2 * (1.0 - ao));
                    c = lerp(brass * (0.85 + 0.3 * n3), float3(0.09, 0.26, 0.2), vg);
                    bRough = lerp(0.28, 0.75, vg); bMetal = lerp(1.0, 0.0, vg);
                    if (pid > 0.5) { c = ((float3)(0.02)); bMetal = 0.0; bEmis += _BInk * (0.4 + 14.0 * _BCannon) + ((float3)(3.0)) * _BCannon * _BCannon; }
                    else { float fl = _BCannon * (0.75 + 0.25 * sin(_BTime * 30.0)); bEmis += _BInk * 0.6 * fl; bRimC += _BInk * 2.5 * fl; bRimP = 2.0; }
                  } else if (cls < 5.5) {
                    // barnacles: chalky plates, purple-grey, a little algae
                    float pl = bNoise(P * 60.0);
                    c = lerp(float3(0.66, 0.61, 0.55), float3(0.25, 0.19, 0.26), smoothstep(0.3, 0.8, n3 * 0.7 + pl * 0.5));
                    c = lerp(c, float3(0.08, 0.14, 0.05), smoothstep(0.7, 0.85, n2) * 0.6);
                    bRough = 0.92; bMetal = 0.0; bBumpH = pl * 0.004;
                  } else if (cls < 6.5) {
                    // weathered planks (deck along the length, crate boards)
                    float pc = pid < 0.5 ? uv.x * 5.0 : P.y * 9.0 + P.x * 0.1;
                    float seam = bLine(abs(frac(pc) - 0.5) - 0.47, 0.02);
                    float grain = bNoise(float3(frac(pc) * 3.0, P.y * 40.0 + P.z * 40.0, floor(pc)));
                    float3 wood = pid < 0.5 ? float3(0.13, 0.09, 0.055) : float3(0.33, 0.2, 0.09);
                    c = lerp(wood * (0.75 + 0.45 * grain), float3(0.23, 0.22, 0.2), smoothstep(0.5, 0.8, n1) * 0.5);
                    if (pid > 1.5) c = lerp(c, BARE * 0.6, 0.8);
                    c *= 1.0 - seam * 0.6; bRough = 0.85; bMetal = 0.0; bBumpH = -seam * 0.004 + grain * 0.0008;
                  } else if (cls < 7.5) {
                    // ink barrels: painted drums full of the boss's ink
                    float band = step(0.9, abs(frac(P.y * 2.0 + 0.5) - 0.5) * 2.0);
                    c = lerp(_BInk * 0.5, ((float3)(0.08)), band); c = lerp(c, RUST, smoothstep(0.7, 0.8, n2));
                    bRough = 0.4; bMetal = 0.2; bCC = 0.6; bCCR = 0.1;
                  } else {
                    // cast-iron anchor
                    float r = smoothstep(0.3, 0.6, n2);
                    c = lerp(float3(0.045, 0.045, 0.05), lerp(RUST, RUSTD, n3), r * 0.8);
                    bRough = 0.7; bMetal = lerp(0.6, 0.0, r); bBumpH = n3 * 0.003;
                  }
                  // phase-3 heat: steel near the tears glows faintly
                  bEmis += _BWeak * _BHeat * 0.05 * smoothstep(0.6, 1.0, n1);
                  albedo = c;
                
                  bEmis += float3(1.0, 0.97, 0.92) * _BFlash * 0.07; bRimC += float3(1.0, 0.97, 0.92) * _BFlash * 1.1; bRimP = min(bRimP, 2.0);
                
            #elif defined(BOSS_CARA)
                
                  float cls = floor(vM.x + 0.5), tone = vM.y, ex = vM.w;
                  float3 P = vB;
                  float tub = bNoise(P * 9.0), pit = bNoise(P * 34.0 + 5.0), mot = bFbm(P * 3.3 + 2.0);
                  float3 TOP = float3(0.1, 0.01, 0.022), MID = float3(0.5, 0.055, 0.04), UNDER = float3(0.86, 0.6, 0.38), TIP = float3(0.018, 0.01, 0.016);
                  float tn = clamp(tone + (tub - 0.5) * 0.22 + (mot - 0.5) * 0.18, 0.0, 1.0);
                  float3 c = lerp(TOP, MID, smoothstep(0.12, 0.5, tn));
                  c = lerp(c, UNDER, smoothstep(0.58, 0.95, tn));
                  c = lerp(c, c * 1.55 + float3(0.02, 0.005, 0.0), smoothstep(0.62, 0.82, tub) * (1.0 - tn) * 0.7);   // tubercle crowns
                  c *= 1.0 - 0.32 * smoothstep(0.72, 0.9, bNoise(P * 15.0 + 11.0)) * (1.0 - tn);                     // speckles
                  float wet = smoothstep(0.35, 0.7, bFbm(P * 1.6 + 7.0));
                  bRough = lerp(0.62, 0.34, wet); bCC = lerp(0.35, 1.0, wet); bCCR = lerp(0.22, 0.05, wet); bSheen = 0.6; bSheenC = float3(1.0, 0.45, 0.35);
                  c *= lerp(0.86, 1.0, wet);                                                                             // dry patches go chalky-dull
                  bBumpH = tub * 0.006 - smoothstep(0.75, 0.9, pit) * 0.0025 + bNoise(P * 70.0) * 0.0006;
                  float legSeg = ex >= 9.5 ? floor(ex) : -1.0, lt = frac(ex);
                  if (legSeg > 0.0) {
                    // hermit-crab leg bands at the joints
                    float band = legSeg < 10.5 ? smoothstep(0.86, 0.9, lt) : legSeg < 11.5 ? (1.0 - smoothstep(0.06, 0.1, lt)) + smoothstep(0.47, 0.5, lt) * (1.0 - smoothstep(0.55, 0.58, lt)) * 0.8 : 0.0;
                    c = lerp(c, float3(0.78, 0.42, 0.3), band * 0.85);
                  }
                  if (cls > 0.5 && cls < 1.5) {
                    // spines + dactyls: dark lacquered tips
                    float k = legSeg > 11.5 ? smoothstep(0.25, 0.85, lt) : 0.75;
                    c = lerp(c * 0.6, TIP, k); bRough = 0.28; bCCR = 0.04;
                  } else if (cls > 1.5 && cls < 2.5) {
                    c = float3(0.83, 0.76, 0.6) * (0.85 + 0.2 * tub); bRough = 0.3; bSheen = 0.2;       // teeth / molars
                  } else if (cls < 0.5) {
                    c = lerp(c, TIP, smoothstep(0.91, 0.985, tone));                                     // claw fingers: lacquered black tips
                  } else if (cls > 2.5) {
                    float pl = bNoise(P * 60.0);
                    c = lerp(float3(0.62, 0.58, 0.52), float3(0.25, 0.19, 0.26), smoothstep(0.3, 0.8, pit * 0.7 + pl * 0.5)); bRough = 0.9; bCC = 0.1; bSheen = 0.0; bBumpH = pl * 0.004;
                  }
                  if (ex > 1.5 && ex < 3.5) { float v = ex - 2.0; c = lerp(c, UNDER * 0.8, step(0.5, frac(v * 7.0)) * 0.6); }           // antenna rings
                  // boss ink: dipped feet + splashes on the claws
                  float inkM = 0.0;
                  if (legSeg > 0.0) inkM = smoothstep(0.42, 0.3, P.y + (bNoise(P * 7.0) - 0.5) * 0.18 - smoothstep(0.6, 0.9, bNoise(float3(P.x * 40.0, P.y * 3.0, P.z * 40.0))) * 0.25);
                  inkM = max(inkM, smoothstep(0.78, 0.84, bFbm(P * 2.6 + 9.0)) * _BDrip * step(0.5, 1.0 - step(9.5, ex)) * step(cls, 0.5));
                  c = lerp(c, _BInk * 0.32, inkM); bRough = lerp(bRough, 0.06, inkM); bCCR = lerp(bCCR, 0.03, inkM); bSheen *= 1.0 - inkM;
                  // crusher charge veins (slam telegraph) — ink colour
                  float cw = (ex > 0.2 && ex < 1.5) ? ex : 0.0;
                  if (cw > 0.0) {
                    // a few fat fissures that light up (not a net): ridged noise at low frequency, masked to the upper carapace
                    float rv = abs(bNoise(P * 2.3 + 5.0) * 2.0 - 1.0);
                    float veins = bLine(rv, 0.03) * smoothstep(0.35, 0.65, bNoise(P * 1.1 + 2.0)) + 0.4 * bLine(abs(bNoise(P * 5.5 + 9.0) * 2.0 - 1.0), 0.02) * smoothstep(0.6, 0.8, bNoise(P * 1.7));
                    float g = _BGlowL * cw;
                    c = lerp(c, float3(0.02, 0.01, 0.02), g * veins * 0.8);
                    bEmis += _BInk * (veins * 10.0 + 0.03) * g + ((float3)(1.0)) * veins * g * g * 0.6; bRimC += _BInk * 0.5 * g;
                  }
                  // phase cracks: carapace fracture lines glowing in the weak-point colour
                  if (_BCrack > 0.001 && cls < 0.5) {
                    float vor = bVoro(P.xz * 1.7 + P.y * 1.1) + bVoro(P.yz * 1.9 + 3.0) * 0.5;
                    float cr = bLine(vor, 0.03) * smoothstep(0.55, 0.3, tone) * smoothstep(0.45, 0.65, bFbm(P * 1.2));
                    float pulse = 0.7 + 0.3 * sin(_BTime * 3.2 + P.y * 3.0);
                    c = lerp(c, ((float3)(0.01)), cr * _BCrack);
                    bEmis += _BWeak * cr * _BCrack * pulse * (2.2 + 2.5 * _BOpen);
                  }
                  // enrage: hotter, redder, heat shimmer on the rims
                  c = lerp(c, c * float3(1.35, 0.55, 0.5), _BEnrage * 0.45);
                  bRimC += _BWeak * _BEnrage * (0.25 + 0.2 * sin(_BTime * 6.0));
                  albedo = c;
                
                  bEmis += float3(1.0, 0.97, 0.92) * _BFlash * 0.07; bRimC += float3(1.0, 0.97, 0.92) * _BFlash * 1.1; bRimP = min(bRimP, 2.0);
                
            #elif defined(BOSS_FLESH)
                
                  float cls = floor(vM.x + 0.5), seg = vM.y;
                  float3 P = vB;
                  float mot = bFbm(P * 3.8 + 1.0), vein = 1.0 - abs(bNoise(P * 4.5) * 2.0 - 1.0), vein2 = 1.0 - abs(bNoise(P * 9.0 + 4.0) * 2.0 - 1.0);
                  float vm = smoothstep(0.9, 0.97, vein) + 0.5 * smoothstep(0.93, 0.985, vein2);
                  float3 PALE = float3(0.74, 0.4, 0.38), PURP = float3(0.26, 0.07, 0.17);
                  float3 c = lerp(PALE, PURP, smoothstep(0.45, 0.85, mot) * 0.6);
                  c = lerp(c, PURP * 0.8, vm * 0.25);
                  if (cls > 0.5 && cls < 1.5) {
                    float fold = sin(P.z * 9.0 + P.y * 3.0);
                    c = lerp(PALE * 1.05, PURP, smoothstep(0.5, 0.85, mot) * 0.35) * (1.0 - 0.35 * smoothstep(0.7, 1.0, fold));
                    vm = smoothstep(0.7, 1.0, fold) * 0.9 + 0.15 * vm; bBumpH = fold * 0.006;
                  }
                  if (cls > 2.5) c = lerp(c, float3(0.3, 0.08, 0.14), 0.4);
                  if (cls < 0.5 && seg > 0.5) c = lerp(c, float3(0.12, 0.03, 0.07), 0.7);                 // joint membranes: dark, recessed
                  if (cls > 1.5 && cls < 2.5) {
                    // hermit-crab abdomen: soft transverse folds, not veins
                    float3 q = mul(_BContInv, float4(P, 1.0)).xyz;
                    float fold = sin(q.z * 7.5 + sin(q.x * 2.0) * 0.6);
                    float groove = smoothstep(0.75, 1.0, fold);
                    c = lerp(PALE * 0.95, PURP * 0.9, smoothstep(0.4, 0.8, mot) * 0.45);
                    c *= 1.0 - 0.45 * groove;
                    vm = groove * 0.8 + 0.2 * vm;
                    bBumpH = fold * 0.01;
                  }
                  c *= lerp(1.0, vM.z, 0.35);
                  bRough = 0.42; bCC = 0.85; bCCR = 0.22; bSheen = 1.0; bSheenC = float3(1.0, 0.5, 0.5) * 0.7;
                  bBumpH += mot * 0.004 + vm * 0.0015;
                  // fake subsurface: a little self-lit warmth
                  bEmis += c * 0.07;
                  float pulse = 0.8 + 0.2 * sin(_BTime * 4.0 + P.z * 2.0);
                  if (cls > 0.5 && cls < 1.5) bEmis += _BWeak * _BBelly * (0.8 + 4.0 * vm) * pulse * (1.0 + 2.0 * _BWeakFlash);
                  if (cls > 1.5 && cls < 2.5) bEmis += _BWeak * (_BOpen * (0.22 + 3.2 * vm + 0.5 * smoothstep(0.55, 0.9, mot)) * pulse + _BCrack * 0.18) * (1.0 + 2.0 * _BWeakFlash);
                  if (cls > 2.5) bEmis += _BInk * _BCannon * (1.2 + 3.0 * vm);
                  if (cls > 0.5 && cls < 1.5) c = lerp(c, _BWeak * 0.45, 0.3 * _BBelly);
                  if (cls > 1.5 && cls < 2.5) c = lerp(c, _BWeak * 0.25 + float3(0.05, 0.0, 0.02), 0.45 * min(1.0, _BOpen));
                  albedo = c;
                
                  bEmis += float3(1.0, 0.97, 0.92) * _BFlash * 0.07; bRimC += float3(1.0, 0.97, 0.92) * _BFlash * 1.1; bRimP = min(bRimP, 2.0);
                
            #elif defined(BOSS_EYE)
                
                  float side = vM.x; float3 d = normalize(vM.yzw);
                  float3 ctr = normalize(float3(0.3 * side, 0.12, 1.0));
                  float ang = acos(clamp(dot(d, ctr), -1.0, 1.0));
                  // local 2D coords around the iris centre
                  float3 ax = normalize(cross(float3(0.0, 1.0, 0.0), ctr)), ay = cross(ctr, ax);
                  float2 q = float2(dot(d, ax), dot(d, ay));
                  float irisR = 0.46;
                  float iris = 1.0 - smoothstep(irisR - 0.025, irisR + 0.015, ang);
                  float ring = smoothstep(irisR - 0.16, irisR - 0.03, ang) * iris;
                  float limbal = smoothstep(irisR - 0.05, irisR - 0.01, ang) * iris;
                  float strie = 0.7 + 0.3 * sin(atan2(q.y, q.x) * 26.0 + ang * 12.0) * sin(atan2(q.y, q.x) * 7.0);
                  float3 dark = float3(0.006, 0.005, 0.01);
                  float3 c = dark;
                  float glow = _BEyeGlow;
                  float3 E = ((float3)(0.0));
                  if (_BEyeMode < 0.5) {
                    // slit pupil (horizontal bar), dilates a touch while enraged
                    // vertical slit pupil, dilates while enraged; the iris burns brightest at its rim
                    float pw = 0.07 + 0.05 * _BEnrage, ph = 0.36;
                    float pup = 1.0 - smoothstep(0.0, 0.08, max(abs(q.x) / pw, abs(q.y) / ph) - 1.0);
                    float halo = (1.0 - smoothstep(0.0, 0.1, max(abs(q.x) / (pw + 0.05), abs(q.y) / (ph + 0.05)) - 1.0)) * (1.0 - pup);   // hot rim hugging the slit
                    float lit = iris * (1.0 - pup) * (1.0 - limbal * 0.75);
                    E = _BWeak * lit * (0.55 + 1.5 * ring * strie + 1.4 * halo) * glow + float3(1.0, 0.85, 0.6) * halo * lit * 0.35 * glow;
                    c = lerp(dark, _BWeak * 0.35, lit);
                  } else if (_BEyeMode < 1.5) {
                    // stunned: hypnotic spiral
                    float a = atan2(q.y, q.x);
                    float sp = sin(a * 1.0 + ang * 22.0 - _BEyeSpin * 6.0);
                    float lit = iris * smoothstep(-0.2, 0.4, sp);
                    E = _BWeak * lit * 2.2 * glow; c = lerp(dark, _BWeak * 0.3, lit);
                  } else {
                    // dead: X
                    float x1 = abs(q.x - q.y) * 0.7071, x2 = abs(q.x + q.y) * 0.7071;
                    float X = max(bLine(x1, 0.07), bLine(x2, 0.07)) * step(ang, 0.9);
                    E = _BWeak * X * 1.8; c = lerp(dark, _BWeak * 0.3, X);
                  }
                  E += _BWeak * 0.005 * glow; bRimC += _BWeak * 0.6 * glow; bRimP = 2.5;   // faint glowing rim so it reads at 30 m
                  E *= 1.0 + 2.5 * _BWeakFlash;
                  E += ((float3)(1.0)) * _BWeakFlash * 0.6;
                  bEmis += E; bRough = 0.12; bCC = 1.0; bCCR = 0.02;
                  albedo = c;
                
                  bEmis += float3(1.0, 0.97, 0.92) * _BFlash * 0.07; bRimC += float3(1.0, 0.97, 0.92) * _BFlash * 1.1; bRimP = min(bRimP, 2.0);
                
            #elif defined(BOSS_JUNK)
                
                  float cls = floor(vM.x + 0.5), prm = vM.y; float3 P = vB; float2 uv = vU;
                  float n2 = bFbm(P * 5.0 + 2.0), n3 = bNoise(P * 31.0);
                  float3 c = ((float3)(0.5)); bRough = 0.8;
                  if (cls < 0.5) {
                    // tyre: rubber, tread blocks around the tube, sun-bleached dust
                    float tread = step(0.5, frac(uv.x * 36.0)) * smoothstep(0.35, 0.45, abs(uv.y - 0.5));
                    c = lerp(float3(0.025, 0.025, 0.028), float3(0.11, 0.1, 0.09), smoothstep(0.55, 0.8, n2) * 0.6);
                    bRough = 0.88; bBumpH = tread * 0.006 + n3 * 0.0006;
                  } else if (cls < 1.5) {
                    // rope: twisted strands
                    float tw = sin((uv.x * 3.0 + uv.y * 26.0) * 6.2831);
                    c = lerp(float3(0.34, 0.24, 0.12), float3(0.2, 0.15, 0.08), smoothstep(0.4, 0.9, n2)) * (0.8 + 0.2 * tw);
                    bRough = 0.92; bBumpH = tw * 0.002 + n3 * 0.0005;
                  } else if (cls < 2.5) {
                    if (prm < 0.5) { float band = step(0.35, abs(uv.y - 0.5)); c = lerp(float3(0.75, 0.13, 0.03), float3(0.8, 0.78, 0.72), 1.0 - band); }
                    else { float q = step(0.5, frac(uv.x * 4.0 + 0.125)); c = lerp(float3(0.8, 0.79, 0.74), float3(0.68, 0.06, 0.04), q); }
                    c = lerp(c, c * 0.55, smoothstep(0.6, 0.85, n2) * 0.7);        // grime
                    bRough = 0.35; bCC = 0.5; bCCR = 0.2;
                  } else if (cls < 3.5) {
                    float rib = sin(uv.y * 700.0);
                    c = float3(0.72, 0.42, 0.04) * (0.85 + 0.1 * rib); c = lerp(c, c * 0.5, smoothstep(0.6, 0.85, n2) * 0.6);
                    bRough = 0.75; bBumpH = rib * 0.0003;
                  } else if (cls < 4.5) {
                    // kelp: olive-brown blades, lighter translucent edges, wet
                    float t = prm; float edge = abs(uv.x - 0.5) * 2.0;
                    c = lerp(float3(0.03, 0.032, 0.008), float3(0.085, 0.07, 0.012), smoothstep(0.5, 1.0, edge) * 0.8 + 0.2 * n2);
                    c *= 0.75 + 0.35 * t;
                    bRough = 0.35; bCC = 0.8; bCCR = 0.18; bSheen = 0.6; bSheenC = float3(0.16, 0.18, 0.03);
                    bEmis += c * 0.05;
                    bBumpH = sin(uv.y * 40.0 + vM.w) * 0.001 + n3 * 0.0005;
                  } else if (cls < 5.5) {
                    // torn pennant: faded red canvas with a white claw roundel
                    float2 f = float2(uv.x, 1.0 - vM.w);
                    float2 cq = (f - float2(0.33, 0.5)) * float2(2.2, 1.0);
                    float rd = length(cq);
                    float claw = step(rd, 0.3) * (1.0 - step(rd, 0.22) * step(0.0, cq.x) * step(abs(cq.y), 0.06 + cq.x * 0.4));
                    c = lerp(float3(0.42, 0.04, 0.03), float3(0.78, 0.74, 0.66), claw * 0.9);
                    c = lerp(c, c * 0.6, smoothstep(0.55, 0.85, n2)); bRough = 0.95; bSheen = 0.4; bSheenC = ((float3)(1.0));
                  } else {
                    c = float3(0.6, 0.02, 0.02); bRough = 0.1; bCC = 1.0; bCCR = 0.02;
                    float blink = step(0.55, frac(_BTime * 0.8)) * _BLamp;
                    bEmis += float3(1.0, 0.08, 0.04) * (0.25 + blink * 7.0);
                  }
                  albedo = c;
                
                  bEmis += float3(1.0, 0.97, 0.92) * _BFlash * 0.07; bRimC += float3(1.0, 0.97, 0.92) * _BFlash * 1.1; bRimP = min(bRimP, 2.0);
                
            #else
                
                  float cls = floor(vM.x + 0.5), tone = vM.y, ex = vM.w; float3 P = vB * 4.0;
                  float n2 = bFbm(P * 3.0), n3 = bNoise(P * 20.0);
                  float3 c; bRough = 0.4; bCC = 1.0; bCCR = 0.08; bSheen = 0.5; bSheenC = float3(1.0, 0.45, 0.35);
                  if (cls < 0.5) {
                    c = lerp(float3(0.04, 0.26, 0.23), float3(0.2, 0.46, 0.41), smoothstep(0.4, 0.8, n2) * 0.5);
                    float chip = smoothstep(0.66, 0.7, n2 + 0.05 * n3); c = lerp(c, float3(0.24, 0.066, 0.02), chip);
                    bRough = lerp(0.5, 0.85, chip); bCC = 0.1; bSheen = 0.0;
                  } else if (cls < 1.5) {
                    c = lerp(float3(0.16, 0.016, 0.03), float3(0.6, 0.07, 0.045), smoothstep(0.1, 0.5, tone));
                    c = lerp(c, float3(0.022, 0.012, 0.02), smoothstep(0.75, 1.0, tone));
                    if (ex > 11.5) c = lerp(c, _BInk * 0.5, smoothstep(0.55, 0.8, frac(ex)));
                  } else if (cls < 2.5) { c = float3(0.74, 0.4, 0.38); bSheen = 1.0; bEmis += c * 0.08;
                  } else if (cls < 3.5) { c = float3(0.3, 0.32, 0.34); bMetal = 0.8; bRough = 0.4;
                  } else {
                    float3 d = normalize(vB - float3(tone * 0.078, 0.42, 0.155));
                    float ang = acos(clamp(dot(d, normalize(float3(0.25 * tone, 0.1, 1.0))), -1.0, 1.0));
                    float iris = 1.0 - smoothstep(0.55, 0.62, ang), slit = 1.0 - smoothstep(0.0, 0.05, abs(d.x - 0.25 * tone * d.z) - 0.05);
                    c = lerp(((float3)(0.01)), _BWeak * 0.3, iris * (1.0 - slit)); bEmis += _BWeak * iris * (1.0 - slit) * 1.4; bRough = 0.1;
                  }
                  bEmis += ((float3)(1.0)) * _BFlash * 1.2;
                  albedo = c;
                
            #endif
                n = bBumpN(n, bBumpH, i.positionWS);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS; inputData.positionCS = i.positionCS; inputData.normalWS = n; inputData.viewDirectionWS = V;
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS); inputData.fogCoord = i.uvFog.z;
                inputData.bakedGI = SampleSH(n) * bAO; inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS); inputData.shadowMask = 1;
                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo; s.metallic = bMetal; s.smoothness = 1.0 - bRough; s.normalTS = float3(0, 0, 1); s.occlusion = bAO; s.alpha = 1;
                float ndv = saturate(abs(dot(n, V)));
                s.emission = bEmis + bRimC * pow(1.0 - ndv, bRimP);
                s.clearCoatMask = bCC; s.clearCoatSmoothness = 1.0 - clamp(bCCR, 0.03, 1.0);
                half4 col = UniversalFragmentPBR(inputData, s);
                // sheen (three's Charlie lobe, approximated): a soft rim lit by the key + the sky
                Light ml = GetMainLight(inputData.shadowCoord);
                col.rgb += bSheenC * bSheen * pow(1.0 - ndv, 3.0) * (ml.color * ml.shadowAttenuation * saturate(dot(n, ml.direction) * 0.6 + 0.4) + SampleSH(n)) * 0.3;
                col.rgb = MixFog(min(col.rgb, 16.0), i.uvFog.z);
                return half4(col.rgb, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection; float3 _LightPosition;
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Vy { float4 positionCS : SV_POSITION; };
            Vy vert(A i)
            {
                Vy o;
                float3 pw = TransformObjectToWorld(i.positionOS.xyz), nw = TransformObjectToWorldNormal(i.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 ld = normalize(_LightPosition - pw);
            #else
                float3 ld = _LightDirection;
            #endif
                float4 c = TransformWorldToHClip(ApplyShadowBias(pw, nw, ld));
            #if UNITY_REVERSED_Z
                c.z = min(c.z, UNITY_NEAR_CLIP_VALUE);
            #else
                c.z = max(c.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = c; return o;
            }
            half4 frag(Vy i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
