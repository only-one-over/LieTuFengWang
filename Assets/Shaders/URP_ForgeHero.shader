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
        [HideInInspector] _BowNock ("Bow nock", Vector) = (0,0,0,0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Smoothness;
            half _Metallic;
            half4 _RimColor;
            half _RimPower;
            half _RimStrength;
            half4 _ShadowTint;
            float4 _BowNock;
        CBUFFER_END

        float3 PoseBowString(float3 p)
        {
            // Only the four central string vertices of SM_Prop_Bow_01 have this position.
            if (_BowNock.w > .5 && abs(p.y) < .006 && p.z < -.11)
                p += _BowNock.xyz - float3(0, 0, -.123);
            return p;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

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
                VertexPositionInputs pos = GetVertexPositionInputs(PoseBowString(IN.positionOS.xyz));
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
                half3 halfVec = SafeNormalize((half3)mainLight.direction + viewDir);
                half specPow = lerp(12.0h, 64.0h, _Smoothness);
                half spec = pow(max(saturate(dot(nWS, halfVec)), 0.0001h), specPow) * (_Smoothness * 0.55h + _Metallic * 0.65h) * atten;

                half fresnel = pow(max(1.0h - saturate(dot(nWS, viewDir)), 0.0001h), _RimPower);
                half3 edgeTint = lerp(half3(.38h, .63h, .78h), _RimColor.rgb, ndl);
                half3 rim = edgeTint * (fresnel * _RimStrength * (.46h + .38h * saturate(nWS.y + .4h)));

                half3 sh = SampleSH(nWS);
                half3 bounce = lerp(half3(.25h, .21h, .18h), half3(.34h, .39h, .47h), nWS.y * .5h + .5h);
                half3 ambient = albedo * lerp(_ShadowTint.rgb, half3(1, .98h, .94h), ndl * atten) * max(sh, bounce);
                half ao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(IN.positionCS)).indirectAmbientOcclusion;
                #endif
                // The forge uses a brighter key than the field. Compress its peak without shifting hue.
                half3 key = mainLight.color;
                key /= 1.0h + .54h * max(Max3(key.r, key.g, key.b) - 1.0h, 0.0h);
                half3 direct = key * (albedo * (ndl * atten * .82h) + spec * saturate(ndlRaw * 4.0h));
                return half4(direct + (ambient + rim) * ao, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/PackNormalsTexture.hlsl"
            struct Normals { float4 pos : SV_POSITION; half3 normal : TEXCOORD0; };
            Normals vert(float3 pos : POSITION, float3 normal : NORMAL)
            {
                Normals o;
                o.pos = TransformObjectToHClip(PoseBowString(pos));
                o.normal = TransformObjectToWorldNormal(normal);
                return o;
            }
            half4 frag(Normals i) : SV_Target { return half4(PackNormalWSToTexture(normalize(i.normal)), 0); }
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
            struct A { float4 pos : POSITION; };
            float4 vert(A i) : SV_POSITION { return TransformObjectToHClip(PoseBowString(i.pos.xyz)); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Simple Lit"
}
