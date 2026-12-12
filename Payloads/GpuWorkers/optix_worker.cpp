#include "benchmark.h"

#include <cuda.h>
#include <optix.h>
#include <optix_function_table_definition.h>
#include <optix_stack_size.h>
#include <optix_stubs.h>

#include "optix_params.h"
#include <filesystem>
#include <fstream>
#include <iterator>

static void cuda_check(CUresult result, const char* call)
{
    if (result == CUDA_SUCCESS) return;
    const char* error = nullptr;
    cuGetErrorString(result, &error);
    throw std::runtime_error(std::string(call) + ": " + (error ? error : "CUDA error"));
}

static void optix_check(OptixResult result, const char* call)
{
    if (result != OPTIX_SUCCESS)
        throw std::runtime_error(std::string(call) + ": " + optixGetErrorName(result));
}

#define CU(call) cuda_check(call, #call)
#define OX(call) optix_check(call, #call)

struct Session {
    CUdevice device{};
    CUcontext context{};
    OptixDeviceContext optix{};
    OptixModule module{};
    OptixProgramGroup groups[3]{};
    OptixPipeline pipeline{};
    CUdeviceptr vertices{}, scratch{}, gas{}, output{}, sbt{}, params{};

    ~Session() {
        if (pipeline) optixPipelineDestroy(pipeline);
        for (auto group : groups) if (group) optixProgramGroupDestroy(group);
        if (module) optixModuleDestroy(module);
        if (optix) optixDeviceContextDestroy(optix);
        for (auto pointer : {vertices, scratch, gas, output, sbt, params})
            if (pointer) cuMemFree(pointer);
        if (context) cuDevicePrimaryCtxRelease(device);
    }
};

struct alignas(OPTIX_SBT_RECORD_ALIGNMENT) SbtRecord {
    char header[OPTIX_SBT_RECORD_HEADER_SIZE];
};

