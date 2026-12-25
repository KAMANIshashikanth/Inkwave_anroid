// Port of three's UnrealBloomPass (vendor/three/jsm/postprocessing/UnrealBloomPass.js) as used by
// src/core/renderer.js: luminance high pass at half resolution, five progressively halved mip levels blurred H then V
// with a gaussian (kernel sizes 6,10,14,18,22, adjacent taps merged into bilinear fetches), then the mips summed with
// per-mip weights (1.0, 0.8, 0.6, 0.4, 0.2, radius-warped by lerpBloomFactor) × 3 × strength and added to the source.
// The grade pass (Grade.shader) runs after this one, exactly as the web stack orders bloom → grade → output.
Shader "Hidden/Inkwave/Bloom"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        // 0: LuminosityHighPassShader — HDR in, only the part above the theme's threshold survives
        Pass
        {
            Name "HighPass"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Threshold, _SmoothWidth;

            half4 frag(Varyings input) : SV_Target
            {
                float4 texel = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
                // three's luminance()
                float v = dot(texel.rgb, float3(0.2126729, 0.7151522, 0.0721750));
                float alpha = smoothstep(_Threshold, _Threshold + _SmoothWidth, v);
                return half4(texel.rgb * alpha, texel.a * alpha);
            }
            ENDHLSL
        }

        // 1/2: separable gaussian, horizontal / vertical. _Offsets/_Weights are the merged bilinear taps
        // (UnrealBloomPass._getSeparableBlurMaterial); _InvSize is 1/size of the mip being written.
        Pass
        {
            Name "BlurH"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment fragH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #define BLUR_DIR float2(1.0, 0.0)
            #define BLUR_FN fragH
            #include "BloomBlur.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "BlurV"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment fragV
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #define BLUR_DIR float2(0.0, 1.0)
            #define BLUR_FN fragV
            #include "BloomBlur.hlsl"
            ENDHLSL
        }

        // 3: composite — the five mips summed with their weights, added onto the camera colour (UnrealBloomPass renders
        //    its composite with AdditiveBlending straight onto the read buffer). World/StageGrade.cs binds _Bloom0..4.
        Pass
        {
            Name "Composite"
            Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // sampler_LinearClamp comes from URP's Core.hlsl (GlobalSamplers.hlsl)
            TEXTURE2D(_Bloom0);
            TEXTURE2D(_Bloom1);
            TEXTURE2D(_Bloom2);
            TEXTURE2D(_Bloom3);
            TEXTURE2D(_Bloom4);
            float _W0, _W1, _W2, _W3, _W4;

            struct Attributes { uint vertexID : SV_VertexID; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 texcoord : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(i.vertexID);
                o.texcoord = GetFullScreenTriangleTexCoord(i.vertexID);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float3 bloom = _W0 * SAMPLE_TEXTURE2D(_Bloom0, sampler_LinearClamp, uv).rgb
                             + _W1 * SAMPLE_TEXTURE2D(_Bloom1, sampler_LinearClamp, uv).rgb
                             + _W2 * SAMPLE_TEXTURE2D(_Bloom2, sampler_LinearClamp, uv).rgb
                             + _W3 * SAMPLE_TEXTURE2D(_Bloom3, sampler_LinearClamp, uv).rgb
                             + _W4 * SAMPLE_TEXTURE2D(_Bloom4, sampler_LinearClamp, uv).rgb;
                return half4(bloom, 0.0);
            }
            ENDHLSL
        }
    }
}
