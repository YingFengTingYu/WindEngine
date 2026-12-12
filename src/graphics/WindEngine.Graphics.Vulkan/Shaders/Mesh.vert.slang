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
    [[vk::location(5)]] float3 Additive : NORMAL;
};
struct PixelInput
{
    float4 Position : SV_Position;
    [[vk::location(0)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(1)]] float4 Color : COLOR0;
    [[vk::location(2)]] float3 Emission : TEXCOORD2;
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
    bool prepared = State.Tint.a <= -1.0;
    output.Color = input.Color * float4(State.Tint.rgb, prepared ? -1.0 - State.Tint.a : State.Tint.a);
    output.Emission = prepared ? input.Additive : float3(0,0,0);
    return output;
}

struct InstancePalette { float4 Rows[1024]; };
[[vk::binding(0, 1)]] ConstantBuffer<InstancePalette> Worlds;
PixelInput instancedMain(VertexInput input, uint instance : SV_InstanceID)
{
    uint r = instance * 4;
    float3 p = input.Position;
    input.Position = p.x * Worlds.Rows[r].xyz + p.y * Worlds.Rows[r + 1].xyz + p.z * Worlds.Rows[r + 2].xyz + Worlds.Rows[r + 3].xyz;
    return main(input);
}
