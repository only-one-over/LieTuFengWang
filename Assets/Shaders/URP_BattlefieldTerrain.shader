Shader "RiverMarch/URP_BattlefieldTerrain"
{
    Properties
    {
        _SplatMap ("Splat Map (R=Dirt G=Grass B=Rock A=Pebble)", 2D) = "green" {}
        _WorldSize ("Terrain World Size", Float) = 200.0
        _PaletteMix ("Painted battlefield", Range(0,1)) = 0
        _WaterLevel ("Water Level Y", Float) = -0.18

        _DirtAlbedo ("Dirt Albedo", 2D) = "white" {}
        _DirtNormal ("Dirt Normal", 2D) = "bump" {}
        _DirtTint ("Dirt Tint", Color) = (0.95, 0.88, 0.78, 1)
        _DirtTile ("Dirt Tile", Float) = 0.22

        _GrassAlbedo ("Grass Albedo", 2D) = "white" {}
        _GrassNormal ("Grass Normal", 2D) = "bump" {}
        _GrassTint ("Grass Tint", Color) = (0.86, 0.88, 0.74, 1)
        _GrassTile ("Grass Tile", Float) = 0.16

        _RockAlbedo ("Rock Albedo", 2D) = "white" {}
        _RockNormal ("Rock Normal", 2D) = "bump" {}
        _RockTint ("Rock Tint", Color) = (0.76, 0.73, 0.69, 1)
        _RockTile ("Rock Tile", Float) = 0.085

        _PebbleAlbedo ("Pebble Albedo", 2D) = "white" {}
        _PebbleNormal ("Pebble Normal", 2D) = "bump" {}
        _PebbleTint ("Pebble Tint", Color) = (0.76, 0.72, 0.64, 1)
        _PebbleTile ("Pebble Tile", Float) = 0.28

        _BumpScale ("Normal Strength", Range(0, 2.5)) = 1.35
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"
            #include "RiverMarchMeadow.hlsl"

            TEXTURE2D(_SplatMap);    SAMPLER(sampler_SplatMap);
            TEXTURE2D(_DirtAlbedo);  SAMPLER(sampler_DirtAlbedo);
            TEXTURE2D(_DirtNormal);  SAMPLER(sampler_DirtNormal);
            TEXTURE2D(_GrassAlbedo); SAMPLER(sampler_GrassAlbedo);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_RockAlbedo);  SAMPLER(sampler_RockAlbedo);
            TEXTURE2D(_RockNormal);  SAMPLER(sampler_RockNormal);
            TEXTURE2D(_PebbleAlbedo);SAMPLER(sampler_PebbleAlbedo);
            TEXTURE2D(_PebbleNormal);SAMPLER(sampler_PebbleNormal);

            // Global weather uniforms driven by WeatherManager
            float _GlobalSnow;
            float _GlobalWetness;

            CBUFFER_START(UnityPerMaterial)
                float _WorldSize;
                float _PaletteMix;
                float _WaterLevel;
                half4 _DirtTint;
                float _DirtTile;
                half4 _GrassTint;
                float _GrassTile;
                half4 _RockTint;
                float _RockTile;
                half4 _PebbleTint;
                float _PebbleTile;
                float _BumpScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half3 meadow      : TEXCOORD3;
                float2 patches    : TEXCOORD4;
                float2 uv         : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.patches = float2(RMNoise(pos.positionWS.xz * .039 + 7), RMNoise(pos.positionWS.xz * .091 - 4));
                OUT.meadow = RMMeadow(pos.positionWS.xz * 3.5, 1-smoothstep(_WaterLevel, _WaterLevel+1.4, pos.positionWS.y));
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half3 SampleTriplanarRock(float3 posWS, float3 absN, float tile)
            {
                half3 cx = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.zy * tile).rgb;
                half3 cy = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.xz * tile).rgb;
                half3 cz = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.xy * tile).rgb;
                float3 w = pow(max(absN, 0.0001), 4.0);
                w /= max(dot(w, 1.0), 0.0001);
                return cx * w.x + cy * w.y + cz * w.z;
            }

            // Proper UDN world-space axis-swizzled triplanar rock normal so steep cliffs catch crisp strata lighting!
            float3 SampleTriplanarRockNormalWS(float3 posWS, float3 nGeo, float tile)
            {
                float3 absN = abs(nGeo);
                half3 tx = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.zy * tile), _BumpScale * 1.15);
                half3 ty = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.xz * tile), _BumpScale * 1.15);
                half3 tz = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.xy * tile), _BumpScale * 1.15);
                float3 sx = float3(tx.z * (nGeo.x >= 0.0 ? 1.0 : -1.0), tx.y, tx.x);
                float3 sy = float3(ty.x, ty.z * (nGeo.y >= 0.0 ? 1.0 : -1.0), ty.y);
                float3 sz = float3(tz.x, tz.y, tz.z * (nGeo.z >= 0.0 ? 1.0 : -1.0));
                float3 w = pow(max(absN, 0.0001), 4.0);
                w /= max(dot(w, 1.0), 0.0001);
                return normalize(sx * w.x + sy * w.y + sz * w.z);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;
                float3 nGeo = normalize(IN.normalWS);
                half4 splat = SAMPLE_TEXTURE2D(_SplatMap, sampler_SplatMap, IN.uv);

                // Dual-scale dirt & grass sampling eliminates far-distance tiling repetition
                float2 uvD1 = posWS.xz * _DirtTile;
                float2 uvD2 = posWS.xz * (_DirtTile * 0.27) + float2(3.7, 1.9);
                half3 cDirt = lerp(
                    SAMPLE_TEXTURE2D(_DirtAlbedo, sampler_DirtAlbedo, uvD1).rgb,
                    SAMPLE_TEXTURE2D(_DirtAlbedo, sampler_DirtAlbedo, uvD2).rgb,
                    0.38) * _DirtTint.rgb;
                half3 nDirt = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uvD1), _BumpScale);

                float2 uvG1 = posWS.xz * _GrassTile;
                float2 uvG2 = float2(posWS.x * .8 - posWS.z * .6, posWS.x * .6 + posWS.z * .8)
                    * (_GrassTile * .36) + float2(8.1, 4.3);
                half3 cGrass = lerp(
                    SAMPLE_TEXTURE2D(_GrassAlbedo, sampler_GrassAlbedo, uvG1).rgb,
                    SAMPLE_TEXTURE2D(_GrassAlbedo, sampler_GrassAlbedo, uvG2).rgb,
                    0.32) * _GrassTint.rgb;
                half3 nGrass = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, uvG1), _BumpScale * .54h);

                half3 cRock = SampleTriplanarRock(posWS, abs(nGeo), _RockTile) * _RockTint.rgb;
                // Subtle horizontal sedimentary rock strata shading across distant cliffs
                half strata = 0.86h + 0.14h * (half)sin(posWS.y * 1.85 + sin(posWS.x * 0.09 + posWS.z * 0.07) * 2.2);
                cRock *= strata;

                float2 uvP = posWS.xz * _PebbleTile;
                half3 cPebble = SAMPLE_TEXTURE2D(_PebbleAlbedo, sampler_PebbleAlbedo, uvP).rgb * _PebbleTint.rgb;
                half3 nPebble = UnpackNormalScale(SAMPLE_TEXTURE2D(_PebbleNormal, sampler_PebbleNormal, uvP), _BumpScale);

                // Height-modulated crisp blending between layers
                half4 h = half4(cDirt.r, cGrass.g, cRock.r, cPebble.r) * 0.35 + 0.1;
                half4 w = max(splat + h * splat, 0.0001);
                w = pow(w, 2.2);
                w /= (w.r + w.g + w.b + w.a);

                half3 albedo = cDirt * w.r + cGrass * w.g + cRock * w.b + cPebble * w.a;

                // Safe world tangent frame for planar layers (dirt, grass, pebble), blended with true world-space rock normal
                float3 refAxis = abs(nGeo.x) < 0.9 ? float3(1.0, 0.0, 0.0) : float3(0.0, 0.0, 1.0);
                float3 tWS = normalize(refAxis - nGeo * dot(nGeo, refAxis));
                // Planar UVs run along +X and +Z.
                float3 bWS = normalize(cross(tWS, nGeo));
                half3 nFlatTS = normalize(nDirt * w.r + nGrass * w.g + nPebble * w.a + half3(0, 0, 0.001h));
                float3 nFlatWS = normalize(tWS * nFlatTS.x + bWS * nFlatTS.y + nGeo * nFlatTS.z);
                float3 nRockWS = SampleTriplanarRockNormalWS(posWS, nGeo, _RockTile);
                float3 normalWS = normalize(lerp(nFlatWS, nRockWS, saturate(w.b)));
                // Grounded cinematic Three Kingdoms palette (no neon spring-emerald!)
                half3 palette = half3(.44,.36,.25) * w.r + half3(.24,.31,.16) * w.g
                              + half3(.34,.33,.31) * w.b + half3(.46,.42,.35) * w.a;
                // Suppress fine grain under the formation while preserving soil, ruts and exposed rock.
                half painted = saturate(_PaletteMix);
                half distant = smoothstep(14.0, 64.0, distance(_WorldSpaceCameraPos, posWS));
                albedo = lerp(albedo, palette, painted * lerp(.10h, .32h, distant));
                half3 meadow = IN.meadow * half3(.81h, .87h, 1.05h) + half3(.006h, .003h, .024h);
                albedo = lerp(albedo, meadow, (.29h + painted * .18h) * w.g);
                normalWS = normalize(lerp(normalWS, nGeo, painted * (.09h + distant * .40h)));

                // Procedural wagon wheel ruts & churned mud track along the central loess road (matches BattleTerrainHeight.SampleRoadCenterX!)
                float roadCenterX = sin((posWS.z + 2.0) * 0.042) * 3.8;
                float roadOff = posWS.x - roadCenterX;
                float inRoad = smoothstep(0.32, 0.78, w.r) * (1.0 - smoothstep(28.0, 48.0, abs(posWS.z)));
                roadOff += (IN.patches.y - .5) * .36 + nDirt.x * .065;
                float rutL = 1.0 - smoothstep(0.08, 0.34, abs(roadOff + 1.18));
                float rutR = 1.0 - smoothstep(0.08, 0.34, abs(roadOff - 1.18));
                float ruts = max(rutL, rutR) * inRoad;
                float centerWear = (1.0 - smoothstep(0.2, 1.5, abs(roadOff))) * inRoad * 0.14;
                albedo *= (1.0 - ruts * 0.28 - centerWear);

                // Multi-octave Petalwake / Ghibli sunlit meadow breakup + synchronized rolling wind-wave sheen
                float m1 = sin(posWS.x * 0.031 + cos(posWS.z * 0.037) * 1.4) * 0.5 + 0.5;
                float m2 = IN.patches.x;
                float m3 = IN.patches.y;
                float patchMix = m1 * 0.52 + m2 * 0.33 + m3 * 0.15;
                float gustPhase = dot(posWS.xz, normalize(float2(0.88, 0.47))) * 0.095 - _Time.y * 1.785;
                float gustWave = smoothstep(0.25, 0.88, sin(gustPhase + sin(posWS.x * 0.04 - posWS.z * 0.05) * 1.6) * 0.5 + 0.5);
                half3 warmMeadow = half3(.99h, .98h, .89h);
                half3 coolHollow = half3(.68h, .83h, .97h);
                half3 dryOchre   = half3(1.02h, .88h, .69h);
                half3 painterlyTint = lerp(coolHollow, warmMeadow, (half)patchMix);
                painterlyTint = lerp(painterlyTint, dryOchre, (half)(smoothstep(0.52, 0.86, m2) * 0.48 * w.g));
                painterlyTint *= (1.0h + (half)(gustWave * 0.08 * w.g));
                // Subtle trampled muddy earth variation even across wide grassy flats
                float mudPatch = smoothstep(0.68, 0.90, m1 * 0.55 + m3 * 0.45) * w.g;
                albedo = lerp(albedo, cDirt * half3(0.86h, 0.78h, 0.66h), (half)(mudPatch * 0.34));
                albedo *= painterlyTint;

                // Darken & gloss damp shoreline riverbanks near water level (plus global rain wetness & wagon ruts)
                float wetness = 1.0 - smoothstep(_WaterLevel - 0.15, _WaterLevel + 0.58, posWS.y);
                wetness = saturate(wetness * (w.a * 1.45 + 0.40) + ruts * 0.22 + saturate(_GlobalWetness) * 0.72);
                half snowAmt = saturate((half)_GlobalSnow);
                half upDot = saturate((half)dot(normalWS, float3(0, 1, 0)));
                half snowMask = smoothstep(lerp(1.02h, 0.36h, snowAmt) - 0.16h, lerp(1.02h, 0.36h, snowAmt) + 0.16h, upDot) * smoothstep(0.01h, 0.18h, snowAmt);
                wetness *= (1.0 - (float)snowMask * 0.9);
                albedo *= lerp(1.0, 0.54, wetness);
                albedo = lerp(albedo, half3(0.92h, 0.95h, 1.0h), snowMask);
                half smoothness = lerp(0.10, 0.78, wetness);
                smoothness = lerp(smoothness, 0.28h, snowMask);

                // SSAO + URP 17 Forward+ cluster light setup
                InputData inputData = (InputData)0;
                inputData.positionWS = posWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                half directAO = 1.0h;
                half indirectAO = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor aoF = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                    directAO = aoF.directAmbientOcclusion;
                    indirectAO = aoF.indirectAmbientOcclusion;
                #endif

                float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
                half cloudSh = SampleRiverMarchCloudShadow(posWS);

                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                half ndlRaw = dot(normalWS, mainLight.direction);
                half ndlToon = smoothstep(0.02h, 0.38h, ndlRaw) * 0.62h + smoothstep(0.42h, 0.82h, ndlRaw) * 0.38h;
                half ndl = lerp(saturate(ndlRaw), ndlToon, 0.55h);
                half mainAtten = mainLight.shadowAttenuation * cloudSh * directAO;
                half3 direct = albedo * mainLight.color * (ndl * mainAtten * 0.85h);

                float3 halfVec = normalize(mainLight.direction + viewDir);
                half spec = pow(max(saturate(dot(normalWS, halfVec)), 0.0001), lerp(14.0, 96.0, smoothness)) * smoothness * 0.45 * mainAtten;
                direct += mainLight.color * spec;

                // Evaluate flickering FireBrazier point lights across Forward+ AND Forward!
                #if defined(_ADDITIONAL_LIGHTS)
                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light al = GetAdditionalLight(lightIndex, posWS);
                        half andl = saturate(dot(normalWS, al.direction));
                        half3 arad = al.color * (al.distanceAttenuation * al.shadowAttenuation);
                        direct += albedo * arad * andl;
                        float3 ah = normalize(al.direction + viewDir);
                        half aspec = pow(max(saturate(dot(normalWS, ah)), 0.0001), lerp(14.0, 64.0, smoothness)) * smoothness * 0.35;
                        direct += arad * aspec * andl;
                    LIGHT_LOOP_END
                #endif

                // Grounded mineral slate shadow fill (deep rich contrast, zero pastel washout)
                half3 skyTint = lerp(half3(0.46h, 0.54h, 0.64h), half3(0.98h, 0.95h, 0.86h), (ndl * mainAtten) * 0.68h + 0.32h);
                half3 ambient = SampleSH(normalWS) * albedo * skyTint * indirectAO * 0.76h;
                if (wetness > 0.02)
                {
                    half3 refl = GlossyEnvironmentReflection(reflect(-viewDir, normalWS), 1.0 - smoothness, indirectAO);
                    ambient = lerp(ambient, refl * 0.60, wetness * 0.38);
                }

                half3 col = min(direct + ambient, half3(12.0, 12.0, 12.0));
                col = ApplyRiverMarchFog(col, posWS);
                return half4(col, 1.0);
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
            half4 frag(V i) : SV_Target { return half4(NormalizeNormalPerPixel(i.n), 0); }
            ENDHLSL
        }
    }
}
