Shader "WindEngine/Present"
{
    SubShader
    {
        Pass
        {
            Cull Off ZTest Always ZWrite Off Blend Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            Texture2D _MainTex;
            SamplerState sampler_MainTex;
            float _WindClipY;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vertex(uint id : SV_VertexID)
            {
                Varyings output;
                output.uv = float2((id << 1) & 2, id & 2);
                output.position = float4(output.uv * 2 - 1, 0, 1);
                output.position.y *= _WindClipY;
                return output;
            }
            float4 Fragment(Varyings i) : SV_Target { return _MainTex.Sample(sampler_MainTex, i.uv); }
            ENDHLSL
        }
    }
}
