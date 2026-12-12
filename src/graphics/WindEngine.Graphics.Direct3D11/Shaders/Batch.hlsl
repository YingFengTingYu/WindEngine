Texture2D SourceTexture : register(t0);
SamplerState SourceSampler : register(s0);
cbuffer BatchConstants : register(b0)
{
    float4 TextureState;
};
struct VertexInput
{
    float2 Position : POSITION;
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
    output.Position = float4(input.Position, 0.0, 1.0);
    output.TexCoord = input.TexCoord;
    output.Color = input.Color;
    return output;
}
float4 PSMain(PixelInput input) : SV_Target
{
    return TextureState.x > 0.5 ? SourceTexture.Sample(SourceSampler, input.TexCoord) * input.Color : input.Color;
}
