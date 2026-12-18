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
    float3 Additive : NORMAL;
};

struct PixelInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
    float3 Emission : TEXCOORD2;
};

PixelInput VSMain(VertexInput input)
{
    PixelInput output;
    output.Position = mul(float4(input.Position, 1.0), WorldViewProjection);
    output.TexCoord = input.TexCoord;
    bool prepared = Tint.a <= -1.0;
    output.Color = input.Color * float4(Tint.rgb, prepared ? -1.0 - Tint.a : Tint.a);
    output.Emission = prepared ? input.Additive : float3(0, 0, 0);
    return output;
}

float4 PSMain(PixelInput input) : SV_Target
{
    float4 texel;
    if (Sampling.w > 0.5)
    {
        // Atlas pages have no periodic gutter or isolated mip chain for arbitrary image views.
        float2 local = clamp(frac(input.TexCoord) * UvOffsetScale.zw, Sampling.yz, UvOffsetScale.zw - Sampling.yz);
#ifdef WIND_LEVEL_9
        // Downlevel pixel shaders lack SampleLevel. Bias the atlas sample to its base level.
        texel = SourceTexture.SampleBias(SourceSampler, UvOffsetScale.xy + local, -16.0);
#else
        texel = SourceTexture.SampleLevel(SourceSampler, UvOffsetScale.xy + local, 0);
#endif
    }
    else
    {
        texel = SourceTexture.Sample(SourceSampler, input.TexCoord);
    }
    float4 color = texel * input.Color;
    if (color.a < Sampling.x) discard;
    return Sampling.x < 0 ? float4(color.rgb * input.Color.a + input.Emission * color.a, color.a) : float4(color.rgb + input.Emission, 1);
}

cbuffer MeshPalette : register(b1)
{
    row_major float4x4 Joints[256];
};

PixelInput VSInstanced(VertexInput input, uint instance : SV_InstanceID)
{
    input.Position = mul(float4(input.Position, 1.0), Joints[instance]).xyz;
    return VSMain(input);
}

PixelInput VSSkinned(VertexInput input, uint4 joints : BLENDINDICES, float4 weights : BLENDWEIGHT)
{
    float4 rest = float4(input.Position, 1.0);
    input.Position = mul(rest, Joints[joints.x]).xyz * weights.x
                   + mul(rest, Joints[joints.y]).xyz * weights.y
                   + mul(rest, Joints[joints.z]).xyz * weights.z
                   + mul(rest, Joints[joints.w]).xyz * weights.w;
    return VSMain(input);
}
