#!/usr/bin/env bash
# Bundles minimal ROCm/HIP runtime libraries into <publish-directory>/payloads/rocm
# without copying the entire ROCm SDK.
#
# System prerequisites that cannot be safely redistributed and must be installed
# on the target machine:
#   - AMDGPU kernel driver (/dev/kfd) with user in `video` and `render` groups
#   - HSA runtime (hsa-rocr / hsa-runtime64) and AMD COMGR (amd_comgr)
#   - HIP RT (hiprt) + hiprt_device.h headers in /opt/rocm/include if using gput-hiprt
#     when not bundled
set -euo pipefail

prefix=${1:?usage: bundle_rocm_runtime.sh <publish-directory> [rocm-library-directory]}
roc_lib=${2:-/opt/rocm/lib}
target="$prefix/payloads/rocm"
mkdir -p "$target"

for library in libamdhip64.so libhiprtc.so libhiprtc-builtins.so; do
    source="$roc_lib/$library"
    if [[ ! -e "$source" ]]; then
        printf 'Missing ROCm library: %s\n' "$source" >&2
        exit 1
    fi
    cp -aL "$source" "$target/$library"
done

if [[ -e "$roc_lib/libhiprt64.so" ]]; then
    cp -aL "$roc_lib/libhiprt64.so" "$target/libhiprt64.so"
fi

for library in "$target"/*.so; do
    patchelf --set-soname "$(basename "$library")" "$library"
    patchelf --set-rpath '$ORIGIN:/opt/rocm/lib' "$library"
done

if [[ -f "$prefix/payloads/gput-hiprt" ]]; then
    patchelf --set-rpath '$ORIGIN:$ORIGIN/rocm:/opt/rocm/lib' "$prefix/payloads/gput-hiprt"
fi
