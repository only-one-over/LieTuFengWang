Shader "RiverMarch/URP_WorldMapWindFoliage"
{
    Properties
    {
        _BaseMap ("Palette Texture", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _WindSpeed ("Wind Speed", Float) = 1.65
        _WindStrength ("Wind Sway Strength", Range(0, 0.25)) = 0.085
        _WindScale ("World Gust Scale", Float) = 0.14
        _PinHeight ("Root Pin Height", Float) = 0.35
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _WindSpeed;
                float _WindStrength;
                float _WindScale;
                float _PinHeight;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
            };

            float3 ApplyBreezeWS(float3 posOS)
            {
                float3 posWS = TransformObjectToWorld(posOS);
                float3 originWS = TransformObjectToWorld(float3(0, 0, 0));
                // Lock roots firmly at y <= 0; crown sways smoothly with world-space collective breeze!
                float mask = smoothstep(0.0, max(_PinHeight, 0.05), posOS.y);
                float phase = (originWS.x * _WindScale + originWS.z * (_WindScale * 0.72));
                float gust = sin(_Time.y * _WindSpeed + phase) * 0.75 + sin(_Time.y * (_WindSpeed * 1.9) + phase * 1.4) * 0.25;
                posWS.x += gust * _WindStrength * mask;
                posWS.z += cos(_Time.y * (_WindSpeed * 0.82) + phase) * (_WindStrength * 0.55) * mask;
                return posWS;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = ApplyBreezeWS(IN.positionOS.xyz);
                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                float3 normalWS = normalize(IN.normalWS);

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                #if defined(_LIGHT_COOKIES)
                    mainLight.color *= clamp(SampleMainLightCookie(IN.positionWS), half3(0.75h, 0.75h, 0.75h), half3(1.0h, 1.0h, 1.0h));
                #endif
                half ndl = saturate((half)dot(normalWS, mainLight.direction));
                half sh = lerp(0.45h, 1.0h, mainLight.shadowAttenuation);

                half canopy = smoothstep(.012h, .088h, albedo.g - albedo.b);
                albedo = lerp(albedo, albedo * half3(1.17h, 1.18h, .94h) + half3(.026h, .050h, .015h), canopy);
                half3 ambient = half3(.32h, .37h, .44h);
                half3 col = albedo * (mainLight.color * (.23h + .77h * ndl) * sh + ambient);

                col = MixFog(min(col, half3(4.0h, 4.0h, 4.0h)), IN.fogFactor);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _WindSpeed;
                float _WindStrength;
                float _WindScale;
                float _PinHeight;
            CBUFFER_END
            struct A { float4 pos : POSITION; };
            float4 vert(A i) : SV_POSITION
            {
                float3 posWS = TransformObjectToWorld(i.pos.xyz);
                float3 originWS = TransformObjectToWorld(float3(0, 0, 0));
                float mask = smoothstep(0.0, max(_PinHeight, 0.05), i.pos.y);
                float phase = (originWS.x * _WindScale + originWS.z * (_WindScale * 0.72));
                float gust = sin(_Time.y * _WindSpeed + phase) * 0.75 + sin(_Time.y * (_WindSpeed * 1.9) + phase * 1.4) * 0.25;
                posWS.x += gust * _WindStrength * mask;
                posWS.z += cos(_Time.y * (_WindSpeed * 0.82) + phase) * (_WindStrength * 0.55) * mask;
                return TransformWorldToHClip(posWS);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.n = TransformObjectToWorldNormal(i.n); return o; }
            half4 frag(V i) : SV_Target { return half4(normalize(i.n), 0); }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
