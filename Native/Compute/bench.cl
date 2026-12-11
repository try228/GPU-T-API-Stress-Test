// The same kernels are built as OpenCL C, as OpenCL SPIR-V for Level Zero,
// and as CUDA/HIP C++ using the small portability definitions below.
#if defined(GPUT_CUDA)
#define KERNEL extern "C" __attribute__((global))
#define GLOBAL
#define UNROLL_OFF _Pragma("clang loop unroll(disable)")
static __attribute__((device)) unsigned int thread_index()
{
    unsigned int lane, group, size;
    asm("mov.u32 %0, %%tid.x;" : "=r"(lane));
    asm("mov.u32 %0, %%ctaid.x;" : "=r"(group));
    asm("mov.u32 %0, %%ntid.x;" : "=r"(size));
    return group * size + lane;
}
#define GID thread_index()
#define FMA(a,b,c) __builtin_fmaf(a,b,c)
#elif defined(GPUT_HIP) || defined(__HIPCC__) || defined(__HIPCC_RTC__)
#define KERNEL extern "C" __global__
#define GLOBAL
#define UNROLL_OFF _Pragma("clang loop unroll(disable)")
#define GID (blockIdx.x * blockDim.x + threadIdx.x)
#define FMA(a,b,c) __builtin_fmaf(a,b,c)
#else
#define KERNEL __kernel
#define GLOBAL __global
#define UNROLL_OFF _Pragma("clang loop unroll(disable)")
#define GID get_global_id(0)
#define FMA(a,b,c) fma(a,b,c)
#endif

typedef unsigned int word;

#define MEMORY_WORDS (1u << 25)
#define LATENCY_WORDS (1u << 24)
#define STREAM_THREADS (1u << 20)
#define CHASE_STEPS (1u << 18)

KERNEL void bench_fp32(GLOBAL float *output, word seed)
{
    word i = (word)GID;
    float x = (float)((i + seed) & 1023u) * 0.0009765625f;
    float a = x, b = 0.71f - x, c = x + 0.375f, d = x - 0.25f;
    UNROLL_OFF
    for (word j = 0; j < 256; ++j) {
        a = FMA(a, 0.91f, b * 0.07f);
        b = FMA(b, 0.89f, c * 0.09f);
        c = FMA(c, 0.87f, d * 0.11f);
        d = FMA(d, 0.85f, a * 0.13f);
    }
    output[i] = a + b + c + d;
}

KERNEL void bench_int32(GLOBAL word *output, word seed)
{
    word i = (word)GID;
    word a = i + seed, b = i ^ 0x9e3779b9u, c = i ^ 0x12345678u, d = ~i;
    UNROLL_OFF
    for (word j = 0; j < 256; ++j) {
        a = (a * 1664525u + b) ^ (d >> 7);
        b = (b * 1664525u + c) ^ (a >> 7);
        c = (c * 1664525u + d) ^ (b >> 7);
        d = (d * 1664525u + a) ^ (c >> 7);
    }
    output[i] = a ^ b ^ c ^ d;
}

KERNEL void init_stream(GLOBAL word *data, word seed)
{
    word i = (word)GID;
    for (; i < MEMORY_WORDS; i += STREAM_THREADS)
        data[i] = i * 2654435761u + seed;
}

KERNEL void bench_stream(GLOBAL word *data, word seed)
{
    word i = (word)GID;
    for (; i < MEMORY_WORDS; i += STREAM_THREADS)
        data[MEMORY_WORDS + i] = data[i] + seed;
}

KERNEL void init_chase(GLOBAL word *data, word seed)
{
    word i = (word)GID;
    // A permutation over the full buffer. Neighbouring nodes land on different lines.
    for (; i < LATENCY_WORDS; i += STREAM_THREADS)
        data[i] = (i + 65521u) & (LATENCY_WORDS - 1u);
    if ((word)GID == 0) data[LATENCY_WORDS] = seed;
}

KERNEL void bench_chase(volatile GLOBAL word *data, word seed)
{
    word node = (data[LATENCY_WORDS] + seed) & (LATENCY_WORDS - 1u);
    UNROLL_OFF
    for (word i = 0; i < CHASE_STEPS; ++i)
        node = data[node];
    data[LATENCY_WORDS] = node;
}
