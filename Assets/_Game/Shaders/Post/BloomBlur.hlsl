// Shared body of Bloom.shader's two separable gaussian passes (BLUR_DIR / BLUR_FN defined per pass).
// Mirrors UnrealBloomPass._getSeparableBlurMaterial: coefficient[i] = 0.39894 * exp(-0.5 i² / sigma²) / sigma with
// sigma = kernelRadius / 3, centre tap = coefficient[0], and pairs (1,2), (3,4), … merged into one bilinear fetch at
// the weighted offset. World/StageGrade.cs fills _Offsets / _Weights / _Center once per kernel.
float4 _InvSize;
float _Center;
float _Pairs;   // KERNEL_PAIRS (float: Material.SetFloat)
float _Offsets[11];
float _Weights[11];

half4 BLUR_FN(Varyings input) : SV_Target
{
    float2 uv = input.texcoord;
    float3 sum = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb * _Center;
    [loop]
    for (int i = 0; i < (int)_Pairs; i++)
    {
        float2 o = BLUR_DIR * _InvSize.xy * _Offsets[i];
        sum += (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + o).rgb
              + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - o).rgb) * _Weights[i];
    }
    return half4(sum, 1.0);
}
