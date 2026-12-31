Shader "RiverMarch/URP_BakedFlowWater"
{
    Properties
    {
        _WaterDataMap ("Baked Flow+SDF Map (Linear RGBA)", 2D) = "bump" {}
        _NormalMap ("Ripple Normal Map", 2D) = "bump" {}
        _CausticsTex ("Caustics / Noise Tex", 2D) = "black" {}
        _NoiseTex ("Phase Jitter & Foam Noise", 2D) = "gray" {}

        _WaterDataBounds ("Data Bounds (minX, minZ, W, D)", Vector) = (-104, -86, 208, 172)
        _ShallowColor ("Shallow Tiffany Aqua", Color) = (0.14, 0.74, 0.80, 1)
        _DeepColor ("Calm Sea Blue Deep", Color) = (0.05, 0.34, 0.64, 1)
        _FoamColor ("Cartoon White Foam", Color) = (0.96, 0.99, 1.0, 1)
        _SkyReflColor ("Fresnel Sky Reflection", Color) = (0.38, 0.72, 0.94, 1)

        _FlowSpeed ("Flow Speed (Cycle/s)", Range(0.05, 1.5)) = 0.42
        _FlowStrength ("Flow UV Distortion", Range(0.05, 1.5)) = 0.55
        _WaveTile ("Ripple World Tile", Float) = 0.24
        _WaveFreq ("Shore Wave Frequency", Float) = 24.0
        _WaveSpeed ("Shore Wave Speed", Float) = 3.2
        _FoamThreshold ("Shore & Pier Foam Width", Range(0.05, 0.65)) = 0.28
        _CausticsScale ("Caustics Tile", Float) = 0.32
        _CausticsStrength ("Caustics Strength", Range(0, 0.8)) = 0.26
        _LodStartDist ("Detail LOD Fade Start", Float) = 75.0
        _LodEndDist ("Detail LOD Fade End", Float) = 165.0
    }

    SubShader
    {
        // Pure single-pass fragment-driven water: ZERO _CameraDepthTexture dependency, 100% SRP Batcher compatible!
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_WaterDataMap); SAMPLER(sampler_WaterDataMap);
            TEXTURE2D(_NormalMap);    SAMPLER(sampler_NormalMap);
            TEXTURE2D(_CausticsTex);  SAMPLER(sampler_CausticsTex);
            TEXTURE2D(_NoiseTex);     SAMPLER(sampler_NoiseTex);

            // Global dynamic ripple array (kept OUTSIDE UnityPerMaterial to preserve SRP Batcher compatibility!)
            float4 _RipplePoints[8]; // xy = world XZ, z = trigger time, w = strength
            int _RippleCount;
            float _StrategicBlend;

            CBUFFER_START(UnityPerMaterial)
                float4 _WaterDataBounds;
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                half4 _SkyReflColor;
                float _FlowSpeed;
                float _FlowStrength;
                float _WaveTile;
                float _WaveFreq;
                float _WaveSpeed;
                half  _FoamThreshold;
                float _CausticsScale;
                half  _CausticsStrength;
                float _LodStartDist;
                float _LodEndDist;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half   fogFactor  : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;
                float t = _Time.y;

                // Distance-based LOD (fades caustics & secondary flow tap when zoomed out -> zero moiré & cheaper ALU!)
                float camDist = length(_WorldSpaceCameraPos - posWS);
                half lodDetail = 1.0h - smoothstep((half)_LodStartDist, (half)_LodEndDist, (half)camDist);

                // Sample offline-baked 1024x1024 Linear RGBA32 WorldWaterDataMap
                float2 dataUV = saturate((posWS.xz - _WaterDataBounds.xy) / max(_WaterDataBounds.zw, float2(1.0, 1.0)));
                half4 waterData = SAMPLE_TEXTURE2D(_WaterDataMap, sampler_WaterDataMap, dataUV);

                half shoreSdf = waterData.b; // 0 = shore, 1 = deep water
                // Pier masks include old bridge footprints. Restrict wakes to the bank so
                // detached square patches cannot appear over deep water.
                half pierWake = (1.0h - smoothstep(.03h, .26h, waterData.a)) * (1.0h - smoothstep(.08h, .32h, shoreSdf));
                half edgeSdf = shoreSdf;

                // Decode river tangent flow vector from RG; zero-magnitude in lakes/open sea
                float2 flowDir = (float2)waterData.rg * 2.0 - 1.0;
                float flowLen = length(flowDir);
                bool inRiver = flowLen > 0.08;
                float2 nFlowDir = inRiver ? (flowDir / flowLen) : float2(1.0, 0.0);

                // Low-freq spatial phase jitter eliminates synchronized texture pulsing along rivers
                float jitter = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, posWS.xz * 0.055).r * 0.75;
                float phase0 = frac(t * _FlowSpeed + jitter);
                float phase1 = frac(t * _FlowSpeed + jitter + 0.5);
                float dualBlend = abs(2.0 * phase0 - 1.0);

                // Advect a fixed world projection. Rotating the projection about the map origin
                // stretched the ripples at bends and made bridge crossings shimmer.
                float2 baseUv = posWS.xz * _WaveTile;
                float2 drift = lerp(float2(.18, .24), nFlowDir, smoothstep(.08, .55, flowLen)) * _FlowStrength;
                float2 flowUv0 = baseUv - phase0 * drift;
                float2 flowUv1 = baseUv - phase1 * drift + float2(.37, .61);
                half3 normalTS = half3(0, 0, 1);
                if (lodDetail > 0.05h)
                {
                    half3 n0 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, flowUv0), .58);
                    half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, flowUv1), .58);
                    normalTS.xy = lerp(n0.xy, n1.xy, (half)dualBlend) * lodDetail;
                }

                // Dual-phase foam/flow streak noise aligned with river tangent
                float foamN0 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, flowUv0 * 0.85).r;
                float foamN1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, flowUv1 * 0.85).r;
                half flowNoise = (half)lerp(foamN0, foamN1, dualBlend);

                // Water depth gradient (Tiffany aqua shallows -> calm sea blue deep)
                half depthCurve = smoothstep(0.0h, .86h, shoreSdf + (flowNoise - .5h) * .075h);
                half3 shallows = lerp(_ShallowColor.rgb, half3(.145h, .343h, .253h), .79h);
                half3 channel = lerp(_DeepColor.rgb, half3(.027h, .121h, .173h), .84h);
                half3 baseCol = lerp(shallows, channel, depthCurve);
                baseCol *= .88h + .24h * flowNoise + .06h * (half)jitter;

                // Shallow-water dual-scrolling cartoon caustics (automatically faded out at far overview LOD!)
                if (lodDetail > 0.05h && shoreSdf < 0.72h)
                {
                    float2 cUvA = baseUv * _CausticsScale + float2(-t * _FlowSpeed * 0.38, t * 0.05);
                    float2 cUvB = posWS.xz * (_CausticsScale * 0.72) + float2(t * 0.04, -t * 0.06);
                    half cA = SAMPLE_TEXTURE2D(_CausticsTex, sampler_CausticsTex, cUvA).r;
                    half cB = SAMPLE_TEXTURE2D(_CausticsTex, sampler_CausticsTex, cUvB).r;
                    half shallowMask = pow(max(1.0h - shoreSdf, 0.0001h), 1.8h);
                    half caust = smoothstep(0.46h, 0.82h, min(cA, cB) * 1.45h) * shallowMask * lodDetail;
                    baseCol += half3(.24h, .39h, .36h) * (caust * _CausticsStrength);
                }

                // Break up the contact rim and fade narrow details in the overview.
                half edgeNoise = (flowNoise - 0.5h) * 0.09h;
                half perturbedEdge = edgeSdf + edgeNoise;
                float shoreWave = sin((float)perturbedEdge * _WaveFreq - t * _WaveSpeed) * 0.5 + 0.5;
                half thinContact = (1.0h - smoothstep(.0h, .065h, max(.0h, perturbedEdge))) *
                    smoothstep(.24h, .72h, flowNoise + (half)jitter * .25h);
                half breathingRing = (1.0h - smoothstep(0.0h, _FoamThreshold, perturbedEdge))
                                   * smoothstep(0.48h, 0.74h, (half)shoreWave * (0.65h + 0.55h * flowNoise));
                // Delicate stretched flow highlights strictly inside flowing rivers (never wide white patches!)
                half flowStreak = inRiver
                    ? smoothstep(0.72h, 0.88h, flowNoise * (0.60h + 0.40h * saturate(normalTS.y + 0.5h))) * 0.22h * smoothstep(0.06h, 0.30h, edgeSdf) * lodDetail
                    : 0.0h;

                half foamMask = saturate((thinContact * .35h + breathingRing * .16h + pierWake * .14h)
                    * (.56h + .44h * lodDetail) + flowStreak * .52h);

                // Module 3: Local expanding dynamic ripples (ship docking / troop bridge crossing)
                half rippleFoam = 0.0h;
                for (int ri = 0; ri < 8; ri++)
                {
                    if (ri >= _RippleCount) break;
                    float4 rp = _RipplePoints[ri];
                    float age = t - rp.z;
                    if (age >= 0.0 && age < 2.6)
                    {
                        float dist = length(posWS.xz - rp.xy);
                        float ringR = age * 2.1;
                        float ring = 1.0 - smoothstep(0.0, 0.38, abs(dist - ringR));
                        float fade = (1.0 - age / 2.6) * rp.w;
                        rippleFoam += (half)(ring * fade);
                        if (dist > 0.01)
                        {
                            float2 dir = (posWS.xz - rp.xy) / dist;
                            normalTS.xy += (half2)(dir * ring * fade * 0.35);
                        }
                    }
                }
                foamMask = saturate(foamMask + rippleFoam * 0.85h);
                baseCol = lerp(baseCol, _FoamColor.rgb * half3(.81h, .89h, .84h), foamMask);

                // Lighting + Cloud Shadow Cookie + Schlick Fresnel Sky Reflection
                float3 normalWS = normalize(float3(normalTS.x, 1.0, normalTS.y));
                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                #if defined(_LIGHT_COOKIES)
                    half3 cookieCol = clamp(SampleMainLightCookie(posWS), half3(0.76h, 0.76h, 0.76h), half3(1.0h, 1.0h, 1.0h));
                    mainLight.color *= cookieCol;
                #endif

                float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
                float3 halfVec = normalize(mainLight.direction + viewDir);
                half ndl = saturate((half)dot(normalWS, mainLight.direction));
                half ndv = saturate((half)dot(normalWS, viewDir));
                half fresnel = 0.04h + 0.96h * pow(max(1.0h - ndv, 0.0001h), 5.0h);
                half spec = pow(max((half)saturate(dot(normalWS, halfVec)), 0.0001h), 78.0h) * .38h;

                half shadowMul = lerp(0.84h, 1.0h, saturate(mainLight.shadowAttenuation));
                half3 col = baseCol * (mainLight.color * (0.74h + 0.26h * ndl) * shadowMul * 0.90h + half3(0.14h, 0.18h, 0.24h));
                col = lerp(col, _SkyReflColor.rgb, saturate(.08h + fresnel * .37h + normalTS.y * .22h));
                col += mainLight.color * spec * mainLight.shadowAttenuation;

                // Harmonize ocean & rivers into antique cartographic slate-teal in zoomed-out strategic realm view
                half strat = saturate((half)_StrategicBlend);
                if (strat > 0.005h)
                {
                    half3 atlasSea = lerp(half3(0.24h, 0.37h, 0.42h), half3(0.12h, 0.21h, 0.28h), depthCurve);
                    half coastHighlight = (1.0h - smoothstep(0.0h, 0.12h, shoreSdf)) * 0.16h;
                    atlasSea += half3(0.16h, 0.14h, 0.10h) * coastHighlight;
                    col = lerp(col, atlasSea, strat * 0.68h);
                }

                col = MixFog(min(col, half3(5.0h, 5.0h, 5.0h)), IN.fogFactor);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
