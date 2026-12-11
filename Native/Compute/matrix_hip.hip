// ROCm emits hardware MFMA or WMMA through these builtins. The translation
// unit intentionally fails to compile on targets without either instruction.
using float4v = float __attribute__((ext_vector_type(4)));
using half4v  = _Float16 __attribute__((ext_vector_type(4)));
using float8v = float __attribute__((ext_vector_type(8)));
using half8v  = _Float16 __attribute__((ext_vector_type(8)));
using half16v = _Float16 __attribute__((ext_vector_type(16)));

extern "C" __global__ void bench_matrix(float* output, unsigned seed)
{
    const unsigned i = blockIdx.x * blockDim.x + threadIdx.x;
    const _Float16 a = (_Float16)(0.25f + ((i + seed) & 31u) * 0.001f);
    const _Float16 b = (_Float16)(0.5f + ((i ^ seed) & 31u) * 0.001f);
#if __has_builtin(__builtin_amdgcn_wmma_f32_16x16x16_f16_w32_gfx12) && defined(__GFX12__)
    half8v av = {a,a,a,a,a,a,a,a}, bv = {b,b,b,b,b,b,b,b};
    float8v c = {};
    for (unsigned k = 0; k < 512; ++k)
        c = __builtin_amdgcn_wmma_f32_16x16x16_f16_w32_gfx12(av, bv, c);
#elif defined(__gfx1100__) || defined(__gfx1101__) || defined(__gfx1102__) || defined(__gfx1103__) || defined(__gfx1150__) || defined(__gfx1151__) || defined(__gfx1152__) || defined(__gfx1153__)
    half16v av = {a,a,a,a,a,a,a,a,a,a,a,a,a,a,a,a}, bv = {b,b,b,b,b,b,b,b,b,b,b,b,b,b,b,b};
    float8v c = {};
    for (unsigned k = 0; k < 512; ++k)
        c = __builtin_amdgcn_wmma_f32_16x16x16_f16_w32(av, bv, c);
#elif defined(__gfx908__) || defined(__gfx90a__) || defined(__gfx942__) || defined(__gfx950__)
    half4v av = {a,a,a,a}, bv = {b,b,b,b};
    float4v c = {};
    for (unsigned k = 0; k < 512; ++k)
        c = __builtin_amdgcn_mfma_f32_16x16x16f16(av, bv, c, 0, 0, 0);
#else
#error "This benchmark requires an AMD WMMA or MFMA target"
#endif
    float sum = 0;
    for (unsigned j = 0; j < sizeof(c) / sizeof(float); ++j) sum += c[j];
    output[i] = sum;
}
