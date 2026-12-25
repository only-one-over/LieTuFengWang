Shader "RiverMarch/URP_CharacterSkin"
{
    Properties
    {
        _BaseMap ("Albedo (sRGB)", 2D) = "white" {}
        _BaseColor ("Base Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Float) = 0.85
        _MetallicGlossMap ("Metallic(R) Smoothness(A)", 2D) = "gray" {}
        _Metallic ("Metallic Multiplier", Range(0, 1)) = 1.0
        _Smoothness ("Smoothness Multiplier", Range(0, 1)) = 1.0
        _OcclusionMap ("Occlusion (G)", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 0.85
        [Normal] _DetailNormalMap ("Micro Detail Normal", 2D) = "bump" {}
        _DetailTile ("Detail Tile", Float) = 20.0
        _DetailBumpScale ("Detail Bump Scale", Range(0, 1)) = 0.24
        _SkinMaskMap ("Zone Mask (R=Skin G=Hair B=Wet)", 2D) = "red" {}
        _SubsurfaceColor ("SSS Warm Tint", Color) = (0.88, 0.28, 0.16, 1)
        _SubsurfaceWrap ("SSS Wrap", Range(0, 0.9)) = 0.46
        _SubsurfaceStrength ("SSS Strength", Range(0, 1.2)) = 0.56
        _ShadowLift ("Skin Shadow Lift", Range(0, 0.35)) = 0.16
        _RimColor ("Warm Rim Color", Color) = (1.0, 0.88, 0.70, 0.32)
        _RimPower ("Rim Power", Float) = 3.6
        _AlbedoLift ("Albedo Contrast Lift", Range(0.85, 1.35)) = 1.06
        _Saturation ("Skin Saturation", Range(0.7, 1.3)) = 1.05
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Cull Back

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_DetailNormalMap); SAMPLER(sampler_DetailNormalMap);
            TEXTURE2D(_SkinMaskMap); SAMPLER(sampler_SkinMaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _SubsurfaceColor;
                half4 _RimColor;
                float _BumpScale;
                float _Metallic;
                float _Smoothness;
                float _OcclusionStrength;
                float _DetailTile;
                float _DetailBumpScale;
                float _SubsurfaceWrap;
                float _SubsurfaceStrength;
                float _ShadowLift;
                float _RimPower;
                float _AlbedoLift;
                float _Saturation;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs vp = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs vn = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionCS = vp.positionCS;
                OUT.positionWS = vp.positionWS;
                OUT.normalWS = vn.normalWS;
                OUT.tangentWS = float4(vn.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half GGXSpec(half ndh, half ndl, half ndv, half rough)
            {
                half a = rough * rough;
                half a2 = a * a;
                half denom = ndh * ndh * (a2 - 1.0h) + 1.0h;
                half D = a2 / max(PI * denom * denom, 0.0001h);
                half k = (rough + 1.0h) * (rough + 1.0h) * 0.125h;
                half G = (ndv / (ndv * (1.0h - k) + k)) * (ndl / max(ndl * (1.0h - k) + k, 0.0001h));
                return (D * G) / max(4.0h * ndv * ndl, 0.001h);
            }

            half3 EvalSkinLight(
                half3 albedo, half metallic, half smoothness,
                half skinMask, half hairMask, half wetMask,
                half3 nWS, half3 nGeoWS, half3 vWS, Light light)
            {
                half3 lDir = normalize(light.direction);
                half3 hDir = normalize(lDir + vWS);
                half rawNdl = dot(nWS, lDir);
                half geoNdl = dot(nGeoWS, lDir);
                half ndl = saturate(rawNdl);
                half ndh = saturate(dot(nWS, hDir));
                half ndv = max(dot(nWS, vWS), 0.001h);
                half vdh = saturate(dot(hDir, vWS));

                half shadow = light.shadowAttenuation;
                // Soften harsh shadow terminators across living skin
                half softShadow = lerp(shadow, max(shadow, 0.24h), skinMask * (half)_SubsurfaceStrength);
                half3 rad = light.color * (light.distanceAttenuation * shadow);
                half3 radDiff = light.color * (light.distanceAttenuation * softShadow);

                // Standard + Pre-Integrated Wrap SSS diffuse (uses smoother geometric normal on skin for creamy falloff)
                half wrap = (half)_SubsurfaceWrap * skinMask;
                half ndlSoft = saturate((lerp(rawNdl, geoNdl, skinMask * 0.45h) + wrap) / (1.0h + wrap));
                half term = abs(geoNdl * 0.85h - 0.06h);
                half scatterBand = exp(-term * term * 8.5h) * skinMask * (half)_SubsurfaceStrength;
                half backLit = pow(max(saturate(dot(-lDir, vWS) * 0.5h + 0.5h), 0.0001h), 3.0h) * saturate(-geoNdl + 0.35h) * skinMask * (half)_SubsurfaceStrength * 0.28h;

                half3 F0 = lerp(half3(0.028h, 0.028h, 0.028h), albedo, metallic);
                F0 = lerp(F0, half3(0.045h, 0.045h, 0.045h), wetMask * (1.0h - metallic));
                half3 F = F0 + (1.0h - F0) * pow(max(1.0h - vdh, 0.0001h), 5.0h);
                half3 kd = (1.0h - F) * (1.0h - metallic);

                half3 diff = kd * (albedo / PI) * (ndlSoft + backLit);
                diff += kd * (albedo * _SubsurfaceColor.rgb / PI) * (scatterBand * 1.15h + backLit * 0.8h);

                // Dual-lobe specular on skin (broad velvety base + crisp T-zone/lip wet oil lobe)
                half roughBase = clamp(1.0h - smoothness, 0.08h, 0.96h);
                half specVal = GGXSpec(ndh, max(ndl, 0.001h), ndv, roughBase);
                if (skinMask > 0.05h)
                {
                    half roughOil = clamp(roughBase * 0.48h, 0.14h, 0.52h);
                    half oilWeight = lerp(0.18h, 0.52h, wetMask) * skinMask;
                    specVal = lerp(specVal, GGXSpec(ndh, max(ndl, 0.001h), ndv, roughOil), oilWeight);
                }
                // Subtle soft anisotropic-style shifted sheen for hair/beard strands
                if (hairMask > 0.05h)
                {
                    half3 hShift = normalize(hDir + half3(0.0h, 0.22h, 0.0h));
                    half hairSpec = GGXSpec(saturate(dot(nWS, hShift)), max(ndl, 0.001h), ndv, 0.42h);
                    specVal = lerp(specVal, hairSpec * 0.85h, hairMask * 0.65h);
                }

                half3 spec = F * specVal * ndl;
                return diff * radDiff + spec * rad;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 alb = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                half luma = dot(alb, half3(0.299h, 0.587h, 0.114h));
                alb = lerp(half3(luma, luma, luma), alb, (half)_Saturation) * (half)_AlbedoLift;
                alb = max(alb, half3(0.002h, 0.002h, 0.002h));

                half3 zone = SAMPLE_TEXTURE2D(_SkinMaskMap, sampler_SkinMaskMap, IN.uv).rgb;
                half skinMask = saturate(zone.r);
                half hairMask = saturate(zone.g);
                half wetMask = saturate(zone.b);

                half4 ms = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, IN.uv);
                half metallic = saturate(ms.r * (half)_Metallic) * (1.0h - skinMask * 0.95h);
                half smoothness = saturate(ms.a * (half)_Smoothness);
                // Keep skin velvety (not plastic!) while letting lips/eyes/nose-tip catch wet highlights
                half skinSmooth = lerp(0.32h, 0.72h, wetMask);
                smoothness = lerp(smoothness, lerp(smoothness, skinSmooth, 0.68h), skinMask);

                half aoRaw = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, IN.uv).g;
                half ao = lerp(1.0h, aoRaw, (half)_OcclusionStrength);

                // Base + micro detail normal (whiteout blend, suppressed slightly on hair)
                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), (half)_BumpScale);
                half detScale = (half)_DetailBumpScale * lerp(0.25h, 1.0h, skinMask) * (1.0h - hairMask * 0.8h);
                if (detScale > 0.01h)
                {
                    half3 dTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap, IN.uv * _DetailTile), detScale);
                    nTS = normalize(half3(nTS.xy + dTS.xy, max(nTS.z * dTS.z, 0.001h)));
                }

                float3 nW = normalize(IN.normalWS);
                float3 tRaw = IN.tangentWS.xyz;
                float tLen = dot(tRaw, tRaw);
                float3 tW = tLen > 0.0001
                    ? normalize(tRaw - nW * dot(tRaw, nW))
                    : (abs(nW.x) < 0.9 ? normalize(cross(nW, float3(1, 0, 0))) : normalize(cross(nW, float3(0, 0, 1))));
                float3 bW = cross(nW, tW) * (IN.tangentWS.w >= 0.0 ? 1.0 : -1.0);
                half3 nWS = normalize(half3(tW * nTS.x + bW * nTS.y + nW * nTS.z));
                half3 nGeoWS = half3(nW);
                half3 vWS = half3(GetWorldSpaceNormalizeViewDir(IN.positionWS));

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor aoF = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                    ao *= lerp(aoF.indirectAmbientOcclusion, 1.0h, skinMask * 0.35h);
                #endif

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                mainLight.shadowAttenuation *= SampleRiverMarchCloudShadow(IN.positionWS);
                half3 col = EvalSkinLight(alb, metallic, smoothness, skinMask, hairMask, wetMask, nWS, nGeoWS, vWS, mainLight);

                #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light al = GetAdditionalLight(lightIndex, IN.positionWS);
                    col += EvalSkinLight(alb, metallic, smoothness, skinMask, hairMask, wetMask, nWS, nGeoWS, vWS, al);
                LIGHT_LOOP_END
                #endif

                // Warm-tinted multi-bounce ambient SH on skin so shadowed faces stay alive instead of muddy grey
                half3 sh = SampleSH(lerp(nWS, nGeoWS, skinMask * 0.5h));
                half3 coloredAo = lerp(half3(ao, ao, ao), pow(max(half3(ao, ao, ao), 0.001h), half3(0.55h, 0.85h, 1.05h)), skinMask * 0.72h);
                half3 shadowBoost = lerp(half3(1.0h, 1.0h, 1.0h), half3(1.08h, 1.02h, 0.96h) + (half)_ShadowLift, skinMask);
                col += sh * alb * (1.0h - metallic * 0.55h) * coloredAo * shadowBoost;

                half3 rDir = reflect(-vWS, nWS);
                half3 env = GlossyEnvironmentReflection(rDir, 1.0h - smoothness, ao);
                half3 hemiRefl = lerp(half3(0.18h, 0.15h, 0.13h), half3(0.46h, 0.48h, 0.52h), saturate(rDir.y * 0.5h + 0.5h));
                env = max(env, hemiRefl * ao);
                half3 F0 = lerp(half3(0.03h, 0.03h, 0.03h), alb, metallic);
                half specEnvW = lerp(0.35h, 1.0h, saturate(metallic + wetMask * 0.75h));
                col += env * F0 * (0.35h + smoothness * 0.75h) * specEnvW;

                // Soft golden-hour Fresnel rim on skin/cheekbones/hair silhouette
                half fres = pow(max(1.0h - saturate(dot(nGeoWS, vWS)), 0.0001h), (half)max(_RimPower, 1.0));
                half rimUp = saturate(nGeoWS.y * 0.45h + 0.55h);
                col += _RimColor.rgb * (_RimColor.a * fres * rimUp * ao * lerp(0.55h, 1.10h, skinMask + hairMask * 0.5h));

                col = min(max(col, half3(0.0h, 0.0h, 0.0h)), half3(12.0h, 12.0h, 12.0h));
                col = ApplyRiverMarchFog(col, IN.positionWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vertShadow(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lDir = normalize(_LightPosition - posWS);
                #else
                float3 lDir = _LightDirection;
                #endif
                OUT.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, lDir));
                #if UNITY_REVERSED_Z
                OUT.positionCS.z = min(OUT.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                OUT.positionCS.z = max(OUT.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return OUT;
            }
            half4 fragShadow(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vertDepth(Attributes IN) { Varyings O; O.positionCS = TransformObjectToHClip(IN.positionOS.xyz); return O; }
            half fragDepth(Varyings IN) : SV_Target { return IN.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vertDN
            #pragma fragment fragDN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vertDN(Attributes IN) { Varyings O; O.positionCS = TransformObjectToHClip(IN.positionOS.xyz); O.normalWS = TransformObjectToWorldNormal(IN.normalOS); return O; }
            half4 fragDN(Varyings IN) : SV_Target { return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0h); }
            ENDHLSL
        }
    }
}
