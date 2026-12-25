Shader "RiverMarch/URP_SoldierLit"
{
    Properties
    {
        _BaseMap ("Atlas Albedo", 2D) = "white" {}
        [Normal] _BumpMap ("Atlas Normal", 2D) = "bump" {}
        _MSAOMap ("Atlas MSAO (R=Metal G=Smooth B=AO)", 2D) = "gray" {}
        _MaskMap ("Atlas Mask (R=Team G=Armor B=Face)", 2D) = "black" {}
        _TeamColor ("Team Cloth Color", Color) = (0.13, 0.42, 0.39, 1)
        _ArmorColor ("Armor Metal Tint", Color) = (0.80, 0.72, 0.58, 1)
        _DirtColor ("Mud / Grime Color", Color) = (0.24, 0.19, 0.13, 1)
        _RimColor ("Warm Rim Color", Color) = (0.98, 0.84, 0.58, 0.28)
        _RimPower ("Rim Power", Float) = 3.2
        _BumpScale ("Normal Strength", Float) = 1.1
        _MudHeight ("Mud Height (m)", Float) = 0.52
        _SoldierData ("Per-Soldier (x=Face y=Tint z=Flash w=Dirt)", Vector) = (0, 1, 0, 0.5)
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
            TEXTURE2D(_MSAOMap); SAMPLER(sampler_MSAOMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _TeamColor;
                half4 _ArmorColor;
                half4 _DirtColor;
                half4 _RimColor;
                float _RimPower;
                float _BumpScale;
                float _MudHeight;
                float4 _SoldierData;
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
                float  heightOS   : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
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
                OUT.heightOS = IN.positionOS.y;
                OUT.fogFactor = ComputeFogFactor(vp.positionCS.z);
                return OUT;
            }

            half3 EvalDirectPBR(half3 albedo, half metallic, half smoothness, half skinMask, half3 nWS, half3 vWS, Light light)
            {
                half3 lDir = normalize(light.direction);
                half3 hDir = normalize(lDir + vWS);
                half rawNdl = dot(nWS, lDir);
                half ndl = saturate(rawNdl);
                half wrap = 0.34h * skinMask;
                half ndlDiff = saturate((rawNdl + wrap) / (1.0h + wrap));
                half ndh = saturate(dot(nWS, hDir));
                half ndv = max(dot(nWS, vWS), 0.001h);

                half rough = max(1.0h - smoothness, 0.08h);
                half a = rough * rough;
                half a2 = a * a;
                half denom = ndh * ndh * (a2 - 1.0h) + 1.0h;
                half D = a2 / max(PI * denom * denom, 0.0001h);
                half k = (rough + 1.0h) * (rough + 1.0h) * 0.125h;
                half G = (ndv / (ndv * (1.0h - k) + k)) * (ndl / max(ndl * (1.0h - k) + k, 0.0001h));
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half3 F = F0 + (1.0h - F0) * pow(max(1.0h - saturate(dot(hDir, vWS)), 0.0001h), 5.0h);

                half3 spec = (D * G * F) / max(4.0h * ndv * ndl, 0.001h);
                half3 kd = (1.0h - F) * (1.0h - metallic);
                half shadow = light.shadowAttenuation;
                half softShadow = lerp(shadow, max(shadow, 0.22h), skinMask * 0.55h);
                half3 rad = light.color * (light.distanceAttenuation * shadow);
                half3 radDiff = light.color * (light.distanceAttenuation * softShadow);
                half term = abs(rawNdl - 0.08h);
                half3 sss = half3(0.85h, 0.28h, 0.16h) * (exp(-term * term * 7.5h) * skinMask * 0.36h);
                return kd * (albedo / PI) * (ndlDiff + sss) * radDiff + spec * rad * ndl;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 baseUV = IN.uv;
                float2 ddxUV = ddx(baseUV);
                float2 ddyUV = ddy(baseUV);

                half4 mask = SAMPLE_TEXTURE2D_GRAD(_MaskMap, sampler_MaskMap, baseUV, ddxUV, ddyUV);
                float2 sampleUV = baseUV;
                if (mask.b > 0.5h)
                {
                    float fi = floor(clamp(_SoldierData.x, 0.0, 3.0));
                    sampleUV = baseUV + float2(fmod(fi, 2.0), floor(fi * 0.5)) * 0.25;
                }

                half3 alb = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, sampleUV, ddxUV, ddyUV).rgb;
                half4 msao = SAMPLE_TEXTURE2D_GRAD(_MSAOMap, sampler_MSAOMap, sampleUV, ddxUV, ddyUV);
                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, sampleUV, ddxUV, ddyUV), _BumpScale);

                half metallic = saturate(msao.r);
                half smoothness = saturate(msao.g);
                half ao = saturate(msao.b);

                // Faction cloth tint + armor metal tint + subtle per-soldier grit variation
                half tintVar = clamp((half)_SoldierData.y, 0.80h, 1.20h);
                alb = lerp(alb, alb * _TeamColor.rgb, mask.r);
                alb = lerp(alb, alb * _ArmorColor.rgb, mask.g);
                alb *= lerp(1.0h, tintVar, saturate(mask.r + mask.g * 0.65h + (1.0h - mask.b) * 0.35h));

                // Ground-up mud/dust grime along boots & lower skirt hem (body only, _SoldierData.w = 0 on helmets/weapons)
                half mudT = saturate(1.0h - (half)(IN.heightOS / max(_MudHeight, 0.05))) * saturate((half)_SoldierData.w);
                mudT = mudT * mudT;
                alb = lerp(alb, _DirtColor.rgb, mudT * 0.72h);
                smoothness = lerp(smoothness, 0.10h, mudT * 0.8h);
                metallic *= (1.0h - mudT * 0.7h);

                // Safe TBN normal transform
                float3 nW = normalize(IN.normalWS);
                float3 tRaw = IN.tangentWS.xyz;
                float tLen = dot(tRaw, tRaw);
                float3 tW = tLen > 0.0001 ? normalize(tRaw - nW * dot(tRaw, nW)) : (abs(nW.x) < 0.9 ? normalize(cross(nW, float3(1, 0, 0))) : normalize(cross(nW, float3(0, 0, 1))));
                float3 bW = cross(nW, tW) * (IN.tangentWS.w >= 0.0 ? 1.0 : -1.0);
                half3 nWS = normalize(half3(tW * nTS.x + bW * nTS.y + nW * nTS.z));
                half3 vWS = half3(GetWorldSpaceNormalizeViewDir(IN.positionWS));

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor aoF = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                    ao *= aoF.indirectAmbientOcclusion;
                #endif

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                mainLight.shadowAttenuation *= SampleRiverMarchCloudShadow(IN.positionWS);
                half skinMask = smoothstep(0.45h, 0.65h, mask.b);
                half3 col = EvalDirectPBR(alb, metallic, smoothness, skinMask, nWS, vWS, mainLight);

                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light al = GetAdditionalLight(lightIndex, IN.positionWS);
                    col += EvalDirectPBR(alb, metallic, smoothness, skinMask, nWS, vWS, al);
                LIGHT_LOOP_END
                #endif

                // Ambient SH + selective metallic IBL reflection with deterministic sky/ground hemisphere fallback
                // (prevents weathered iron lamellar from crushing to black in shadowed areas or low-intensity probes)
                half3 sh = SampleSH(nWS);
                half3 faceWarmAo = lerp(half3(ao, ao, ao), pow(max(half3(ao, ao, ao), 0.001h), half3(0.62h, 0.88h, 1.04h)), skinMask * 0.65h);
                half3 diffAmbient = sh * alb * (1.0h - metallic * 0.55h) * faceWarmAo * lerp(1.0h, 1.14h, skinMask);
                half3 rDir = reflect(-vWS, nWS);
                half3 env = GlossyEnvironmentReflection(rDir, 1.0h - smoothness, ao);
                half3 hemiRefl = lerp(half3(0.18h, 0.16h, 0.13h), half3(0.46h, 0.48h, 0.50h), saturate(rDir.y * 0.5h + 0.5h));
                env = max(env, hemiRefl * ao);
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), alb, metallic);
                half3 specAmbient = env * F0 * (0.45h + smoothness * 0.85h) * saturate(metallic * 1.4h + 0.08h);
                col += diffAmbient + specAmbient;

                // Subtle warm directional Fresnel rim light to separate overlapping warriors in melee
                half fres = pow(max(1.0h - saturate(dot(nWS, vWS)), 0.0001h), (half)max(_RimPower, 1.0));
                half rimUp = saturate(nWS.y * 0.5h + 0.5h);
                col += _RimColor.rgb * (_RimColor.a * fres * rimUp * ao);

                // Pure-white hit-flash emission boost (0.07s sharp decay, FP16-safe)
                half flash = saturate((half)_SoldierData.z);
                col = lerp(col, half3(2.35h, 2.35h, 2.35h), flash * 0.86h);
                col += flash * half3(0.45h, 0.45h, 0.48h) * (0.25h + fres * 0.75h);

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

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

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

            Varyings vertDepth(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }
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

            Varyings vertDN(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }
            half4 fragDN(Varyings IN) : SV_Target { return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0h); }
            ENDHLSL
        }
    }
}
