#include "benchmark.h"
#include <hip/hip_runtime_api.h>
#include <hiprt/hiprt.h>
#include <string_view>
#include <filesystem>

static void hip_check(hipError_t result, const char* call)
{
    if (result != hipSuccess)
        throw std::runtime_error(std::string(call) + ": " + hipGetErrorString(result));
}

static void rt_check(hiprtError result, const char* call)
{
    if (result != hiprtSuccess)
        throw std::runtime_error(std::string(call) + ": HIP RT error " + std::to_string(result));
}

#define HIP(call) hip_check(call, #call)
#define RT(call) rt_check(call, #call)

struct Session {
    hipDevice_t device{};
    hipCtx_t context{};
    hiprtContext rt{};
    hiprtGeometry geometry{};
    void *vertices{}, *temporary{}, *output{};

    ~Session() {
        if (geometry) hiprtDestroyGeometry(rt, geometry);
        if (rt) hiprtDestroyContext(rt);
        if (output) hipFree(output);
        if (temporary) hipFree(temporary);
        if (vertices) hipFree(vertices);
        if (context) hipDevicePrimaryCtxRelease(device);
    }
};

static constexpr char Kernel[] = R"(
#include <hiprt/hiprt_device.h>

extern "C" __global__ void trace(hiprtGeometry geometry, unsigned* output, unsigned seed)
{
    unsigned i = blockIdx.x * blockDim.x + threadIdx.x;
    unsigned cell = (i / 2 + seed) & 4095u;
    float offset = (i & 1u) ? 0.8f : 0.2f;
    hiprtRay ray{};
    ray.origin = {float(cell & 63u) + offset, float(cell >> 6) + offset, 0.0f};
    ray.direction = {0.0f, 0.0f, 1.0f};
    ray.maxT = 100.0f;
    hiprtGeomTraversalClosest traversal(geometry, ray);
    output[i] = traversal.getNextHit().hasHit();
}
)";

extern "C" int gput_run(int argc, char** argv)
{
    return worker_main(argc, argv, [argv](const char* selector, int duration) {
        const int ordinal = std::stoi(selector);
        HIP(hipInit(0));
        HIP(hipSetDevice(ordinal));
        hipDeviceProp_t properties{};
        HIP(hipGetDeviceProperties(&properties, ordinal));
        const std::string_view arch = properties.gcnArchName;
        if (!(arch.substr(0, 6) == "gfx103" || arch.substr(0, 5) == "gfx11" || arch.substr(0, 5) == "gfx12"))
            throw std::runtime_error("HIP RT hardware traversal requires a supported RDNA GPU.");

        Session session;
        HIP(hipDeviceGet(&session.device, ordinal));
        HIP(hipDevicePrimaryCtxRetain(&session.context, session.device));
        HIP(hipCtxSetCurrent(session.context));
        auto vertices = triangles();
        const auto vertexBytes = vertices.size() * sizeof(Vertex);
        HIP(hipMalloc(&session.vertices, vertexBytes));
        HIP(hipMemcpy(session.vertices, vertices.data(), vertexBytes, hipMemcpyHostToDevice));
        HIP(hipMalloc(&session.output, RayCount * sizeof(unsigned)));

        hiprtContextCreationInput context{session.context, session.device, hiprtDeviceAMD};
        RT(hiprtCreateContext(HIPRT_API_VERSION, context, session.rt));

        hiprtGeometryBuildInput mesh{};
        mesh.type = hiprtPrimitiveTypeTriangleMesh;
        mesh.primitive.triangleMesh.vertices = session.vertices;
        mesh.primitive.triangleMesh.vertexCount = static_cast<unsigned>(vertices.size());
        mesh.primitive.triangleMesh.vertexStride = sizeof(Vertex);
        mesh.primitive.triangleMesh.triangleCount = Grid * Grid;
        hiprtBuildOptions options{hiprtBuildFlagBitPreferHighQualityBuild};
        size_t scratchBytes{};
        RT(hiprtGetGeometryBuildTemporaryBufferSize(session.rt, mesh, options, scratchBytes));
        if (scratchBytes) HIP(hipMalloc(&session.temporary, scratchBytes));
        RT(hiprtCreateGeometry(session.rt, mesh, options, session.geometry));
        RT(hiprtBuildGeometry(session.rt, hiprtBuildOperationBuild, mesh, options, session.temporary, nullptr, session.geometry));
        HIP(hipDeviceSynchronize());

        const char* entry = "trace";
        auto headers = std::filesystem::path(argv[0]).parent_path() / "rocm/include";
        if (!std::filesystem::exists(headers / "hiprt/hiprt_device.h")) headers = GPUT_HIPRT_INCLUDE;
        std::string include = "-I" + headers.string();
        const char* compilerOptions[] = {include.c_str()};
        hiprtApiFunction trace{};
        RT(hiprtBuildTraceKernels(session.rt, 1, &entry, Kernel, "trace.hip", 0, nullptr, nullptr,
            1, compilerOptions, 0, 0, nullptr, &trace, nullptr, false));
        auto launch = [&](unsigned seed) {
            void* args[] = {&session.geometry, &session.output, &seed};
            HIP(hipModuleLaunchKernel(static_cast<hipFunction_t>(trace), RayCount / 64, 1, 1,
                64, 1, 1, 0, nullptr, args, nullptr));
            HIP(hipDeviceSynchronize());
        };
        launch(0);
        unsigned sample[2]{};
        HIP(hipMemcpy(sample, session.output, sizeof(sample), hipMemcpyDeviceToHost));
        validate_rays(sample);
        std::cout << "HIP RT: " << properties.name << std::endl;
        measure(duration, RayCount / 1e6, "MRays/s", launch);
    });
}
