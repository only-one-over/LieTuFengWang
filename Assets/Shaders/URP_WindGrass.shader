Shader "RiverMarch/URP_WindGrass"
{
    Properties
    {
        _BaseColor ("Root Color", Color) = (0.11, 0.13, 0.07, 1)
        _TipColor ("Tip Color (Olive)", Color) = (0.28, 0.31, 0.15, 1)
        _DryTipColor ("Tip Color (Dry Gold)", Color) = (0.48, 0.38, 0.18, 1)
        _WindStrength ("Wind Strength", Float) = 0.22
        _WindSpeed ("Wind Speed", Float) = 1.9
        _FadeStart ("Fade Start Distance", Float) = 30.0
        _FadeEnd ("Fade End Distance", Float) = 52.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+5" "RenderPipeline"="UniversalPipeline" }
        Cull Off

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _TipColor;
                half4 _DryTipColor;
                float _WindStrength;
                float _WindSpeed;
                float _FadeStart;
                float _FadeEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float  height01   : TEXCOORD1;
                float  patchVar   : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posOS = IN.positionOS.xyz;
                float3 pivotWS = TransformObjectToWorld(float3(0, 0, 0));
                float dist = distance(pivotWS, _WorldSpaceCameraPos);
                float fadeScale = 1.0 - smoothstep(_FadeStart, _FadeEnd, dist);
                posOS.y *= fadeScale;

                float h = saturate(IN.color.r);
                float3 posWS = TransformObjectToWorld(posOS);

                float phase = pivotWS.x * 0.24 + pivotWS.z * 0.17 + _Time.y * _WindSpeed;
                float sway = (sin(phase) * 0.7 + sin(phase * 2.13 + 1.1) * 0.3) * _WindStrength * (h * h);
                posWS.x += sway;
                posWS.z += sway * 0.48;

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.height01 = h;
                OUT.patchVar = sin(pivotWS.x * 0.13 + cos(pivotWS.z * 0.17)) * 0.5 + 0.5;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 tip = lerp(_TipColor.rgb, _DryTipColor.rgb, (half)IN.patchVar);
                half3 albedo = lerp(_BaseColor.rgb, tip, pow(max((half)IN.height01, 0.0001h), 0.75h));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half atten = mainLight.shadowAttenuation * SampleRiverMarchCloudShadow(IN.positionWS);

                half ssao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(IN.positionCS)).indirectAmbientOcclusion;
                #endif

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half ndl = saturate(mainLight.direction.y * 0.72 + 0.32);
                half backlight = pow(max((half)saturate(dot(viewDir, -mainLight.direction)), 0.0001h), 2.8h) * (half)IN.height01 * 0.55h;
                half ao = lerp(0.42h, 1.08h, (half)IN.height01) * ssao;

                half3 col = albedo * (mainLight.color * (ndl * atten + backlight * atten) + SampleSH(float3(0, 1, 0))) * ao;
                col = ApplyRiverMarchFog(min(col, half3(12.0h, 12.0h, 12.0h)), IN.positionWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
