Shader "RiverMarch/URP_SoldierBAT"
{
    Properties
    {
        _BaseMap ("Atlas Albedo", 2D) = "white" {}
        _AllyOutfit ("Ally palette", 2D) = "white" {}
        _EnemyOutfit ("Enemy palette", 2D) = "white" {}
        _KitKingdom ("Kingdom equipment", 2D) = "white" {}
        _KitKnights ("Knights equipment", 2D) = "white" {}
        [Normal] _BumpMap ("Atlas Normal", 2D) = "bump" {}
        _MSAOMap ("Atlas MSAO (R=Metal G=Smooth B=AO)", 2D) = "gray" {}
        _MaskMap ("Atlas Mask (R=Team G=Armor B=Face)", 2D) = "black" {}
        _BatTex ("BAT Matrix Texture (RGBAHalf)", 2D) = "black" {}
        _BatTexParams ("BAT Params (1/W, 1/H, Bones, Frames)", Vector) = (0.01234, 0.0048, 27, 208)
        _DirtColor ("Mud / Grime Color", Color) = (0.24, 0.19, 0.13, 1)
        _RimColor ("Warm Rim Color", Color) = (0.98, 0.84, 0.58, 0.28)
        _RimPower ("Rim Power", Float) = 3.2
        _BumpScale ("Normal Strength", Float) = 0.95
        _MudHeight ("Mud Height (m)", Float) = 0.52
        _BatData ("Instance (x=Frame y=Face z=Tint w=Flash)", Vector) = (0, 0, 1, 0)
        _InstTeamColor ("Instance Team Color", Color) = (0.13, 0.42, 0.39, 1)
        _InstArmorColor ("Instance Armor Color", Color) = (0.80, 0.72, 0.58, 1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" "RenderPipeline"="UniversalPipeline" }
        Cull Back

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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_AllyOutfit); SAMPLER(sampler_AllyOutfit);
            TEXTURE2D(_EnemyOutfit);
            TEXTURE2D(_KitKingdom);
            TEXTURE2D(_KitKnights);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MSAOMap); SAMPLER(sampler_MSAOMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
            TEXTURE2D(_BatTex);  SAMPLER(sampler_BatTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BatTexParams;
                half4 _DirtColor;
                half4 _RimColor;
                float _RimPower;
                float _BumpScale;
                float _MudHeight;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BatData)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstTeamColor)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstArmorColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 positionOS  : POSITION;
                float3 normalOS    : NORMAL;
                float4 tangentOS   : TANGENT;
                float2 uv          : TEXCOORD0;
                float4 boneIndices : TEXCOORD1;
                float4 boneWeights : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                float  heightOS   : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4x4 LoadBoneMat(float boneIdx, float frameV)
            {
                float u0 = (boneIdx * 3.0 + 0.5) * _BatTexParams.x;
                float u1 = (boneIdx * 3.0 + 1.5) * _BatTexParams.x;
                float u2 = (boneIdx * 3.0 + 2.5) * _BatTexParams.x;
                float4 r0 = SAMPLE_TEXTURE2D_LOD(_BatTex, sampler_BatTex, float2(u0, frameV), 0);
                float4 r1 = SAMPLE_TEXTURE2D_LOD(_BatTex, sampler_BatTex, float2(u1, frameV), 0);
                float4 r2 = SAMPLE_TEXTURE2D_LOD(_BatTex, sampler_BatTex, float2(u2, frameV), 0);
                return float4x4(r0, r1, r2, float4(0.0, 0.0, 0.0, 1.0));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float4 batData = UNITY_ACCESS_INSTANCED_PROP(Props, _BatData);
                float frameIdx = clamp(floor(batData.x), 0.0, max(_BatTexParams.w - 1.0, 0.0));
                float frameV = (frameIdx + 0.5) * _BatTexParams.y;

                float4 w = IN.boneWeights;
                float4 bi = IN.boneIndices;
                float wSum = w.x + w.y + w.z + w.w;

                float3 posOS = IN.positionOS.xyz;
                float3 normOS = IN.normalOS;
                float3 tangOS = IN.tangentOS.xyz;

                if (wSum > 0.001 && _BatTexParams.z > 0.5)
                {
                    float invW = 1.0 / wSum;
                    w *= invW;
                    float4x4 skinM = LoadBoneMat(bi.x, frameV) * w.x;
                    if (w.y > 0.001) skinM += LoadBoneMat(bi.y, frameV) * w.y;
                    if (w.z > 0.001) skinM += LoadBoneMat(bi.z, frameV) * w.z;
                    if (w.w > 0.001) skinM += LoadBoneMat(bi.w, frameV) * w.w;

                    posOS = mul(skinM, float4(posOS, 1.0)).xyz;
                    normOS = normalize(mul((float3x3)skinM, normOS));
                    tangOS = normalize(mul((float3x3)skinM, tangOS));
                }

                float3 posWS = TransformObjectToWorld(posOS);
                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(normOS);
                OUT.tangentWS = float4(TransformObjectToWorldDir(tangOS), IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.heightOS = posOS.y;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float4 batData = UNITY_ACCESS_INSTANCED_PROP(Props, _BatData);
                half3 teamCol = half3(UNITY_ACCESS_INSTANCED_PROP(Props, _InstTeamColor).rgb);
                half3 armorCol = half3(UNITY_ACCESS_INSTANCED_PROP(Props, _InstArmorColor).rgb);

                float2 baseUV = IN.uv;
                float2 ddxUV = ddx(baseUV);
                float2 ddyUV = ddy(baseUV);

                half4 mask, msao;
                half3 alb, nTS;
                if (baseUV.x > 5.0)
                {
                    alb = baseUV.x > 8.0
                        ? SAMPLE_TEXTURE2D_GRAD(_KitKnights,sampler_AllyOutfit,baseUV-float2(9,0),ddxUV,ddyUV).rgb
                        : SAMPLE_TEXTURE2D_GRAD(_KitKingdom,sampler_AllyOutfit,baseUV-float2(6,0),ddxUV,ddyUV).rgb;
                    mask = 0;
                    msao = half4(0,.12,1,0);
                    nTS = half3(0,0,1);
                }
                else if (baseUV.x > 2.0)
                {
                    float2 outfitUV = baseUV - float2(3,0);
                    half ally = UNITY_ACCESS_INSTANCED_PROP(Props, _InstTeamColor).a;
                    alb = ally > .5h
                        ? SAMPLE_TEXTURE2D_GRAD(_AllyOutfit,sampler_AllyOutfit,outfitUV,ddxUV,ddyUV).rgb
                        : SAMPLE_TEXTURE2D_GRAD(_EnemyOutfit,sampler_AllyOutfit,outfitUV,ddxUV,ddyUV).rgb;
                    // Match close-up UniformBody ApplyFactionTint (14% subtle faction dye) so near/far colors match seamlessly.
                    alb = lerp(alb, alb * teamCol, 0.14h);
                    mask = 0;
                    msao = half4(0,.13,1,0);
                    nTS = half3(0,0,1);
                }
                else
                {
                    mask = SAMPLE_TEXTURE2D_GRAD(_MaskMap, sampler_MaskMap, baseUV, ddxUV, ddyUV);
                    float2 sampleUV = baseUV;
                    if (mask.b > 0.5h)
                    {
                        float fi = floor(clamp(batData.y, 0.0, 3.0));
                        sampleUV = baseUV + float2(fmod(fi, 2.0), floor(fi * 0.5)) * 0.25;
                    }
                    alb = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, sampleUV, ddxUV, ddyUV).rgb;
                    msao = SAMPLE_TEXTURE2D_GRAD(_MSAOMap, sampler_MSAOMap, sampleUV, ddxUV, ddyUV);
                    nTS = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, sampleUV, ddxUV, ddyUV), _BumpScale);
                }

                half metallic = saturate(msao.r);
                half smoothness = saturate(msao.g);
                half ao = saturate(msao.b);

                half tintVar = clamp((half)batData.z, 0.80h, 1.20h);
                alb = lerp(alb, alb * teamCol, mask.r);
                alb = lerp(alb, alb * armorCol, mask.g);
                alb *= lerp(1.0h, tintVar, saturate(mask.r + mask.g * 0.65h));

                half mudT = saturate(1.0h - (half)(IN.heightOS / max(_MudHeight, 0.05))) * 0.55h;
                mudT = mudT * mudT;
                alb = lerp(alb, _DirtColor.rgb, mudT * 0.72h);
                smoothness = lerp(smoothness, 0.10h, mudT * 0.8h);
                metallic *= (1.0h - mudT * 0.7h);

                float3 nW = normalize(IN.normalWS);
                float3 tRaw = IN.tangentWS.xyz - nW * dot(IN.tangentWS.xyz, nW);
                float tLen = dot(tRaw, tRaw);
                float3 tW = tLen > 0.0001 ? normalize(tRaw) : (abs(nW.x) < 0.9 ? normalize(cross(nW, float3(1, 0, 0))) : normalize(cross(nW, float3(0, 0, 1))));
                float3 bW = cross(nW, tW) * (IN.tangentWS.w >= 0.0 ? 1.0 : -1.0);
                half3 nWS = normalize(half3(tW * nTS.x + bW * nTS.y + nW * nTS.z));
                half3 vWS = half3(GetWorldSpaceNormalizeViewDir(IN.positionWS));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 lDir = normalize(mainLight.direction);
                half ndl = saturate(dot(nWS, lDir));
                half3 hDir = normalize(lDir + vWS);
                half specPow = exp2(smoothness * 8.0h + 1.0h);
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), alb, metallic);
                half spec = pow(max(saturate(dot(nWS, hDir)), 0.0001h), specPow) * (smoothness * 0.85h);

                half3 rad = mainLight.color * (mainLight.shadowAttenuation * SampleRiverMarchCloudShadow(IN.positionWS));
                half3 col = (alb * (1.0h - metallic * 0.52h) * .52h + F0 * spec) * rad * ndl;
                half3 fill = max(SampleSH(nWS), half3(.18h,.21h,.27h));
                col += fill * alb * (1.0h - metallic * 0.55h) * ao;

                half3 rDir = reflect(-vWS, nWS);
                half3 env = GlossyEnvironmentReflection(rDir, 1.0h - smoothness, ao);
                half3 hemiRefl = lerp(half3(0.18h, 0.16h, 0.13h), half3(0.46h, 0.48h, 0.50h), saturate(rDir.y * 0.5h + 0.5h));
                env = max(env, hemiRefl * ao);
                col += env * F0 * (0.45h + smoothness * 0.85h) * saturate(metallic * 1.4h + 0.08h);

                half fres = pow(max(1.0h - saturate(dot(nWS, vWS)), 0.0001h), (half)max(_RimPower, 1.0));
                col += _RimColor.rgb * (_RimColor.a * fres * saturate(nWS.y * 0.5h + 0.5h) * ao);

                // Pure-white hit-flash emission boost (0.07s sharp decay, FP16-safe)
                half flash = saturate((half)batData.w);
                col = lerp(col, half3(2.35h, 2.35h, 2.35h), flash * 0.86h);
                col += flash * half3(0.45h, 0.45h, 0.48h) * (0.25h + fres * 0.75h);

                col = min(max(col, half3(0.0h, 0.0h, 0.0h)), half3(12.0h, 12.0h, 12.0h));
                col = ApplyRiverMarchFog(col, IN.positionWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
