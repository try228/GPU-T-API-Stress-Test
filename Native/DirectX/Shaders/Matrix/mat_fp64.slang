[[vk::binding(0, 0)]] RWStructuredBuffer<double2> bufferA;
[[vk::binding(1, 0)]] RWStructuredBuffer<double2> bufferB;
[[vk::binding(2, 0)]] RWStructuredBuffer<double2> bufferC;

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint idx = id.x & 4095;
    double2 acc = bufferC[idx];

    [loop]
    for (int k = 0; k < 64; k++)
    {
        double2 a = bufferA[(idx + k) & 4095];
        double2 b = bufferB[(idx * 2 + k) & 4095];
        acc = fma(a, b, acc);
        acc = fma(a.yx, b.xy, acc);
    }

    bufferC[idx] = acc;
}
