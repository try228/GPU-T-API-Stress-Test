[[vk::binding(0, 0)]] RWStructuredBuffer<int64_t2> bufferA;
[[vk::binding(1, 0)]] RWStructuredBuffer<int64_t2> bufferB;
[[vk::binding(2, 0)]] RWStructuredBuffer<int64_t2> bufferC;

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint idx = id.x & 4095;
    int64_t2 acc = bufferC[idx];

    [loop]
    for (int k = 0; k < 64; k++)
    {
        int64_t2 a = bufferA[(idx + k) & 4095];
        int64_t2 b = bufferB[(idx * 2 + k) & 4095];
        acc = acc + a * b;
        acc = acc + a.yx * b.xy;
    }

    bufferC[idx] = acc;
}
