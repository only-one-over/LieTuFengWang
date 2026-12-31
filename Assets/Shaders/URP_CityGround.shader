Shader "RiverMarch/URP_CityGround"
{
    Properties
    {
        _BaseMap ("Meadow", 2D) = "white" {}
        _BumpMap ("Ground normal", 2D) = "bump" {}
        _SoilMap ("Packed earth", 2D) = "gray" {}
        [PerRendererData] _WearMap ("Roads and foundations", 2D) = "black" {}
        [PerRendererData] _WearScale ("Layout scale", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Ground"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchMeadow.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_SoilMap); SAMPLER(sampler_SoilMap);
            TEXTURE2D(_WearMap); SAMPLER(sampler_WearMap);
            float _WearScale;
            float _GlobalSnow, _GlobalWetness;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half fog : TEXCOORD1;
            };

            Varyings vert(float3 positionOS : POSITION)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                half2 wear = SAMPLE_TEXTURE2D(_WearMap, sampler_WearMap, p * _WearScale + 0.5).rg;
                half3 grass = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p * .19).rgb;
                half3 soil = SAMPLE_TEXTURE2D(_SoilMap, sampler_SoilMap, p * .27).rgb;
                half3 bump = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, p * .19), .42h);
                half3 n = normalize(half3(bump.x, 1, bump.y));

                // Break up the tile pattern in world space. Red marks roads, green marks foundations.
                half dry = RMNoise(p * .042 + 7) * .67h + RMNoise(p * .14) * .33h;
                half3 meadow = lerp(half3(.32h,.64h,.55h), half3(.78h,.72h,.36h), dry) * grass;
                meadow += half3(.025h,.033h,.039h);
                half contact = max(wear.r, wear.g);
                half verge = smoothstep(.04h, .54h, contact * (.55h + soil.r + dry * .44h));
                half bare = saturate(verge + .44h * smoothstep(.60h, .89h, dry));
                half3 ground = lerp(meadow, soil * half3(.75h,.63h,.46h), bare);
                ground *= 1.0h - .22h * saturate(_GlobalWetness);
                ground = lerp(ground, half3(.78h,.84h,.9h), saturate(_GlobalSnow) * (1.0h - bare * .68h));

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS)).indirectAmbientOcclusion;
                #endif
                half3 fill = max(SampleSH(n), half3(.20h,.24h,.31h)) * ao;
                half3 direct = sun.color * saturate(dot(n, sun.direction)) * sun.shadowAttenuation;
                half3 color = ground * (fill * .72h + direct * .75h) * (1.0h - .52h * wear.g - .15h * wear.r);
                return half4(MixFog(min(color, half3(12,12,12)), i.fog), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 vert(float3 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p); }
            half4 frag() : SV_Target { return 0; }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/PackNormalsTexture.hlsl"
            float4 vert(float3 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p); }
            // Only used on the horizontal city plane. Fine texture normals should not drive SSAO.
            half4 frag() : SV_Target { return half4(PackNormalWSToTexture(half3(0,1,0)), 0); }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
