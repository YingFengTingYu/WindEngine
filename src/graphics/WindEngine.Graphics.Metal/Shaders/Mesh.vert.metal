#include <metal_stdlib>
#include <metal_math>
#include <metal_texture>
using namespace metal;
struct VSMain_Result_0
{
    float4 Position_0 [[position]];
    float2 TexCoord_0 [[user(TEXCOORD)]];
    float4 Color_0 [[user(COLOR)]];
    float3 Emission_0 [[user(TEXCOORD_2)]];
};

struct vertexInput_0
{
    float3 Position_1 [[attribute(0)]];
    float2 TexCoord_1 [[attribute(1)]];
    float4 Color_1 [[attribute(2)]];
    float3 Additive_0 [[attribute(3)]];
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
    float3 Emission_1;
};

[[vertex]] VSMain_Result_0 VSMain(vertexInput_0 _S1 [[stage_in]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_0 [[buffer(0)]])
{
    thread PixelInput_0 output_0;
    (&output_0)->Position_2 = (((MeshConstants_0->WorldViewProjection_0) * (float4(_S1.Position_1, 1.0f))));
    (&output_0)->TexCoord_2 = _S1.TexCoord_1;
    bool prepared_0 = (MeshConstants_0->Tint_0.w) <= -1.0f;
    float3 _S2 = MeshConstants_0->Tint_0.xyz;
    float _S3;
    if(prepared_0)
    {
        _S3 = -1.0f - MeshConstants_0->Tint_0.w;
    }
    else
    {
        _S3 = MeshConstants_0->Tint_0.w;
    }
    (&output_0)->Color_2 = _S1.Color_1 * float4(_S2, _S3);
    float3 _S4;
    if(prepared_0)
    {
        _S4 = _S1.Additive_0;
    }
    else
    {
        _S4 = float3(0.0f, 0.0f, 0.0f);
    }
    (&output_0)->Emission_1 = _S4;
    PixelInput_0 _S5 = output_0;
    thread VSMain_Result_0 _S6;
    (&_S6)->Position_0 = _S5.Position_2;
    (&_S6)->TexCoord_0 = _S5.TexCoord_2;
    (&_S6)->Color_0 = _S5.Color_2;
    (&_S6)->Emission_0 = _S5.Emission_1;
    return _S6;
}
