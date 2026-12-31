Shader "RiverMarch/URP_WindGrass"
{
    Properties
    {
        _BaseColor ("Root Color (Matches Terrain)", Color) = (0.14, 0.21, 0.09, 1)
        _TipColor ("Tip Color (Olive Meadow)", Color) = (0.28, 0.36, 0.16, 1)
        _DryTipColor ("Tip Color (Dry Autumn Straw)", Color) = (0.48, 0.43, 0.24, 1)
        _WindStrength ("Wind Strength", Float) = 0.34
        _WindSpeed ("Wind Speed", Float) = 2.2
        _FadeStart ("Fade Start Distance", Float) = 55.0
        _FadeEnd ("Fade End Distance", Float) = 130.0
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
            #include "RiverMarchMeadow.hlsl"

            float4 _HeroWakePos; // xyz = world pos, w = wake radius
            float4 _HeroWakeVel; // xyz = planar velocity, w = normalized speed
            float  _GlobalSnow;
            float  _GlobalWindStrength;
            float4 _GlobalWindDir;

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
                float  gustWave   : TEXCOORD3;
                float  flowerSeed : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posOS = IN.positionOS.xyz;
                // The instance transform already contains the clump footprint.
                float3 pivotWS = TransformObjectToWorld(float3(0, 0, 0));
                float dist = distance(pivotWS, _WorldSpaceCameraPos);
                float fadeScale = 1.0 - smoothstep(_FadeStart, _FadeEnd, dist);
                posOS.y *= fadeScale;

                float h = saturate(IN.color.r) * fadeScale;
                float3 posWS = TransformObjectToWorld(posOS);

                // Sweeping Petalwake / Ghibli wind-gust waves rolling across the flower meadow
                float2 wDir = dot(_GlobalWindDir.xz, _GlobalWindDir.xz) > 0.01 ? normalize(_GlobalWindDir.xz) : normalize(float2(0.88, 0.47));
                float windMult = _GlobalWindStrength > 0.01 ? clamp(_GlobalWindStrength * 0.32, 0.70, 2.2) : 1.0;
                float gust = RMGust(pivotWS.xz, wDir, _Time.y * _WindSpeed * .12);

                float flutterPhase = pivotWS.x * 0.25 + pivotWS.z * 0.19 + _Time.y * (_WindSpeed * 1.35);
                float sway = (sin(flutterPhase) * 0.34 + gust * 0.96) * _WindStrength * windMult * (h * h);
                posWS.xz += wDir * sway;
                posWS.y -= abs(sway) * 0.20 * h;

                // Petalwake interactive wake: part & lay grass outward around the galloping hero/horse
                if (_HeroWakePos.w > 0.05)
                {
                    float2 toBlade = pivotWS.xz - _HeroWakePos.xz;
                    float dWake = length(toBlade);
                    float radius = _HeroWakePos.w;
                    if (dWake < radius && dWake > 0.001)
                    {
                        float wakeAmt = 1.0 - smoothstep(0.15, radius, dWake);
                        wakeAmt = wakeAmt * wakeAmt;
                        float2 pushDir = normalize(toBlade + _HeroWakeVel.xz * 0.35);
                        float pushMag = wakeAmt * (0.55 + 0.36 * _HeroWakeVel.w) * (h * h);
                        posWS.xz += pushDir * pushMag;
                        posWS.y -= pushMag * 0.50;
                    }
                }

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.height01 = h;
                OUT.patchVar = sin(pivotWS.x * 0.075 + cos(pivotWS.z * 0.085) * 1.4) * 0.5 + 0.5;
                OUT.gustWave = gust;
                OUT.flowerSeed = frac(sin(dot(floor(pivotWS.xz * 2.2), float2(12.9898, 78.233))) * 43758.5453);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Seamless root-to-tip Ghibli meadow gradient (matches terrain green at root -> zero black gaps!)
                half h = (half)IN.height01;
                half3 tip = lerp(_TipColor.rgb, _DryTipColor.rgb, saturate((half)IN.patchVar * 0.52h + (half)IN.gustWave * 0.48h));
                half3 albedo = lerp(_BaseColor.rgb, tip, smoothstep(0.05h, 0.92h, h));

                // Sparse muted wildflower & wheat tips (~8% instead of bright anime sakura meadows)
                half fSeed = (half)IN.flowerSeed;
                if (fSeed > 0.92h && h > 0.68h)
                {
                    half bloomT = smoothstep(0.68h, 0.90h, h);
                    half3 flowerCol = fSeed > 0.97h ? half3(0.76h, 0.70h, 0.56h)   // Dry reed cream
                                    : (fSeed > 0.94h ? half3(0.68h, 0.58h, 0.30h)  // Muted ochre
                                                     : half3(0.58h, 0.58h, 0.48h));// Sage seed head
                    albedo = lerp(albedo, flowerCol, bloomT * 0.78h);
                }

                // Subtle wind-wave sheen
                albedo *= (1.0h + (half)IN.gustWave * 0.10h * h);

                half snowAmt = saturate((half)_GlobalSnow);
                if (snowAmt > 0.01h)
                {
                    albedo = lerp(albedo, half3(0.86h, 0.89h, 0.92h), snowAmt * (0.45h + 0.50h * h));
                }

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half atten = mainLight.shadowAttenuation * SampleRiverMarchCloudShadow(IN.positionWS);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half ndl = saturate(mainLight.direction.y * 0.72 + 0.30);
                half backlight = pow(max((half)saturate(dot(viewDir, -mainLight.direction)), 0.0001h), 2.4h) * h * 0.42h;
                // Grounded dark roots so tufts sit solidly inside the soil with natural depth!
                half ao = lerp(.68h, .97h, h);
                albedo += half3(.026h, .030h, .015h) * (1.0h - .68h * h);
                albedo *= .86h + .22h * fSeed;
                half3 earthShadow = lerp(half3(0.38h, 0.44h, 0.50h), half3(0.96h, 0.92h, 0.82h), atten * 0.70h + 0.30h);

                half3 col = albedo * (mainLight.color * (ndl * atten + backlight * atten) * 0.78h + earthShadow * 0.46h) * ao;
                col = ApplyRiverMarchFog(min(col, half3(12.0h, 12.0h, 12.0h)), IN.positionWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
