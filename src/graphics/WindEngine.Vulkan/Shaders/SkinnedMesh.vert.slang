struct MeshState
{
    float4 Row0, Row1, Row2, Row3;
    float4 Tint;
    float4 UvOffsetScale;
    float4 Sampling;
    float4 SurfaceRotation;
};
[[vk::push_constant]] ConstantBuffer<MeshState> State;

struct SkinPalette
{
    float4 Rows[1024]; // 256 System.Numerics row-vector joint matrices.
};
[[vk::binding(0, 1)]] ConstantBuffer<SkinPalette> Palette;

struct VertexInput
{
    [[vk::location(0)]] float3 Position : POSITION;
    [[vk::location(1)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(2)]] float4 Color : COLOR0;
    [[vk::location(3)]] uint4 Joints : BLENDINDICES0;
    [[vk::location(4)]] float4 Weights : BLENDWEIGHT0;
};
struct PixelInput
{
    float4 Position : SV_Position;
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
    [[vk::location(2)]] float3 Emission : TEXCOORD2;
};

float3 jointPosition(float3 p, uint joint)
{
    uint row = joint * 4;
    return p.x * Palette.Rows[row].xyz + p.y * Palette.Rows[row + 1].xyz +
        p.z * Palette.Rows[row + 2].xyz + Palette.Rows[row + 3].xyz;
}

PixelInput main(VertexInput input)
{
    float3 p = jointPosition(input.Position, input.Joints.x) * input.Weights.x +
        jointPosition(input.Position, input.Joints.y) * input.Weights.y +
        jointPosition(input.Position, input.Joints.z) * input.Weights.z +
        jointPosition(input.Position, input.Joints.w) * input.Weights.w;
    float4 clip = p.x * State.Row0 + p.y * State.Row1 + p.z * State.Row2 + State.Row3;
    float2 xy = float2(clip.x, -clip.y);
    float2 rotation = State.SurfaceRotation.xy;
    clip.xy = float2(xy.x * rotation.x - xy.y * rotation.y, xy.x * rotation.y + xy.y * rotation.x);
    PixelInput output;
    output.Position = clip;
    output.TexCoord = input.TexCoord;
    output.Color = input.Color * State.Tint;
    output.Emission = float3(0, 0, 0);
    return output;
}
