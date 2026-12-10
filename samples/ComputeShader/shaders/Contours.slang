struct Parameters
{
    uint width;
    uint height;
    float time;
    float padding;
};

ConstantBuffer<Parameters> parameters;

[format("rgba8")]
WTexture2D<float4> outputImage;

[shader("compute")]
[numthreads(8, 8, 1)]
void drawContours(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= parameters.width || id.y >= parameters.height)
        return;

    float2 uv = (float2(id.xy) + 0.5) / float2(parameters.width, parameters.height);
    float2 p = (uv - 0.5) * float2(1.78, 1.0);
    float t = parameters.time * 0.65;

    // Animate a height field, then draw a line at each evenly spaced elevation.
    float2 a = p - float2(-0.34 + 0.16 * sin(t), 0.21 * cos(t * 0.8));
    float2 b = p - float2(0.36 + 0.15 * cos(t * 0.7), -0.12 + 0.14 * sin(t));
    float height = 0.95 * exp(-4.5 * dot(a, a)) + 0.78 * exp(-7.0 * dot(b, b));
    height += 0.08 * sin(9.0 * p.x + 4.0 * p.y + t) * cos(6.0 * p.y - t);

    float distanceToLine = abs(frac(height * 18.0) - 0.5);
    float line = 1.0 - smoothstep(0.018, 0.095, distanceToLine);
    float glow = 1.0 - smoothstep(0.03, 0.28, distanceToLine);
    float3 deep = float3(0.025, 0.055, 0.13);
    float3 teal = float3(0.035, 0.30, 0.31);
    float3 highlight = lerp(float3(0.20, 0.76, 0.70), float3(0.99, 0.79, 0.42),
        smoothstep(0.5, 1.1, height));
    float3 color = lerp(deep, teal, smoothstep(0.08, 1.05, height));
    color += highlight * (0.62 * line + 0.17 * glow) * saturate(height * 1.35 + 0.15);
    outputImage.Store(id.xy, float4(saturate(color), 1.0));
}
