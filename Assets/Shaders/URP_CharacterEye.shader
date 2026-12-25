Shader "RiverMarch/URP_CharacterEye"
{
    Properties
    {
        _BaseMap ("Eye Albedo (Sclera + Iris)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 0.97, 0.95, 1)
        _CorneaSmoothness ("Cornea Smoothness", Range(0.7, 0.99)) = 0.96
        _CatchlightColor ("Catchlight Color", Color) = (1.0, 0.97, 0.90, 1.0)
        _CatchlightStrength ("Catchlight Strength", Range(0, 2.5)) = 1.35
        _LidOcclusion ("Upper Eyelid AO", Range(0, 0.85)) = 0.42
        _IrisGlow ("Iris Lower Bounce", Range(0, 0.5)) = 0.22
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
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _CatchlightColor;
                float _CorneaSmoothness;
                float _CatchlightStrength;
                float _LidOcclusion;
                float _IrisGlow;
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
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs vp = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = vp.positionCS;
                OUT.positionWS = vp.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 alb = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                half3 nWS = normalize(half3(IN.normalWS));
                half3 vWS = half3(GetWorldSpaceNormalizeViewDir(IN.positionWS));

                // Soft wrap diffuse so sclera never goes dead black in shadow
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                half3 lDir = normalize(mainLight.direction);
                half ndl = saturate(dot(nWS, lDir) * 0.65h + 0.35h);
                half lidAo = 1.0h - (half)_LidOcclusion * saturate(nWS.y * 1.15h + 0.15h);

                // Subtle caustic bounce in darker iris region
                half luma = dot(alb, half3(0.299h, 0.587h, 0.114h));
                half irisMask = saturate((0.55h - luma) * 2.5h);
                half lowerBounce = saturate(-nWS.y * 0.7h + 0.5h) * irisMask * (half)_IrisGlow;

                half3 sh = SampleSH(nWS);
                half3 diff = alb * (mainLight.color * (ndl * lerp(mainLight.shadowAttenuation, 1.0h, 0.45h) / PI) + sh * 0.95h + lowerBounce) * lidAo;

                // Dual sharp cornea catchlight: real sun + gentle upper-right sky fill (keeps eyes alive in shadow!)
                half rough = max(1.0h - (half)_CorneaSmoothness, 0.025h);
                half specPow = 2.0h / (rough * rough * rough * rough + 0.0002h);
                specPow = min(specPow, 420.0h);

                half3 hSun = normalize(lDir + vWS);
                half3 keySpec = pow(max(saturate(dot(nWS, hSun)), 0.0001h), specPow) * mainLight.color * (half)_CatchlightStrength * 0.75h;

                half3 fillDir = normalize(half3(0.38h, 0.68h, 0.62h));
                half3 fillWS = normalize(vWS * 0.45h + fillDir * 0.55h);
                half3 hFill = normalize(fillWS + vWS);
                half3 catchSpec = pow(max(saturate(dot(nWS, hFill)), 0.0001h), 180.0h) * _CatchlightColor.rgb * (half)_CatchlightStrength * 0.55h;

                half3 rDir = reflect(-vWS, nWS);
                half3 env = max(GlossyEnvironmentReflection(rDir, 0.08h, lidAo), lerp(half3(0.14h, 0.12h, 0.10h), half3(0.55h, 0.60h, 0.66h), saturate(rDir.y * 0.5h + 0.5h)));
                half fres = 0.04h + 0.24h * pow(max(1.0h - saturate(dot(nWS, vWS)), 0.0001h), 4.0h);

                half3 col = diff + keySpec + catchSpec + env * fres;
                col = min(max(col, half3(0.0h, 0.0h, 0.0h)), half3(12.0h, 12.0h, 12.0h));
                col = ApplyRiverMarchFog(col, IN.positionWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
