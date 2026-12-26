// fx.js glows (GLOW_FRAG, additive HDR so the bright ones bloom): kind × 10 + core in aMisc.w — 0 soft glow, 1 star
// glint (4-point cross flare), 2 bubble (thin rim + specular dot), 3 halo ring flash. Vertex: FxSprite.hlsl.
Shader "Inkwave/Fx/Glow"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite Off
            Blend One One
            HLSLPROGRAM
            #pragma vertex spriteVert
            #pragma fragment frag
            #include "FxSprite.hlsl"

            float4 frag(SpriteV i) : SV_Target
            {
                float2 uv = i.uv;
                float r = length(uv);
                float kind = floor(i.misc.w / 10.0 + 0.001);
                float core = i.misc.w - kind * 10.0;
                float3 col;
                if (kind < 0.5)
                {
                    float g = pow(max(1.0 - r, 0.0), 2.2);
                    float c = pow(max(1.0 - r * 1.8, 0.0), 3.0);
                    col = i.col.rgb * g + float3(1.0, 0.97, 0.92) * c * core;
                }
                else if (kind < 1.5)
                {
                    // star glint: 4-point cross flare + faint diagonals + tight hot core
                    float2 q = uv;
                    float cr = max(exp(-abs(q.x) * 22.0) * exp(-abs(q.y) * 2.6), exp(-abs(q.y) * 22.0) * exp(-abs(q.x) * 2.6));
                    float2 d = float2(q.x + q.y, q.x - q.y) * 0.7071;
                    float dg = max(exp(-abs(d.x) * 30.0) * exp(-abs(d.y) * 6.0), exp(-abs(d.y) * 30.0) * exp(-abs(d.x) * 6.0)) * 0.4;
                    float halo = pow(max(1.0 - r, 0.0), 3.0) * 0.45;
                    float hot = pow(max(1.0 - r * 3.2, 0.0), 2.0);
                    col = i.col.rgb * (cr + dg + halo) + float3(1.0, 0.98, 0.95) * hot * core;
                }
                else if (kind < 2.5)
                {
                    // bubble: thin bright rim + specular dot
                    float rim = smoothstep(0.16, 0.0, abs(r - 0.8)) * 0.8 + smoothstep(0.5, 0.95, r) * step(r, 0.9) * 0.25;
                    float hl = smoothstep(0.24, 0.0, length(uv - float2(-0.3, 0.34)));
                    col = i.col.rgb * rim + hl * (0.6 + core * 0.2);
                }
                else
                {
                    // halo ring flash
                    float ring = exp(-pow((r - 0.78) * 7.0, 2.0));
                    col = i.col.rgb * ring + ring * ring * core * 0.3;
                }
                return float4(col * i.col.a, 1.0);
            }
            ENDHLSL
        }
    }
}
