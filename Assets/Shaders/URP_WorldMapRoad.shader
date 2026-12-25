Shader "RiverMarch/URP_WorldMapRoad"
{
    Properties
    {
        _BaseMap ("Road Albedo", 2D) = "white" {}
        _BumpMap ("Road Normal", 2D) = "bump" {}
        _BaseColor ("Road Tint", Color) = (0.74, 0.63, 0.46, 1)
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.85
        _EdgeNoiseScale ("Edge Erosion Scale", Float) = 0.65
        _EdgeFeather ("Edge Softness", Range(0.05, 0.45)) = 0.28
        _DetailTile ("UV Tile", Float) = 1.4
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+15" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Offset -1, -1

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
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half  _BumpScale;
                float _EdgeNoiseScale;
                half  _EdgeFeather;
                float _DetailTile;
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

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                    lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x),
                    f.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Ribbon UV.x runs [0..0.45] across road width -> normalize to [0..1]
                float across = saturate(IN.uv.x / 0.45);
                float edgeDist = min(across, 1.0 - across) * 2.0; // 0 at outer edge, 1 at center

                // Organic low-freq world noise erodes straight edges so road never looks like plastic tape!
                float n1 = Noise2D(IN.positionWS.xz * _EdgeNoiseScale);
                float n2 = Noise2D(IN.positionWS.xz * (_EdgeNoiseScale * 2.3) + float2(7.1, 3.4));
                float nMix = n1 * 0.65 + n2 * 0.35;
                half alpha = smoothstep(0.0h, _EdgeFeather, (half)(edgeDist - (0.5 - nMix) * 0.46));
                if (alpha < 0.04h) discard;

                float2 tileUv = IN.positionWS.xz * (_DetailTile * 0.22);
                half3 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, tileUv).rgb;
                half texLum = dot(texCol, half3(0.299h, 0.587h, 0.114h));
                half3 baseAlbedo = _BaseColor.rgb * lerp(0.84h, 1.18h, saturate(texLum * 1.45h));
                // Slightly warmer dusty border blending into grass
                baseAlbedo = lerp(baseAlbedo * half3(0.82h, 0.78h, 0.68h), baseAlbedo, smoothstep(0.0h, 0.55h, (half)edgeDist));

                half3 nMap = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, tileUv), _BumpScale);
                float3 normalWS = normalize(float3(IN.normalWS.x + nMap.x * 0.5, IN.normalWS.y, IN.normalWS.z + nMap.y * 0.5));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                #if defined(_LIGHT_COOKIES)
                    mainLight.color *= clamp(SampleMainLightCookie(IN.positionWS), half3(0.75h, 0.75h, 0.75h), half3(1.0h, 1.0h, 1.0h));
                #endif
                half ndl = saturate((half)dot(normalWS, mainLight.direction));
                half sh = lerp(0.50h, 1.0h, mainLight.shadowAttenuation);
                half3 col = baseAlbedo * (mainLight.color * (0.28h + 0.72h * ndl) * sh + half3(0.16h, 0.18h, 0.22h));

                col = MixFog(min(col, half3(4.0h, 4.0h, 4.0h)), IN.fogFactor);
                return half4(col, alpha * 0.92h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
