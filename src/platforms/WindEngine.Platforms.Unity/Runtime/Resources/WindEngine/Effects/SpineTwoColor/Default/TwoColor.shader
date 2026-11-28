Shader "WindEngine/SpineTwoColor"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _WindSrc ("Source", Float) = 1
        [HideInInspector] _WindDst ("Destination", Float) = 10
        [HideInInspector] _WindSrcA ("Alpha source", Float) = 1
        [HideInInspector] _WindDstA ("Alpha destination", Float) = 10
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend [_WindSrc] [_WindDst], [_WindSrcA] [_WindDstA]
            HLSLPROGRAM
            #pragma vertex WindVertex
            #pragma fragment WindFragment
            #include "Packages/com.windengine.host/Runtime/WindBatch.hlsl"
            float4 WindFragment(WindVaryings i) : SV_Target
            {
                float4 texel = _MainTex.Sample(sampler_MainTex, i.uv);
                return float4((texel.a - texel.rgb) * _WindConstants[0].rgb + texel.rgb * i.color.rgb, texel.a * i.color.a);
            }
            ENDHLSL
        }
    }
}
