#include <cuda_runtime.h>
#include "optix_params.h"
#include <optix_device.h>

extern "C" { __constant__ TraceParams params; }

extern "C" __global__ void __raygen__trace()
{
    const unsigned i = optixGetLaunchIndex().x + optixGetLaunchIndex().y * optixGetLaunchDimensions().x;
    const unsigned cell = (i / 2 + params.seed) & 4095u;
    const float offset = (i & 1u) ? 0.8f : 0.2f;
    unsigned hit = 0;
    optixTrace(params.geometry, make_float3(float(cell & 63u) + offset, float(cell >> 6) + offset, 0.0f),
        make_float3(0.0f, 0.0f, 1.0f), 0.0f, 100.0f, 0.0f, 255,
        OPTIX_RAY_FLAG_DISABLE_ANYHIT, 0, 1, 0, hit);
    params.output[i] = hit;
}

extern "C" __global__ void __closesthit__trace() { optixSetPayload_0(1); }
extern "C" __global__ void __miss__trace() { optixSetPayload_0(0); }
