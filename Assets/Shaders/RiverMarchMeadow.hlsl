// Ported from Petalwake src/shaders/common.js and src/world/water.js.
// Copyright (c) 2026 Jacob Miller, MIT. See StreamingAssets/Notices/Petalwake.txt.
#ifndef RIVERMARCH_MEADOW_INCLUDED
#define RIVERMARCH_MEADOW_INCLUDED
float RMHash(float2 p)
{
    float3 q = frac(p.xyx * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float RMNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f*f*(3-2*f);
    return lerp(lerp(RMHash(i), RMHash(i+float2(1,0)), u.x),
                lerp(RMHash(i+float2(0,1)), RMHash(i+1), u.x), u.y);
}

half3 RMMeadow(float2 xz, float wet)
{
    float a = RMNoise(xz * .0031 + 11);
    float b = RMNoise(xz * .0125 - 5);
    float c = RMNoise(xz * .047 + 2);
    half3 lush = half3(.085,.235,.050);
    half3 color = lerp(lush,half3(.190,.315,.068),smoothstep(.22,.78,a*.6+b*.4));
    color = lerp(color,half3(.390,.365,.130),smoothstep(.38,.8,(b+c)*.5)*(1-wet)*.85);
    return lerp(color,lush*.92,wet*.65);
}

float RMGust(float2 xz, float2 dir, float t)
{
    float2 a = float2(dot(xz,dir),dot(xz,float2(-dir.y,dir.x)));
    float front = RMNoise(float2(a.x-t*12,a.y*.42)*.155);
    float ripple = RMNoise(float2(a.x-t*19,a.y*.55)*.575+.31);
    return smoothstep(.28,.8,front*.72+ripple*.28);
}

half RMSurf(float depth, float t, float seed)
{
    float wave = sin(depth*8.0+t*.62+seed*5.0)*.5+.5;
    return wave*wave*wave*wave*wave*(1.0-smoothstep(.025,.22,depth));
}
#endif
