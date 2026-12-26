// fx.js SPRITE_VERT: camera-facing billboards shared by the puff (alpha) and glow (additive) pools.
// POSITION = quad corner (−0.5..0.5), TEXCOORD0 aPosSize (three-space xyz, size), TEXCOORD1 aColA, TEXCOORD2 aMisc
// (x rotation, y seed, z t 0..1, w kind).
#ifndef IW_FX_SPRITE
#define IW_FX_SPRITE
#include "FxCommon.hlsl"

struct SpriteA { float3 corner : POSITION; float4 posSize : TEXCOORD0; float4 colA : TEXCOORD1; float4 misc : TEXCOORD2; };
struct SpriteV { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 col : TEXCOORD1; float4 misc : TEXCOORD2; };

SpriteV spriteVert(SpriteA i)
{
    SpriteV o;
    float3 camR = iwCamRight3(), camU = iwCamUp3();
    float c = cos(i.misc.x), s = sin(i.misc.x);
    float2 q = float2(c * i.corner.x - s * i.corner.y, s * i.corner.x + c * i.corner.y);   // GLSL mat2(c, s, -s, c) * p
    float3 wp = i.posSize.xyz + (camR * q.x + camU * q.y) * i.posSize.w;
    o.uv = i.corner.xy * 2.0;
    o.col = i.colA;
    o.misc = i.misc;
    o.pos = iwClip3(wp);
    return o;
}
#endif
