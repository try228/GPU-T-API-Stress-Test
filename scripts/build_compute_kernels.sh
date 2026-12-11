#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
kernels="$root/Native/Compute"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT

clang -x cuda --cuda-device-only -nocudainc -nocudalib --cuda-gpu-arch=sm_52 \
    -DGPUT_CUDA -O2 -S "$kernels/bench.cl" -o "$scratch/bench.ptx"
clang -x cl -cl-std=CL1.2 -target spir64 -Xclang -finclude-default-header \
    -O2 -emit-llvm -c "$kernels/bench.cl" -o "$scratch/bench.bc"
llvm-spirv --spirv-max-version=1.2 "$scratch/bench.bc" -o "$scratch/bench.spv"
spirv-val --target-env opencl2.2 "$scratch/bench.spv"

# Drop debugging file paths from the generated PTX and keep the OpenCL IL as readable assembly.
sed '/^[[:space:]]*\.file[[:space:]]/d' "$scratch/bench.ptx" > "$kernels/bench.ptx"
spirv-dis "$scratch/bench.spv" -o "$kernels/compute_bench.spvasm"
clang -x cuda --cuda-device-only -nocudainc -nocudalib --cuda-gpu-arch=sm_80 \
    -O2 -S "$kernels/matrix_cuda.cu" -o "$scratch/matrix.ptx"
sed '/^[[:space:]]*\.file[[:space:]]/d' "$scratch/matrix.ptx" > "$kernels/matrix_cuda.ptx"
