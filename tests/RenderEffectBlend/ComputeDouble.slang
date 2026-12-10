struct Parameters
{
    uint count;
};

ConstantBuffer<Parameters> parameters;
StructuredBuffer<uint> inputValues;
RWStructuredBuffer<uint> outputValues;

[shader("compute")]
[numthreads(64, 1, 1)]
void doubleValues(uint3 id : SV_DispatchThreadID)
{
    if (id.x < parameters.count)
        outputValues[id.x] = inputValues[id.x] * 2u;
}
