#include <metal_stdlib>
#include <metal_math>
#include <metal_texture>
using namespace metal;
struct pixelOutput_0
{
    float4 output_0 [[color(0)]];
};

struct pixelInput_0
{
    float2 TexCoord_0 [[user(TEXCOORD)]];
    float4 Color_0 [[user(COLOR)]];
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
    SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_0;
    texture2d<float, access::sample> SourceTexture_0;
    sampler SourceSampler_0;
};

[[fragment]] pixelOutput_0 PSMain(pixelInput_0 _S1 [[stage_in]], float4 Position_0 [[position]], SLANG_ParameterGroup_MeshConstants_0 constant* MeshConstants_1 [[buffer(0)]], texture2d<float, access::sample> SourceTexture_1 [[texture(0)]], sampler SourceSampler_1 [[sampler(0)]])
{
    thread KernelContext_0 kernelContext_0;
    (&kernelContext_0)->MeshConstants_0 = MeshConstants_1;
    (&kernelContext_0)->SourceTexture_0 = SourceTexture_1;
    (&kernelContext_0)->SourceSampler_0 = SourceSampler_1;
    float4 texel_0;
    if((MeshConstants_1->Sampling_0.w) > 0.5f)
    {
        texel_0 = (((&kernelContext_0)->SourceTexture_0).sample(((&kernelContext_0)->SourceSampler_0), ((&kernelContext_0)->MeshConstants_0->UvOffsetScale_0.xy + clamp(fract(_S1.TexCoord_0) * (&kernelContext_0)->MeshConstants_0->UvOffsetScale_0.zw, MeshConstants_1->Sampling_0.yz, (&kernelContext_0)->MeshConstants_0->UvOffsetScale_0.zw - MeshConstants_1->Sampling_0.yz)), level((0.0f))));
    }
    else
    {
        texel_0 = (((&kernelContext_0)->SourceTexture_0).sample(((&kernelContext_0)->SourceSampler_0), (_S1.TexCoord_0)));
    }
    float4 color_0 = texel_0 * _S1.Color_0;
    if((color_0.w) < (MeshConstants_1->Sampling_0.x))
    {
        discard_fragment();
    }
    pixelOutput_0 _S2 = { float4(color_0.xyz, 1.0f) };
    return _S2;
}
