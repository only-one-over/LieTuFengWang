Shader "RiverMarch/URP_FlowPathLine"
{
    Properties
    {
        _BaseColor ("Line Color", Color) = (0.98, 0.24, 0.18, 0.94)
        _GlowColor ("Dash Edge Color", Color) = (1.00, 0.56, 0.34, 1.0)
        _DashFreq ("Dash Frequency", Range(0.2, 8.0)) = 2.0
        _FlowSpeed ("Flow Speed", Range(0.1, 8.0)) = 2.4
        _DutyCycle ("Dash Duty Cycle", Range(0.15, 0.85)) = 0.56
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+8" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "FlowPathLine"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _GlowColor;
                half _DashFreq;
                half _FlowSpeed;
                half _DutyCycle;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = frac(IN.uv.x * _DashFreq - _Time.y * _FlowSpeed);
                half dash = smoothstep(0.0, 0.08, t) * (1.0 - smoothstep(_DutyCycle - 0.08, _DutyCycle, t));
                half head = smoothstep(_DutyCycle - 0.22, _DutyCycle - 0.04, t) * dash;
                half edgeFade = 1.0h - smoothstep(0.32, 0.5, abs(IN.uv.y - 0.5));
                half alpha = dash * edgeFade * _BaseColor.a * IN.color.a;
                half3 rgb = lerp(_BaseColor.rgb, _GlowColor.rgb, head) * IN.color.rgb;
                return half4(min(rgb, half3(4.0h, 4.0h, 4.0h)), saturate(alpha));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
