[[vk::binding(0, 0)]] Sampler2D<float4> SourceTexture;
struct BatchState
{
    int UseTexture;
};
[[vk::push_constant]] ConstantBuffer<BatchState> State;
struct PixelInput
{
    float4 Position : SV_Position;
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
};
float4 main(PixelInput input) : SV_Target
{
    return State.UseTexture != 0 ? SourceTexture.Sample(input.TexCoord) * input.Color : input.Color;
}
