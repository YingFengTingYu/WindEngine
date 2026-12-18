// The Direct3D batch provides clip-space positions and the source texture at slot zero.
Sampler2D<float4> tex;

struct Vertex { float2 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR0; };
struct Pixel { float4 position : SV_Position; float2 uv : TEXCOORD0; float4 color : COLOR0; };

Pixel texture_v(Vertex input)
{
    Pixel result;
    result.position = float4(input.position, 0, 1);
    result.uv = input.uv;
    result.color = input.color;
    return result;
}

float4 texture_f(Pixel input) : SV_Target
{
    return tex.Sample(input.uv) * input.color;
}
