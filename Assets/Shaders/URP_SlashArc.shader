Shader "RiverMarch/URP_SlashArc"
{
    Properties
    {
        [HDR] _CoreColor ("Core Hot Color", Color) = (2.6, 2.2, 1.5, 1)
        [HDR] _EdgeColor ("Edge Accent Color", Color) = (1.6, 0.72, 0.18, 1)
        _Progress ("Sweep Progress", Range(0, 1)) = 0.45
        _ArcWidth ("Arc Window Width", Range(0.15, 0.95)) = 0.52
        _Alpha ("Opacity", Range(0, 1)) = 1.0
        _FlipDir ("Flip Sweep Direction", Float) = 0.0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+80" "RenderPipeline"="UniversalPipeline" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "SlashArc"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _EdgeColor;
                float _Progress;
                float _ArcWidth;
                float _Alpha;
                float _FlipDir;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0; // u = along arc [0..1], v = inner (0) -> outer sharp edge (1)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float u = _FlipDir > 0.5 ? (1.0 - IN.uv.x) : IN.uv.x;
                float v = saturate(IN.uv.y);

                // Leading edge zips swiftly ahead; trailing edge dissolves with wispy ink/flame noise
                float head = saturate(_Progress * 1.48 + 0.04);
                float tail = saturate((_Progress - (1.0 - _ArcWidth) * 0.35) * 1.38 - _ArcWidth * 0.25);

                float n1 = ValueNoise(float2(u * 9.0 - _Progress * 4.5, v * 5.0 + 1.3));
                float n2 = ValueNoise(float2(u * 21.0 - _Progress * 9.0, v * 11.0 - 2.1));
                float streak = n1 * 0.65 + n2 * 0.35;

                // Crisp razor leading tip + noise-torn trailing tail
                float leadMask = 1.0 - smoothstep(head - 0.09, head + 0.02, u);
                float tailDissolve = smoothstep(tail - 0.14, tail + 0.22, u + (streak - 0.5) * 0.28 * (1.0 - v * 0.55));
                float arcEnv = sin(saturate(IN.uv.x) * 3.14159265);
                float tipTaper = pow(max(arcEnv, 0.0001), 0.45);

                // Radial crescent profile: sharp glowing outer blade edge, soft feathered inner wake
                float outerEdge = smoothstep(0.58, 0.96, v) * (1.0 - smoothstep(0.96, 1.0, v));
                float coreBand = smoothstep(0.74, 0.94, v) * (1.0 - smoothstep(0.95, 1.0, v));
                float bodyWake = smoothstep(0.04 + (1.0 - tipTaper) * 0.45, 0.78, v) * (0.45 + 0.55 * streak);

                float shape = saturate(bodyWake * 0.72 + outerEdge * 0.95) * leadMask * tailDissolve * tipTaper;

                // Incandescent head boost
                float headGlow = exp(-pow(max(head - u, 0.0) / 0.14, 2.0)) * outerEdge;
                half coreMix = (half)saturate(coreBand * 0.92 + headGlow * 0.85);
                half3 col = lerp(_EdgeColor.rgb, _CoreColor.rgb, coreMix);
                col += _CoreColor.rgb * (half)(headGlow * 0.9);
                col = min(col, half3(8.0h, 8.0h, 8.0h)); // FP16 mobile HDR clamp

                // Overall fade-out toward end of lifetime
                float fadeOut = 1.0 - smoothstep(0.66, 1.0, _Progress);
                half alpha = (half)saturate(shape * fadeOut * _Alpha);
                return half4(col * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
