Sampler2D<float4> SourceTexture;
cbuffer Constants
{
    float Strength;
    float4x4 Transform;
    float2 Bias;
    int Iterations;
};

struct Vertex { float2 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR0; };
struct Pixel { float4 position : SV_Position; float2 uv : TEXCOORD0; float4 color : COLOR0; };

Pixel VSMain(Vertex v)
{
    Pixel p;
    p.position = float4(v.position, 0, 1);
    p.uv = v.uv;
    p.color = v.color;
    return p;
}

Pixel VSMatrix(Vertex v)
{
    Pixel p = VSMain(v);
    p.color *= mul(Transform, float4(0.25, 0.5, 0.75, 1.0));
    return p;
}

float4 PSLeft(Pixel p) : SV_Target
{
    float4 v = mul(Transform, SourceTexture.Sample(p.uv));
    return float4(v.rgb * Strength + Bias.xyx, v.a) * p.color;
}

float4 PSRight(Pixel p) : SV_Target
{
    return mul(SourceTexture.Sample(p.uv), Transform) * p.color;
}

float4 PSIndex(Pixel p) : SV_Target
{
    return float4(Transform[0].xy, Transform[2][0], Transform[3][3]) * p.color;
}

float4 PSVertex(Pixel p) : SV_Target
{
    return p.color;
}

float4 PSBranch(Pixel p) : SV_Target
{
    float4 v = SourceTexture.Sample(p.uv);
#ifndef WIND_LEVEL_9
    [branch]
#endif
    if (v.r > Strength)
        v.rgb = v.bgr * Strength;
    else
        v.rgb = v.gbr;
    return v * p.color;
}

float4 PSGradient(Pixel p) : SV_Target
{
    float4 color = float4(Bias, Strength, 1);
    if (p.uv.x > Strength)
        color = SourceTexture.Sample(p.uv * Strength + Bias);
    return color * p.color;
}

float4 PSReturns(Pixel p) : SV_Target
{
    float4 v = SourceTexture.Sample(p.uv);
    if (v.r > Strength) return v.grba;
    if (v.g > Strength) return v.brga;
    return float4(Bias, Strength, 1);
}

float4 PSIntLoop(Pixel p) : SV_Target
{
#ifdef WIND_LEVEL_9
    // FL 9.x cannot execute the dynamic loop. After skipping i=2, the sum
    // after n iterations is n*(n-1)/16 - 1/4. Stop at the first sum >= Strength.
    float k = floor(0.5 + sqrt(4.25 + 16.0 * max(0.0, Strength)));
    float stop = k + (k * (k - 1.0) * 0.0625 - 0.25 < Strength ? 1.0 : 0.0);
    stop = Strength <= 0.0 ? 0.0 : Strength <= 0.125 ? 2.0 : stop;
    float n = min(max(float(Iterations), 0.0), stop);
    float sum = n * (n - 1.0) * 0.0625 - (n >= 3.0 ? 0.25 : 0.0);
    return float4(sum, Bias, 1) * p.color;
#else
    float sum = 0.0;
    [loop] for (int i = 0; i < Iterations; i++)
    {
        if (i == 2) continue;
        if (sum >= Strength) break;
        sum += i * 0.125;
    }
    return float4(sum, Bias, 1) * p.color;
#endif
}

float4 PSSwap(Pixel p) : SV_Target
{
#ifdef WIND_LEVEL_9
    float4 v = SourceTexture.Sample(p.uv);
    bool odd = frac(max(float(Iterations), 0.0) * 0.5) > 0.0;
    return (odd ? v.yxzw : v) * p.color;
#else
    float4 v = SourceTexture.Sample(p.uv);
    float a = v.x, b = v.y;
    [loop] for (int i = 0; i < Iterations; i++)
    {
        float tmp = a;
        a = b;
        b = tmp;
    }
    return float4(a, b, v.zw) * p.color;
#endif
}

float4 PSTruncate(Pixel p) : SV_Target
{
    int n = int(-Strength * 3.75);
    float2 v = float2(n, int(Strength * 5)) * float2(-0.25, 0.25);
    return float4(v, Bias.y, 1) * p.color;
}

