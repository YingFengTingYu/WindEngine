Texture2D _MainTex;
SamplerState sampler_MainTex;
float4x4 _WindProjection;
float4 _WindConstants[16];
struct WindVertexData { float3 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
struct WindVaryings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
WindVaryings WindVertex(WindVertexData v)
{
    WindVaryings o;
    o.position = mul(_WindProjection, float4(v.position, 1));
    o.uv = v.uv;
    o.color = v.color;
    return o;
}
