#include <metal_stdlib>
#include <metal_math>
#include <metal_texture>
using namespace metal;
struct PixelInput_0
{
    float4 Position_0;
    float2 TexCoord_0;
    float4 Color_0;
    float3 Emission_0;
};

struct VertexInput_0
{
    float3 Position_1;
    float2 TexCoord_1;
    float4 Color_1;
    float3 Additive_0;
};

struct SLANG_ParameterGroup_MeshPalette_0
{
    array<matrix<float,int(4),int(4)> , int(256)> Joints_0;
};

struct SLANG_ParameterGroup_MeshConstants_0
{
    matrix<float,int(4),int(4)>  WorldViewProjection_0;
    float4 Tint_0;
    float4 UvOffsetScale_0;
    float4 Sampling_0;
};

struct KernelContext_0
{
    SLANG_ParameterGroup_MeshPalette_0 constant* MeshPalette_0;
    SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_0;
};

PixelInput_0 VSMain_0(const VertexInput_0 thread* input_0, KernelContext_0 thread* kernelContext_0)
{
    thread PixelInput_0 output_0;
    (&output_0)->Position_0 = (((kernelContext_0->MeshConstants_0->WorldViewProjection_0) * (float4(input_0->Position_1, 1.0f))));
    (&output_0)->TexCoord_0 = input_0->TexCoord_1;
    bool prepared_0 = (kernelContext_0->MeshConstants_0->Tint_0.w) <= -1.0f;
    float4 _S1 = input_0->Color_1;
    float3 _S2 = kernelContext_0->MeshConstants_0->Tint_0.xyz;
    float _S3;
    if(prepared_0)
    {
        _S3 = -1.0f - kernelContext_0->MeshConstants_0->Tint_0.w;
    }
    else
    {
        _S3 = kernelContext_0->MeshConstants_0->Tint_0.w;
    }
    (&output_0)->Color_0 = _S1 * float4(_S2, _S3);
    float3 _S4;
    if(prepared_0)
    {
        _S4 = input_0->Additive_0;
    }
    else
    {
        _S4 = float3(0.0f, 0.0f, 0.0f);
    }
    (&output_0)->Emission_0 = _S4;
    return output_0;
}

struct VSSkinned_Result_0
{
    float4 Position_2 [[position]];
    float2 TexCoord_2 [[user(TEXCOORD)]];
    float4 Color_2 [[user(COLOR)]];
    float3 Emission_1 [[user(TEXCOORD_2)]];
};

struct vertexInput_0
{
    uint4 joints_0 [[attribute(4)]];
    float4 weights_0 [[attribute(5)]];
    float3 Position_3 [[attribute(0)]];
    float2 TexCoord_3 [[attribute(1)]];
    float4 Color_3 [[attribute(2)]];
    float3 Additive_1 [[attribute(3)]];
};

[[vertex]] VSSkinned_Result_0 VSSkinned(vertexInput_0 _S5 [[stage_in]], SLANG_ParameterGroup_MeshPalette_0 constant* MeshPalette_1 [[buffer(1)]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_1 [[buffer(0)]])
{
    thread KernelContext_0 kernelContext_1;
    (&kernelContext_1)->MeshPalette_0 = MeshPalette_1;
    (&kernelContext_1)->MeshConstants_0 = MeshConstants_1;
    thread VertexInput_0 _S6;
    (&_S6)->Position_1 = _S5.Position_3;
    (&_S6)->TexCoord_1 = _S5.TexCoord_3;
    (&_S6)->Color_1 = _S5.Color_3;
    (&_S6)->Additive_0 = _S5.Additive_1;
    float4 rest_0 = float4((&_S6)->Position_1, 1.0f);
    (&_S6)->Position_1 = (((MeshPalette_1->Joints_0[_S5.joints_0.x]) * (rest_0))).xyz * float3(_S5.weights_0.x)  + (((MeshPalette_1->Joints_0[_S5.joints_0.y]) * (rest_0))).xyz * float3(_S5.weights_0.y)  + (((MeshPalette_1->Joints_0[_S5.joints_0.z]) * (rest_0))).xyz * float3(_S5.weights_0.z)  + (((MeshPalette_1->Joints_0[_S5.joints_0.w]) * (rest_0))).xyz * float3(_S5.weights_0.w) ;
    thread VertexInput_0 _S7 = _S6;
    PixelInput_0 _S8 = VSMain_0(&_S7, &kernelContext_1);
    thread VSSkinned_Result_0 _S9;
    (&_S9)->Position_2 = _S8.Position_0;
    (&_S9)->TexCoord_2 = _S8.TexCoord_0;
    (&_S9)->Color_2 = _S8.Color_0;
    (&_S9)->Emission_1 = _S8.Emission_0;
    return _S9;
}
