[[vk::binding(0, 2)]] Sampler2D<float4> SourceTexture;
struct PixelInput
{
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
};
float4 main(PixelInput input) : SV_Target
{
    return SourceTexture.Sample(input.TexCoord) * input.Color;
}
