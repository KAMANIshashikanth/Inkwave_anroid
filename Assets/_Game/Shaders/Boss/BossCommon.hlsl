// Shared uniform block of the boss materials (Boss/BossModel.cs sets it through one property block on every renderer).
#ifndef INKWAVE_BOSS_COMMON
#define INKWAVE_BOSS_COMMON
CBUFFER_START(UnityPerMaterial)
    float _Cull; float4 _BStencil_ST;
CBUFFER_END
TEXTURE2D(_BStencil); SAMPLER(sampler_BStencil);
float _BTime, _BFlash, _BWeakFlash, _BCrack, _BOpen, _BEnrage, _BGlowL, _BCannon, _BBelly, _BEyeMode, _BEyeSpin, _BEyeGlow, _BDrip, _BLamp, _BHeat, _BAO;
float3 _BInk, _BWeak; float4x4 _BContInv;
#endif
