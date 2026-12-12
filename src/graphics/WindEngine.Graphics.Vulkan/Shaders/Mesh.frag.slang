[[vk::binding(0, 0)]] Sampler2D<float4> SourceTexture;
struct MeshState
{
    float4 Row0, Row1, Row2, Row3;
    float4 Tint;
    float4 UvOffsetScale;
    float4 Sampling;
    float4 SurfaceRotation;
};
[[vk::push_constant]] ConstantBuffer<MeshState> State;

struct PixelInput
{
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
    [[vk::location(2)]] float3 Emission : TEXCOORD2;
};
float4 main(PixelInput input) : SV_Target
{
    float4 texel;
    if (State.Sampling.w > 0.5)
    {
        float2 extent = State.UvOffsetScale.zw;
        float2 local = clamp(frac(input.TexCoord) * extent, State.Sampling.yz, extent - State.Sampling.yz);
        texel = SourceTexture.SampleLevel(State.UvOffsetScale.xy + local, 0);
    }
    else texel = SourceTexture.Sample(input.TexCoord);
    float4 color = texel * input.Color;
    clip(color.a - State.Sampling.x);
    return State.Sampling.x < 0 ? float4(color.rgb * input.Color.a + input.Emission * color.a, color.a) : float4(color.rgb + input.Emission, 1);
}
