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

struct VSInstanced_Result_0
{
    float4 Position_2 [[position]];
    float2 TexCoord_2 [[user(TEXCOORD)]];
    float4 Color_2 [[user(COLOR)]];
    float3 Emission_1 [[user(TEXCOORD_2)]];
};

struct vertexInput_0
{
    float3 Position_3 [[attribute(0)]];
    float2 TexCoord_3 [[attribute(1)]];
    float4 Color_3 [[attribute(2)]];
    float3 Additive_1 [[attribute(3)]];
};

[[vertex]] VSInstanced_Result_0 VSInstanced(vertexInput_0 _S5 [[stage_in]], uint instance_0 [[instance_id]], uint base_instance_0 [[base_instance]], SLANG_ParameterGroup_MeshPalette_0 constant* MeshPalette_1 [[buffer(1)]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_1 [[buffer(0)]])
{
    thread KernelContext_0 kernelContext_1;
    (&kernelContext_1)->MeshPalette_0 = MeshPalette_1;
    (&kernelContext_1)->MeshConstants_0 = MeshConstants_1;
    uint _S6 = instance_0 - base_instance_0;
    thread VertexInput_0 _S7;
    (&_S7)->Position_1 = _S5.Position_3;
    (&_S7)->TexCoord_1 = _S5.TexCoord_3;
    (&_S7)->Color_1 = _S5.Color_3;
    (&_S7)->Additive_0 = _S5.Additive_1;
    (&_S7)->Position_1 = (((MeshPalette_1->Joints_0[_S6]) * (float4((&_S7)->Position_1, 1.0f)))).xyz;
    thread VertexInput_0 _S8 = _S7;
    PixelInput_0 _S9 = VSMain_0(&_S8, &kernelContext_1);
    thread VSInstanced_Result_0 _S10;
    (&_S10)->Position_2 = _S9.Position_0;
    (&_S10)->TexCoord_2 = _S9.TexCoord_0;
    (&_S10)->Color_2 = _S9.Color_0;
    (&_S10)->Emission_1 = _S9.Emission_0;
    return _S10;
}
