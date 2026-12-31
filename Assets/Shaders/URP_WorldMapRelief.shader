Shader "RiverMarch/URP_WorldMapRelief"
{
    Properties
    {
        _GrassAlbedo ("Ground / Grass Albedo", 2D) = "white" {}
        _GrassNormal ("Ground / Grass Normal", 2D) = "bump" {}
        _RockAlbedo ("Cliff / Rock Albedo", 2D) = "white" {}
        _RockNormal ("Cliff / Rock Normal", 2D) = "bump" {}
        _DistanceMask ("Legacy Distance Mask", 2D) = "white" {}
        _RoadDataMap ("WorldRoadDataMap (R=RoadSDF G=Tier B=Plaza A=Water)", 2D) = "white" {}
        _RoadBounds ("Data Bounds (minX, minZ, W, D)", Vector) = (-104, -86, 208, 172)

        _SandShoreColor ("Wet Shore / Bank Sand Color", Color) = (0.76, 0.65, 0.44, 1)
        _RoadCoreColor ("Main Highway Packed Dirt", Color) = (0.74, 0.63, 0.45, 1)
        _DirtRoadColor ("Rural Dirt Road", Color) = (0.62, 0.51, 0.36, 1)
        _RoadShoulderColor ("Road Shoulder Dark Soil", Color) = (0.37, 0.29, 0.20, 1)
        _RoadRutColor ("Main Road Wheel Ruts", Color) = (0.45, 0.36, 0.25, 1)
        _PlazaColor ("City Plaza & Bridge Apron", Color) = (0.60, 0.56, 0.49, 1)

        _WaterLevel ("Water Level Y", Float) = 0.16
        _DetailTile ("Ground Tile Scale", Float) = 0.14
        _RockTile ("Rock Tile Scale", Float) = 0.12
        _TextureMix ("Albedo Texture Strength", Range(0, 1)) = 0.86
        _BumpScale ("Micro-Normal Strength", Range(0, 1.5)) = 1.05
        _FacetStrength ("Low-Poly Facet Crispness", Range(0, 1)) = 0.08
        _MacroVariation ("Macro Meadow Variation", Range(0, 0.35)) = 0.18
        _ShadowTint ("Cool Diorama Shadow Tint", Color) = (0.50, 0.58, 0.78, 1)
        _RimColor ("Highlight Rim Color", Color) = (1.0, 0.96, 0.86, 1)
        _RimStrength ("Rim Strength", Range(0, 0.5)) = 0.08
        _GridOpacity ("Subtle Board Grid", Range(0, 0.15)) = 0.008
        _GridScale ("Board Grid Scale", Float) = 0.08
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
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RiverMarchAtmosphere.hlsl"

            float _GlobalSnow;
            float _StrategicBlend;

            TEXTURE2D(_GrassAlbedo);  SAMPLER(sampler_GrassAlbedo);
            TEXTURE2D(_GrassNormal);  SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_RockAlbedo);   SAMPLER(sampler_RockAlbedo);
            TEXTURE2D(_RockNormal);   SAMPLER(sampler_RockNormal);
            TEXTURE2D(_DistanceMask); SAMPLER(sampler_DistanceMask);
            TEXTURE2D(_RoadDataMap);  SAMPLER(sampler_RoadDataMap);
            TEXTURE2D(_TerritoryMap); SAMPLER(sampler_TerritoryMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _RoadBounds;
                half4 _SandShoreColor;
                half4 _RoadCoreColor;
                half4 _DirtRoadColor;
                half4 _RoadShoulderColor;
                half4 _RoadRutColor;
                half4 _PlazaColor;
                float _WaterLevel;
                float _DetailTile;
                float _RockTile;
                half  _TextureMix;
                half  _BumpScale;
                half  _FacetStrength;
                half  _MacroVariation;
                half4 _ShadowTint;
                half4 _RimColor;
                half  _RimStrength;
                float _GridOpacity;
                float _GridScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : COLOR;
                half   fogFactor  : TEXCOORD2;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half3 SampleGrassDual(float2 xz)
            {
                float2 uvA = xz * _DetailTile;
                float2 rot = float2(xz.x * 0.80 - xz.y * 0.60, xz.x * 0.60 + xz.y * 0.80);
                float2 uvB = rot * (_DetailTile * 2.45) + float2(17.3, 9.1);
                half3 cA = SAMPLE_TEXTURE2D(_GrassAlbedo, sampler_GrassAlbedo, uvA).rgb;
                half3 cB = SAMPLE_TEXTURE2D(_GrassAlbedo, sampler_GrassAlbedo, uvB).rgb;
                return lerp(cA, cB, 0.45h);
            }

            half3 SampleGrassNormalDual(float2 xz)
            {
                float2 uvA = xz * _DetailTile;
                float2 rot = float2(xz.x * 0.80 - xz.y * 0.60, xz.x * 0.60 + xz.y * 0.80);
                float2 uvB = rot * (_DetailTile * 2.45) + float2(17.3, 9.1);
                half3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, uvA), _BumpScale);
                half3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, uvB), _BumpScale * 0.85);
                return normalize(half3(nA.xy + nB.xy, max(nA.z * nB.z, 0.05h)));
            }

            half3 SampleRockTriplanar(float3 posWS, float3 wTri)
            {
                half3 cX = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.zy * _RockTile).rgb;
                half3 cY = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.xz * _RockTile).rgb;
                half3 cZ = SAMPLE_TEXTURE2D(_RockAlbedo, sampler_RockAlbedo, posWS.xy * _RockTile).rgb;
                return cX * (half)wTri.x + cY * (half)wTri.y + cZ * (half)wTri.z;
            }

            half3 SampleRockNormalWS(float3 posWS, float3 nBase, float3 wTri)
            {
                half3 tX = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.zy * _RockTile), _BumpScale * 1.15);
                half3 tY = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.xz * _RockTile), _BumpScale * 1.15);
                half3 tZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, posWS.xy * _RockTile), _BumpScale * 1.15);
                float3 nX = float3(nBase.x, nBase.y + tX.y, nBase.z + tX.x);
                float3 nY = float3(nBase.x + tY.x, nBase.y, nBase.z + tY.y);
                float3 nZ = float3(nBase.x + tZ.x, nBase.y + tZ.y, nBase.z);
                return (half3)normalize(nX * wTri.x + nY * wTri.y + nZ * wTri.z);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;

                float3 flatN = normalize(cross(ddy(posWS), ddx(posWS)));
                float3 nGeo = normalize(IN.normalWS);
                if (dot(flatN, nGeo) < 0.0) flatN = -flatN;
                float3 baseN = normalize(lerp(nGeo, flatN, _FacetStrength * smoothstep(.012, .16, 1.0 - nGeo.y)));

                float3 wTri = pow(max(abs(baseN), float3(0.0001, 0.0001, 0.0001)), 4.0);
                wTri /= max(wTri.x + wTri.y + wTri.z, 0.0001);

                half slopeRock = 1.0h - smoothstep(0.60h, 0.86h, (half)baseN.y);
                half elevRock  = smoothstep(1.35h, 2.55h, (half)posWS.y) * (1.0h - smoothstep(0.84h, 0.96h, (half)baseN.y));
                half rockMask  = saturate(max(slopeRock, elevRock * 0.72h));

                half3 gCol = SampleGrassDual(posWS.xz);
                half3 rCol = SampleRockTriplanar(posWS, wTri);

                half gLum = dot(gCol, half3(0.299h, 0.587h, 0.114h));
                half rLum = dot(rCol, half3(0.299h, 0.587h, 0.114h));
                half gDetail = lerp(1.0h, clamp(gLum * 2.08h, 0.55h, 1.42h), _TextureMix);
                half rDetail = lerp(1.0h, clamp(rLum * 2.18h, 0.50h, 1.44h), min(_TextureMix * 1.15h, 1.0h));

                half3 rawBiome = IN.color.rgb;
                half bLum = dot(rawBiome, half3(0.299h, 0.587h, 0.114h));
                half grassland = smoothstep(.005h, .09h, rawBiome.g - rawBiome.b) *
                    smoothstep(-.035h, .045h, rawBiome.g - rawBiome.r);
                half3 vividBiome = lerp(bLum.xxx, rawBiome, .79h);
                vividBiome = lerp(vividBiome, vividBiome * half3(1.12h, 1.02h, .84h) + half3(.052h, .062h, .013h), grassland);

                half3 grassTexTint = lerp(vividBiome * gDetail, vividBiome * gCol * 2.05h, _TextureMix * 0.10h);
                half3 rockTexTint  = lerp(vividBiome * rDetail, lerp(vividBiome * rDetail, rCol * 1.12h, 0.24h), _TextureMix * 0.72h);
                half3 albedo = lerp(grassTexTint, rockTexTint, rockMask);

                float macroN1 = ValueNoise2D(posWS.xz * 0.032 + float2(3.1, 7.4));
                float macroN2 = ValueNoise2D(posWS.xz * 0.095 - float2(5.2, 2.8));
                half macro = (half)((macroN1 * 0.62 + macroN2 * 0.38) - 0.5) * 2.0h * _MacroVariation;
                // Keep broad meadow and ochre patches legible without another texture sample.
                half dry = smoothstep(.31h, .82h, (half)(macroN2 * .7 + macroN1 * .3));
                albedo *= clamp(1.0h + macro, .80h, 1.20h);
                albedo = lerp(albedo, albedo * half3(1.28h, 1.03h, .87h) + half3(.056h, .016h, .004h),
                    dry * grassland * (1.0h - rockMask));
                albedo += half3(.018h, .024h, .026h) * (1.0h - rockMask);

                // Sample 1024x1024 Linear WorldRoadDataMap (R=Road SDF, G=Tier, B=Plaza/Bridge Apron, A=Water SDF)
                float2 rdUV = saturate((posWS.xz - _RoadBounds.xy) / max(_RoadBounds.zw, float2(1.0, 1.0)));
                half4 rd = SAMPLE_TEXTURE2D(_RoadDataMap, sampler_RoadDataMap, rdUV);
                half roadSdf  = rd.r; // 0 = road center, 1 = >= 3.2m away
                half roadTier = rd.g; // 1.0 = main highway, 0.5 = dirt road
                half plazaM   = rd.b; // 1.0 = settlement plaza / bridgehead approach
                half waterSdf = rd.a; // 0 = water edge, 1 = inland

                // Wet sandy shoreline & riverbank soil transition
                half bankBlend = (1.0h - smoothstep(0.0h, 0.30h, waterSdf)) * smoothstep(0.05h, 0.25h, (half)baseN.y);
                half wetEdge = 1.0h - smoothstep(0.0h, 0.09h, waterSdf);
                half3 bankCol = lerp(_SandShoreColor.rgb, _SandShoreColor.rgb * 0.68h, wetEdge);
                bankCol = lerp(bankCol, half3(.31h, .26h, .132h), .45h);
                albedo = lerp(albedo, bankCol, bankBlend * .65h);

                half shoreWet = 1.0h - smoothstep((half)_WaterLevel, (half)(_WaterLevel + 0.22), (half)posWS.y);
                albedo *= lerp(1.0h, 0.80h, shoreWet * 0.65h);

                // Ground normal before road gravel overlay
                half3 gN = SampleGrassNormalDual(posWS.xz);
                float3 grassNWS = normalize(float3(baseN.x + gN.x, baseN.y, baseN.z + gN.y));
                float3 rockNWS  = (float3)SampleRockNormalWS(posWS, baseN, wTri);
                float3 normalWS = normalize(lerp(grassNWS, rockNWS, rockMask));

                // ---- Integrated Multi-Layer Baked Road Rendering (ZERO floating ribbon / Z-fighting!) ----
                half isMain = smoothstep(0.70h, 0.90h, roadTier);
                float edgeNoise = ValueNoise2D(posWS.xz * 1.35) * 0.65 + ValueNoise2D(posWS.xz * 3.1 + float2(4.2, 8.7)) * 0.35;
                half perturbedRoad = roadSdf + (half)((edgeNoise - 0.5) * 0.049);

                half halfWidthCore = lerp(.094h, .134h, isMain);
                half pixel = min(.06h, max(.008h, fwidth(roadSdf)));
                half halfWidthShoulder = halfWidthCore + .096h + pixel;

                half roadKeep = smoothstep(0.03h, 0.14h, waterSdf); // bridges handle over-water crossings cleanly!
                half shoulderMask = (1.0h - smoothstep(halfWidthCore, halfWidthShoulder, perturbedRoad)) * roadKeep;
                half coreMask     = (1.0h - smoothstep(halfWidthCore * .60h, halfWidthCore + pixel, perturbedRoad)) * roadKeep;

                // High-frequency gravel/sand micro-grain & bump for tactile sunlight sparkle on dirt roads
                float gravelFine = ValueNoise2D(posWS.xz * 11.5);
                float gravelMed  = ValueNoise2D(posWS.xz * 4.8 + float2(9.1, 2.3));
                half gravelDetail = 1.0h - smoothstep(.045h, .21h, (half)length(fwidth(posWS.xz)));
                half gravelTex = (half)lerp(.88, 1.09, lerp(gravelMed, gravelFine, .58h * gravelDetail));

                half3 roadBase = lerp(_DirtRoadColor.rgb, _RoadCoreColor.rgb, isMain) * gravelTex;
                roadBase = lerp(roadBase, half3(.45h, .313h, .169h), .24h);
                // Fade the wagon tracks when the two wheel ruts merge into a single pixel.
                half rutPos = lerp(0.0h, 0.062h, isMain);
                half rutMask = isMain * (1.0h - smoothstep(.0h, .019h + pixel, abs(roadSdf - rutPos))) * coreMask * (1.0h - smoothstep(.018h, .052h, pixel));
                roadBase = lerp(roadBase, _RoadRutColor.rgb * gravelTex, rutMask * .38h);

                // Blend shoulder -> core + city/bridgehead cobblestone plaza apron
                albedo = lerp(albedo, _RoadShoulderColor.rgb * gravelTex, shoulderMask * .39h);
                albedo = lerp(albedo, roadBase, coreMask * 0.96h);
                if (plazaM > 0.02h && waterSdf > 0.04h)
                {
                    half plazaGrain = (half)lerp(0.86, 1.14, ValueNoise2D(posWS.xz * 6.5));
                    albedo = lerp(albedo, _PlazaColor.rgb * plazaGrain, plazaM * 0.68h);
                }

                // Subtle gravel normal perturbation on roads so angled sunlight catches real surface grit!
                half roadNormalWeight = saturate(max(shoulderMask, plazaM * 0.5h));
                roadNormalWeight *= gravelDetail;
                if (roadNormalWeight > 0.02h)
                {
                    float gx = ValueNoise2D(posWS.xz * 10.5 + float2(0.15, 0.0)) - ValueNoise2D(posWS.xz * 10.5 - float2(0.15, 0.0));
                    float gz = ValueNoise2D(posWS.xz * 10.5 + float2(0.0, 0.15)) - ValueNoise2D(posWS.xz * 10.5 - float2(0.0, 0.15));
                    float3 gravelN = normalize(float3(baseN.x - gx * 1.4, baseN.y, baseN.z - gz * 1.4));
                    normalWS = normalize(lerp(normalWS, gravelN, roadNormalWeight * .30h));
                }

                half gSnow = saturate((half)_GlobalSnow);
                if (gSnow > 0.01h)
                {
                    half sMask = smoothstep(0.45h, 0.78h, (half)normalWS.y) * gSnow;
                    albedo = lerp(albedo, half3(0.92h, 0.96h, 1.0h), sMask * 0.80h);
                }

                if (_GridOpacity > 0.001 && posWS.y > _WaterLevel + 0.05)
                {
                    float2 gUv = frac(posWS.xz * _GridScale);
                    float2 gLine = min(gUv, 1.0 - gUv);
                    float gMask = 1.0 - smoothstep(0.0, 0.018, min(gLine.x, gLine.y));
                    albedo = lerp(albedo, albedo * 0.80h + half3(0.06h, 0.06h, 0.05h), (half)(gMask * _GridOpacity));
                }

                // ---- Mount & Blade / Bannerlord Zoom-Out Strategic Realm Map (版图) Overlay ----
                half strat = saturate((half)_StrategicBlend);
                if (strat > 0.005h)
                {
                    half4 terr = SAMPLE_TEXTURE2D(_TerritoryMap, sampler_TerritoryMap, rdUV);
                    half landMask = smoothstep(0.015h, 0.085h, waterSdf) * smoothstep((half)(_WaterLevel - 0.04), (half)(_WaterLevel + 0.08), (half)posWS.y);

                    // Warm antique parchment relief base preserving sculpted ridges & mountain elevation
                    half baseLum = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                    half3 parchment = half3(0.84h, 0.77h, 0.63h) * (0.64h + 0.42h * baseLum);
                    parchment = lerp(parchment, half3(0.56h, 0.51h, 0.43h), rockMask * 0.45h);

                    // Subtle antique atlas longitude/latitude hairlines across the zoomed-out continent
                    float2 atlasUv = frac(posWS.xz * 0.045);
                    float2 atlasLine = min(atlasUv, 1.0 - atlasUv);
                    half atlasGrid = (half)(1.0 - smoothstep(0.0, 0.014, min(atlasLine.x, atlasLine.y)));
                    parchment = lerp(parchment, parchment * 0.82h, atlasGrid * 0.35h);

                    // Rich faction realm wash + inner saturated border band + crisp dark-ink/brass frontier line
                    // terr.a encodes continuous border proximity: 0 = deep interior, 0.15..0.55 = inner edge, >0.55 = frontier line
                    half hasOwner = step(0.02h, terr.r + terr.g + terr.b);
                    half innerBand = smoothstep(0.06h, 0.42h, terr.a) * (1.0h - smoothstep(0.52h, 0.78h, terr.a));
                    half frontierLine = smoothstep(0.50h, 0.78h, terr.a);

                    half3 realmFill = lerp(parchment, terr.rgb * 0.86h + parchment * 0.18h, 0.58h * hasOwner);
                    // Deepen faction color saturation along inner edge of each territory (Bannerlord/EU style!)
                    realmFill = lerp(realmFill, terr.rgb * 0.74h, innerBand * 0.58h * hasOwner);
                    // Bold dark-ink frontier line with warm brass undertone between rival realms
                    half3 frontierCol = half3(0.14h, 0.11h, 0.08h) + terr.rgb * 0.14h;
                    realmFill = lerp(realmFill, frontierCol, frontierLine * 0.88h * hasOwner);

                    // Crisp sepia coastline & major riverbank contour ink stroke
                    half coastInk = (1.0h - smoothstep(0.015h, 0.075h, waterSdf)) * smoothstep(0.0h, 0.02h, waterSdf);
                    realmFill = lerp(realmFill, half3(0.24h, 0.20h, 0.15h), coastInk * 0.58h);

                    // Keep main highways softly etched like ink trade routes on the parchment map
                    half routeInk = coreMask * isMain * 0.32h;
                    realmFill = lerp(realmFill, half3(0.36h, 0.28h, 0.18h), routeInk);

                    albedo = lerp(albedo, realmFill, strat * landMask);
                }

                half ao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ao = lerp(1.0h, GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(IN.positionCS)).indirectAmbientOcclusion, 0.52h);
                #endif

                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                #if defined(_LIGHT_COOKIES)
                    half3 cookieCol = clamp(SampleMainLightCookie(posWS), half3(0.72h, 0.72h, 0.72h), half3(1.0h, 1.0h, 1.0h));
                    mainLight.color *= cookieCol;
                #endif
                half ndlRaw = (half)dot(normalWS, mainLight.direction);
                half wrapNdl = saturate(ndlRaw * 0.72h + 0.28h);
                half toonBlend = smoothstep(-0.06h, 0.22h, ndlRaw) * 0.55h + smoothstep(0.40h, 0.72h, ndlRaw) * 0.45h;
                half litAmt = lerp(wrapNdl, toonBlend, 0.35h);
                half shAtten = lerp(0.48h, 1.0h, mainLight.shadowAttenuation);

                // Even out harsh shadow contrast in zoomed-out strategic atlas mode while keeping 3D relief legible
                litAmt = lerp(litAmt, 0.62h + 0.38h * wrapNdl, strat * 0.58h);
                shAtten = lerp(shAtten, 0.88h, strat * 0.62h);

                half3 litColor = mainLight.color * ((0.20h + litAmt * 0.88h) * shAtten);
                half3 shadowFill = _ShadowTint.rgb * .66h + half3(.035h, .053h, .071h);
                half3 combinedLight = lerp(shadowFill, max(litColor, shadowFill * 0.82h), saturate(wrapNdl * shAtten * 1.15h));
                half3 col = albedo * (combinedLight + half3(.072h, .084h, .104h)) * ao;

                float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
                half rim = pow(max(1.0h - saturate((half)dot(normalWS, viewDir)), 0.0001h), 4.0h) * _RimStrength * saturate(ndlRaw + 0.15h);
                col += _RimColor.rgb * rim * 0.65h;

                if (rockMask > 0.08h)
                {
                    float3 halfVec = normalize(mainLight.direction + viewDir);
                    half spec = pow(max((half)saturate(dot(normalWS, halfVec)), 0.0001h), 24.0h) * 0.06h * rockMask * shAtten;
                    col += mainLight.color * spec;
                }

                col = MixFog(min(col, half3(6.0h, 6.0h, 6.0h)), IN.fogFactor);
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
            half4 frag(V i) : SV_Target { return half4(normalize(i.n), 0); }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
