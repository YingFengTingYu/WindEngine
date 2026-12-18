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
    float4 clip = Row0 * input.Position.x + Row1 * input.Position.y + Row2 * input.Position.z + Row3;
#ifndef WIND_D3D_BATCH
    clip.z = 2.0 * clip.z - clip.w;
#endif
    output.Position = clip;
    output.TexCoord = input.TexCoord;
    bool prepared = Tint.a <= -1.0;
    output.Color = input.Color * float4(Tint.rgb, prepared ? -1.0 - Tint.a : Tint.a);
    output.Emission = prepared ? input.Additive : float3(0, 0, 0);
    return output;
}
#ifdef WIND_D3D_BATCH
// A Direct3D WindFX draw receives a 2D batch, with no Z or additive vertex field.
// Preserve D3D clip space and reuse the same tint, region, sampling and alpha test.
PixelInput VSBatch(float2 position : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR0)
{
    VertexInput input;
    input.Position = float3(position, 0);
    input.TexCoord = uv;
    input.Color = color;
    input.Additive = 0;
    return VSMain(input);
}
#endif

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
    return Sampling.x < 0 ? float4(color.rgb * input.Color.a + input.Emission * color.a, color.a) : float4(color.rgb + input.Emission, 1);
}
