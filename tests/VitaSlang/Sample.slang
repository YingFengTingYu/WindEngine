Sampler2D<float4> SourceTexture;
cbuffer Constants { float4 Gain; };
struct Vertex { float2 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR0; };
struct Pixel { float4 position : SV_Position; float2 uv : TEXCOORD0; float4 color : COLOR0; };
Pixel VSMain(Vertex v)
{
    Pixel output;
    output.position = float4(v.position, 0, 1);
    output.uv = v.uv;
    output.color = v.color;
    return output;
}
float4 PSMain(Pixel p) : SV_Target
{
    float2 uv = p.uv + float2(Gain.w, 0);
    float4 value = SourceTexture.SampleLevel(uv, 0.0);
    return float4(value.rgb * Gain.xyz, value.a) * p.color;
}
float4 PSLoop(Pixel p) : SV_Target
{
    float4 value = SourceTexture.Sample(p.uv);
    float x = 0.0;
    for (float i = 0; i < Gain.y * 4; i += 1.0)
        x += (value.r > 0.5 ? 0.25 : 1.0);
    return float4(value.rgb * (x * 0.25), value.a) * p.color;
}
