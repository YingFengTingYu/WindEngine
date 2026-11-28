struct MeshState
{
    float4 Row0, Row1, Row2, Row3;
    float4 Tint;
    float4 UvOffsetScale;
    float4 Sampling;
    float4 SurfaceRotation;
};
[[vk::push_constant]] ConstantBuffer<MeshState> State;

struct VertexInput
{
    [[vk::location(0)]] float3 Position : POSITION;
    [[vk::location(1)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(2)]] float4 Color : COLOR0;
};
struct PixelInput
{
    float4 Position : SV_Position;
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
};
PixelInput main(VertexInput input)
{
    float3 p = input.Position;
    float4 clip = p.x * State.Row0 + p.y * State.Row1 + p.z * State.Row2 + State.Row3;
    // Positive Vulkan viewport height maps increasing clip Y down the image.
    float2 xy = float2(clip.x, -clip.y);
    float2 rotation = State.SurfaceRotation.xy;
    clip.xy = float2(xy.x * rotation.x - xy.y * rotation.y, xy.x * rotation.y + xy.y * rotation.x);
    PixelInput output;
    output.Position = clip;
    output.TexCoord = input.TexCoord;
    output.Color = input.Color * State.Tint;
    return output;
}
