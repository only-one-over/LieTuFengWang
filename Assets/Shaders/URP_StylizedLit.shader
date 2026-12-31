Shader "RiverMarch/URP_StylizedLit"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _DetailNormalMap ("Detail Normal Map", 2D) = "bump" {}
        _DetailScale ("Detail Tiling", Float) = 3.0
        _DetailStrength ("Detail Normal Strength", Range(0, 1)) = 0.0

        _Smoothness ("Base Smoothness", Range(0, 1)) = 0.22
        _Metallic ("Base Metallic", Range(0, 1)) = 0.0
        _ArmorMetalBoost ("Auto Steel Metal Boost", Range(0, 1)) = 0.0

        _ShadowTint ("Cool Shadow Tint", Color) = (0.74, 0.80, 0.90, 1)
        _RimColor ("Sun Rim Color", Color) = (1.0, 0.90, 0.72, 1)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.22
        _RimPower ("Rim Power", Range(1, 8)) = 3.6
        _GroundAO ("Base Contact AO", Range(0, 0.6)) = 0.0
        _GroundAOHeight ("Base Contact AO Height", Float) = 0.75

        _AlphaClip ("Alpha Clip", Float) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
            TEXTURE2D(_DetailNormalMap);SAMPLER(sampler_DetailNormalMap);

            // Global weather uniforms driven by WeatherManager
            float _GlobalSnow;
            float _GlobalWetness;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _DetailScale;
                half _DetailStrength;
                half _Smoothness;
                half _Metallic;
                half _ArmorMetalBoost;
                half4 _ShadowTint;
                half4 _RimColor;
                half _RimStrength;
                half _RimPower;
                half _GroundAO;
                float _GroundAOHeight;
                half _AlphaClip;
                half _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  localY     : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.localY = IN.positionOS.y;
                return OUT;
            }

            half4 frag(Varyings IN, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                #ifdef _ALPHATEST_ON
                    clip(baseSample.a - _Cutoff);
                #endif

                half3 albedo = baseSample.rgb * _BaseColor.rgb;
                float3 nWS = normalize(IN.normalWS) * (facing >= 0.0h ? 1.0 : -1.0);

                // Subtle world-space triplanar-like micro-normal so sculpted rocks & tents have crisp tactile grain
                if (_DetailStrength > 0.001h)
                {
                    float2 dUV = (abs(nWS.y) > 0.65) ? IN.positionWS.xz : (abs(nWS.x) > 0.65 ? IN.positionWS.zy : IN.positionWS.xy);
                    half3 dN = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap, dUV * _DetailScale), _DetailStrength);
                    float3 refAxis = abs(nWS.x) < 0.9 ? float3(1, 0, 0) : float3(0, 0, 1);
                    float3 tWS = normalize(refAxis - nWS * dot(nWS, refAxis));
                    float3 bWS = normalize(cross(nWS, tWS));
                    nWS = normalize(tWS * dN.x + bWS * dN.y + nWS * dN.z);
                }

                // Auto-detect neutral/cool steel & gold trims in LINEAR space (Synty dark gunmetal has linear luma ~0.03..0.18!)
                half metallic = _Metallic;
                half smoothness = _Smoothness;
                half metalMask = 0.0h;
                if (_ArmorMetalBoost > 0.001h)
                {
                    half maxC = max(albedo.r, max(albedo.g, albedo.b));
                    half minC = min(albedo.r, min(albedo.g, albedo.b));
                    half sat = (maxC > 0.001h) ? (maxC - minC) / maxC : 0.0h;
                    half luma = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                    // Exclude warm brown leather/wood/skin (where R >> B) while catching all gunmetal, iron & bright steel plates
                    half rbRatio = albedo.r / max(albedo.b, 0.015h);
                    half notWarmBrown = 1.0h - smoothstep(1.22h, 1.48h, rbRatio);
                    half steelMask = (1.0h - smoothstep(0.16h, 0.32h, sat)) * notWarmBrown * smoothstep(0.012h, 0.045h, luma) * _ArmorMetalBoost;
                    // Also catch warm gold/bronze trims
                    half goldMask = smoothstep(0.22h, 0.45h, albedo.r) * smoothstep(0.14h, 0.34h, albedo.g) * (1.0h - smoothstep(0.06h, 0.18h, albedo.b)) * _ArmorMetalBoost;
                    metalMask = saturate(max(steelMask, goldMask));
                    metallic = max(metallic, metalMask * 0.86h);
                    smoothness = lerp(smoothness, 0.68h, metalMask);
                }

                // Global weather snow accumulation (upward-facing roofs/boulders/pines) & rain wetness
                half wSnow = saturate((half)_GlobalSnow);
                half wWet = saturate((half)_GlobalWetness);
                if (wSnow > 0.005h || wWet > 0.005h)
                {
                    half upN = saturate((half)dot(nWS, float3(0, 1, 0)));
                    half sMask = smoothstep(lerp(1.02h, 0.42h, wSnow) - 0.14h, lerp(1.02h, 0.42h, wSnow) + 0.14h, upN) * smoothstep(0.01h, 0.18h, wSnow) * (1.0h - _ArmorMetalBoost * 0.65h);
                    half effWet = wWet * (1.0h - sMask * 0.85h) * (0.45h + 0.55h * upN);
                    albedo *= (1.0h - effWet * 0.30h);
                    albedo = lerp(albedo, half3(0.93h, 0.96h, 1.0h), sMask);
                    smoothness = lerp(smoothness, max(smoothness, 0.80h), effWet);
                    smoothness = lerp(smoothness, 0.30h, sMask);
                    metallic = lerp(metallic, 0.0h, sMask);
                }

                // Soft grounded contact AO near object base (rocks, tents, pines)
                half baseAO = 1.0h;
                if (_GroundAO > 0.001h)
                {
                    half h01 = saturate((half)(IN.localY / max(_GroundAOHeight, 0.05)));
                    baseAO = lerp(1.0h - _GroundAO, 1.0h, h01 * h01);
                }

                half ssao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(IN.positionCS)).indirectAmbientOcclusion;
                #endif
                half ao = baseAO * lerp(.24h, 1.0h, ssao);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = mainLight.shadowAttenuation * SampleRiverMarchCloudShadow(IN.positionWS);

                // Petalwake / Ghibli soft painterly cel-band diffuse on cloth/foliage/stone, smooth PBR on gleaming steel armor
                half ndlRaw = dot(nWS, mainLight.direction);
                half ndlLinear = saturate(ndlRaw * 0.92h + 0.08h);
                half ndlToon = smoothstep(0.02h, 0.34h, ndlRaw) * 0.62h + smoothstep(0.38h, 0.78h, ndlRaw) * 0.38h;
                half ndl = lerp(lerp(ndlLinear, ndlToon, 0.58h), ndlLinear, metallic);
                half litFactor = ndl * shadow;
                half ndv = saturate(dot(nWS, viewDir));
                half fresnel = pow(max(1.0h - ndv, 0.0001h), 3.2h);

                // Real metals have low diffuse + bright, high-contrast specular/environment reflections
                half3 diffColor = albedo * (1.0h - metallic * 0.78h);
                half3 metalF0 = saturate(albedo * 1.45h + half3(0.12h, 0.13h, 0.15h));
                half3 specColor = lerp(half3(0.04h, 0.04h, 0.04h), metalF0, metallic);
                specColor = lerp(specColor, half3(0.96h, 0.98h, 1.0h), fresnel * metallic * 0.55h);

                // Dual-lobe stylized metallic specular: broad brushed-steel sheen + sharp mirror glint on facets
                float3 halfVec = normalize(mainLight.direction + viewDir);
                half ndh = saturate(dot(nWS, halfVec));
                half broadSpec = pow(max(ndh, 0.0001h), lerp(10.0h, 18.0h, smoothness)) * lerp(0.12h, 0.85h, metallic) * (0.25h + 0.75h * litFactor);
                half sharpSpec = pow(max(ndh, 0.0001h), lerp(24.0h, 96.0h, smoothness)) * lerp(0.16h, 2.45h, smoothness * (0.35h + 0.65h * metallic)) * litFactor;

                // Luminous Ghibli cerulean-indigo shadow fill (never muddy dark gray!)
                half3 bounce = lerp(half3(.15h,.125h,.105h), half3(.25h,.31h,.41h), saturate(nWS.y * .5h + .5h));
                half3 sh = max(SampleSH(nWS), bounce);
                half3 painterlyShadow = lerp(_ShadowTint.rgb, half3(0.62h, 0.76h, 0.96h), 0.45h);
                half3 ambient = diffColor * sh * lerp(painterlyShadow, half3(1.04h, 1.02h, 0.96h), litFactor * 0.65h + 0.35h);

                // High-contrast metallic environment reflection: real ReflectionProbe + stylized sky-horizon-sun band
                float3 reflDir = reflect(-viewDir, nWS);
                half perceptualRough = 1.0h - smoothness;
                half3 probeEnv = GlossyEnvironmentReflection(reflDir, perceptualRough, ao);
                // Stylized metallic horizon contrast (dark earth bounce below, crisp bright sky-horizon band above, sun reflection glint)
                half horizonBand = smoothstep(-0.08h, 0.18h, (half)reflDir.y);
                half zenithBand  = smoothstep(0.18h, 0.82h, (half)reflDir.y);
                half sunRefl = pow(max((half)saturate(dot(reflDir, mainLight.direction)), 0.0001h), 18.0h);
                half3 synthEnv = lerp(half3(0.10h, 0.09h, 0.08h), half3(0.95h, 0.92h, 0.84h), horizonBand);
                synthEnv = lerp(synthEnv, half3(0.55h, 0.72h, 0.95h), zenithBand * 0.75h);
                synthEnv += mainLight.color * sunRefl * (0.65h + 0.55h * shadow);
                half3 envColor = lerp(probeEnv, synthEnv, 0.62h);
                half envWeight = lerp(0.12h, 1.25h, metallic) * (0.45h + 0.55h * smoothness) * (0.60h + 0.40h * fresnel);
                half3 envSpec = envColor * specColor * envWeight;

                half3 direct = diffColor * mainLight.color * litFactor + specColor * mainLight.color * (broadSpec + sharpSpec);
                half3 col = direct * lerp(.68h, 1.0h, ao) + (ambient + envSpec) * ao;

                // Additional point lights (braziers!)
                #if defined(_ADDITIONAL_LIGHTS)
                uint addCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < addCount; ++li)
                {
                    Light al = GetAdditionalLight(li, IN.positionWS);
                    half andl = saturate(dot(nWS, al.direction));
                    float3 aHalf = normalize(al.direction + viewDir);
                    half aSpec = pow(max((half)saturate(dot(nWS, aHalf)), 0.0001h), 32.0h) * metallic * 0.9h;
                    col += (diffColor * andl + specColor * aSpec) * al.color * (al.distanceAttenuation * al.shadowAttenuation);
                }
                #endif

                // Sun-gated grazing rim highlight (brighter metallic edge glint on steel armor)
                half rim = pow(max(1.0h - ndv, 0.0001h), lerp(_RimPower, 2.4h, metallic)) * _RimStrength * lerp(1.0h, 1.75h, metallic) * (0.30h + 0.70h * litFactor);
                half3 rimTint = lerp(half3(.48h, .64h, .88h), _RimColor.rgb, saturate(ndlRaw * .65h + .50h));
                col += rimTint * rim * (.45h + .55h * ao) * (.54h + .46h * shadow);

                col = ApplyRiverMarchFog(min(col, half3(12.0h, 12.0h, 12.0h)), IN.positionWS);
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _DetailScale;
                half _DetailStrength;
                half _Smoothness;
                half _Metallic;
                half _ArmorMetalBoost;
                half4 _ShadowTint;
                half4 _RimColor;
                half _RimStrength;
                half _RimPower;
                half _GroundAO;
                float _GroundAOHeight;
                half _AlphaClip;
                half _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float3 _LightDirection;

            Varyings ShadowPassVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 ShadowPassFragment(Varyings input) : SV_TARGET
            {
                #ifdef _ALPHATEST_ON
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                    clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _DetailScale;
                half _DetailStrength;
                half _Smoothness;
                half _Metallic;
                half _ArmorMetalBoost;
                half4 _ShadowTint;
                half4 _RimColor;
                half _RimStrength;
                half _RimPower;
                half _GroundAO;
                float _GroundAOHeight;
                half _AlphaClip;
                half _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 DepthOnlyFragment(Varyings input) : SV_TARGET
            {
                #ifdef _ALPHATEST_ON
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                    clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _DetailScale;
                half _DetailStrength;
                half _Smoothness;
                half _Metallic;
                half _ArmorMetalBoost;
                half4 _ShadowTint;
                half4 _RimColor;
                half _RimStrength;
                half _RimPower;
                half _GroundAO;
                float _GroundAOHeight;
                half _AlphaClip;
                half _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float2 uv         : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 DepthNormalsFragment(Varyings input) : SV_TARGET
            {
                #ifdef _ALPHATEST_ON
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                    clip(a - _Cutoff);
                #endif
                return half4(normalize(input.normalWS), 0.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
