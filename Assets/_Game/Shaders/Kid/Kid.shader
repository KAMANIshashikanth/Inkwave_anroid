// The squidkid's opaque materials (port of src/game/character-mats.js, first pass): one program, the part picked by
// _Kind — 0 skin · 1 cloth · 2 hair · 3 eye · 4 squid · 5 dark (vertex colour) · 6 weapon plastic (aMat classes) ·
// 7 team ink · 8 lamp · 9 charge coil · 10 tank ink fill · 11 glow · 12 matte prop · 13 canopy fabric · 14 blade edge · 15 sponge · 16 ink fist. Every vertex contract of the baked meshes is honoured
// (colour sources, part ids, material classes, AO, eye space). The full surface detail of the body parts (Task 18: cloth
// graphics, face pigments + skin scatter, gummy hair + headgear fabrics, the parallax eye) lives in KidDetail.hlsl and is
// compiled only into the per-kind variants KID_SKIN / KID_CLOTH / KID_HAIR / KID_EYE (CharacterMats enables them on the
// per-character materials), so weapon and prop draws keep the light program. The lid / mouth rig is blend shapes
// (Game/CharacterGeo.cs face rig).
Shader "Inkwave/Kid/Body"
{
    Properties
    {
        _Kind ("Kind", Float) = 0
        _BaseColor ("Base", Color) = (1, 1, 1, 1)
        _Team ("Team", Color) = (1, 0.54, 0.08, 1)
        _Skin ("Skin", Color) = (1, 0.85, 0.76, 1)
        _Shirt ("Shirt", Color) = (0.95, 0.95, 0.93, 1)
        _Shorts ("Shorts", Color) = (0.16, 0.2, 0.31, 1)
        _Shoe ("Shoe", Color) = (0.16, 0.17, 0.21, 1)
        _Sole ("Sole", Color) = (0.95, 0.95, 0.93, 1)
        _Sock ("Sock", Color) = (0.97, 0.97, 0.96, 1)
        _Strap ("Strap", Color) = (0.2, 0.21, 0.25, 1)
        _Iris ("Iris top", Color) = (1, 0.7, 0.11, 1)
        _Iris2 ("Iris bottom", Color) = (1, 0.42, 0, 1)
        _Emissive ("Emissive", Color) = (0, 0, 0, 1)
        _EmissiveI ("Emissive intensity", Float) = 0
        _Rough ("Roughness", Float) = 0.5
        _Metal ("Metallic", Float) = 0
        _Cull ("Cull", Float) = 2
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
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fog
            #pragma multi_compile_local_fragment _ KID_SKIN KID_CLOTH KID_HAIR KID_EYE KID_SQUID

            #define _CLEARCOAT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "KidCommon.hlsl"
            #include "KidDetail.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION; float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0; float4 col : TEXCOORD1; float ex : TEXCOORD2; float4 v3 : TEXCOORD3; float4 face : TEXCOORD4; float3 bind : TEXCOORD5;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1;
                float4 uvEx : TEXCOORD2;     // uv, ex, fog
                float4 col : TEXCOORD3; float4 v3 : TEXCOORD4; float4 face : TEXCOORD5; float3 bind : TEXCOORD6;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 pos = i.positionOS.xyz;
                int kind = (int)round(_Kind);
                // squid arms: a travelling sideways wave down each arm (colour g = weight along the arm, b = phase)
                if (kind == 4)
                {
                    // arms: a wave travelling root → tip (phase per arm) that flexes each arm in / out and sways it sideways, growing
                    // toward the tip, so the arms coil and uncoil like live tentacles (makeSquidMaterial vBegin; colour g = weight
                    // along the arm, b = phase; the mesh is in three space, so x / z are three's)
                    float wig = i.col.g, ph = i.col.b * 6.2831;
                    float sw = sin(_Clock.x * _Wig.y + ph - wig * 4.2);
                    float cw = cos(_Clock.x * _Wig.y * 0.8 + ph * 1.3 - wig * 3.1);
                    float kw = wig * wig * _Wig.x * 2.0;
                    float2 rad = pos.xz; float rl = length(rad); rad = rl > 1e-4 ? rad / rl : float2(0.0, 1.0);
                    float2 tng = float2(-rad.y, rad.x);
                    pos.xz += rad * (sw * kw * 1.1) + tng * (cw * kw * 0.9);
                    pos.y += (sw * 0.5 + 0.5) * wig * _Wig.x * 0.8 + sw * kw * 0.35;
                }
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uvEx = float4(i.uv, i.ex, ComputeFogFactor(p.positionCS.z));
                o.col = i.col; o.v3 = i.v3; o.face = i.face;
                o.bind = kind <= 3 ? i.bind : i.positionOS.xyz;
                return o;
            }

            // ---- skin: the Inkling eye mask in the head's (az, el) (character-face.js visorSD)
            float iwSmax(float a, float b, float k) { float h = saturate(0.5 + 0.5 * (a - b) / k); return lerp(b, a, h) + k * h * (1.0 - h); }
            float iwVisorSD(float az, float el)
            {
                float ax = abs(az);
                float lobe = (1.0 - length(float2((ax - 0.355) / 0.3, (el - 0.15) / 0.29))) * 0.26;
                float bridge = ax < 0.42 ? 0.1 + 0.1 * smoothstep(0.0, 0.36, ax) - abs(el - 0.17) : -1.0;
                float s = (ax - 0.42) / 0.9;
                float wc = 0.16 + 0.2 * pow(saturate(s), 1.35);
                float wh = 0.205 * pow(saturate(1.0 - s), 0.8);
                float wing = (s > -0.1 && s <= 1.0) ? wh - abs(el - wc) : -1.0;
                return iwSmax(iwSmax(lobe, bridge, 0.06), wing, 0.07);
            }

            // sponge pores (kind 15): a 3D Worley cell distance
            float3 spHash(float3 p)
            {
                p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)), dot(p, float3(113.5, 271.9, 124.6)));
                return frac(sin(p) * 43758.5453);
            }
            float spPore(float3 p)
            {
                float3 i0 = floor(p), f = frac(p); float d = 8.0;
                for (int z = -1; z <= 1; z++) for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
                {
                    float3 g = float3(x, y, z);
                    float3 r = g + 0.1 + 0.8 * spHash(i0 + g) - f;
                    d = min(d, dot(r, r));
                }
                return 1.0 - smoothstep(0.02, 0.17, d);
            }

            float3 contrast(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)) > 0.45 ? c * 0.35 : lerp(c, float3(1, 1, 1), 0.75); }

            half4 frag(Varyings i) : SV_Target
            {
                iwLodDither(i.positionCS);
                int kind = (int)round(_Kind);
                float3 n = normalize(i.normalWS);
                float2 uv = i.uvEx.xy; float ex = i.uvEx.z;
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 albedo = 1; float rough = 0.5; float metal = 0; float coat = 0; float coatRough = 0.1; float ao = 1;
                float3 emit = 0; bool hurt = false;
                // detail-variant terms: bump height (m), skin scatter / thinness, gummy ink, sheen, eye rim
                float bumpH = 0, sssK = 0, thinK = 0, gumOn = 0, gumThin = 0, eyeRim = 0; float3 gumTrans = 0, sheenC = 0;
                float3 team = _Team.rgb, skin = _Skin.rgb;

                if (kind == 0)
                {
#if defined(KID_SKIN)
                    // ---- SKIN (character-mats.js makeSkinMaterial): sub-materials (aEx) 0 skin · 1 nail · 2 ear cup · 8 ear shell · 9 lid
                    // margin · 10 cavity · 11 teeth · 12 tongue; the face pigments in the head's (az, el): painted hairline, blush, freckles,
                    // nose, lips + lip line, the Inkling mask (satin pigment), the wet lid margin (uv.x) and the mouth cavity (uv.y)
                    float sub = round(ex);
                    float3 bp = i.bind;
                    albedo = skin; rough = 0.6; hurt = true;
                    float aoF = saturate(i.face.w); ao = aoF;
                    float nail = 0, wet = 0, tooth = 0, inner = 0, visor = 0, hairP = 0;
                    sssK = 1.0;
                    albedo *= 1.0 + (iwFbm(bp * 60.0) - 0.5) * 0.06 * iwLod(bp.y * 60.0, 1.0);   // subtle mottling (up close only)
                    if (sub == 1) { nail = 1; sssK = 0.3; albedo = lerp(albedo, float3(1.0, 0.86, 0.84), 0.45); }
                    else if (sub == 2) { albedo *= float3(1.0, 0.8, 0.76); thinK = 1; }
                    else if (sub == 8) { albedo *= lerp(float3(1.0, 0.95, 0.93), float3(1.0, 0.8, 0.76), uv.x); thinK = lerp(0.75, 1.0, uv.x); }
                    else if (sub == 11)
                    {
                        float g = abs(frac(uv.x * 3.3 + 0.5) - 0.5);
                        float gap = (1.0 - smoothstep(0.015, 0.05, g)) * step(0.2, abs(uv.x) * 3.3);
                        albedo = float3(0.96, 0.95, 0.92) * (1.0 - 0.18 * gap) * lerp(0.82, 1.0, smoothstep(1.0, 0.6, abs(uv.x)));
                        tooth = 1; sssK = 0.25;
                    }
                    else if (sub == 12)
                    {
                        float groove = exp(-pow(uv.x / 0.12, 2.0));
                        albedo = float3(0.96, 0.44, 0.42) * (1.0 - 0.2 * groove) * (0.94 + 0.12 * iwNoise(bp * 900.0));
                        wet = 0.7;
                    }
                    float3 hd = i.v3.xyz; float hl = length(hd);
                    if (hl > 0.5 && sub < 0.5)
                    {
                        float3 d = hd / hl;
                        float az = atan2(d.x, d.z), el = asin(clamp(d.y, -1.0, 1.0));
                        // painted hairline under the cap edge, soft shadow just below it
                        float hs = el - iwHairline(az) + 0.004;
                        float hw = max(fwidth(hs), 1e-4);
                        hairP = smoothstep(-hw, hw, hs);
                        float capShadow = smoothstep(-0.09, 0.0, hs) * (1.0 - hairP);
                        albedo *= 1.0 - 0.22 * capShadow;
                        albedo = lerp(albedo, team * 0.55, hairP);
                        // blush over the cheek apples (+ the blush channel), stronger on fair skin
                        float bl = exp(-pow((abs(az) - 0.6) / 0.2, 2.0) - pow((el + 0.3) / 0.13, 2.0));
                        float blushK = bl * lerp(0.3, 0.12, smoothstep(0.35, 0.8, 1.0 - _SkinLum)) * (1.0 + 1.5 * saturate(_Mouth2.w));
                        albedo *= lerp(float3(1, 1, 1), float3(1.0, 0.72, 0.72), blushK);
                        // freckles across the nose bridge + cheeks
                        if (_Freckle > 0.5)
                        {
                            float2 fp = float2(az, el + 0.12) * 42.0;
                            float2 cell = floor(fp); float2 fr = frac(fp) - 0.5;
                            float rnd = iwHash2(cell);
                            float2 off = float2(iwHash2(cell + 3.1), iwHash2(cell + 7.7)) - 0.5;
                            float region = exp(-pow((abs(az) - 0.3) / 0.28, 2.0) - pow((el + 0.14) / 0.1, 2.0));
                            float fd = length(fr - off * 0.5) - 0.13 * rnd;
                            float fk = iwFill(fd) * step(0.45, rnd) * region;
                            albedo = lerp(albedo, albedo * float3(0.78, 0.6, 0.5), fk * 0.7);
                        }
                        // nose tip + nostril rims: slightly warmer
                        float nose = exp(-pow(az / 0.06, 2.0) - pow((el + 0.13) / 0.06, 2.0)) + 0.6 * exp(-pow((abs(az) - 0.045) / 0.03, 2.0) - pow((el + 0.165) / 0.025, 2.0));
                        albedo *= lerp(float3(1, 1, 1), float3(1.0, 0.88, 0.86), nose * 0.5);
                        // lips: a faint rosy tint, darker at the line and in the corners (FACE_SHADER mouthEl / mouthAz)
                        const float mEl = -0.41, mAz = 0.12;
                        float lipX = 1.0 - smoothstep(mAz * 0.64, mAz * 1.14, abs(az));
                        float lip = lipX * smoothstep(mEl - 0.06, mEl - 0.032, el) * (1.0 - smoothstep(mEl + 0.012, mEl + 0.032, el));
                        albedo *= lerp(float3(1, 1, 1), lerp(float3(0.95, 0.8, 0.8), float3(0.98, 0.88, 0.85), smoothstep(0.35, 0.8, 1.0 - _SkinLum)), lip * 0.8);
                        float lx = abs(az) / mAz;
                        float lineW = 0.0038 * lerp(1.0, 0.5, smoothstep(0.6, 1.05, lx));
                        float lineK = iwStroke(el - mEl + 0.002, lineW) * (1.0 - smoothstep(0.98, 1.12, lx)) * (1.0 - smoothstep(0.04, 0.2, _Mouth.z));
                        albedo = lerp(albedo, albedo * float3(0.42, 0.26, 0.28), lineK * 0.85);
                        // the mask: near-black pigment with a faint cool tint, satin, a soft feathered edge
                        float sd = iwVisorSD(az, el);
                        float w = max(fwidth(sd), 1e-4);
                        visor = smoothstep(-0.008 - w, 0.008 + w, sd);
                        float3 vc = lerp(float3(0.012, 0.0135, 0.02), float3(0.018, 0.021, 0.032), smoothstep(-0.1, 0.5, el));
                        albedo = lerp(albedo, vc, visor);
                        sssK *= 1.0 - 0.88 * visor;
                        // lid margin (uv.x: rolls under the eyeball): wet, a touch warmer than the mask
                        albedo = lerp(albedo, float3(0.06, 0.035, 0.045), uv.x);
                        wet = max(wet, uv.x);
                        // inner lip → mouth cavity (uv.y), darkening with depth behind the lips
                        if (uv.y > 0.001)
                        {
                            float dz = dot(_MouthC.xyz - bp, _MouthF.xyz);
                            float3 c = lerp(float3(0.8, 0.36, 0.38), float3(0.3, 0.04, 0.05), smoothstep(0.003, 0.011, dz));
                            c *= lerp(1.0, 0.45, smoothstep(0.011, 0.026, dz));
                            albedo = lerp(albedo, c, uv.y);
                            wet = max(wet, smoothstep(0.55, 1.0, uv.y) * 0.7 * smoothstep(0.04, 0.25, _Mouth.z));
                            sssK *= 1.0 - 0.4 * uv.y; visor *= 1.0 - uv.y; inner = uv.y;
                        }
                    }
                    rough = lerp(rough, 0.48, visor); rough = lerp(rough, 0.35, hairP); rough = lerp(rough, 0.22, nail); rough = lerp(rough, 0.14, wet); rough = lerp(rough, 0.28, tooth);
                    coat = max(nail * 0.6, max(wet * 0.8, tooth * 0.5)) * lerp(1.0, aoF * aoF, max(inner, tooth));
                    coatRough = lerp(0.45, 0.06, wet);
                    sheenC = float3(1.0, 0.82, 0.75) * (1.0 - 0.85 * visor) * (1.0 - hairP) * (1.0 - wet) * (1.0 - tooth) * lerp(0.4, 0.22, _SkinLum);
#else
                    // ---- SKIN: sub-materials (aEx) 0 skin · 1 nail · 2 ear cup · 8 ear shell · 9 lid margin · 10 cavity · 11 teeth · 12 tongue
                    float sub = round(ex);
                    albedo = skin; rough = 0.55; hurt = true; ao = saturate(i.face.w);
                    if (sub == 1) { albedo = lerp(skin, float3(1, 0.92, 0.9), 0.4); rough = 0.3; coat = 0.6; }
                    else if (sub == 2) albedo = skin * float3(0.86, 0.68, 0.66);
                    else if (sub == 9) albedo = skin * float3(0.9, 0.62, 0.6);
                    else if (sub == 10) { albedo = float3(0.22, 0.045, 0.05); rough = 0.4; }
                    else if (sub == 11) { albedo = float3(0.9, 0.89, 0.85); rough = 0.3; }
                    else if (sub == 12) { albedo = float3(0.75, 0.24, 0.27); rough = 0.35; }
                    float3 hd = i.v3.xyz;
                    if (sub == 0 && dot(hd, hd) > 0.25)
                    {
                        hd = normalize(hd);
                        float sd = iwVisorSD(atan2(hd.x, hd.z), asin(clamp(hd.y, -1, 1)));
                        float w = max(fwidth(sd), 1e-4);
                        float m = smoothstep(-w, w, sd);
                        // glossy black lacquer mask
                        albedo = lerp(albedo, float3(0.018, 0.02, 0.028), m);
                        rough = lerp(rough, 0.18, m); coat = max(coat, m);
                    }
                    // blush (cheeks under the mask)
                    if (_Mouth2.w > 0.01 && sub == 0 && dot(i.v3.xyz, i.v3.xyz) > 0.25)
                    {
                        float3 h2 = normalize(i.v3.xyz);
                        float az = abs(atan2(h2.x, h2.z)), el = asin(clamp(h2.y, -1, 1));
                        float b = exp(-pow((az - 0.62) / 0.18, 2) - pow((el + 0.05) / 0.12, 2));
                        albedo = lerp(albedo, albedo * float3(1.05, 0.62, 0.62), saturate(b * _Mouth2.w));
                    }
#endif
                }
                else if (kind == 1)
                {
#if defined(KID_CLOTH)
                    // ---- CLOTH (character-mats.js makeClothMaterial): colour source (aEx), part id / material class / param (aCloth),
                    // part coordinates (uv) → seams, stitching, graphics, ribbing, weave micro-normals, tread, per-class surface
                    float slot = round(ex), part = round(i.v3.x), cls = round(i.v3.y), L = i.v3.z;
                    float3 p = i.bind; float3 uTeam = team;
                    float aoC = 1.0 - clamp(i.v3.w, 0.0, 0.95);
                    float shine = 0.0;
                    float3 base = 1;
                    if (slot == 1) base = uTeam;
                    else if (slot == 2) base = iwShirtCol(p, uv, part, L);
                    else if (slot == 3) base = _Shorts.rgb;
                    else if (slot == 4) base = _Shoe.rgb;
                    else if (slot == 5) base = _Sock.rgb;
                    else if (slot == 6) base = _Sole.rgb;
                    else if (slot == 7) base = _Strap.rgb;
                    else if (slot == 8) base = iwContrast(_Shoe.rgb);
                    else if (slot == 9) base = lerp(_Sole.rgb * 0.3 + 0.035, float3(0.09, 0.09, 0.1), 0.35);
                    else if (slot == 10) base = float3(0.78, 0.8, 0.84);
                    else if (slot == 11) base = _Strap.rgb * 0.55 + 0.02;
                    else if (slot == 12) base = lerp(_Sock.rgb, 0.96, 0.6);
                    else if (slot == 13) base = uTeam * 0.62;
                    else if (slot == 14) base = iwTrimCol();
                    // ---------------- part decorations ----------------
                    if (part == 1)
                    {   // TEE body: uv = (theta/2pi, y)
                        float circ = 0.68, th = uv.x;
                        [unroll] for (int s = 0; s < 2; s++)
                        {
                            float c = s == 0 ? 0.25 : 0.75;
                            float dx = (th - c) * circ;
                            float seam = iwStroke(dx, 0.0008);
                            bumpH -= 0.0005 * exp(-pow(dx / 0.0016, 2.0));
                            float st = iwStroke(abs(dx) - 0.004, 0.0005) * iwDash(p.y, 0.0055, 0.6);
                            base *= 1.0 - 0.12 * seam;
                            base = lerp(base, base * 0.8, st * iwLod(p.y, 0.0055));
                            bumpH += 0.00025 * st;
                        }
                        float hy = p.y - L;
                        float st2 = (iwStroke(hy - 0.013, 0.0005) + iwStroke(hy - 0.019, 0.0005)) * iwDash(th * circ, 0.0055, 0.62);
                        base = lerp(base, base * 0.8, st2 * iwLod(th * circ, 0.0055));
                        bumpH += 0.0003 * st2 - 0.0006 * exp(-pow((hy - 0.024) / 0.002, 2.0));
                        bumpH += iwTeeCrease(p, th) * iwLod(p.y, 0.012);
                        if (p.z > 0.0)
                        {
                            float2 q; float R; float on = 1.0;
                            if (_Pattern < 0.5) { q = float2(p.x, p.y - 0.826); R = 0.038; }
                            else if (_Pattern < 1.5) { q = float2(p.x, p.y - 0.927); R = 0.0135; }
                            else if (_Pattern < 2.5) { q = float2(p.x, p.y - 0.818); R = 0.032; }
                            else if (_Pattern < 3.5) { q = float2(p.x, p.y - 0.8); R = 0.028; }
                            else if (_Pattern < 4.5) { q = float2(p.x, p.y - 0.927); R = 0.0135; }
                            else if (_Pattern < 5.5) { q = 0; R = 1.0; on = 0.0; }
                            else if (_Pattern < 6.5) { q = float2(p.x - 0.05, p.y - 0.905); R = 0.0125; }
                            else if (_Pattern < 7.5) { q = float2(p.x, p.y - 0.862); R = 0.03; }
                            else if (_Pattern < 8.5) { q = 0; R = 1.0; on = 0.0; }
                            else { q = float2(p.x - 0.048, p.y - 0.925); R = 0.0115; }
                            if (on > 0.5)
                            {
                                float2 e = iwEmblem(q, R);
                                base = lerp(base, uTeam, e.x);
                                base = lerp(base, _Shirt.rgb * 1.02 + 0.02, e.y * e.x);
                                bumpH += 0.00018 * e.x;
                                shine += 0.35 * e.x;
                            }
                            if (_Pattern > 7.5 && _Pattern < 8.5)
                            {
                                // jersey number (stable per character), team fill + dark outline
                                float no = floor(frac(_HurtSeed * 0.6180339 + 0.137) * 98.0) + 1.0;
                                float d1 = floor(no / 10.0), d0 = no - d1 * 10.0;
                                float2 nq = float2(p.x, p.y - 0.8) / 0.029;
                                float sdN = d1 > 0.5 ? min(iwDigitSD(nq - float2(-0.6, 0.0), d1), iwDigitSD(nq - float2(0.6, 0.0), d0)) : iwDigitSD(nq, d0);
                                sdN *= 0.029;
                                float nf = iwFill(sdN), no2 = iwFill(sdN - 0.0034);
                                base = lerp(base, float3(0.09, 0.1, 0.12), no2);
                                base = lerp(base, uTeam, nf);
                                bumpH += 0.00016 * no2; shine += 0.3 * no2;
                            }
                            else if (_Pattern > 8.5)
                            {
                                // track top: centre-front zip
                                float zx = abs(p.x);
                                float tape = iwFill(zx - 0.0046) * step(p.y, 0.994);
                                base = lerp(base, _Shirt.rgb * 0.45 + 0.01, tape);
                                float teeth = iwFill(zx - 0.0021) * lerp(0.6, step(0.5, frac(p.y / 0.0034)), iwLod(p.y, 0.0034)) * step(p.y, 0.992);
                                base = lerp(base, float3(0.74, 0.76, 0.8), teeth);
                                float pull = iwFill(iwSdBox(float2(p.x - 0.0036, p.y - 0.968), float2(0.0034, 0.0088), 0.0022));
                                base = lerp(base, float3(0.8, 0.82, 0.86), pull);
                                bumpH += 0.00025 * (teeth + pull) - 0.0002 * tape;
                                shine += teeth + pull;
                            }
                        }
                        if (p.z < 0.0 && _Pattern > 0.5 && _Pattern < 3.5)
                        {
                            float band = iwBand(p.y, 0.735, 0.748) * step(0.06, abs(p.x));
                            base = lerp(base, uTeam, band * 0.9);
                        }
                        aoC *= 1.0 - 0.18 * exp(-pow((abs(p.x) - 0.075) / 0.018, 2.0)) * smoothstep(0.9, 0.98, p.y);
                    }
                    else if (part == 2)
                    {   // SLEEVE: uv = (theta, s along from shoulder)
                        float s = uv.y;
                        float cuff = smoothstep(L - 0.02, L - 0.018, s);
                        base = lerp(base, slot == 2 ? iwCuffCol() : base, cuff);
                        float circ = 0.3;
                        float st = iwStroke(s - (L - 0.024), 0.0005) * iwDash(uv.x * circ, 0.005, 0.6);
                        float st2 = iwStroke(s - 0.012, 0.0005) * iwDash(uv.x * circ, 0.005, 0.6);
                        base = lerp(base, base * 0.78, (st + st2) * iwLod(uv.x * circ, 0.005));
                        bumpH += 0.0003 * (st + st2);
                        float rib = sin(uv.x * 6.2831 * 70.0);
                        bumpH += cuff * 0.00035 * rib * iwLod(uv.x * circ, circ / 70.0);
                        bumpH += 0.0012 * sin(uv.x * 6.2831 * 3.0 + s * 60.0) * smoothstep(0.03, 0.0, s);
                    }
                    else if (part == 3)
                    {   // COLLAR rib
                        float rib = sin(uv.x * 6.2831 * 90.0);
                        bumpH += 0.0004 * rib * iwLod(uv.x * 0.3, 0.3 / 90.0);
                        aoC *= lerp(0.8, 1.0, smoothstep(0.0, 0.35, uv.y));
                    }
                    else if (part == 4 || part == 5)
                    {   // SHORTS: uv = (theta, y | s)
                        float circ = part == 4 ? 0.66 : 0.46;
                        float th = uv.x;
                        float dx0 = (th - 0.25) * circ, dx1 = (th - 0.75) * circ;
                        float dxs = part == 4 ? min(abs(dx0), abs(dx1)) : abs(th - 0.5) * circ;
                        bumpH -= 0.0005 * exp(-pow(dxs / 0.0016, 2.0));
                        float stripe = 0.0; float3 stripeC = uTeam;
                        if (_Pattern > 0.5 && _Pattern < 2.5) stripe = iwStroke(dxs, 0.0065);
                        else if (_Pattern > 7.5 && _Pattern < 8.5) stripe = iwStroke(dxs, 0.011);
                        else if (_Pattern > 8.5) { stripe = iwStroke(dxs - 0.0075, 0.0026); stripeC = 0.95; }
                        base = lerp(base, stripeC, stripe);
                        float ss = iwStroke(dxs - 0.0045, 0.00045) * iwDash(p.y, 0.005, 0.6);
                        base = lerp(base, base * 0.75 + 0.02, ss * iwLod(p.y, 0.005));
                        if (part == 4)
                        {
                            float2 f = float2(p.x, p.y);
                            if (p.z > 0.0)
                            {
                                float fly = iwSdSeg(f, float2(0.012, 0.745), float2(0.012, 0.64));
                                fly = min(fly, iwSdSeg(f, float2(0.012, 0.64), float2(0.0, 0.625)));
                                float fs = iwStroke(fly, 0.0005) * iwDash(p.y + p.x, 0.005, 0.6);
                                base = lerp(base, base * 0.72 + 0.02, fs * iwLod(p.y, 0.005));
                                bumpH -= 0.0006 * exp(-pow(abs(p.x) / 0.0018, 2.0)) * step(0.63, p.y);
                                [unroll] for (int s = -1; s <= 1; s += 2)
                                {
                                    float sx = (float)s;
                                    float pk = iwSdSeg(f, float2(sx * 0.062, 0.752), float2(sx * 0.112, 0.668));
                                    bumpH -= 0.0009 * exp(-pow(pk / 0.0018, 2.0));
                                    float ps = iwStroke(pk - 0.004, 0.00045) * iwDash(p.y, 0.005, 0.6);
                                    base = lerp(base, base * 0.72 + 0.02, ps * iwLod(p.y, 0.005));
                                    aoC *= 1.0 - 0.25 * exp(-pow(pk / 0.003, 2.0));
                                }
                            }
                            else
                            {
                                [unroll] for (int s = -1; s <= 1; s += 2)
                                {
                                    float sx = (float)s;
                                    float pb = iwSdBox(f - float2(sx * 0.058, 0.668), float2(0.036, 0.04), 0.01);
                                    bumpH += 0.0008 * (1.0 - smoothstep(-0.002, 0.0015, pb));
                                    float ps = iwStroke(pb + 0.0035, 0.00045) * iwDash(p.x + p.y, 0.005, 0.6);
                                    base = lerp(base, base * 0.72 + 0.02, ps * iwLod(p.y, 0.005));
                                    aoC *= 1.0 - 0.3 * exp(-pow(pb / 0.0022, 2.0)) * step(0.0, pb);
                                    if (s < 0) { float lab = iwSdBox(f - float2(sx * 0.03, 0.692), float2(0.006, 0.012), 0.002); base = lerp(base, uTeam, iwFill(lab)); }
                                }
                                bumpH -= 0.0006 * exp(-pow(p.x / 0.0017, 2.0));
                            }
                            float ws = iwStroke(p.y - 0.735, 0.0005) * iwDash(th * circ, 0.005, 0.6);
                            base = lerp(base, base * 0.75, ws);
                        }
                        else
                        {
                            float dxi = min(th, 1.0 - th) * circ;
                            bumpH -= 0.0004 * exp(-pow(dxi / 0.0015, 2.0));
                            float hs = iwStroke(uv.y - (L - 0.02), 0.00045) * iwDash(th * circ, 0.005, 0.6);
                            base = lerp(base, base * 0.72 + 0.02, hs * iwLod(th * circ, 0.005));
                            bumpH += 0.0013 * sin(th * 6.2831 * 5.0 + uv.y * 30.0) * smoothstep(0.02, 0.1, uv.y);
                        }
                    }
                    else if (part == 6)
                    {   // SOCK
                        float rib = sin(uv.x * 6.2831 * 56.0);
                        bumpH += 0.00045 * rib * iwLod(uv.x * 0.22, 0.22 / 56.0);
                        float s = uv.y;
                        float stripes = iwBand(s, 0.018, 0.026) + iwBand(s, 0.033, 0.041);
                        base = lerp(base, uTeam, stripes);
                        bumpH += 0.0012 * sin(s * 190.0 + uv.x * 18.0) * smoothstep(0.05, 0.1, s) * smoothstep(0.14, 0.1, s);
                    }
                    else if (part == 7)
                    {   // SHOE UPPER (base layer): uv = (phi/2pi from the toe, t sole → collar, > 1 = lining)
                        float phi = uv.x, t = uv.y;
                        float front = cos(phi * 6.2831);
                        float perfZ = smoothstep(0.72, 0.82, front) * smoothstep(0.47, 0.51, t) * smoothstep(0.62, 0.58, t);
                        float2 pp = float2(p.x, p.z) * 260.0; pp.x += 0.5 * step(0.5, frac(pp.y * 0.5)); float2 pc = frac(pp) - 0.5;
                        float perf = iwFill(length(pc) - 0.16) * perfZ * iwLod(p.z * 260.0, 1.0) * iwLod(p.x * 260.0, 1.0);
                        aoC *= 1.0 - 0.55 * perf; bumpH -= 0.00018 * perf;
                        bumpH += 0.00005 * (iwNoise(p * 1400.0) - 0.5) * iwLod(p.z * 1400.0, 2.0);
                        aoC *= lerp(0.7, 1.0, smoothstep(0.0, 0.14, t));
                        if (t > 1.001) aoC *= 0.55;
                    }
                    else if (part == 20)
                    {   // SHOE OVERLAYS (L: 0 mudguard, 1 heel counter, 2 eyestay, 3 side panel); uv = patch (u, v)
                        float ov = floor(L + 0.5);
                        float2 q = uv;
                        float st = 0.0;
                        if (ov < 0.5) st = (iwStroke(q.y - 0.86, 0.018) + iwStroke(q.y - 0.79, 0.018)) * iwDash(q.x * 0.14, 0.0035, 0.6);
                        else if (ov < 1.5) st = iwStroke(q.y - 0.88, 0.02) * iwDash(q.x * 0.12, 0.0035, 0.6);
                        else if (ov < 2.5) st = (iwStroke(q.x - 0.84, 0.03) + iwStroke(q.x - 0.15, 0.03)) * iwDash(q.y * 0.06, 0.0035, 0.6);
                        else st = (iwStroke(q.y - 0.8, 0.045) + iwStroke(q.y - 0.2, 0.045)) * iwDash(q.x * 0.1, 0.0035, 0.6) * step(0.06, q.x) * step(q.x, 0.97);
                        st = saturate(st) * step(0.05, q.y) * iwLod(q.x * 0.1, 0.0035);
                        base = lerp(base, base * 0.62 + 0.04, st * 0.9);
                        bumpH += 0.00018 * st;
                        bumpH += 0.00004 * (iwNoise(p * 1600.0) - 0.5) * iwLod(p.z * 1600.0, 2.0);
                        if (ov > 2.5) shine += 0.45;
                    }
                    else if (part == 8)
                    {   // MIDSOLE / cupsole wall: uv = (phi, h 0..1)
                        float phi = uv.x, hh = uv.y;
                        float front = cos(phi * 6.2831), side = sin(phi * 6.2831);
                        float st = iwStroke(hh - 0.64, 0.035) * iwDash(phi * 0.62, 0.0042, 0.62) * iwLod(phi * 0.62, 0.0042);
                        base = lerp(base, base * 0.62 + 0.02, st);
                        bumpH += 0.00018 * st;
                        float pin = iwStroke(hh - 0.82, 0.035) * step(abs(front), 0.96);
                        base = lerp(base, uTeam, pin * 0.95);
                        bumpH += 0.00016 * sin(hh * 6.2831 * 9.0) * smoothstep(0.08, 0.2, hh) * smoothstep(0.58, 0.5, hh);
                        float win = iwSdBox(float2(front + 0.64, hh - 0.34), float2(0.16, 0.14), 0.08);
                        float wm = iwFill(win * 0.05) * step(0.3, abs(side));
                        base = lerp(base, uTeam * 0.85, wm);
                        bumpH -= 0.0005 * wm; shine += wm;
                        bumpH += 0.00008 * (iwNoise(p * 700.0) - 0.5) * iwLod(p.z * 700.0, 1.0);
                        float grime = (1.0 - smoothstep(0.0, 0.35, hh)) * (0.55 + 0.45 * iwFbm(p * 90.0));
                        float scuff = smoothstep(0.62, 0.8, iwFbm(p * 140.0 + 3.0)) * smoothstep(0.3, 0.9, front);
                        base *= 1.0 - 0.13 * grime - 0.1 * scuff;
                    }
                    else if (part == 9)
                    {   // OUTSOLE: uv = foot-local (x, z)
                        float2 f = uv;
                        float edgeZone = step(0.5, L);
                        float herr = abs(frac(f.y * 55.0 + abs(f.x) * 22.0) - 0.5);
                        float lug = smoothstep(0.18, 0.26, herr);
                        bumpH += 0.0012 * lug * (1.0 - edgeZone) * iwLod(f.y * 55.0, 1.0);
                        aoC *= lerp(0.6, 1.0, lerp(lug, 1.0, edgeZone));
                        float wear = smoothstep(0.05, 0.11, f.y) + smoothstep(-0.03, -0.07, f.y);
                        base = lerp(base, base * 1.35 + 0.04, 0.35 * wear * (1.0 - edgeZone) * lug);
                        base = lerp(base, base * 0.8 + float3(0.03, 0.028, 0.025), edgeZone * (0.4 + 0.6 * iwFbm(p * 120.0)) * 0.5);
                    }
                    else if (part == 10)
                    {   // STRAP webbing: uv = (along m, across -1..1)
                        float edge = abs(uv.y);
                        float st = iwStroke(edge - 0.72, 0.035) * iwDash(uv.x, 0.005, 0.62);
                        base = lerp(base, base * 0.6 + 0.06, st * iwLod(uv.x, 0.005));
                        bumpH += 0.00025 * st;
                        aoC *= lerp(1.0, 0.8, smoothstep(0.8, 1.0, edge));
                    }
                    else if (part == 11)
                    {   // TONGUE: team tab + logo at the top
                        float tab = smoothstep(0.78, 0.8, uv.y);
                        base = lerp(base, uTeam, tab);
                        float2 e = iwEmblem(float2(uv.x * 0.018, (uv.y - 0.9) * 0.02), 0.0065);
                        base = lerp(base, 0.97, e.x * tab);
                        float st = iwStroke(abs(uv.x) - 0.82, 0.03) * iwDash(uv.y * 0.05, 0.004, 0.6);
                        base = lerp(base, base * 0.7, st);
                        float2 mp = float2(uv.x * 0.02, uv.y * 0.05) * 700.0;
                        float mh = iwFill(length(frac(mp) - 0.5) - 0.2) * (1.0 - tab) * iwLod(uv.y * 0.05 * 700.0, 1.0);
                        aoC *= 1.0 - 0.35 * mh;
                    }
                    else if (part == 12)
                    {   // TANK CAP: knurled grip band
                        float kn = sin(uv.x * 6.2831 * 48.0);
                        float band = step(0.18, uv.y) * step(uv.y, 0.82);
                        bumpH += 0.0005 * kn * band * iwLod(uv.x * 0.42, 0.42 / 48.0);
                    }
                    else if (part == 13)
                    {   // GAUGE face: uv = polar (angle 0..1, r 0..1)
                        float a = uv.x, r = uv.y;
                        float3 face = float3(0.95, 0.94, 0.9);
                        float ticks = iwStroke(frac(a * 24.0) - 0.5, 0.06) * step(0.72, r) * step(r, 0.9) * step(0.1, a) * step(a, 0.9);
                        float red = step(0.72, r) * step(r, 0.9) * step(0.78, a) * step(a, 0.9);
                        face = lerp(face, 0.1, ticks);
                        face = lerp(face, float3(0.85, 0.15, 0.12), red);
                        base = lerp(face, 0.05, smoothstep(0.93, 0.97, r));
                    }
                    else if (part == 15)
                    {   // shorts CUFF: rolled hem + stitch
                        float st = iwStroke(uv.y - 0.5, 0.05) * iwDash(uv.x * 0.46, 0.005, 0.6);
                        base = lerp(base, base * 0.75, st);
                    }
                    else if (part == 17) bumpH += 0.0005 * sin(uv.x * 6.2831 * 14.0);   // COLLAR PAD: soft quilting lines
                    else if (part == 18)
                    {   // PLATE: quilted back pad
                        float2 q = uv * 38.0;
                        float quilt = iwStroke(frac(q.x + q.y) - 0.5, 0.03) + iwStroke(frac(q.x - q.y) - 0.5, 0.03);
                        bumpH -= 0.0004 * quilt; aoC *= 1.0 - 0.18 * quilt;
                    }
                    else if (part == 16) bumpH += 0.0003 * sin(uv.x * 900.0 + uv.y * 6.2831 * 3.0);   // drawcord: twisted
                    // ---------------- material-class micro detail ----------------
                    if (cls == 0)
                    {   // jersey knit: columns of tiny V loops (~1.1 mm wales)
                        float wale = atan2(p.x, p.z + 0.012) * 0.105 * 900.0, course = p.y * 1150.0;
                        float v = abs(frac(wale) - 0.5) * 2.0;
                        float k = sin((course + v * 0.9) * 6.2831);
                        bumpH += 0.000028 * k * iwLod(course, 1.0) * iwLod(wale, 1.0);
                    }
                    else if (cls == 1)
                    {   // twill: fine 45° wales over a slubby yarn
                        float w = (p.y * 0.8 + (p.x + p.z) * 0.6) * 6400.0;
                        float k = sin(w + 1.3 * iwNoise(p * 420.0));
                        bumpH += 0.000035 * k * iwLod(w, 6.2831);
                        bumpH += 0.00004 * (iwNoise(p * 260.0) - 0.5) * iwLod(p.y * 260.0, 1.0);
                    }
                    else if (cls == 8) bumpH += 0.00004 * sin(uv.x * 2600.0) * iwLod(uv.x * 2600.0, 6.2831);   // webbing: cross ribs
                    else if (cls == 10) bumpH += 0.00012 * sin(uv.x * 1800.0) * iwLod(uv.x * 1800.0, 6.2831); // lace braid
                    albedo = base; hurt = true; ao = aoC;
                    float r0 = 0.84;
                    if (cls == 1) r0 = 0.8; else if (cls == 2) r0 = 0.86; else if (cls == 3) r0 = 0.46; else if (cls == 4) r0 = 0.62;
                    else if (cls == 5) r0 = 0.86; else if (cls == 6) r0 = 0.3; else if (cls == 7) r0 = 0.28; else if (cls == 8) r0 = 0.7;
                    else if (cls == 9) r0 = 0.74; else if (cls == 10) r0 = 0.8; else if (cls == 11) r0 = 0.78; else if (cls == 12) r0 = 0.5;
                    rough = lerp(r0, r0 * 0.55, saturate(shine));
                    metal = cls == 7 ? 1.0 : 0.0;
                    float cc = 0.0, ccr = 0.3, sh = 0.0;
                    if (cls == 0) sh = 0.55; else if (cls == 1) sh = 0.35; else if (cls == 2) sh = 0.6;
                    else if (cls == 3) { cc = 0.35; ccr = 0.28; sh = 0.1; } else if (cls == 4) { cc = 0.05; ccr = 0.5; }
                    else if (cls == 6) { cc = 1.0; ccr = 0.12; } else if (cls == 7) { cc = 0.4; ccr = 0.15; }
                    else if (cls == 8) sh = 0.45; else if (cls == 9) sh = 0.4; else if (cls == 10) sh = 0.5; else if (cls == 11) sh = 0.7;
                    coat = max(cc, shine * 0.6); coatRough = max(lerp(ccr, 0.15, saturate(shine)), 0.06);
                    sheenC = lerp(float3(1, 1, 1), base * 1.3 + 0.12, 0.6) * sh;
#else
                    // ---- CLOTH: colour source (aEx), part id + material class (aCloth.xy), AO (aOcc)
                    float slot = round(ex), cls = round(i.v3.y);
                    float3 base = 1;
                    if (slot == 1) base = team;
                    else if (slot == 2) base = _Shirt.rgb;
                    else if (slot == 3) base = _Shorts.rgb;
                    else if (slot == 4) base = _Shoe.rgb;
                    else if (slot == 5) base = _Sock.rgb;
                    else if (slot == 6) base = _Sole.rgb;
                    else if (slot == 7) base = _Strap.rgb;
                    else if (slot == 8) base = contrast(_Shoe.rgb);
                    else if (slot == 9) base = lerp(_Sole.rgb * 0.3 + 0.035, float3(0.09, 0.09, 0.1), 0.35);
                    else if (slot == 10) base = float3(0.78, 0.8, 0.84);
                    else if (slot == 11) base = _Strap.rgb * 0.55 + 0.02;
                    else if (slot == 12) base = lerp(_Sock.rgb, 0.96, 0.6);
                    else if (slot == 13) base = team * 0.62;
                    else if (slot == 14) base = lerp(_Shorts.rgb, team, 0.5);
                    albedo = base; hurt = true;
                    ao = 1.0 - clamp(i.v3.w, 0.0, 0.95);
                    // material class: 0 jersey · 1 twill · 2 rib · 3 leather · 4 foam · 5 rubber · 6 plastic · 7 metal · 8 webbing · 9 mesh · 10 lace · 11 padding · 12 print
                    rough = cls == 3 ? 0.45 : cls == 4 ? 0.7 : cls == 5 ? 0.62 : cls == 6 ? 0.35 : cls == 7 ? 0.3 : cls == 12 ? 0.6 : cls == 1 ? 0.78 : 0.84;
                    if (cls == 7) metal = 0.85;
                    if (cls == 3 || cls == 6) coat = 0.35;
                    // weave micro-shading so the fabric does not read as plastic
                    if (cls <= 2 || cls == 8 || cls == 9) albedo *= 0.94 + 0.06 * iwNoise(i.bind * 900.0);
#endif
                }
                else if (kind == 2)
                {
#if defined(KID_HAIR)
                    // ---- HAIR (character-mats.js makeHairMaterial): glossy, translucent team-ink jelly. Strands: colour = (t, suckers,
                    // sin(angle)), uv = (distance, cos(angle)), aHair = (thickness, cup ring, AO); cap: colour.b ≥ 1.5, uv = stereographic
                    // head direction about the groove pole; gear (aTint ≤ −1.5): colour = rgb (r < 0 → team × g), class = −aTint − 2
                    float tint = ex; float3 c = i.col.rgb; float3 bp = i.bind;
                    float3 tc = team;
                    float lum = dot(tc, float3(0.299, 0.587, 0.114));
                    float3 light = lerp(tc, 1.0, 0.55);
                    float3 dark = tc * lerp(1.0, 0.45, saturate(lum * 1.4));
                    float3 tsat = iwSat(tc, 1.4);
                    float3 core = pow(max(tc, 1e-4), 1.35) * lerp(0.8, 0.9, saturate(lum * 1.2));
                    float nv = saturate(dot(n, V));
                    float aoH = 1.0, suck = 0.0, cup = 0.0, tipK = 0.0, gear = 0.0, gearCls = 0.0;
                    hurt = true; rough = 0.34;
                    if (tint <= -1.5)
                    {
                        // ---------------- gear accessory ----------------
                        gear = 1.0; gearCls = floor(-tint - 2.0 + 0.5);
                        float3 gc = c;
                        if (gc.r < -0.5) { float code = floor(-gc.r + 0.5); gc = (code == 1 ? tc : code == 2 ? _Shirt.rgb : code == 3 ? _Strap.rgb : _Shorts.rgb) * gc.g; }
                        albedo = gc;
                        if (gearCls == 2) bumpH += 0.00018 * iwNoise(bp * 1400.0) * iwLod(bp.y * 1400.0, 1.0);   // terry / knit fabric
                        else if (gearCls > 3.5) iwHatShade(gearCls, uv, bp, albedo, bumpH, aoH);                 // headgear fabrics
                        rough = gearCls == 1 ? 0.26 : gearCls == 2 ? 0.85 : gearCls == 3 ? 0.7 : gearCls > 3.5 ? 0.84 : 0.3;
                        metal = gearCls == 1 ? 1.0 : 0.0;
                        coat = gearCls == 0 ? 1.0 : gearCls == 1 ? 0.3 : 0.0; coatRough = 0.12;
                        sheenC = gearCls == 2 ? 0.6 : gearCls > 3.5 ? lerp(float3(1, 1, 1), albedo, 0.5) * 0.45 : 0;
                    }
                    else if (c.b >= 1.5)
                    {
                        // ---------------- scalp cap: tentacle bundles radiating from the crown ----------------
                        float spr = dot(uv, uv);
                        float az = atan2(uv.x, uv.y), el = asin(clamp((1.0 - spr) / (1.0 + spr), -1.0, 1.0));
                        float crown = smoothstep(1.45, 0.9, el);
                        float bundles = sin(az * 9.0 + 0.35 * sin(el * 5.0));
                        float groove = pow(1.0 - abs(bundles), 6.0) * crown;
                        bumpH -= 0.0016 * groove;
                        float vz = i.v3.z > 0.001 ? saturate(i.v3.z) : 1.0;
                        aoH *= (1.0 - 0.3 * groove) * vz;
                        float edge = smoothstep(0.0, 0.25, c.g);   // g = distance above the hairline
                        albedo = lerp(lerp(core, tc, 0.5), tc, 0.45 + 0.55 * edge);
                        albedo = lerp(albedo, lerp(tc, light, 0.3), 0.3 * smoothstep(0.8, 1.5, el) * (1.0 - groove));
                        albedo *= lerp(0.62, 1.0, vz);
                        gumOn = 1.0; gumThin = 0.12 * (1.0 - edge) + 0.05; gumTrans = tsat * 1.05;
                    }
                    else
                    {
                        // ---------------- strand / sculpted lock / modelled cup ----------------
                        float t = c.r, on = c.g, dist = uv.x, cs = uv.y, sinA = c.b * 2.0 - 1.0;
                        float thick = i.v3.x; cup = i.v3.y; float vz = i.v3.z > 0.001 ? saturate(i.v3.z) : 1.0;
                        float3 base = tint >= 0.0 ? lerp(tc, light, tint) : lerp(tc, dark, -tint);
                        float path = thick * (0.25 + 0.75 * nv);
                        float deep = smoothstep(0.002, 0.012, path);
                        albedo = lerp(base, lerp(base, core, 0.62), deep);
                        tipK = smoothstep(0.55, 1.0, t);
                        albedo *= lerp(0.8, 1.0, smoothstep(0.0, 0.3, t));
                        albedo = lerp(albedo, lerp(base, light, 0.22), 0.4 * tipK);
                        float edgeK = smoothstep(0.7, 0.98, abs(sinA)) * smoothstep(0.02, 0.12, t) * step(cup, 0.5);
                        albedo = lerp(albedo, albedo * lerp(0.8, core / max(tc, 1e-3), 0.5), edgeK * 0.7);
                        aoH *= 1.0 - 0.25 * edgeK;
                        float ridge = smoothstep(0.75, 1.0, cs) * (1.0 - smoothstep(0.2, 0.5, abs(sinA)));
                        albedo = lerp(albedo, lerp(albedo, light, 0.3), ridge * 0.45);
                        albedo = lerp(albedo, lerp(base, light, 0.2), 0.22 * smoothstep(-0.3, -0.85, cs) * step(cup, 0.5));
                        bumpH += 0.00009 * (iwNoise(bp * float3(55.0, 70.0, 55.0)) - 0.5);
                        aoH *= vz;
                        gumOn = 1.0;
                        gumThin = 1.0 - smoothstep(0.0015, 0.013, thick);
                        gumTrans = lerp(tsat, lerp(tsat, 1.0, 0.15), tipK);
                        if (cup > 0.5)
                        {
                            float ring = cup - 1.0;
                            float3 rimC = lerp(tc, 1.0, 0.42);
                            float3 dish = lerp(core * 0.38, core * 0.8, smoothstep(0.15, 0.6, ring));
                            float3 cupC = ring < 1.0 ? lerp(dish, rimC, smoothstep(0.55, 0.9, ring)) : lerp(rimC, albedo, smoothstep(1.02, 1.3, ring));
                            float cupLod = 1.0 - smoothstep(0.3, 0.7, fwidth(ring));
                            albedo = lerp(lerp(albedo, rimC, 0.35), cupC, cupLod);
                            aoH *= lerp(1.0, ring < 1.0 ? lerp(0.55, 1.0, smoothstep(0.1, 0.8, ring)) : lerp(1.0, 0.5, smoothstep(1.12, 1.4, ring)), cupLod);
                            gumThin = ring < 1.0 ? 0.35 + 0.5 * smoothstep(0.4, 1.0, ring) : 0.6;
                            suck = 1.0;
                        }
                        else if (on > 0.75 && t > 0.3 && t < 0.97 && cs < -0.15)
                        {
                            // printed suction cups (low detail tiers): two staggered rows along the underside
                            float row = sinA > 0.0 ? 0.5 : 0.0;
                            float fa = frac(dist / 0.021 + row) - 0.5;
                            float lat = (abs(sinA) - 0.42) / 0.24;
                            float size = lerp(0.58, 0.34, smoothstep(0.35, 0.96, t));
                            float d = length(float2(fa * 1.2, lat));
                            float w = max(fwidth(d), 1e-3);
                            float under = smoothstep(-0.15, -0.5, cs);
                            suck = (1.0 - smoothstep(size - w, size + w, d)) * under;
                            float ringS = smoothstep(size * 0.35, size * 0.8, d) * suck;
                            float cupS = (1.0 - smoothstep(size * 0.25, size * 0.6, d)) * suck;
                            albedo = lerp(albedo, lerp(tc, 1.0, 0.45), suck * 0.8);
                            albedo *= 1.0 - cupS * 0.22;
                            bumpH += 0.0009 * ringS - 0.0006 * cupS;
                        }
                        albedo *= lerp(0.66, 1.0, vz);   // crevices: the baked occlusion darkens the direct light a little
                    }
                    if (gear < 0.5)
                    {
                        rough = lerp(0.34, 0.42, suck * (1.0 - step(0.5, cup)));
                        coat = lerp(1.0, 0.55, suck * (1.0 - step(0.5, cup))) * lerp(0.35, 1.0, aoH); coatRough = cup > 0.5 ? 0.09 : 0.06;
                        sheenC = lerp(0.1, lerp(tc, 1.0, 0.6) * 0.22, tipK) * aoH;
                        emit += _Glow.rgb * (0.6 + 0.4 * saturate(tint + 0.5)) * (0.7 + 0.6 * gumThin);
                    }
                    ao = aoH;
#else
                    // ---- HAIR: aTint (+ lighter / − darker team ink; ≤ −1.5 gear) · colour = strand data | cap | gear rgb
                    float tint = ex; float3 c = i.col.rgb;
                    float lum = dot(team, float3(0.299, 0.587, 0.114));
                    float3 light = lerp(team, 1.0, 0.55);
                    float3 core = pow(max(team, 1e-4), 1.35) * lerp(0.8, 0.9, saturate(lum * 1.2));
                    ao = saturate(i.v3.z > 0.001 ? i.v3.z : 1.0); hurt = true;
                    if (tint <= -1.5)
                    {
                        // gear accessory: colour code in r (>= 0 literal rgb; −1 team, −2 shirt, −3 strap, −4 shorts, each × g)
                        float3 gc = c;
                        if (gc.r < -0.5) { float code = round(-gc.r); gc = (code == 1 ? team : code == 2 ? _Shirt.rgb : code == 3 ? _Strap.rgb : _Shorts.rgb) * gc.g; }
                        albedo = gc; rough = 0.6;
                        float cls = round(-tint - 2.0);
                        if (cls == 0) { rough = 0.35; coat = 0.6; }        // plastic
                        else if (cls == 1) { rough = 0.3; metal = 0.8; }   // metal
                    }
                    else if (c.b >= 1.5)
                    {
                        // scalp cap: deep ink at the hairline, brighter toward the crown
                        float edge = smoothstep(0.0, 0.25, c.g);
                        albedo = lerp(lerp(core, team, 0.5), team, 0.45 + 0.55 * edge);
                        rough = 0.3; coat = 1; coatRough = 0.05;
                    }
                    else
                    {
                        // tentacle strands: gummy ink, darker down the core, lighter on the + tint locks
                        float tAlong = c.r;
                        albedo = tint >= 0 ? lerp(team, light, saturate(tint)) : team * (1.0 + max(tint, -0.9));
                        albedo = lerp(albedo, lerp(core, albedo, 0.6), 0.35 * (1.0 - saturate(tAlong)));
                        // printed suckers on the underside (colour g = sucker flag, b = section sin)
                        float under = saturate(-(c.b * 2.0 - 1.0));
                        albedo = lerp(albedo, lerp(albedo, light, 0.5), c.g * under * 0.6);
                        rough = 0.3; coat = 1; coatRough = 0.05;
                        emit += team * 0.06 * (1.0 - lum);   // jelly self-light
                    }
#endif
                }
                else if (kind == 3)
                {
#if defined(KID_EYE)
                    // ---- EYES (character-mats.js makeEyeMaterial): socketed balls (aEx = ±2, aEyeS = eye-space position) / painted patches
                    // (aEx = ±1, squid). The ball turns for the gaze in eye space (port: the surface point is turned back into ball space
                    // here — the same picture on a sphere); the lids are the skin's (blend shapes), this draws their contact shadow
                    float side = ex > 0 ? 1.0 : -1.0;
                    rough = 0.14; coat = 1; coatRough = 0.03;
                    if (abs(ex) > 1.5)
                    {
                        float3 s = i.v3.xyz;                     // socket frame (the ball as authored)
                        float yaw = -0.06 + side * clamp(0.6 * (_Look.x * 1.25 + (side > 0 ? _Gaze.x : _Gaze.z)), -0.36, 0.36);
                        float pitch = clamp(0.6 * (_Look.y * 1.25 + (side > 0 ? _Gaze.y : _Gaze.w)), -0.3, 0.3);
                        float cy = cos(yaw), sy = sin(yaw), cp = cos(pitch), sp = sin(pitch);
                        float3 a3 = float3(cy * s.x - sy * s.z, s.y, sy * s.x + cy * s.z);
                        float3 eyeS = float3(a3.x, cp * a3.y - sp * a3.z, sp * a3.y + cp * a3.z);   // ball coords (iris = +Z cap)
                        float3 dS = normalize(eyeS);
                        // view direction in ball space: world → head rest frame (_HeadW2L) → eye frame (Mi) → turned back like the point
                        float3 Vr = mul((float3x3)_HeadW2L, V);
                        float3x3 Mi = side > 0 ? (float3x3)_EyeMi0 : (float3x3)_EyeMi1;
                        float3 Vm = mul(Mi, Vr);
                        float3 va = float3(cy * Vm.x - sy * Vm.z, Vm.y, sy * Vm.x + cy * Vm.z);
                        float3 Ve = normalize(float3(va.x, cp * va.y - sp * va.z, sp * va.y + cp * va.z));
                        // lid positions in the socket frame (same curves as the skin's lids) → contact shadow + corner shade
                        float3 sk = normalize(s);
                        float2 lidC = float2(side > 0 ? _Lid.x : _Lid.y, side > 0 ? _Lid.z : _Lid.w);
                        float lam = atan2(sk.y, sk.z), xu = sk.x / _EyeAp.x, q = sqrt(max(1.0 - xu * xu, 0.0));
                        float lU0 = _EyeAp.w + _EyeAp.y * q, lL0 = _EyeAp.w - _EyeAp.z * q, lC = lL0 + _EyeLidK.x * (lU0 - lL0);
                        float lU = lU0 - lidC.x * (lU0 - lC + _EyeLidK.y), lL = lL0 + lidC.y * (lC - lL0);
                        float dU = lU - lam, dL = lam - lL;
                        float shade = lerp(0.3, 1.0, smoothstep(0.0, 0.2, dU)) * lerp(0.55, 1.0, smoothstep(0.0, 0.12, dL));
                        shade *= lerp(0.7, 1.0, smoothstep(1.0, 0.72, abs(xu)));
                        // soft contact shadow under the two lash tabs (they ride the upper lid)
                        {
                            float lnS = (lam - _EyeAp.w) / (lam >= _EyeAp.w ? _EyeAp.y : _EyeAp.z);
                            [unroll] for (int k = 0; k < 2; k++)
                            {
                                float3 Lt = k == 0 ? float3(0.91 * cos(0.58), 0.91 * sin(0.58), 0.155) : float3(0.93 * cos(0.24), 0.93 * sin(0.24), 0.115);
                                float tipA = k == 0 ? -1.2 : -0.7;
                                float ql = sqrt(max(1.0 - Lt.x * Lt.x, 0.0));
                                float lU0l = _EyeAp.w + _EyeAp.y * ql, lCl = _EyeAp.w - _EyeAp.z * ql + _EyeLidK.x * (_EyeAp.y + _EyeAp.z) * ql;
                                float yl = Lt.y - lidC.x * (lU0l - lCl + _EyeLidK.y) / _EyeAp.y;
                                float2 dv = float2(xu - Lt.x, lnS - yl);
                                float dl = length(dv) - Lt.z * (1.0 + 0.9 * pow(max(0.0, cos(atan2(dv.y, dv.x) - tipA)), 5.0));
                                shade *= lerp(0.45, 1.0, smoothstep(-0.02, 0.07, dl));
                            }
                        }
                        // sclera: warm white, cooler toward the rim, a hint of pink in the corners
                        float3 sclera = lerp(float3(0.95, 0.94, 0.92), float3(0.8, 0.82, 0.88), smoothstep(0.35, 1.1, acos(clamp(dS.z, -1.0, 1.0))));
                        sclera = lerp(sclera, float3(0.95, 0.8, 0.8), smoothstep(0.75, 1.05, abs(xu)) * 0.45);
                        // iris seen through the cornea: refract the view ray onto a plane just under the limbus
                        float zI = cos(_IrisR) - 0.03;
                        float3 rd = refract(-Ve, dS, 0.75);
                        float tI = (eyeS.z - zI) / max(-rd.z, 0.12);
                        float3 ip = eyeS + rd * max(tI, 0.0);
                        float2 iq = ip.xy / sin(_IrisR);
                        float r = length(iq), ang = atan2(iq.y, iq.x);
                        float iwI = max(fwidth(r), 1e-3);
                        float irisM = 1.0 - smoothstep(1.0 - iwI, 1.0 + iwI, r);
                        float3 ic = lerp(_Iris2.rgb, _Iris.rgb, smoothstep(0.55, -0.8, iq.y));
                        float fl = iwLod(r * 24.0, 1.0);
                        float2 idr = iq / max(r, 1e-4);
                        float fib = iwNoise(float3(idr * 11.0, r * 4.0 + ex * 7.0)) * 0.6 + iwNoise(float3(idr * 27.0, r * 1.5 + ex)) * 0.4;
                        ic *= lerp(1.0, lerp(0.76, 1.2, fib), smoothstep(0.3, 0.7, r) * fl);
                        float coll = 1.0 - smoothstep(0.0, 0.07, abs(r - 0.47 - 0.035 * sin(ang * 9.0 + ex)));
                        ic = lerp(ic, ic * 1.3 + 0.04, coll * 0.55 * fl);
                        ic = lerp(ic, ic * 1.45 + 0.07, smoothstep(0.3, 0.95, r) * smoothstep(0.15, -0.7, iq.y) * 0.85);   // lower glow
                        ic *= lerp(1.0, 0.22, smoothstep(0.78, 0.99, r));                                                    // limbal ring
                        float pr = 0.34 * (0.8 + 0.45 * saturate(_Pupil));
                        float pd = length(iq * float2(1.0, 0.86) - float2(0.0, 0.03)) - pr;
                        float pw = max(fwidth(pd), 1e-4);
                        float pupil = (1.0 - smoothstep(-pw, pw, pd)) * irisM;
                        ic = lerp(ic, ic * 0.55, (1.0 - smoothstep(0.0, 0.08, pd)) * (1.0 - pupil));                       // pupil rim
                        float3 col0 = lerp(sclera, ic, irisM);
                        col0 = lerp(col0, float3(0.01, 0.009, 0.022), pupil);
                        albedo = col0 * shade;
                        eyeRim = 1.0 - shade;
                        emit += ic * irisM * (1.0 - pupil) * 0.07 * shade;
                        // catch-light: a virtual key from the camera's upper left, on the cornea's true normal (view space)
                        float3 nV = normalize(mul((float3x3)UNITY_MATRIX_V, n));
                        float spread = saturate(length(fwidth(nV)) * 6.0);
                        float3 Vv = normalize(-mul(UNITY_MATRIX_V, float4(i.positionWS, 1)).xyz);
                        float e1 = lerp(1100.0, 90.0, spread), e2 = lerp(1800.0, 160.0, spread);
                        float c1 = pow(max(dot(nV, normalize(normalize(float3(-0.42, 0.55, 0.72)) + Vv)), 0.0), e1);
                        float c2 = pow(max(dot(nV, normalize(normalize(float3(0.5, -0.35, 0.8)) + Vv)), 0.0), e2);
                        emit += (c1 * 1.6 + c2 * 0.7) * lerp(1.0, 0.35, spread) * smoothstep(0.02, 0.12, dU);
                    }
                    else
                    {
                        // ---------------- painted eye patch (squid form) ----------------
                        float2 p2 = uv;
                        float r = length(p2);
                        float outer = p2.x * sign(ex + 1e-3);
                        float2 q = p2 - _Look.xy;
                        float3 sclera = lerp(float3(0.93, 0.94, 0.97), float3(0.78, 0.8, 0.88), smoothstep(0.35, 1.0, r));
                        sclera *= lerp(0.72, 1.0, smoothstep(0.98, 0.3, p2.y));
                        float2 iq = q * float2(1.0, 0.94);
                        float ir = length(iq) / 0.66;
                        float iris = iwFill(length(iq) - 0.66);
                        float ang = atan2(iq.y, iq.x);
                        float3 ic = lerp(_Iris2.rgb, _Iris.rgb, smoothstep(0.55, -0.75, q.y));
                        float stri = 0.5 + 0.5 * sin(ang * 23.0 + 3.0 * sin(ang * 5.0));
                        ic *= lerp(0.86, 1.08, stri * smoothstep(0.25, 0.8, ir));
                        ic = lerp(ic, ic * 1.45 + 0.06, smoothstep(0.3, 0.95, ir) * smoothstep(0.15, -0.65, q.y));
                        ic = lerp(ic, ic * 1.25 + 0.04, (1.0 - smoothstep(0.34, 0.5, ir)) * 0.6);
                        ic *= lerp(1.0, 0.42, smoothstep(0.78, 1.0, ir));
                        ic *= lerp(0.7, 1.0, smoothstep(0.75, 0.1, q.y));
                        float2 pq = (q - float2(0.0, 0.03)) * float2(1.0, 0.8);
                        float pd = length(float2(pq.x, max(abs(pq.y) - 0.07, 0.0))) - 0.24;
                        float pw = max(fwidth(pd), 1e-4);
                        float pupil = 1.0 - smoothstep(-pw, pw, pd);
                        float3 col0 = lerp(sclera, ic, iris);
                        col0 = lerp(col0, float3(0.012, 0.01, 0.028), pupil);
                        float h1 = iwFill(length(p2 * float2(1.0, 0.9) - (_Look.xy * 0.5 + float2(-0.25, 0.3))) - 0.19);
                        float h2 = iwFill(length(p2 - (_Look.xy * 0.5 + float2(0.24, -0.3))) - 0.075);
                        float h3 = iwFill(length(p2 * float2(1.0, 1.6) - (_Look.xy * 0.5 + float2(0.08, 0.62))) - 0.07) * 0.6;
                        col0 = lerp(col0, 1.0, max(max(h1, h2 * 0.9), h3));
                        float lidTop = smoothstep(0.7, 0.82, p2.y + 0.12 * outer * outer) * smoothstep(0.35, 0.6, r);
                        float lash1 = iwFill(length(float2(outer, p2.y) - float2(0.86, 0.46)) - 0.1);
                        float lash2 = iwFill(length(float2(outer, p2.y) - float2(0.95, 0.24)) - 0.07);
                        float rimL = smoothstep(0.84, 0.97, r);
                        float lids = max(max(lidTop, rimL), max(lash1, lash2) * smoothstep(0.7, 0.9, r));
                        col0 = lerp(col0, float3(0.018, 0.018, 0.03), lids);
                        eyeRim = lids;
                        albedo = col0;
                        emit += col0 * (0.07 * (1.0 - lids)) + max(h1, h2) * 0.2 + ic * iris * (1.0 - pupil) * 0.06;
                    }
                    rough = lerp(rough, 0.35, eyeRim);
                    coat *= lerp(1.0, 0.35, eyeRim);
#else
                    // ---- EYES: socketed balls (aEx = ±2, aEyeS = eye-space position) / flat painted patches (aEx = ±1, squid)
                    float side = ex > 0 ? 1.0 : -1.0;
                    rough = 0.14; coat = 1; coatRough = 0.03;
                    float3 sclera = float3(0.95, 0.94, 0.92);
                    if (abs(ex) > 1.5)
                    {
                        float3 s = i.v3.xyz;
                        // gaze: the ball turns in eye space (yaw about +Y, pitch about −X); the iris is the ball's +Z cap
                        float yaw = -0.06 + side * clamp(0.6 * (_Look.x * 1.25 + (side > 0 ? _Gaze.x : _Gaze.z)), -0.36, 0.36);
                        float pitch = clamp(0.6 * (_Look.y * 1.25 + (side > 0 ? _Gaze.y : _Gaze.w)), -0.3, 0.3);
                        float cy = cos(yaw), sy = sin(yaw), cp = cos(pitch), sp = sin(pitch);
                        // inverse rotation (Ry·Rx)ᵀ applied to the surface point
                        float3 a = float3(cy * s.x - sy * s.z, s.y, sy * s.x + cy * s.z);
                        float3 b = float3(a.x, cp * a.y - sp * a.z, sp * a.y + cp * a.z);
                        float3 d = normalize(b);
                        float th = acos(clamp(d.z, -1, 1));
                        const float IRIS = 0.37;
                        float r = th / IRIS;
                        float2 iq = d.xy / max(length(d.xy), 1e-4) * r;
                        float wI = max(fwidth(r), 1e-3);
                        float irisM = 1.0 - smoothstep(1.0 - wI, 1.0 + wI, r);
                        float3 ic = lerp(_Iris2.rgb, _Iris.rgb, saturate(0.5 + 0.5 * iq.y));
                        ic *= 0.85 + 0.15 * sin(atan2(iq.y, iq.x) * 18.0) * smoothstep(0.3, 0.9, r);   // radial fibres
                        ic = lerp(ic * 0.45, ic, smoothstep(1.0, 0.82, r));                          // limbal ring
                        float pr = lerp(0.36, 0.58, _Pupil);
                        float pupil = (1.0 - smoothstep(pr - wI, pr + wI, r)) * irisM;
                        albedo = lerp(sclera, ic, irisM);
                        albedo = lerp(albedo, float3(0.01, 0.009, 0.022), pupil);
                        emit += ic * irisM * (1.0 - pupil) * 0.07;
                        // lids: the upper lid comes down with blinks / squints, the lower one rises with squints / smiles
                        float closeU = side > 0 ? _Lid.x : _Lid.y, closeL = side > 0 ? _Lid.z : _Lid.w;
                        float meet = -0.12;
                        float up = lerp(0.62, meet, saturate(closeU)), lo = lerp(-0.6, meet, saturate(closeL) * 0.6);
                        float wl = max(fwidth(s.y), 1e-3);
                        float lidM = max(smoothstep(up - wl, up + wl, s.y), smoothstep(lo + wl, lo - wl, s.y));
                        float lash = (1.0 - smoothstep(0.0, 0.07, abs(s.y - up))) * step(0.02, closeU);
                        albedo = lerp(albedo, float3(0.03, 0.02, 0.03), lash * (1.0 - lidM));
                        albedo = lerp(albedo, skin * 0.92, lidM);
                        rough = lerp(rough, 0.55, lidM); coat *= 1.0 - lidM;
                        // contact shadow under the upper lid
                        ao = 1.0 - 0.4 * smoothstep(up - 0.3, up, s.y);
                    }
                    else
                    {
                        // painted patch (polar uv): iris disc + pupil, looking with the squid's gaze
                        float2 q = uv - float2(_Look.x * 0.3 * side, _Look.y * 0.3);
                        float r = length(q) / 0.66;
                        float wI = max(fwidth(r), 1e-3);
                        float iris = 1.0 - smoothstep(1.0 - wI, 1.0 + wI, r);
                        float3 ic = lerp(_Iris2.rgb, _Iris.rgb, saturate(0.5 + 0.5 * q.y / 0.66));
                        float pupil = 1.0 - smoothstep(0.45 - wI, 0.45 + wI, r);
                        albedo = lerp(sclera, ic, iris);
                        albedo = lerp(albedo, float3(0.012, 0.01, 0.028), pupil);
                        emit += albedo * 0.07;
                    }
#endif
                }
                else if (kind == 4)
                {
#if defined(KID_SQUID)
                    // ---- SQUID (character-mats.js makeSquidMaterial): glossy, translucent team-ink jelly. colour = (tint, wiggle, phase),
                    // uv = (t along the arm, cos(angle)), aEx = part (0 mantle · 1/3 arm · 2 modelled sucker), aSq = (thickness, ring, AO)
                    float part = round(ex);
                    float3 tc = team;
                    float lum = dot(tc, float3(0.299, 0.587, 0.114));
                    float3 light = lerp(tc, 1.0, 0.6);
                    float3 dark = tc * lerp(1.0, 0.5, saturate(lum * 1.4));
                    float3 core = pow(max(tc, 1e-4), 1.45) * lerp(0.82, 0.92, saturate(lum * 1.2));
                    float tint = i.col.r;
                    float3 base = tint >= 0.0 ? lerp(tc, light, saturate(tint)) : lerp(tc, dark, saturate(-tint));
                    float nv = saturate(dot(n, V));
                    float thick = i.v3.x;
                    float deep = smoothstep(0.003, 0.03, thick * (0.25 + 0.75 * nv));
                    albedo = lerp(base, lerp(base, core, 0.7), deep);
                    float aoQ = i.v3.z > 0.001 ? saturate(i.v3.z) : 1.0;
                    float cupQ = 0.0, tipK = 0.0;
                    gumOn = 1.0;
                    gumThin = 1.0 - smoothstep(0.0015, 0.016, thick);
                    gumTrans = iwSat(tc, 1.4);
                    bumpH += 0.00008 * (iwNoise(i.bind * 60.0) - 0.5);
                    if (part > 0.5 && part < 3.5 && part != 2)
                    {
                        // arm
                        float t = uv.x, cs = uv.y;
                        tipK = smoothstep(0.55, 1.0, t);
                        albedo *= lerp(0.86, 1.04, t);
                        albedo = lerp(albedo, lerp(base, light, 0.22), 0.25 * smoothstep(-0.3, -0.85, cs));   // paler sucker side
                        if (part < 1.5 && cs < -0.2 && t > 0.2 && t < 0.95)
                        {
                            // printed suckers (tiers without modelled ones)
                            float fa = frac(t * 14.0) - 0.5;
                            float d = length(float2(fa, (cs + 0.78) * 2.2));
                            float size = lerp(0.3, 0.2, t);
                            float w = max(fwidth(d), 1e-3);
                            float sk = 1.0 - smoothstep(size - w, size + w, d);
                            albedo = lerp(albedo, light, sk * 0.75);
                            bumpH += 0.0006 * smoothstep(size * 0.4, size * 0.85, d) * sk - 0.0004 * (1.0 - smoothstep(0.0, size * 0.5, d)) * sk;
                        }
                    }
                    else if (part > 1.5 && part < 2.5)
                    {
                        // modelled sucker: ring 0 = dish centre, 1 = rim top, → 1.4 = foot
                        float ring = i.v3.y - 1.0; cupQ = 1.0;
                        float3 rimC = lerp(tc, 1.0, 0.42);
                        float3 dish = lerp(core * 0.38, core * 0.8, smoothstep(0.15, 0.6, ring));
                        float cupLod = 1.0 - smoothstep(0.3, 0.7, fwidth(ring));
                        float3 cupC = ring < 1.0 ? lerp(dish, rimC, smoothstep(0.55, 0.9, ring)) : lerp(rimC, albedo, smoothstep(1.02, 1.3, ring));
                        albedo = lerp(lerp(albedo, rimC, 0.35), cupC, cupLod);
                        aoQ *= lerp(1.0, ring < 1.0 ? lerp(0.6, 1.0, smoothstep(0.1, 0.8, ring)) : lerp(1.0, 0.55, smoothstep(1.12, 1.4, ring)), cupLod);
                        gumThin = ring < 1.0 ? 0.35 + 0.5 * smoothstep(0.4, 1.0, ring) : 0.6;
                    }
                    albedo *= lerp(0.7, 1.0, aoQ);
                    gumTrans = lerp(gumTrans, lerp(gumTrans, 1.0, 0.15), tipK);
                    ao = aoQ;
                    rough = lerp(0.3, 0.4, cupQ); coat = lerp(0.35, 1.0, aoQ); coatRough = cupQ > 0.5 ? 0.09 : 0.06;
                    sheenC = lerp(0.08, lerp(tc, 1.0, 0.6) * 0.2, tipK) * aoQ;
                    emit += _Glow.rgb * 0.5 * (0.7 + 0.6 * gumThin);
#else
                    // ---- SQUID: colour = (tint, wiggle weight, phase) · aEx = part (0 mantle · 1/3 arm · 2 sucker) · aSq.z = AO
                    float part = round(ex);
                    float tint = i.col.r;
                    float3 light = lerp(team, 1.0, 0.45);
                    albedo = tint >= 0 ? lerp(team, light, saturate(tint) * 0.6) : team * (1.0 + max(tint, -0.8));
                    if (part == 2) albedo = lerp(albedo, light, 0.45);
                    ao = i.v3.z > 0.001 ? saturate(i.v3.z) : 1.0;
                    rough = 0.28; coat = 1; coatRough = 0.05;
                    emit += team * 0.05;
#endif
                }
                else if (kind == 5)
                {
                    // ---- dark lacquer (squid visor band)
                    albedo = i.col.rgb; rough = 0.25; coat = 1; coatRough = 0.03;
                }
                else if (kind == 6)
                {
                    // ---- weapon plastic: vertex colour, aMat = 0 satin · 1 gloss · 2 rubber · 3 metal · 4 lens · 5 LED · 6 print
                    float m = round(ex);
                    albedo = i.col.rgb;
                    rough = m == 1 ? 0.18 : m == 2 ? 0.85 : m == 3 ? 0.28 : m == 4 ? 0.05 : m == 5 ? 0.3 : m == 6 ? 0.55 : 0.48;
                    if (m == 3) metal = 0.9;
                    if (m == 1 || m == 4) { coat = 1; coatRough = 0.05; }
                    if (m == 5) emit += albedo * 1.5;
                }
                else if (kind == 7)
                {
                    // ---- team ink gloss (weapon tanks, bomb bulbs)
                    albedo = _BaseColor.rgb; rough = 0.12; coat = 1; coatRough = 0.04;
                    emit += albedo * 0.06;
                }
                else if (kind == 8)
                {
                    // ---- lamp (LEDs, scope lenses, hot ports)
                    albedo = _BaseColor.rgb; rough = _Rough;
                    emit += _Emissive.rgb * _EmissiveI;
                }
                else if (kind == 9)
                {
                    // ---- charge coil: the rings light one after another as the charge passes their aSeg threshold
                    float seg = i.v3.x, ch = _Coil.x, full = _Coil.y, flash = _Coil.z, tm = _Coil.w;
                    float lit = smoothstep(seg - 0.1, seg + 0.01, ch);
                    float edge = exp(-pow((ch - seg + 0.05) * 11.0, 2.0)) * (1.0 - full);
                    float I = 0.05 + lit * (0.9 + 1.7 * ch) + edge * (1.3 + 0.9 * sin(tm * 57.0)) + full * (1.1 + 1.0 * (0.5 + 0.5 * sin(tm * 34.0 - seg * 14.0))) + flash * 6.0;
                    albedo = float3(0.106, 0.11, 0.133); rough = 0.3; metal = 0.25;
                    emit += _Emissive.rgb * I + flash * 2.0;
                }
                else if (kind == 10)
                {
                    // ---- tank ink fill
                    albedo = team; rough = 0.1; coat = 1; coatRough = 0.03;
                    emit += _Emissive.rgb * _EmissiveI;
                }
                else if (kind == 12)
                {
                    // ---- matte prop (bomb caps, storm clouds): plain lit colour + emissive
                    albedo = _BaseColor.rgb; rough = _Rough; metal = _Metal;
                    emit += _Emissive.rgb * _EmissiveI;
                }
                else if (kind == 15)
                {
                    // ---- Sponge Mitts pad (kits/mitts-model.js makeSpongeMaterial): team-ink sponge — Worley pores (two octaves, object
                    // space so they ride the squash) darken + roughen it, faded out once smaller than a pixel; a wet coat on top.
                    // _Coil = glow (the leap charge soaks it up), soak. (The pores' screen-space bump is not ported.)
                    float3 q = i.bind * 92.0;
                    float fd = 1.0 - smoothstep(0.35, 0.9, length(fwidth(q)));
                    float h = saturate((spPore(q) + 0.55 * spPore(q * 2.1 + 3.7)) * fd);
                    albedo = _BaseColor.rgb * (1.0 - 0.42 * h * _Coil.y); rough = min(1.0, 0.34 + 0.45 * h); coat = 0.7; coatRough = 0.18;
                    emit += _BaseColor.rgb * _Coil.x * (0.55 + 0.45 * (1.0 - h));
                }
                else if (kind == 16)
                {
                    // ---- Mitts ink fist (mitts.js fist material): glossy team ink with a rim glow so it reads fast
                    float fr = 1.0 - abs(dot(n, V));
                    albedo = _BaseColor.rgb; rough = 0.12; coat = 1; coatRough = 0.05;
                    emit += albedo * (0.18 + 0.9 * fr * fr * fr);
                }
                else if (kind == 14)
                {
                    // ---- Cutlass ink edge (kits/blade-model.js makeEdgeMaterial): team ink at rest (a faint glow), the charge (_Coil =
                    // charge, full, flash, time) fills it with light from the hilt (aSeg 0) to the tip (1) with a hot front at the fill
                    // line; full charge ripples toward the tip; the release flashes white-hot
                    float seg = i.v3.x, ch = _Coil.x, full = _Coil.y, flash = _Coil.z, tm = _Coil.w;
                    float lit = smoothstep(seg - 0.06, seg + 0.01, ch);
                    float front = exp(-pow((ch - seg) * 16.0, 2.0)) * (1.0 - full) * step(0.02, ch);
                    float rip = full * (1.2 + 1.3 * pow(0.5 + 0.5 * sin(tm * 26.0 - seg * 22.0), 3.0));
                    float I = 0.22 + lit * (0.9 + 2.2 * ch) + front * (2.5 + 1.0 * sin(tm * 61.0)) + rip + flash * 6.0;
                    albedo = _BaseColor.rgb; rough = 0.16; metal = 0.05;
                    emit += _Emissive.rgb * I + (flash * 2.5 + front * 0.6 + full * 0.25);
                }
                else if (kind == 13)
                {
                    // ---- canopy fabric (Canopy Brolly gores): vertex colour × _BaseColor (team ink / white), clearcoat = _Metal,
                    // emissive = hit flash + low-hp flicker; see-through via the _LodFade dither (the owner's open canopy, fades)
                    albedo = i.col.rgb * _BaseColor.rgb; rough = _Rough; coat = _Metal; coatRough = 0.12;
                    emit += _Emissive.rgb * _EmissiveI;
                }
                else
                {
                    // ---- glow (charger lamp / special-ready glow)
                    albedo = _BaseColor.rgb; rough = 0.4;
                    emit += _Emissive.rgb * _EmissiveI;
                }

                if (hurt) albedo = iwHurt(albedo, i.bind);
            #if defined(KID_SKIN) || defined(KID_CLOTH) || defined(KID_HAIR) || defined(KID_SQUID)
                n = iwBumpN(n, bumpH, i.positionWS);   // (character-mats.js iwBumpN: seams, stitching, weave, grooves)
            #endif

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = V;
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.uvEx.w;
                inputData.bakedGI = SampleSH(n) * ao;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);
                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = metal;
                surf.smoothness = 1.0 - rough;
                surf.normalTS = float3(0, 0, 1);
                surf.occlusion = ao;
                surf.alpha = 1;
                surf.emission = emit;
                surf.clearCoatMask = coat;
                surf.clearCoatSmoothness = 1.0 - coatRough;
                half4 col = UniversalFragmentPBR(inputData, surf);
            #if defined(KID_SKIN) || defined(KID_CLOTH) || defined(KID_HAIR) || defined(KID_SQUID)
                {
                    Light ml = GetMainLight(inputData.shadowCoord);
                    float3 Lc = ml.color * (ml.shadowAttenuation * ml.distanceAttenuation);
                    float ndl = dot(n, ml.direction), ndv = saturate(dot(n, V));
                #if defined(KID_SKIN)
                    // stylised subsurface: the key's Lambert lobe becomes a per-channel wrapped profile (red scatters past the
                    // terminator, blue stays tight) with the scatter tint in the band; thin parts (ears) glow against back light
                    if (sssK > 0.001)
                    {
                        float3 w = _SSSW.rgb * sssK;
                        float3 lam = saturate(ndl).xxx;
                        float3 wrapD = saturate((ndl.xxx + w) / (1.0 + w));
                        wrapD = lam + max(wrapD - lam, 0.0) * (1.0 - smoothstep(0.05, 0.55, ndl));
                        float band = saturate(1.0 - abs(ndl) * 3.2) * sssK;
                        float3 sss = wrapD * lerp(float3(1, 1, 1), _SSSTint.rgb * 1.6, band * 0.4);
                        col.rgb += albedo * 0.96 * Lc * (lerp(lam, sss, 0.85) - lam);
                    }
                    float backS = pow(saturate(dot(V, -ml.direction)), 2.5);
                    col.rgb += ml.color * ml.distanceAttenuation * albedo * _SSSTint.rgb * (thinK * backS * 0.55 + thinK * 0.12 * saturate(-ndl + 0.3));
                #endif
                #if defined(KID_HAIR) || defined(KID_SQUID)
                    // gummy ink: light bleeds through thin parts when back-lit and soaks round the terminator (Beer–Lambert tint),
                    // sky light glows through the thin parts
                    if (gumOn > 0.001)
                    {
                        float wrap = saturate((ndl + 0.6) / 1.6);
                        float soak = max(wrap * wrap - max(ndl, 0.0), 0.0);
                        float3 Lb = normalize(ml.direction + n * 0.45);
                        float back = pow(saturate(dot(V, -Lb)), 3.0);
                        float3 tr = pow(max(gumTrans, 1e-4), lerp(2.1, 0.85, gumThin));
                        float3 bleed = tr * back * (0.12 + 2.6 * gumThin * gumThin + 0.35 * gumThin) + pow(max(gumTrans, 1e-4), 1.8) * soak * 0.4;
                        col.rgb += gumOn * ml.color * ml.distanceAttenuation * bleed;
                        col.rgb += gumOn * gumTrans * SampleSH(n) * (0.015 + 0.14 * gumThin * gumThin) * ao;
                    }
                #endif
                    // sheen (three's Charlie lobe, approximated): a soft velvet rim lit by the key and the sky
                    col.rgb += sheenC * pow(1.0 - ndv, 3.0) * (Lc * saturate(ndl * 0.6 + 0.4) + SampleSH(n)) * 0.35;
                }
            #endif
                if (kind <= 4) col.rgb += iwRimFill(n, V, albedo);
                // invuln flash + special-ready glow (the detail variants: flash only — the hair adds the glow itself, as the JS)
            #if defined(KID_SKIN) || defined(KID_CLOTH) || defined(KID_HAIR) || defined(KID_EYE) || defined(KID_SQUID)
                col.rgb += _Flash.rgb * (kind == 3 ? 0.5 : 1.0);
            #else
                col.rgb += _Flash.rgb + (kind <= 2 ? _Glow.rgb * 0.5 : 0);
            #endif
                col.rgb = min(col.rgb, 8.0);
                col.rgb = MixFog(col.rgb, i.uvEx.w);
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
            #include "KidCommon.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Vy { float4 positionCS : SV_POSITION; };
            Vy vert(A i)
            {
                Vy o;
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                float3 nws = TransformObjectToWorldNormal(i.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 dir = normalize(_LightPosition - ws);
            #else
                float3 dir = _LightDirection;
            #endif
                float4 cs = TransformWorldToHClip(ApplyShadowBias(ws, nws, dir));
            #if UNITY_REVERSED_Z
                cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
            #else
                cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = cs;
                return o;
            }
            half4 frag(Vy i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "KidCommon.hlsl"
            struct A { float4 positionOS : POSITION; };
            struct Vy { float4 positionCS : SV_POSITION; };
            Vy vert(A i) { Vy o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }
            half4 frag(Vy i) : SV_Target { iwLodDither(i.positionCS); return 0; }
            ENDHLSL
        }
    }
}
