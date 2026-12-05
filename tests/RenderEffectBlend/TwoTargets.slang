Sampler2D<float4> SourceTexture;
Sampler2D<float4> DetailTexture;
struct VertexInput { float2 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR0; };
struct PixelInput { float4 position : SV_Position; float2 uv : TEXCOORD0; float4 color : COLOR0; };
PixelInput VSMain(VertexInput input) {
    PixelInput output;
    output.position = float4(input.position, 0, 1);
    output.uv = input.uv;
    output.color = input.color;
    return output;
}
struct Outputs { float4 primary : SV_Target0; float4 detail : SV_Target1; };
Outputs PSMain(PixelInput input) {
    Outputs result;
    result.primary = SourceTexture.Sample(input.uv) * input.color;
    result.detail = DetailTexture.Sample(input.uv);
    return result;
}
