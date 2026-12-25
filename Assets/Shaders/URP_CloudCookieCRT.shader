Shader "RiverMarch/URP_CloudCookieCRT"
{
    Properties
    {
        _Cloud_Texture ("Cloud Mask", 2D) = "black" {}
        _Speed ("Drift Speed (XY)", Vector) = (0.009, 0.0035, 0, 0)
        _ShadowStrength ("Shadow Darkening (0.15-0.25)", Range(0, 0.5)) = 0.21
    }

    SubShader
    {
        Lighting Off
        Blend One Zero

        Pass
        {
            Name "Update"
            CGPROGRAM
            #include "UnityCustomRenderTexture.cginc"
            #pragma vertex CustomRenderTextureVertexShader
            #pragma fragment frag
            #pragma target 3.0

            sampler2D _Cloud_Texture;
            float4 _Speed;
            float _ShadowStrength;

            float4 frag(v2f_customrendertexture IN) : SV_Target
            {
                float2 uv = IN.localTexcoord.xy;
                float t = _Time.y;
                float2 uv1 = uv + _Speed.xy * t;
                float2 uv2 = uv * 1.45 - _Speed.yx * (t * 0.65) + float2(0.37, 0.19);

                float c1 = tex2D(_Cloud_Texture, uv1).r;
                float c2 = tex2D(_Cloud_Texture, uv2).r;
                float cloud = saturate(c1 * 0.68 + c2 * 0.32);

                // Smooth organic cloud patches: open sunlit sky = 1.0, cloud core = 1.0 - _ShadowStrength (~0.81)
                float patchMask = smoothstep(0.34, 0.74, cloud);
                float lightVal = lerp(1.0, 1.0 - _ShadowStrength, patchMask);
                return float4(lightVal, lightVal, lightVal, lightVal);
            }
            ENDCG
        }
    }
}
