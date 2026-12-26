// Shared pieces of the fx.js particle shaders (Fx/FxSystem.cs). Every pool feeds THREE-SPACE positions / directions
// (the JS numbers); the shaders do the JS math in three space and convert only at the end. Unity's world is three's
// mirrored on Z, so the view matrix of a three-space point is UNITY_MATRIX_V · diag(1,1,-1): the view-space values,
// camera right / up and camera position below are exactly the ones three.js computes.
#ifndef IW_FX_COMMON
#define IW_FX_COMMON
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

float3 iwM3(float3 p) { return float3(p.x, p.y, -p.z); }                         // three space ⇄ Unity world
float4 iwClip3(float3 p3) { return TransformWorldToHClip(iwM3(p3)); }
float3 iwView3(float3 p3) { return TransformWorldToView(iwM3(p3)); }
float3 iwViewDir3(float3 d3) { return TransformWorldToViewDir(iwM3(d3), false); }
float3 iwCamRight3() { return iwM3(UNITY_MATRIX_V[0].xyz); }                    // three: (viewMatrix[0][0], [1][0], [2][0])
float3 iwCamUp3() { return iwM3(UNITY_MATRIX_V[1].xyz); }
float3 iwCamPos3() { return iwM3(_WorldSpaceCameraPos); }
float iwMod(float x, float y) { return x - y * floor(x / y); }                   // GLSL mod (fmod differs below 0)
float3 iwMod3(float3 x, float y) { return x - y * floor(x / y); }

// GLSL_HASH
float fxHash(float2 p) { float3 p3 = frac(p.xyx * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
float fxNoise(float2 p)
{
    float2 i = floor(p), f = frac(p); float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(fxHash(i), fxHash(i + float2(1.0, 0.0)), u.x), lerp(fxHash(i + float2(0.0, 1.0)), fxHash(i + float2(1.0, 1.0)), u.x), u.y);
}
float fxH3(float3 p) { return fxHash(p.xy + p.z * float2(37.13, 17.31)); }
float fxN3(float3 p)
{
    float3 i = floor(p), f = frac(p); float3 u = f * f * (3.0 - 2.0 * f);
    float a = lerp(fxH3(i), fxH3(i + float3(1.0, 0.0, 0.0)), u.x), b = lerp(fxH3(i + float3(0.0, 1.0, 0.0)), fxH3(i + float3(1.0, 1.0, 0.0)), u.x);
    float c = lerp(fxH3(i + float3(0.0, 0.0, 1.0)), fxH3(i + float3(1.0, 0.0, 1.0)), u.x), d = lerp(fxH3(i + float3(0.0, 1.0, 1.0)), fxH3(i + float3(1.0, 1.0, 1.0)), u.x);
    return lerp(lerp(a, b, u.y), lerp(c, d, u.y), u.z);
}

// lighting handed over by FxSystem.setLighting (three space, linear): sun direction, sun colour, sky, ground
float4 _FxSunDir, _FxSunCol, _FxSky, _FxGround;
float _FxTime;
float _FxA2C;   // 1 = the camera has MSAA (alpha-to-coverage softens the edges); 0 = cut at half coverage
#endif
