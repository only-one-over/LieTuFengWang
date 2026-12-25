Shader "RiverMarch/URP_ShallowWater"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.19, 0.26, 0.20, 0.42)
        _DeepColor ("Deep Color", Color) = (0.06, 0.13, 0.13, 0.88)
        _FoamColor ("Foam Color", Color) = (0.86, 0.87, 0.82, 0.78)
        _NormalMap ("Ripple Normal", 2D) = "bump" {}
        _WaveSpeed ("Wave Speed", Float) = 0.055
        _WaveScale ("Wave Scale", Float) = 0.40
        _BumpStrength ("Ripple Strength", Range(0, 1)) = 0.42
        _SpecPower ("Sun Glint Power", Float) = 210.0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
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
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "RiverMarchAtmosphere.hlsl"
            #include "RiverMarchMeadow.hlsl"

            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float _WaveSpeed;
                float _WaveScale;
                float _BumpStrength;
                float _SpecPower;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float  depthMask  : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.depthMask = IN.color.r;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;
                float2 uv1 = posWS.xz * _WaveScale + float2(_Time.y * _WaveSpeed, _Time.y * _WaveSpeed * 0.42);
                float2 uv2 = posWS.xz * (_WaveScale * 1.52) + float2(-_Time.y * _WaveSpeed * 0.64, _Time.y * _WaveSpeed * 0.85);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv1), _BumpStrength);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv2), _BumpStrength);
                float3 nTS = normalize(float3(n1.xy + n2.xy, 1.0));
                float3 normalWS = normalize(float3(nTS.x, nTS.z, nTS.y));

                // Combine analytical vertex depth with real scene depth buffer for boulder & bridge-piling contact foam!
                float2 screenUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                float rawDepth = SampleSceneDepth(screenUV);
                bool hasDepth = rawDepth > 0.0001 && rawDepth < 0.9999;
                float depthDiff = 1.0;
                if (hasDepth)
                {
                    float sceneEye = LinearEyeDepth(rawDepth, _ZBufferParams);
                    float waterEye = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                    depthDiff = saturate(max(0.0, sceneEye - waterEye) / 0.65);
                }
                float effDepth = hasDepth ? min(IN.depthMask, depthDiff) : IN.depthMask;

                float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                half cloudSh = SampleRiverMarchCloudShadow(posWS);
                half shadow = mainLight.shadowAttenuation * cloudSh;

                float fresnel = pow(max(1.0 - saturate(dot(normalWS, viewDir)), 0.0001), 4.0);
                half3 skyRefl = min(GlossyEnvironmentReflection(reflect(-viewDir, normalWS), 0.14, 1.0), half3(2.8, 2.8, 2.8));
                skyRefl = lerp(skyRefl * 0.55h, skyRefl * 0.88h, shadow);

                // Translucent jade-olive mountain creek + animated dual-layer shallow caustics
                half3 waterBase = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(effDepth * 1.45));
                waterBase *= lerp(0.58h, 1.05h, shadow);
                float caust = pow(max(saturate(1.0 - abs(n1.x + n2.y) * 2.2), 0.0001), 4.0);
                half shallowVis = (half)(smoothstep(0.04, 0.25, effDepth) * (1.0 - smoothstep(0.35, 0.90, effDepth)));
                waterBase += mainLight.color * (caust * shallowVis * shadow * 0.34h);

                half3 col = lerp(waterBase, skyRefl, saturate(fresnel * 0.72 + 0.10));

                // Crisp sunlit glints across ripples (suppressed cleanly under bridge shadow!)
                float3 halfVec = normalize(mainLight.direction + viewDir);
                half glint = pow(max(saturate(dot(normalWS, halfVec)), 0.0001), _SpecPower) * shadow;
                col += min(mainLight.color * glint * 1.85, half3(4.5, 4.5, 4.5));

                // Warm flickering FireBrazier reflections on creek ripples near the bridge!
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = posWS;
                    inputData.normalizedScreenSpaceUV = screenUV;
                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light al = GetAdditionalLight(lightIndex, posWS);
                        float3 ah = normalize(al.direction + viewDir);
                        half aglint = pow(max(saturate(dot(normalWS, ah)), 0.0001), 72.0);
                        half3 arad = al.color * (al.distanceAttenuation * al.shadowAttenuation);
                        col += arad * (aglint * 0.95h + 0.08h);
                    LIGHT_LOOP_END
                #endif

                // Soft shoreline edge fade + whisper-thin world-space broken lacy foam around boulders & bridge pilings
                float edgeFade = smoothstep(0.0, 0.20, IN.depthMask);
                float contactBand = (1.0 - smoothstep(0.0, 0.13, effDepth));
                float wsNoise = sin(posWS.x * 5.3 + cos(posWS.z * 4.7 + _Time.y * 0.9) * 2.1) * cos(posWS.z * 6.9 - sin(posWS.x * 5.1 - _Time.y * 1.1) * 1.8);
                float foamWave = sin(effDepth * 38.0 - _Time.y * 2.2 + wsNoise * 3.4 + n1.x * 14.0) * 0.5 + 0.5;
                float foam = edgeFade * contactBand * smoothstep(0.42, 0.88, foamWave) * smoothstep(-0.35, 0.55, wsNoise);
                foam = saturate(foam + edgeFade * RMSurf(effDepth,_Time.y,wsNoise*.5+.5) * .5);
                col = lerp(col, _FoamColor.rgb * lerp(0.68h, 0.96h, shadow), foam * 0.30);

                half alpha = lerp(0.0, _DeepColor.a, smoothstep(0.0, 0.62, IN.depthMask));
                alpha = saturate(alpha + fresnel * 0.22 * edgeFade + foam * 0.14);

                col = ApplyRiverMarchFog(min(col, half3(10.0, 10.0, 10.0)), posWS);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
