#pragma once

#include <sycl/sycl.hpp>
#include "benchmark.h"

inline sycl::device level_zero_gpu(const std::string& name)
{
    std::vector<sycl::device> matches;
    for (const auto& device : sycl::device::get_devices(sycl::info::device_type::gpu)) {
        if (device.get_backend() == sycl::backend::ext_oneapi_level_zero &&
            device.get_info<sycl::info::device::vendor_id>() == 0x8086 &&
            device.get_info<sycl::info::device::name>() == name)
            matches.push_back(device);
    }
    if (matches.size() != 1)
        throw std::runtime_error("Expected exactly one Intel Level Zero GPU named '" + name + "'.");
    return matches.front();
}

template <class T>
class SharedMemory {
public:
    SharedMemory(sycl::queue& queue, size_t count) : queue_(queue), ptr_(sycl::malloc_shared<T>(count, queue)) {
        if (!ptr_) throw std::bad_alloc();
    }

    ~SharedMemory() { sycl::free(ptr_, queue_); }
    SharedMemory(const SharedMemory&) = delete;
    SharedMemory& operator=(const SharedMemory&) = delete;
    T* get() const { return ptr_; }

private:
    sycl::queue& queue_;
    T* ptr_;
};
