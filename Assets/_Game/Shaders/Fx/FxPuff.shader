// fx.js soft puffs (PUFF_FRAG, alpha blended): kind 0 ink mist, 1 storm cloud puff, 2 gull feather, 3 squid ghost,
// 4 dust. Vertex: FxSprite.hlsl.
Shader "Inkwave/Fx/Puff"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+12" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex spriteVert
            #pragma fragment frag
            #include "FxSprite.hlsl"

            float4 frag(SpriteV i) : SV_Target
            {
                float2 uv = i.uv;
                float r = length(uv);
                float seed = i.misc.y * 37.0;
                float ang = atan2(uv.y, uv.x);
                float n = fxNoise(float2(cos(ang), sin(ang)) * 2.2 + seed) * 0.6 + fxNoise(uv * 3.1 + seed + i.misc.z * 1.5) * 0.4;
                float a = 0.0;
                float3 col = i.col.rgb;
                float kind = i.misc.w;
                if (kind > 3.5)
                {
                    // dust: grainy, soft-edged, lit from the top
                    float n2 = fxNoise(uv * 4.0 + seed + i.misc.z * 2.0);
                    float edge = 0.55 + (n - 0.5) * 0.6;
                    a = smoothstep(1.0, edge * 0.4, r + (n2 - 0.5) * 0.35) * (0.72 + 0.28 * n2);
                    col = i.col.rgb * (0.86 + 0.24 * clamp(uv.y * 0.8 + 0.2, -1.0, 1.0)) * (0.92 + 0.12 * n2);
                }
                else if (kind > 2.5)
                {
                    // squid ghost: pointed mantle with fins, round head, two dark eyes, four wavy tentacles
                    float2 q = uv * float2(1.0, 1.05);
                    float t = saturate((q.y - 0.05) / 0.9);
                    float mw = lerp(0.46, 0.0, pow(t, 0.9));
                    float fin = 0.22 * exp(-pow((q.y - 0.3) / 0.12, 2.0));
                    float mantle = step(0.02, q.y) * step(q.y, 0.95) * smoothstep(mw + fin + 0.025, mw + fin - 0.025, abs(q.x));
                    float head = smoothstep(0.43, 0.39, length(q - float2(0.0, -0.12)));
                    float tent = 0.0;
                    [unroll] for (int k = 0; k < 4; k++)
                    {
                        float fi = (float)k;
                        float wx = -0.27 + 0.18 * fi + 0.05 * sin(q.y * 9.0 + i.misc.z * 14.0 + fi * 1.7);
                        tent = max(tent, smoothstep(0.07, 0.045, abs(q.x - wx)) * smoothstep(-0.95, -0.85, q.y) * step(q.y, -0.25));
                    }
                    float body = max(max(mantle, head), tent);
                    float eyes = max(smoothstep(0.105, 0.085, length(q - float2(-0.15, -0.1))), smoothstep(0.105, 0.085, length(q - float2(0.15, -0.1))));
                    float shine = smoothstep(0.035, 0.02, length(q - float2(-0.17, -0.07))) + smoothstep(0.035, 0.02, length(q - float2(0.13, -0.07)));
                    a = body;
                    col = lerp(i.col.rgb, float3(1.0, 1.0, 1.0), 0.3) * (0.88 + 0.22 * saturate(q.y + 0.4));
                    col = lerp(col, float3(0.06, 0.06, 0.1), eyes * 0.9);
                    col = lerp(col, float3(1.0, 1.0, 1.0), saturate(shine));
                }
                else if (kind > 1.5)
                {
                    // feather: tapered curved vane with barbs, a notch and a quill
                    float2 q = uv;
                    float y = q.y;
                    float xv = q.x - 0.07 * (1.0 - y * y);
                    float halfW = 0.3 * sqrt(max(0.0, 1.0 - y * y)) * (1.0 - 0.25 * y);
                    float vane = smoothstep(halfW, halfW - 0.07, abs(xv)) * step(-0.78, y);
                    float notch = 1.0 - smoothstep(0.03, 0.0, abs(y - 0.2 - xv * 0.7)) * step(0.0, xv) * 0.85;
                    float shaft = smoothstep(0.035, 0.0, abs(xv)) * step(y, 0.98);
                    float barbs = 0.84 + 0.16 * sin(y * 34.0 + abs(xv) * 24.0 + (xv > 0.0 ? 0.0 : 1.7));
                    a = max(vane * notch, shaft);
                    col = i.col.rgb * barbs * (0.88 + 0.14 * y);
                    col = lerp(col, i.col.rgb * 0.78, shaft);
                }
                else if (kind > 0.5)
                {
                    // storm cloud puff: crisp billowy edge, bright top, dark inky belly
                    float rr = r + (n - 0.5) * 0.16;
                    a = smoothstep(1.0, 0.84, rr);
                    float top = smoothstep(-0.85, 0.75, uv.y + (n - 0.5) * 0.2);
                    col = lerp(i.col.rgb * 0.45, lerp(i.col.rgb, float3(1.0, 1.0, 1.0), 0.32), top);
                    col += 0.18 * smoothstep(0.6, 0.95, rr) * smoothstep(0.0, 0.6, uv.y);
                }
                else
                {
                    // soft ink mist, cartoon-lit from the top
                    float edge = 0.62 + (n - 0.5) * 0.5;
                    a = smoothstep(1.0, edge * 0.55, r + (n - 0.5) * 0.25);
                    float lit = 0.78 + 0.32 * clamp(uv.y * 0.8 + 0.25, -1.0, 1.0) + (n - 0.5) * 0.18;
                    col = i.col.rgb * lit;
                }
                float4 o = float4(col, a * i.col.a);
                if (o.a < 0.004) discard;
                return o;
            }
            ENDHLSL
        }
    }
}
