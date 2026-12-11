#pragma once
#include <optix.h>

struct TraceParams {
    OptixTraversableHandle geometry;
    unsigned* output;
    unsigned seed;
};
