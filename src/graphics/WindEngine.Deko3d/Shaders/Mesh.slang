Sampler2D<float4> SourceTexture;
cbuffer MeshConstants
{
    float4 Row0, Row1, Row2, Row3;
    float4 Tint;
    float4 UvRegion;
    float4 Sampling; // alpha cutoff, size in texels; zero width selects hardware repeat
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
    float4 clip = Row0 * input.Position.x + Row1 * input.Position.y + Row2 * input.Position.z + Row3;
    clip.z = 2.0 * clip.z - clip.w;
    output.Position = clip;
    output.TexCoord = input.TexCoord;
    output.Color = input.Color * Tint;
    return output;
}
float4 SampleRegion(float2 uv)
{
    return SourceTexture.Sample(UvRegion.xy + UvRegion.zw * uv);
}
float4 PSMain(PixelInput input) : SV_Target
{
    float4 texel;
    if (Sampling.y > 0.0)
    {
        float2 size = Sampling.yz;
        float2 pixel = frac(input.TexCoord) * size - 0.5;
        float2 lo = frac(floor(pixel) / size) + 0.5 / size;
        float2 hi = frac((floor(pixel) + 1) / size) + 0.5 / size;
        float2 wt = frac(pixel);
        texel = lerp(lerp(SampleRegion(lo), SampleRegion(float2(hi.x, lo.y)), wt.x),
                     lerp(SampleRegion(float2(lo.x, hi.y)), SampleRegion(hi), wt.x), wt.y);
    }
    else
    {
        texel = SampleRegion(input.TexCoord);
    }
    float4 color = texel * input.Color;
    clip(color.a - Sampling.x);
    return float4(color.rgb, 1);
}
