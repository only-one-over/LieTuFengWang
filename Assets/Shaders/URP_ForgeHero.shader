Shader "RiverMarch/URP_ForgeHero"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.28
        _Metallic ("Metallic", Range(0, 1)) = 0.12
        _RimColor ("Rim Color", Color) = (1.0, 0.88, 0.62, 1)
        _RimPower ("Rim Power", Range(1.5, 6.0)) = 3.2
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.32
        _ShadowTint ("Shadow Tint", Color) = (0.46, 0.52, 0.62, 1)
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
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Smoothness;
                half _Metallic;
                half4 _RimColor;
                half _RimPower;
                half _RimStrength;
                half4 _ShadowTint;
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
                half3  normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = (half3)TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;
                half3 albedo = tex * _BaseColor.rgb;
                half3 nWS = normalize(IN.normalWS);

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half ndlRaw = dot(nWS, (half3)mainLight.direction);
                // Crisp stylized 2-band lighting with soft falloff (cheap on mobile TBDR GPUs!)
                half ndl = lerp(saturate(ndlRaw * 0.85h + 0.15h), smoothstep(-0.08h, 0.42h, ndlRaw), 0.48h);
                half atten = lerp(0.55h, 1.0h, (half)mainLight.shadowAttenuation);

                half3 viewDir = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half3 halfVec = normalize((half3)mainLight.direction + viewDir);
                half specPow = lerp(12.0h, 64.0h, _Smoothness);
                half spec = pow(max(saturate(dot(nWS, halfVec)), 0.0001h), specPow) * (_Smoothness * 0.55h + _Metallic * 0.65h) * atten;

                half fresnel = pow(max(1.0h - saturate(dot(nWS, viewDir)), 0.0001h), _RimPower);
                half3 rim = _RimColor.rgb * (fresnel * _RimStrength * (0.45h + 0.55h * ndl));

                half3 sh = SampleSH(nWS);
                half3 ambient = albedo * lerp(_ShadowTint.rgb, half3(1.0h, 0.98h, 0.94h), ndl * atten) * max(sh, half3(0.28h, 0.28h, 0.30h));
                half3 direct = albedo * (half3)mainLight.color * (ndl * atten * 0.95h) + (half3)mainLight.color * spec;
                return half4(min(direct + ambient + rim, half3(8.0h, 8.0h, 8.0h)), 1.0h);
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
            struct A { float4 pos : POSITION; };
            float4 vert(A i) : SV_POSITION { return TransformObjectToHClip(i.pos.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Simple Lit"
}
