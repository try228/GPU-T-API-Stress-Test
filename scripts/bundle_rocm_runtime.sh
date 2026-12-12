#!/usr/bin/env bash
# The target still needs amdgpu/KFD, HSA, COMGR and their system dependencies.
set -euo pipefail
prefix=${1:?usage: bundle_rocm_runtime.sh <publish-directory> [rocm-library-directory]}
roc_lib=${2:-/opt/rocm/lib}
target="$prefix/payloads/rocm"
mkdir -p "$target"

# Keep the ELF SONAME. HIPRTC and the native HIP RT worker load versioned names.
copy_library() {
    local source=$1 name soname
    name=$(basename "$source")
    soname=$(readelf -d "$source" | sed -n 's/.*(SONAME).*\[\(.*\)\].*/\1/p')
    cp -L "$source" "$target/$name"
    if [[ -n "$soname" && "$name" != "$soname" ]]; then
        ln -sfn "$name" "$target/$soname"
    fi
}
for library in libamdhip64.so libhiprtc.so libhiprtc-builtins.so; do
    copy_library "$roc_lib/$library"
done
for license in "$roc_lib"/../share/doc/hip/LICENSE* /usr/share/licenses/hip-runtime-amd/LICENSE; do
    if [[ -f "$license" ]]; then cp -L "$license" "$target/LICENSE-HIP"; break; fi
done
if [[ -f "$prefix/payloads/libgput-hiprt.so" ]]; then
    rt_lib=${HIPRT_LIB:-$roc_lib}
    for license in "$rt_lib"/../share/doc/hiprt/LICENSE* /usr/share/licenses/hiprt/LICENSE; do
        if [[ -f "$license" ]]; then cp -L "$license" "$target/LICENSE-HIPRT"; break; fi
    done
    copy_library "$rt_lib/libhiprt64.so"
    cp "$rt_lib"/hiprt*_amd.hipfb "$rt_lib"/hiprt*_amd_lib_linux.bc "$target/"
    mkdir -p "$target/include"
    cp -rL "$rt_lib/../include/hiprt" "$target/include/"
fi