extern "C" int gput_run(int argc, char** argv)
{
    const auto shader = std::filesystem::path(argv[0]).parent_path() / "gput-optix.ptx";
    return worker_main(argc, argv, [&](const char* selector, int duration) {
        Session s;
        CU(cuInit(0));
        CU(cuDeviceGet(&s.device, std::stoi(selector)));
        CU(cuDevicePrimaryCtxRetain(&s.context, s.device));
        CU(cuCtxSetCurrent(s.context));
        OX(optixInit());
        OptixDeviceContextOptions contextOptions{};
        OX(optixDeviceContextCreate(s.context, &contextOptions, &s.optix));
        unsigned version{};
        OX(optixDeviceContextGetProperty(s.optix, OPTIX_DEVICE_PROPERTY_RTCORE_VERSION, &version, sizeof(version)));
        if (!version) throw std::runtime_error("OptiX reports no hardware RT cores on this GPU.");

        std::ifstream file(shader);
        if (!file) throw std::runtime_error("Missing OptiX PTX: " + shader.string());
        std::string ptx((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        OptixModuleCompileOptions moduleOptions{};
        OptixPipelineCompileOptions compile{};
        compile.traversableGraphFlags = OPTIX_TRAVERSABLE_GRAPH_FLAG_ALLOW_SINGLE_GAS;
        compile.numPayloadValues = 1;
        compile.numAttributeValues = 2;
        compile.pipelineLaunchParamsVariableName = "params";
        compile.usesPrimitiveTypeFlags = OPTIX_PRIMITIVE_TYPE_FLAGS_TRIANGLE;
        char log[4096]{};
        size_t logSize = sizeof(log);
        const auto created = optixModuleCreate(s.optix, &moduleOptions, &compile,
            ptx.data(), ptx.size(), log, &logSize, &s.module);
        if (created != OPTIX_SUCCESS) std::cerr << log << '\n';
        OX(created);

        OptixProgramGroupDesc descriptions[3]{};
        descriptions[0].kind = OPTIX_PROGRAM_GROUP_KIND_RAYGEN;
        descriptions[0].raygen.module = s.module;
        descriptions[0].raygen.entryFunctionName = "__raygen__trace";
        descriptions[1].kind = OPTIX_PROGRAM_GROUP_KIND_MISS;
        descriptions[1].miss.module = s.module;
        descriptions[1].miss.entryFunctionName = "__miss__trace";
        descriptions[2].kind = OPTIX_PROGRAM_GROUP_KIND_HITGROUP;
        descriptions[2].hitgroup.moduleCH = s.module;
        descriptions[2].hitgroup.entryFunctionNameCH = "__closesthit__trace";
        OptixProgramGroupOptions programOptions{};
        OX(optixProgramGroupCreate(s.optix, descriptions, 3, &programOptions, nullptr, nullptr, s.groups));
        OptixPipelineLinkOptions link{};
        link.maxTraceDepth = 1;
        OX(optixPipelineCreate(s.optix, &compile, &link, s.groups, 3, nullptr, nullptr, &s.pipeline));

        OptixStackSizes stack{};
        for (auto group : s.groups) OX(optixUtilAccumulateStackSizes(group, &stack, s.pipeline));
        unsigned fromTraversal{}, fromState{}, continuation{};
        OX(optixUtilComputeStackSizes(&stack, 1, 0, 0, &fromTraversal, &fromState, &continuation));
        OX(optixPipelineSetStackSize(s.pipeline, fromTraversal, fromState, continuation, 1));

        auto hostVertices = triangles();
        const auto vertexBytes = hostVertices.size() * sizeof(Vertex);
        CU(cuMemAlloc(&s.vertices, vertexBytes));
        CU(cuMemcpyHtoD(s.vertices, hostVertices.data(), vertexBytes));
        unsigned geometryFlags = OPTIX_GEOMETRY_FLAG_DISABLE_ANYHIT;
        OptixBuildInput mesh{};
        mesh.type = OPTIX_BUILD_INPUT_TYPE_TRIANGLES;
        mesh.triangleArray.vertexBuffers = &s.vertices;
        mesh.triangleArray.numVertices = static_cast<unsigned>(hostVertices.size());
        mesh.triangleArray.vertexFormat = OPTIX_VERTEX_FORMAT_FLOAT3;
        mesh.triangleArray.vertexStrideInBytes = sizeof(Vertex);
        mesh.triangleArray.flags = &geometryFlags;
        mesh.triangleArray.numSbtRecords = 1;
        OptixAccelBuildOptions build{};
        build.buildFlags = OPTIX_BUILD_FLAG_PREFER_FAST_TRACE;
        build.operation = OPTIX_BUILD_OPERATION_BUILD;
        OptixAccelBufferSizes sizes{};
        OX(optixAccelComputeMemoryUsage(s.optix, &build, &mesh, 1, &sizes));
        CU(cuMemAlloc(&s.scratch, sizes.tempSizeInBytes));
        CU(cuMemAlloc(&s.gas, sizes.outputSizeInBytes));

        TraceParams params{};
        OX(optixAccelBuild(s.optix, nullptr, &build, &mesh, 1, s.scratch, sizes.tempSizeInBytes,
            s.gas, sizes.outputSizeInBytes, &params.geometry, nullptr, 0));
        CU(cuCtxSynchronize());

        SbtRecord records[3]{};
        for (int i = 0; i < 3; ++i) OX(optixSbtRecordPackHeader(s.groups[i], &records[i]));
        CU(cuMemAlloc(&s.sbt, sizeof(records)));
        CU(cuMemcpyHtoD(s.sbt, records, sizeof(records)));
        OptixShaderBindingTable sbt{};
        sbt.raygenRecord = s.sbt;
        sbt.missRecordBase = s.sbt + sizeof(SbtRecord);
        sbt.hitgroupRecordBase = s.sbt + 2 * sizeof(SbtRecord);
        sbt.missRecordStrideInBytes = sbt.hitgroupRecordStrideInBytes = sizeof(SbtRecord);
        sbt.missRecordCount = sbt.hitgroupRecordCount = 1;

        CU(cuMemAlloc(&s.params, sizeof(params)));
        CU(cuMemAlloc(&s.output, RayCount * sizeof(unsigned)));
        params.output = reinterpret_cast<unsigned*>(s.output);
        auto launch = [&](unsigned seed) {
            params.seed = seed;
            CU(cuMemcpyHtoD(s.params, &params, sizeof(params)));
            OX(optixLaunch(s.pipeline, nullptr, s.params, sizeof(params), &sbt, 1024, RayCount / 1024, 1));
            CU(cuCtxSynchronize());
        };
        launch(0);
        unsigned sample[2]{};
        CU(cuMemcpyDtoH(sample, s.output, sizeof(sample)));
        validate_rays(sample);
        std::cout << "OptiX RT cores, version " << version << std::endl;
        measure(duration, RayCount / 1e6, "MRays/s", launch);
    });
}
