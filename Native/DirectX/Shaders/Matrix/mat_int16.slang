[[vk::binding(0, 0)]] RWStructuredBuffer<int16_t4> bufferA;
[[vk::binding(1, 0)]] RWStructuredBuffer<int16_t4> bufferB;
[[vk::binding(2, 0)]] RWStructuredBuffer<int16_t4> bufferC;

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint idx = id.x & 4095;
    int16_t4 acc = bufferC[idx];

    [loop]
    for (int k = 0; k < 64; k++)
    {
        int16_t4 a = bufferA[(idx + k) & 4095];
        int16_t4 b = bufferB[(idx * 2 + k) & 4095];
        acc = acc + a * b;
        acc = acc + a.yzwx * b.wxyz;
        acc = acc + a.zwxy * b.zwxy;
        acc = acc + a.wxyz * b.yzwx;
    }

    bufferC[idx] = acc;
}
