// D3D9 vertex and pixel constants occupy independent register files.
row_major float4x4 WorldViewProjection : register(c0);
float4 Tint : register(c4);
float4 PixelCenterOffset : register(c5);
float4 UvOffsetScale : register(c0);
float4 Sampling : register(c1); // alpha cutoff, half texel in U/V, atlas flag
sampler2D SourceTexture : register(s0);

struct VertexInput
{
    float3 Position : POSITION;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
};

struct Varyings
{
    float4 Position : POSITION;
    float2 TexCoord : TEXCOORD0;
    float4 Color : TEXCOORD1;
};

Varyings VSMain(VertexInput input)
{
    Varyings output;
    output.Position = mul(float4(input.Position, 1), WorldViewProjection);
    output.Position.xy += PixelCenterOffset.xy * output.Position.w;
    output.TexCoord = input.TexCoord;
    output.Color = input.Color * Tint;
    return output;
}

// c0..c5 hold the regular mesh constants. c6/c7 are reserved for SM2 immediates.
row_major float4x4 Joints[62] : register(c8);

Varyings VSSkinned(VertexInput input, float4 joints : BLENDINDICES0, float4 weights : BLENDWEIGHT0)
{
    float4 rest = float4(input.Position, 1);
    input.Position = mul(rest, Joints[(int)joints.x]).xyz * weights.x
                   + mul(rest, Joints[(int)joints.y]).xyz * weights.y
                   + mul(rest, Joints[(int)joints.z]).xyz * weights.z
                   + mul(rest, Joints[(int)joints.w]).xyz * weights.w;
    return VSMain(input);
}

float4 PSMain(float2 uv : TEXCOORD0, float4 color : TEXCOORD1) : COLOR0
{
    float2 local = clamp(frac(uv) * UvOffsetScale.zw, Sampling.yz, UvOffsetScale.zw - Sampling.yz);
    float2 sampleUv = lerp(uv, UvOffsetScale.xy + local, Sampling.w);
    float4 result = tex2D(SourceTexture, sampleUv) * color;
    clip(result.a - Sampling.x);
    return float4(result.rgb, 1.0);
}
