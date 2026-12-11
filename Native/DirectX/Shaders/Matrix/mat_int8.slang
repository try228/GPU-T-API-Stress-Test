[[vk::binding(0, 0)]] RWStructuredBuffer<uint4> bufferA;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> bufferB;
[[vk::binding(2, 0)]] RWStructuredBuffer<int4> bufferC;

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint idx = id.x & 4095;
    int4 acc = bufferC[idx];

    [loop]
    for (int k = 0; k < 64; k++)
    {
        uint4 a = bufferA[(idx + k) & 4095];
        uint4 b = bufferB[(idx * 2 + k) & 4095];
        acc.x = dot4add_i8packed(a.x, b.x, acc.x);
        acc.y = dot4add_i8packed(a.y, b.y, acc.y);
        acc.z = dot4add_i8packed(a.z, b.z, acc.z);
        acc.w = dot4add_i8packed(a.w, b.w, acc.w);
    }

    bufferC[idx] = acc;
}
