Sampler2D<float4> SourceTexture;
cbuffer BatchConstants
{
    float TextureEnabled;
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
    return TextureEnabled > 0.5 ? SourceTexture.Sample(input.TexCoord) * input.Color : input.Color;
}
