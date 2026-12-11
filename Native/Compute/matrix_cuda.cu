// One m16n8k16 operation per warp. Each lane supplies the packed FP16
// elements for its part of A and B and retains four FP32 accumulator values.
extern "C" __attribute__((global)) void bench_matrix(float* output, unsigned seed)
{
    unsigned lane, group, size;
    asm("mov.u32 %0, %%tid.x;" : "=r"(lane));
    asm("mov.u32 %0, %%ctaid.x;" : "=r"(group));
    asm("mov.u32 %0, %%ntid.x;" : "=r"(size));
    unsigned a = ((lane + seed) & 31u) | 0x30003000u;
    unsigned b = ((lane ^ seed) & 31u) | 0x34003400u;
    float result;
    asm volatile(
        "{ .reg .f32 c<4>; .reg .u32 i; .reg .pred repeat; "
        "mov.f32 c0, 0f00000000; mov.f32 c1, 0f00000000; "
        "mov.f32 c2, 0f00000000; mov.f32 c3, 0f00000000; mov.u32 i, 512; "
        "loop: mma.sync.aligned.m16n8k16.row.col.f32.f16.f16.f32 "
        "{c0,c1,c2,c3}, {%1,%1,%1,%1}, {%2,%2}, {c0,c1,c2,c3}; "
        "add.u32 i, i, -1; setp.ne.u32 repeat, i, 0; @repeat bra loop; "
        "add.f32 c0, c0, c1; add.f32 c2, c2, c3; add.f32 %0, c0, c2; }"
        : "=f"(result) : "r"(a), "r"(b));
    output[group * size + lane] = result;
}
