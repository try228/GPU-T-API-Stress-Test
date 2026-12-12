#include "intel_gpu.h"
#include <embree4/rtcore.h>
#include <cstring>

struct Scene {
    RTCDevice device{};
    RTCScene scene{};
    RTCGeometry mesh{};

    ~Scene() {
        if (mesh) rtcReleaseGeometry(mesh);
        if (scene) rtcReleaseScene(scene);
        if (device) rtcReleaseDevice(device);
    }
};

extern "C" int gput_run(int argc, char** argv)
{
    return worker_main(argc, argv, [](const char* selector, int duration) {
        const auto device = level_zero_gpu(selector);
        if (!rtcIsSYCLDeviceSupported(device))
            throw std::runtime_error("Embree SYCL does not support ray tracing on this GPU.");

        sycl::queue queue(device);
        Scene scene;
        scene.device = rtcNewSYCLDevice(queue.get_context(), nullptr);
        if (!scene.device)
            throw std::runtime_error("Could not initialize the Embree SYCL device. Check the Level Zero RTAS runtime.");
        scene.scene = rtcNewScene(scene.device);
        scene.mesh = rtcNewGeometry(scene.device, RTC_GEOMETRY_TYPE_TRIANGLE);
        if (!scene.scene || !scene.mesh)
            throw std::runtime_error("Could not allocate an Embree SYCL scene.");

        auto vertices = triangles();
        auto* positions = rtcSetNewGeometryBuffer(scene.mesh, RTC_BUFFER_TYPE_VERTEX, 0,
            RTC_FORMAT_FLOAT3, sizeof(Vertex), vertices.size());
        auto* indices = static_cast<unsigned*>(rtcSetNewGeometryBuffer(scene.mesh, RTC_BUFFER_TYPE_INDEX, 0,
            RTC_FORMAT_UINT3, 3 * sizeof(unsigned), Grid * Grid));
        if (!positions || !indices)
            throw std::runtime_error("Could not allocate Embree geometry buffers.");
        std::memcpy(positions, vertices.data(), vertices.size() * sizeof(Vertex));
        for (unsigned i = 0; i < vertices.size(); ++i) indices[i] = i;
        rtcCommitGeometry(scene.mesh);
        rtcAttachGeometry(scene.scene, scene.mesh);
        rtcCommitScene(scene.scene);
        RTCTraversable traversal = rtcGetSceneTraversable(scene.scene);
        if (!traversal || rtcGetDeviceError(scene.device) != RTC_ERROR_NONE)
            throw std::runtime_error("Failed to build the Embree RTAS.");

        SharedMemory<unsigned> results(queue, RayCount);
        auto* output = results.get();
        auto launch = [&](unsigned seed) {
            queue.parallel_for(sycl::range<1>(RayCount), [=](sycl::id<1> id) {
                unsigned i = static_cast<unsigned>(id[0]);
                unsigned cell = (i / 2 + seed) & 4095u;
                float offset = (i & 1u) ? 0.8f : 0.2f;
                RTCRayHit ray{};
                ray.ray.org_x = float(cell & 63u) + offset;
                ray.ray.org_y = float(cell >> 6) + offset;
                ray.ray.dir_z = 1.0f;
                ray.ray.tfar = 100.0f;
                ray.ray.mask = ~0u;
                ray.hit.geomID = RTC_INVALID_GEOMETRY_ID;
                RTCIntersectArguments args;
                rtcInitIntersectArguments(&args);
                args.feature_mask = RTC_FEATURE_FLAG_TRIANGLE;
                rtcTraversableIntersect1(traversal, &ray, &args);
                output[i] = ray.hit.geomID != RTC_INVALID_GEOMETRY_ID;
            }).wait_and_throw();
        };
        launch(0);
        validate_rays(output);
        std::cout << "Intel Embree SYCL / Level Zero: " << selector << std::endl;
        measure(duration, RayCount / 1e6, "MRays/s", launch);
    });
}