float4 PSVectorTruncate(Pixel p) : SV_Target
{
    float4 v = SourceTexture.Sample(p.uv) * float4(-5.5, 5.5, -5.5, 5.5);
    return saturate(trunc(v) * 0.25 + float4(0.5, 0, 1.25, 0)) * p.color;
}

float4 PSNested(Pixel p) : SV_Target
{
#ifdef WIND_LEVEL_9
    float n = max(float(Iterations), 0.0);
    return float4(n * (n - 1.0) * 0.0625, Bias, 1) * p.color;
#else
    float sum = 0;
    [loop] for (int j = 0; j < Iterations; j++)
        [loop] for (int i = 0; i < j; i++)
            sum += 0.125;
    return float4(sum, Bias, 1) * p.color;
#endif
}

float4 PSRoots(Pixel p) : SV_Target
{
    return float4(sqrt(float2(Strength * Strength, Strength * 0.125)), rsqrt(Strength * 8), 1) * p.color;
}

float4 PSExponents(Pixel p) : SV_Target
{
    return float4(exp2(-Strength * 2), -log2(Strength) * 0.25, pow(Strength, Strength * 4), 1) * p.color;
}

float4 PSVector(Pixel p) : SV_Target
{
    float2 v = Strength * float2(0.6, 0.8);
    return float4(normalize(v), distance(v, 0.0), 1) * p.color;
}

float4 PSRamp(Pixel p) : SV_Target
{
    return float4(smoothstep(0.0, 1.0, Strength), step(0.5, Strength), ceil(Strength) * 0.25, 1) * p.color;
}

float4 PSNormal(Pixel p) : SV_Target
{
    float3 normal = float3(0, 0, Strength * 2);
    float3 dir = float3(Strength, 0, -0.25);
    return float4(cross(normal, dir).y, reflect(dir, normal).xz, 1) * p.color;
}

float4 PSOptics(Pixel p) : SV_Target
{
    float3 normal = float3(0, 0, 1);
    float3 ray = float3(0.6, 0, -0.8);
    float3 refracted = refract(ray, normal, Strength);
    return float4(refracted.x, -refracted.z, exp(log(Strength)), 1) * p.color;
}

float4 PSTrig(Pixel p) : SV_Target
{
    float2 s = sin(Strength * float2(1.047197551, -15.707963268));
    return float4(s.x, -s.y, cos(Strength * 2.094395102), 1) * p.color;
}

float4 PSRemainder(Pixel p) : SV_Target
{
    float2 v = fmod(float2(-2.25, 3.375), Strength);
    return float4(-v.x, v.y, tan(Strength * 0.927295218), 1) * p.color;
}

// Slang can leave the unused middle component undefined.
float4 PSSparseMix(Pixel p) : SV_Target
{
    float3 a = float3(SourceTexture.Sample(p.uv).rg, Strength);
    float3 b = float3(Bias.y, -Strength, Bias.x + 0.3);
    return float4(lerp(a, b, Strength).zx, Strength, 1) * p.color;
}

float4 PSProject(Pixel p) : SV_Target
{
    float4 v = SourceTexture.Sample(p.uv);
    // Only two roots are needed. The normal still depends on all four lanes.
    return float4(sqrt(v).zx, normalize(v).y, 1) * p.color;
}

float4 PSCastChain(Pixel p) : SV_Target
{
    float4 v = SourceTexture.Sample(p.uv);
    float x = int(v.r * 4.5);
    float y = int(-v.b * 4.5);
    float z = int((x - y) * Strength);
    return float4(x, -y, z, 4) * 0.25 * p.color;
}

Pixel VSShared(Vertex v)
{
    Pixel p = VSMain(v);
    // A shared temporary must survive both output writes.
    float2 xy = v.color.rg * float2(0.375, 0.625);
    p.uv = xy;
    p.color = float4(xy, 1, 1);
    return p;
}

float4 PSDirectUv(Pixel p) : SV_Target
{
    return SourceTexture.Sample(p.uv) * p.color;
}

float4 PSSwappedUv(Pixel p) : SV_Target
{
    return SourceTexture.Sample(p.uv.yx) * p.color;
}
