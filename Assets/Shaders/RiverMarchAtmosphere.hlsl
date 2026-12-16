#ifndef RIVERMARCH_ATMOSPHERE_INCLUDED
#define RIVERMARCH_ATMOSPHERE_INCLUDED

// Global atmospheric uniforms driven by [ExecuteAlways] BattlefieldAtmosphere (never inside UnityPerMaterial!)
half4 _AtmoFogCool;
half4 _AtmoFogWarm;
float4 _AtmoFogParams;   // x=density, y=heightBase, z=heightFalloff, w=maxOpacity
float4 _AtmoSunDir;      // xyz=direction toward sun
float4 _AtmoCloudParams; // x=scale, y=speed, z=strength, w=unused

/// <summary>Soft drifting cloud shadow attenuation in [1 - strength, 1.0].</summary>
half SampleRiverMarchCloudShadow(float3 posWS)
{
    float str = _AtmoCloudParams.z;
    if (str <= 0.001) return 1.0h;
    float sc = max(_AtmoCloudParams.x, 0.002);
    float2 drift = float2(_Time.y * _AtmoCloudParams.y, _Time.y * _AtmoCloudParams.y * 0.42);
    float2 p = posWS.xz * sc + drift;
    float c1 = sin(p.x * 1.13 + sin(p.y * 0.87 + 1.4));
    float c2 = cos(p.y * 1.71 - cos(p.x * 1.29 + 0.6));
    float cloud = saturate((c1 * 0.58 + c2 * 0.42) * 0.5 + 0.5);
    float mask = smoothstep(0.46, 0.82, cloud);
    return (half)(1.0 - mask * saturate(str));
}

/// <summary>
/// Dual-tone directional height fog:
/// - Thicker misty haze in the low river valley, clearer up on high ridges
/// - Cool slate-blue haze in shadow / away from sun
/// - Warm amber-gold Mie forward scattering glow looking toward the low golden-hour sun
/// </summary>
half3 ApplyRiverMarchFog(half3 col, float3 posWS)
{
    float3 toFrag = posWS - _WorldSpaceCameraPos;
    float dist = length(toFrag);
    float3 viewRay = toFrag / max(dist, 0.0001);

    float dens = _AtmoFogParams.x > 0.00001 ? _AtmoFogParams.x : 0.0068;
    float hBase = _AtmoFogParams.x > 0.00001 ? _AtmoFogParams.y : 2.0;
    float hFall = _AtmoFogParams.x > 0.00001 ? _AtmoFogParams.z : 0.065;
    float maxOp = _AtmoFogParams.x > 0.00001 ? _AtmoFogParams.w : 0.88;

    float heightFactor = exp(-max(posWS.y - hBase, 0.0) * hFall);
    float effDist = max(0.0, dist - 8.0);
    float fog = 1.0 - exp(-effDist * dens * lerp(0.42, 1.35, heightFactor));
    fog = saturate(min(fog, maxOp));

    half3 coolCol = _AtmoFogCool.a > 0.01h ? _AtmoFogCool.rgb : half3(0.44h, 0.52h, 0.64h);
    half3 warmCol = _AtmoFogWarm.a > 0.01h ? _AtmoFogWarm.rgb : half3(0.96h, 0.72h, 0.42h);
    float3 sunDir = dot(_AtmoSunDir.xyz, _AtmoSunDir.xyz) > 0.01 ? normalize(_AtmoSunDir.xyz) : normalize(float3(0.62, 0.44, -0.64));
    half sunAmt = pow(max((half)saturate(dot(viewRay, sunDir)), 0.0001h), 3.6h);

    // Subtle cool-to-warm elevation & golden-autumn tint so distant layered ridges separate without turning twilight-blue
    half3 fogCol = lerp(coolCol, warmCol, saturate(sunAmt * 0.72h + (half)(1.0 - heightFactor) * 0.28h + 0.18h));
    return lerp(col, min(fogCol, half3(4.0h, 4.0h, 4.0h)), (half)fog);
}

#endif
