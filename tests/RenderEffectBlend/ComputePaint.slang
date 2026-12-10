StructuredBuffer<uint> values;
[format("rgba8")]
WTexture2D<float4> outputImage;

[shader("compute")]
[numthreads(4, 4, 1)]
void paint(uint3 id : SV_DispatchThreadID)
{
    bool red = values[0] == 2;
    outputImage.Store(id.xy, red ? float4(1, 0, 0, 1) : float4(0, 1, 0, 1));
}
