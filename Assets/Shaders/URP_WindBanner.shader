Shader "RiverMarch/URP_WindBanner"
{
    Properties
    {
        _BaseMap ("Banner Texture", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _WaveSpeed ("Wave Speed", Float) = 3.2
        _WaveAmp ("Wave Amplitude", Float) = 0.24
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Cull Off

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
                half4 _BaseColor;
                float _WaveSpeed;
                float _WaveAmp;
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
                float  fogFactor  : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pos = IN.positionOS.xyz;
                float3 worldOrigin = TransformObjectToWorld(float3(0, 0, 0));
                float phaseOff = worldOrigin.x * 0.45 + worldOrigin.z * 0.31;

                // Top edge (uv.y = 1) pinned to crossbar; bottom billows smoothly in the breeze
                float freeT = saturate(1.0 - IN.uv.y);
                float pin = freeT * freeT;
                float wave1 = sin(IN.uv.y * 5.8 + IN.uv.x * 2.2 + _Time.y * _WaveSpeed + phaseOff);
                float wave2 = cos(IN.uv.y * 9.5 - IN.uv.x * 4.1 + _Time.y * (_WaveSpeed * 1.37) + phaseOff);
                float disp = (wave1 * 0.72 + wave2 * 0.28) * _WaveAmp * pin;
                pos.z += disp;
                pos.x += pin * 0.14; // steady slight wind drift

                VertexPositionInputs vp = GetVertexPositionInputs(pos);
                OUT.positionCS = vp.positionCS;
                OUT.positionWS = vp.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(normalize(IN.normalOS + float3(0, 0, -wave1 * 0.35 * pin)));
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(vp.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, half facing : VFACE) : SV_Target
            {
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                float3 nWS = normalize(IN.normalWS) * (facing > 0 ? 1.0 : -1.0);
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half atten = mainLight.shadowAttenuation * SampleRiverMarchCloudShadow(IN.positionWS);
                half ndl = saturate(dot(nWS, mainLight.direction) * 0.72 + 0.28);
                half sss = pow(max((half)saturate(dot(viewDir, -mainLight.direction)), 0.0001h), 3.0h) * 0.38h * atten;
                half3 col = albedo * (mainLight.color * (ndl * atten + sss) + SampleSH(nWS) * 1.02h);
                col = ApplyRiverMarchFog(min(col, half3(12.0h, 12.0h, 12.0h)), IN.positionWS);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
