#include <metal_stdlib>
#include <metal_math>
#include <metal_texture>
using namespace metal;
struct VSMain_Result_0
{
    float4 Position_0 [[position]];
    float2 TexCoord_0 [[user(TEXCOORD)]];
    float4 Color_0 [[user(COLOR)]];
};

struct vertexInput_0
{
    float3 Position_1 [[attribute(0)]];
    float2 TexCoord_1 [[attribute(1)]];
    float4 Color_1 [[attribute(2)]];
};

struct SLANG_ParameterGroup_MeshConstants_0
{
    matrix<float,int(4),int(4)>  WorldViewProjection_0;
    float4 Tint_0;
    float4 UvOffsetScale_0;
    float4 Sampling_0;
};

struct PixelInput_0
{
    float4 Position_2;
    float2 TexCoord_2;
    float4 Color_2;
};

[[vertex]] VSMain_Result_0 VSMain(vertexInput_0 _S1 [[stage_in]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_0 [[buffer(0)]])
{
    thread PixelInput_0 output_0;
    (&output_0)->Position_2 = (((MeshConstants_0->WorldViewProjection_0) * (float4(_S1.Position_1, 1.0f))));
    (&output_0)->TexCoord_2 = _S1.TexCoord_1;
    (&output_0)->Color_2 = _S1.Color_1 * MeshConstants_0->Tint_0;
    thread VSMain_Result_0 _S2;
    (&_S2)->Position_0 = output_0.Position_2;
    (&_S2)->TexCoord_0 = output_0.TexCoord_2;
    (&_S2)->Color_0 = output_0.Color_2;
    return _S2;
}
