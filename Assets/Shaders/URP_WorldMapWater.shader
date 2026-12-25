Shader "RiverMarch/URP_WorldMapWater"
{
    Properties
    {
        _ShallowColor ("Shallow Tiffany Aqua", Color) = (0.14, 0.72, 0.79, 1)
        _DeepColor ("Soft Sea Blue Deep", Color) = (0.05, 0.34, 0.64, 1)
        _FoamColor ("Crisp Shoreline Foam", Color) = (0.95, 0.99, 1.0, 1)
        _NormalMap ("Ripple Normal A", 2D) = "bump" {}
        _NormalMapB ("Ripple Normal B", 2D) = "bump" {}
        _FoamNoise ("Foam Noise", 2D) = "white" {}
        _WaveScale ("Wave Scale", Float) = 0.32
        _FlowSpeed ("River Flow Speed", Range(0.1, 1.5)) = 0.54
        _WaveHeight ("Wave Height", Range(0, 0.14)) = 0.032
        _DepthFade ("Depth Absorption Distance", Range(0.2, 8.0)) = 2.4
        _FoamDistance ("Shore & Pier Foam Width", Range(0.05, 2.0)) = 0.34
        _WaterAlpha ("Deep Water Opacity", Range(0.4, 1.0)) = 0.92
    }

    SubShader
    {
        // Transparent queue so _CameraDepthTexture contains true riverbed & bridge pier geometry behind the water!
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "IgnoreProjector"="True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_NormalMap);  SAMPLER(sampler_NormalMap);
            TEXTURE2D(_NormalMapB); SAMPLER(sampler_NormalMapB);
            TEXTURE2D(_FoamNoise);  SAMPLER(sampler_FoamNoise);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float _WaveScale;
                float _FlowSpeed;
                float _WaveHeight;
                float _DepthFade;
                float _FoamDistance;
                half  _WaterAlpha;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                half   depthMask  : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 p = IN.positionOS.xyz;
                float d = saturate(IN.color.r);
                float t = _Time.y * (_FlowSpeed * 2.6);
                // Directional wave bob traveling downstream (+X)
                float wave = sin(p.x * (_WaveScale * 0.65) - t) * cos(p.z * (_WaveScale * 1.4) + t * 0.45)
                           + sin(p.x * (_WaveScale * 1.15) - t * 1.35) * 0.35;
                p.y += wave * _WaveHeight * smoothstep(0.04, 0.55, d);

                VertexPositionInputs pos = GetVertexPositionInputs(p);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.screenPos = ComputeScreenPos(pos.positionCS);
                OUT.depthMask = IN.color.r;
                OUT.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;
                float t = _Time.y;
                half sdfMask = saturate(IN.depthMask);

                // True URP scene depth difference (riverbed, coasts, AND bridge piers!)
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 0.0001);
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float sceneEyeZ = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float surfaceEyeZ = IN.screenPos.w;
                float geomDepth = max(0.0, sceneEyeZ - surfaceEyeZ);

                half depth01 = saturate((half)(geomDepth / max(_DepthFade, 0.1)));
                half waterDepth = max(depth01, sdfMask * 0.62h);

                // Stretched directional river ripples: LONG along E-W flow (X), DENSE across N-S (Z)
                float meander = sin(posWS.x * 0.085) * 0.18;
                float2 uv1 = float2(posWS.x * 0.085 - t * _FlowSpeed,       posWS.z * 0.46 + meander);
                float2 uv2 = float2(posWS.x * 0.135 - t * (_FlowSpeed*0.72), posWS.z * 0.62 - meander * 0.6 - t * 0.04);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap,  sampler_NormalMap,  uv1), 0.42);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapB, sampler_NormalMapB, uv2), 0.36);
                float3 normalWS = normalize(float3(n1.x + n2.x, 1.0, n1.y + n2.y));

                // Shallow Tiffany aqua -> soft sea blue gradient
                half3 baseCol = lerp(_ShallowColor.rgb, _DeepColor.rgb, smoothstep(0.0h, 0.85h, waterDepth));

                // Stretched downstream flow streaks (replaces static puffy cloud blobs!)
                float2 fuv1 = float2(posWS.x * 0.11 - t * (_FlowSpeed * 0.78), posWS.z * 0.48 + meander);
                float2 fuv2 = float2(posWS.x * 0.19 - t * (_FlowSpeed * 1.15), posWS.z * 0.72 - t * 0.05);
                half fNoise = SAMPLE_TEXTURE2D(_FoamNoise, sampler_FoamNoise, fuv1).r * 0.62h
                            + SAMPLE_TEXTURE2D(_FoamNoise, sampler_FoamNoise, fuv2).r * 0.38h;

                // Narrow static contact rim + traveling concentric waves pushing toward banks & bridge piers!
                float wave1 = sin(geomDepth * 16.0 - t * 3.8 + fNoise * 3.2) * 0.5 + 0.5;
                float wave2 = sin(geomDepth * 24.0 - t * 2.9 - fNoise * 2.6) * 0.5 + 0.5;
                half edgeZone  = 1.0h - smoothstep(0.0h, (half)_FoamDistance, (half)geomDepth);
                half thinRim   = 1.0h - smoothstep(0.0h, (half)(_FoamDistance * 0.22), (half)geomDepth);
                half shoreWave = edgeZone * smoothstep(0.46h, 0.74h, (half)(wave1 * 0.65 + wave2 * 0.35) * (0.65h + 0.55h * fNoise));

                // Crisp elongated white current streaks rushing along river & ocean
                half currentLine = smoothstep(0.66h, 0.84h, fNoise * (0.62h + 0.38h * saturate(n1.y + n2.y + 0.5h)))
                                 * 0.28h * smoothstep(0.05h, 0.28h, waterDepth);
                half foamMask = saturate(max(thinRim * (0.76h + 0.24h * fNoise), shoreWave * 0.90h) + currentLine);
                baseCol = lerp(baseCol, _FoamColor.rgb, foamMask);

                // Lighting + Cloud Cookies + crisp stretched sun sparkles
                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                #if defined(_LIGHT_COOKIES)
                    half3 cookieCol = clamp(SampleMainLightCookie(posWS), half3(0.76h, 0.76h, 0.76h), half3(1.0h, 1.0h, 1.0h));
                    mainLight.color *= cookieCol;
                #endif
                float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
                float3 halfVec = normalize(mainLight.direction + viewDir);
                half ndl = saturate((half)dot(normalWS, mainLight.direction));
                half fresnel = pow(max(1.0h - saturate((half)dot(normalWS, viewDir)), 0.0001h), 3.0h);
                half spec = pow(max((half)saturate(dot(normalWS, halfVec)), 0.0001h), 84.0h) * 0.78h;

                half3 skyRefl = half3(0.28h, 0.66h, 0.90h);
                half lightMul = (0.72h + 0.28h * ndl) * lerp(0.84h, 1.0h, saturate(mainLight.shadowAttenuation));
                half3 col = baseCol * (mainLight.color * lightMul * 0.88h + half3(0.14h, 0.18h, 0.24h));
                col = lerp(col, skyRefl, fresnel * 0.18h);
                col += mainLight.color * spec * mainLight.shadowAttenuation;

                half alpha = lerp(0.70h, _WaterAlpha, smoothstep(0.0h, 0.25h, waterDepth));
                alpha = max(alpha, foamMask * 0.96h);

                col = MixFog(min(col, half3(5.0h, 5.0h, 5.0h)), IN.fogFactor);
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
}
