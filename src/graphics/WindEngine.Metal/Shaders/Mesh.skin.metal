#include <metal_stdlib>
#include <metal_math>
#include <metal_texture>
using namespace metal;
struct PixelInput_0
{
    float4 Position_0;
    float2 TexCoord_0;
    float4 Color_0;
};

struct VertexInput_0
{
    float3 Position_1;
    float2 TexCoord_1;
    float4 Color_1;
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
    (&output_0)->Color_0 = input_0->Color_1 * kernelContext_0->MeshConstants_0->Tint_0;
    return output_0;
}

struct VSSkinned_Result_0
{
    float4 Position_2 [[position]];
    float2 TexCoord_2 [[user(TEXCOORD)]];
    float4 Color_2 [[user(COLOR)]];
};

struct vertexInput_0
{
    uint4 joints_0 [[attribute(3)]];
    float4 weights_0 [[attribute(4)]];
    float3 Position_3 [[attribute(0)]];
    float2 TexCoord_3 [[attribute(1)]];
    float4 Color_3 [[attribute(2)]];
};

[[vertex]] VSSkinned_Result_0 VSSkinned(vertexInput_0 _S1 [[stage_in]], SLANG_ParameterGroup_MeshPalette_0 constant* MeshPalette_1 [[buffer(1)]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_1 [[buffer(0)]])
{
    thread KernelContext_0 kernelContext_1;
    (&kernelContext_1)->MeshPalette_0 = MeshPalette_1;
    (&kernelContext_1)->MeshConstants_0 = MeshConstants_1;
    thread VertexInput_0 _S2;
    (&_S2)->Position_1 = _S1.Position_3;
    (&_S2)->TexCoord_1 = _S1.TexCoord_3;
    (&_S2)->Color_1 = _S1.Color_3;
    float4 rest_0 = float4((&_S2)->Position_1, 1.0f);
    (&_S2)->Position_1 = (((MeshPalette_1->Joints_0[_S1.joints_0.x]) * (rest_0))).xyz * float3(_S1.weights_0.x)  + (((MeshPalette_1->Joints_0[_S1.joints_0.y]) * (rest_0))).xyz * float3(_S1.weights_0.y)  + (((MeshPalette_1->Joints_0[_S1.joints_0.z]) * (rest_0))).xyz * float3(_S1.weights_0.z)  + (((MeshPalette_1->Joints_0[_S1.joints_0.w]) * (rest_0))).xyz * float3(_S1.weights_0.w) ;
    thread VertexInput_0 _S3 = _S2;
    PixelInput_0 _S4 = VSMain_0(&_S3, &kernelContext_1);
    thread VSSkinned_Result_0 _S5;
    (&_S5)->Position_2 = _S4.Position_0;
    (&_S5)->TexCoord_2 = _S4.TexCoord_0;
    (&_S5)->Color_2 = _S4.Color_0;
    return _S5;
}
