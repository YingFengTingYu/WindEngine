struct MeshState
{
    float4 Row0, Row1, Row2, Row3;
    float4 Tint;
    float4 UvOffsetScale;
    float4 Sampling;
};
[[vk::binding(0, 1)]] ConstantBuffer<MeshState> State;

struct VertexInput
{
    [[vk::location(0)]] float3 Position : POSITION;
    [[vk::location(1)]] float2 TexCoord : TEXCOORD0;
    [[vk::location(2)]] float4 Color : COLOR0;
    [[vk::location(3)]] float3 Additive : NORMAL;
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
    PixelInput output;
    output.Position = clip;
    output.TexCoord = input.TexCoord;
    bool prepared = State.Tint.a <= -1.0;
    output.Color = input.Color * float4(State.Tint.rgb, prepared ? -1.0 - State.Tint.a : State.Tint.a);
    output.Emission = prepared ? input.Additive : float3(0,0,0);
    return output;
}

struct InstanceData
{
    [[vk::location(0)]] float4 Row0 : TEXCOORD4;
    [[vk::location(1)]] float4 Row1 : TEXCOORD5;
    [[vk::location(2)]] float4 Row2 : TEXCOORD6;
    [[vk::location(3)]] float4 Row3 : TEXCOORD7;
};
PixelInput instancedMain(VertexInput input, InstanceData world)
{
    float3 p = input.Position;
    input.Position = p.x * world.Row0.xyz + p.y * world.Row1.xyz + p.z * world.Row2.xyz + world.Row3.xyz;
    return main(input);
}
