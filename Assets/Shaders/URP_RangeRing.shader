Shader "RiverMarch/URP_RangeRing"
{
    Properties
    {
        _OuterColor ("Outer Range Color", Color) = (0.18, 0.86, 0.36, 0.36)
        _OuterBorderColor ("Outer Border Color", Color) = (0.22, 1.00, 0.42, 0.88)
        _BlindColor ("Blind Zone Color", Color) = (0.94, 0.22, 0.18, 0.38)
        _BlindBorderColor ("Blind Border Color", Color) = (1.00, 0.28, 0.22, 0.90)
        _BlindRatio ("Blind Radius Ratio", Range(0, 0.9)) = 0.2
        _BorderWidth ("Border Width (UV)", Range(0.002, 0.05)) = 0.014
        _PulseSpeed ("Pulse Speed", Range(0, 6)) = 2.0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "RangeRing"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OuterColor;
                half4 _OuterBorderColor;
                half4 _BlindColor;
                half4 _BlindBorderColor;
                half _BlindRatio;
                half _BorderWidth;
                half _PulseSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv * 2.0 - 1.0;
                float d = length(p);
                float fw = max(fwidth(d), 0.002);

                // Outside unit circle -> discard softly
                half outerMask = 1.0h - smoothstep(1.0 - fw, 1.0 + fw, d);
                if (outerMask <= 0.001h) return half4(0, 0, 0, 0);

                half pulse = 0.88h + 0.12h * (half)sin(_Time.y * _PulseSpeed);
                half outerBorder = smoothstep(1.0 - _BorderWidth - fw, 1.0 - _BorderWidth + fw, d) * outerMask;

                half4 col = _OuterColor;
                col.a *= pulse * outerMask;
                col = lerp(col, _OuterBorderColor, outerBorder);

                if (_BlindRatio > 0.005h)
                {
                    half bMask = 1.0h - smoothstep(_BlindRatio - fw, _BlindRatio + fw, d);
                    half bBorder = smoothstep(_BlindRatio - _BorderWidth * 0.85 - fw, _BlindRatio - _BorderWidth * 0.85 + fw, d) * bMask;
                    half4 bCol = lerp(_BlindColor, _BlindBorderColor, bBorder);
                    col = lerp(col, bCol, bMask);
                }

                col.rgb = min(col.rgb, half3(4.0h, 4.0h, 4.0h));
                return col;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
