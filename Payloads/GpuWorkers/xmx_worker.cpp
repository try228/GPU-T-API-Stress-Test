#include "intel_gpu.h"
#include <sycl/ext/oneapi/experimental/matrix/matrix.hpp>
#include <algorithm>
#include <cmath>

namespace matrix = sycl::ext::oneapi::experimental::matrix;
namespace device_info = sycl::ext::oneapi::experimental::info::device;

extern "C" int gput_run(int argc, char** argv)
{
    return worker_main(argc, argv, [](const char* selector, int duration) {
        constexpr size_t M = 8, N = 16, K = 16, Subgroup = 16;
        constexpr size_t Tiles = 4096, Iterations = 512;
        const auto device = level_zero_gpu(selector);
        auto combinations = device.get_info<device_info::matrix_combinations>();
        const bool available = std::any_of(combinations.begin(), combinations.end(), [](const auto& shape) {
            using matrix::matrix_type;
            return shape.atype == matrix_type::fp16 && shape.btype == matrix_type::fp16 &&
                shape.ctype == matrix_type::fp32 && shape.dtype == matrix_type::fp32 &&
                ((shape.msize == M && shape.nsize == N && shape.ksize == K) ||
                 (shape.max_msize >= M && shape.max_nsize >= N && shape.max_ksize >= K));
        });
        if (!available)
            throw std::runtime_error("The GPU did not report the required FP16/FP32 XMX matrix shape.");
        sycl::queue queue(device);
        SharedMemory<sycl::half> aMemory(queue, M * K), bMemory(queue, K * N);
        SharedMemory<float> outputMemory(queue, Tiles * M * N);
        auto *a = aMemory.get(), *b = bMemory.get();
        auto* output = outputMemory.get();
        std::fill_n(a, M * K, sycl::half(0.25f));
        std::fill_n(b, K * N, sycl::half(0.5f));

        auto launch = [&](unsigned) {
            queue.parallel_for(sycl::nd_range<1>{Tiles * Subgroup, Subgroup},
                [=](sycl::nd_item<1> item) [[sycl::reqd_sub_group_size(Subgroup)]] {
                    auto group = item.get_sub_group();
                    matrix::joint_matrix<sycl::sub_group, sycl::half, matrix::use::a, M, K, matrix::layout::row_major> am;
                    matrix::joint_matrix<sycl::sub_group, sycl::half, matrix::use::b, K, N, matrix::layout::row_major> bm;
                    matrix::joint_matrix<sycl::sub_group, float, matrix::use::accumulator, M, N> cm;
                    using Space = sycl::access::address_space;
                    using Decor = sycl::access::decorated;
                    matrix::joint_matrix_load(group, am, sycl::address_space_cast<Space::global_space, Decor::no>(a), K);
                    matrix::joint_matrix_load(group, bm, sycl::address_space_cast<Space::global_space, Decor::no>(b), N);
                    matrix::joint_matrix_fill(group, cm, 0.0f);
                    for (size_t j = 0; j < Iterations; ++j)
                        matrix::joint_matrix_mad(group, cm, am, bm, cm);
                    auto* tile = output + item.get_group_linear_id() * M * N;
                    matrix::joint_matrix_store(group, cm, sycl::address_space_cast<Space::global_space, Decor::no>(tile),
                        N, matrix::layout::row_major);
                }).wait_and_throw();
        };

        launch(0);
        if (!std::isfinite(output[0]) || std::abs(output[0] - Iterations * K * 0.125f) > 0.01f)
            throw std::runtime_error("XMX validation failed.");
        std::cout << "Intel XMX: " << selector << std::endl;
        measure(duration, Tiles * Iterations * M * N * K * 2.0 / 1e12, "TFLOP/s", launch);
    });
}
