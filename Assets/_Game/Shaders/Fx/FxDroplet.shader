// fx.js droplets (DROP_VERT / DROP_FRAG): velocity-stretched liquid impostors, 2 triangles each. Slow drops are spheres,
// fast ones teardrops (round head leading, tapered tail), shaded as glossy translucent ink: dark lens rim, light
// transmitted through the body on the side away from the sun, sky reflection at grazing angles and a crisp sun glint.
// Matte mode (gloss 0) = dust grains. One dynamic quad mesh (FxSystem.QuadPool): POSITION = quad corner (−1..1),
// TEXCOORD0 aPosR (three-space xyz, radius), TEXCOORD1 aVelS (velocity, stretch), TEXCOORD2 aColA (linear rgb, gloss).
Shader "Inkwave/Fx/Droplet"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest+4" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite On AlphaToMask On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "FxCommon.hlsl"

            struct A { float3 corner : POSITION; float4 posR : TEXCOORD0; float4 velS : TEXCOORD1; float4 colA : TEXCOORD2; };
            struct V
            {
                float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 col : TEXCOORD1; float2 ax : TEXCOORD2;
                float gloss : TEXCOORD3; float tail : TEXCOORD4; float3 sunV : TEXCOORD5; float3 upV : TEXCOORD6;
            };

            V vert(A i)
            {
                V o;
                float3 c = iwView3(i.posR.xyz);
                float3 vv = iwViewDir3(i.velS.xyz);
                float s3 = length(vv), s2 = length(vv.xy);
                float2 ax = s2 > 1e-4 ? vv.xy / max(s2, 1e-4) : float2(0.0, 1.0);
                float st = 1.0 + (i.velS.w - 1.0) * (s3 > 1e-4 ? s2 / max(s3, 1e-4) : 0.0);
                float2 bx = float2(ax.y, -ax.x);   // right-handed with ax so the quad stays front-facing
                float r = i.posR.w;
                c.xy += ax * i.corner.y * r * st + bx * i.corner.x * r / sqrt(st);
                c += normalize(-c) * r * 0.6;
                o.uv = i.corner.xy;
                o.col = i.colA.rgb;
                o.gloss = i.colA.a;
                o.ax = ax;
                o.tail = saturate((st - 1.15) / 1.1);
                o.sunV = iwViewDir3(_FxSunDir.xyz);
                o.upV = iwViewDir3(float3(0.0, 1.0, 0.0));
                o.pos = TransformWViewToHClip(c);
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                // silhouette: a sphere, pulled into a teardrop as the drop speeds up (head at +y = the direction of travel)
                float yc = 0.42 * i.tail, rh = 1.0 - yc, rt = lerp(rh, 0.1, i.tail);
                float2 A0 = float2(0.0, yc), Bp = float2(0.0, -1.0 + rt);   // the tail's end cap stays inside the quad
                float2 pa = i.uv - A0, ba = Bp - A0;
                float h = i.tail > 0.0 ? saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6)) : 0.0;
                float2 o = pa - ba * h;
                float rad = lerp(rh, rt, h);
                float sd = length(o) - rad;
                float fw = max(fwidth(sd), 1e-4);
                float cov = 1.0 - smoothstep(-fw, fw, sd);
                if (cov <= 0.0) discard;
                if (_FxA2C < 0.5) clip(cov - 0.5);
                float2 q = o / max(rad, 1e-3);
                float z = sqrt(max(1.0 - dot(q, q), 0.0));
                float2 bx = float2(i.ax.y, -i.ax.x);
                float3 n = normalize(float3(bx * q.x + i.ax * q.y, z + 0.05));
                float g = i.gloss;
                float3 sunV = normalize(i.sunV), upV = normalize(i.upV);
                float ndl = dot(n, sunV);
                float up = dot(n, upV) * 0.5 + 0.5;
                float3 amb = lerp(_FxGround.rgb, _FxSky.rgb, up);
                float3 base = i.col * (amb * 0.55 + _FxSunCol.rgb * saturate(ndl * 0.6 + 0.4) * 0.8 + 0.14);
                float edge = 1.0 - z;
                // light passes through the ink and exits on the far side: a saturated glow opposite the sun, strongest near the rim
                float2 sxy = normalize(float2(dot(sunV.xy, bx), dot(sunV.xy, i.ax)) + 1e-4);
                float trans = pow(saturate(-dot(q, sxy)), 1.5) * (0.35 + 0.65 * edge);
                base += i.col * (i.col + 0.25) * trans * 0.7 * g;
                // lens rim: the curved edge of the liquid reads darker and richer
                base *= lerp(1.0, 0.6, pow(edge, 2.2) * g);
                float3 R = reflect(float3(0.0, 0.0, -1.0), n);
                float rup = dot(R, upV);
                float3 env = lerp(_FxGround.rgb * 0.7, _FxSky.rgb * 1.4, smoothstep(-0.15, 0.35, rup));
                float fres = (0.04 + 0.96 * pow(edge, 4.0)) * g;
                float3 col = lerp(base, env, fres * 0.42);
                float rl = saturate(dot(R, sunV));
                col += _FxSunCol.rgb * (pow(rl, 150.0) * 7.0 + pow(rl, 16.0) * 0.28) * g;
                col *= lerp(0.85, 1.0, g);
                return float4(col, cov);
            }
            ENDHLSL
        }
    }
}
