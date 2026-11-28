Texture2D SourceTexture : register(t0);
SamplerState SourceSampler : register(s0);

cbuffer MeshConstants : register(b0)
{
    row_major float4x4 WorldViewProjection;
    float4 Tint;
    float4 UvOffsetScale;
    float4 Sampling; // alpha cutoff, half texel in U/V, atlas view flag
};

struct VertexInput
{
    float3 Position : POSITION;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
};

struct PixelInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
};

PixelInput VSMain(VertexInput input)
{
    PixelInput output;
    output.Position = mul(float4(input.Position, 1.0), WorldViewProjection);
    output.TexCoord = input.TexCoord;
    output.Color = input.Color * Tint;
    return output;
}

float4 PSMain(PixelInput input) : SV_Target
{
    float4 texel;
    if (Sampling.w > 0.5)
    {
        // Atlas pages have no periodic gutter or isolated mip chain for arbitrary image views.
        float2 local = clamp(frac(input.TexCoord) * UvOffsetScale.zw, Sampling.yz, UvOffsetScale.zw - Sampling.yz);
        texel = SourceTexture.SampleLevel(SourceSampler, UvOffsetScale.xy + local, 0);
    }
    else
    {
        texel = SourceTexture.Sample(SourceSampler, input.TexCoord);
    }
    float4 color = texel * input.Color;
    if (color.a < Sampling.x) discard;
    return float4(color.rgb, 1.0);
}

cbuffer MeshPalette : register(b1)
{
    row_major float4x4 Joints[256];
};

PixelInput VSSkinned(VertexInput input, uint4 joints : BLENDINDICES, float4 weights : BLENDWEIGHT)
{
    float4 rest = float4(input.Position, 1.0);
    input.Position = mul(rest, Joints[joints.x]).xyz * weights.x
                   + mul(rest, Joints[joints.y]).xyz * weights.y
                   + mul(rest, Joints[joints.z]).xyz * weights.z
                   + mul(rest, Joints[joints.w]).xyz * weights.w;
    return VSMain(input);
}
