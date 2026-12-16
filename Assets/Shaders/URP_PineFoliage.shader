Shader "RiverMarch/URP_PineFoliage"
{
    Properties
    {
        _BaseMap ("Needle Frond RGBA", 2D) = "white" {}
        _BaseColor ("Foliage Tint (Ink Pine)", Color) = (0.48, 0.56, 0.42, 1)
        _AutumnColor ("Autumn Dry Tint", Color) = (0.64, 0.52, 0.28, 1)
        _SubsurfaceColor ("Sun Backlight Tint", Color) = (0.72, 0.62, 0.26, 1)
        _Cutoff ("Alpha Cutoff", Range(0.1, 0.8)) = 0.36
        _WindAmp ("Wind Rustle Amp", Float) = 0.08
    }

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" }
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
                half4 _AutumnColor;
                half4 _SubsurfaceColor;
                float _Cutoff;
                float _WindAmp;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR; // r = crown AO (0=inner, 1=outer tip)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  ao         : TEXCOORD3;
                float  treeVar    : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pivotWS = TransformObjectToWorld(float3(0, 0, 0));
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float tip = saturate(IN.uv.y);
                float phase = posWS.x * 0.55 + posWS.z * 0.43 + _Time.y * 1.65;
                posWS.x += sin(phase) * _WindAmp * tip;
                posWS.z += cos(phase * 0.83) * (_WindAmp * 0.7) * tip;

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.ao = lerp(0.56, 1.12, saturate(IN.color.r));
                OUT.treeVar = frac(sin(dot(pivotWS.xz, float2(12.9898, 78.233))) * 43758.5453);
                return OUT;
            }

            half4 frag(Varyings IN, half facing : VFACE) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                clip(tex.a - _Cutoff);

                // Per-tree hue & brightness shift between deep ink-pine, muted sage, and late-autumn bronze-russet
                half autumnMix = saturate(pow(max((half)IN.treeVar, 0.001h), 1.45h) * 0.78h + (half)(sin(IN.positionWS.y * 0.65) * 0.08));
                half shadeVar = lerp(0.76h, 1.14h, frac((half)IN.treeVar * 3.71h));
                half3 tint = lerp(_BaseColor.rgb, _AutumnColor.rgb, autumnMix) * shadeVar;
                half3 albedo = tex.rgb * tint;

                // Blend card normal softly upward so crowns read as lush layered foliage volume
                float3 cardN = normalize(IN.normalWS) * (facing > 0 ? 1.0 : -1.0);
                float3 nWS = normalize(lerp(cardN, float3(0, 1, 0), 0.48));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half cloudSh = SampleRiverMarchCloudShadow(IN.positionWS);
                half atten = mainLight.shadowAttenuation * cloudSh;
                half ndl = saturate(dot(nWS, mainLight.direction) * 0.72 + 0.28);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half sss = pow(max((half)saturate(dot(viewDir, -mainLight.direction)), 0.0001h), 2.8h) * 0.68h * atten * (half)saturate(IN.ao);

                half3 direct = albedo * mainLight.color * (ndl * atten) + _SubsurfaceColor.rgb * mainLight.color * sss;
                half3 ambient = SampleSH(nWS) * albedo * 1.12h;
                half3 col = min((direct + ambient) * (half)IN.ao, half3(12.0h, 12.0h, 12.0h));
                col = ApplyRiverMarchFog(col, IN.positionWS);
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
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.uv = i.uv; return o; }
            half4 frag(V i) : SV_Target { clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
    }
}
