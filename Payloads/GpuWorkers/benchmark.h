#pragma once

#include <chrono>
#include <cstdlib>
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>

constexpr unsigned Grid = 64;
constexpr unsigned RayCount = 1u << 20;
struct Vertex { float x, y, z; };

inline std::vector<Vertex> triangles()
{
    std::vector<Vertex> mesh;
    mesh.reserve(Grid * Grid * 3);
    for (unsigned y = 0; y < Grid; ++y) {
        for (unsigned x = 0; x < Grid; ++x) {
            // Stagger the triangles in Z and leave gaps so batches contain hits and misses.
            float z = 2.0f + (x ^ y) * 0.015625f;
            mesh.push_back({float(x), float(y), z});
            mesh.push_back({x + 0.85f, float(y), z});
            mesh.push_back({float(x), y + 0.85f, z});
        }
    }
    return mesh;
}

inline void validate_rays(const unsigned* results)
{
    if (results[0] != 1 || results[1] != 0)
        throw std::runtime_error("Ray validation failed: expected a hit followed by a miss.");
}

template <class Launch>
void measure(int duration, double workPerLaunch, const char* unit, Launch launch)
{
    using clock = std::chrono::steady_clock;
    const auto start = clock::now();
    auto sample = start;
    unsigned launches = 0;
    for (unsigned seed = 0;; ++seed) {
        launch(seed);
        ++launches;
        const auto now = clock::now();
        const double seconds = std::chrono::duration<double>(now - sample).count();
        const bool finished = duration > 0 && now - start >= std::chrono::seconds(duration);
        if (seconds >= 1.0 || finished) {
            std::cout << launches * workPerLaunch / seconds << ' ' << unit << std::endl;
            launches = 0;
            sample = now;
        }
        if (finished) return;
    }
}

template <class Run>
int worker_main(int argc, char** argv, Run run)
{
    try {
        if (argc != 3) throw std::runtime_error("Expected a GPU selector and duration in seconds.");
        run(argv[1], std::stoi(argv[2]));
        return 0;
    } catch (const std::exception& e) {
        std::cerr << e.what() << '\n';
        return 1;
    }
}
