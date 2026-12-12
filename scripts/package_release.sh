#!/usr/bin/env bash
# Package only the release files, never a Wine prefix, logs, debug symbols or shader caches.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
src=${1:?usage: package_release.sh <publish-directory> [output-directory]}
out=${2:-"$root/artifacts"}
name=GPU-T.StressTest-linux-x64
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
pkg=$temp/$name
mkdir -p "$pkg/payloads/rocm" "$out" "$temp/check"
for file in GPU-T.StressTest libglfw.so.3 payloads/d3d{,7}_stress.exe payloads/rocm/lib{amdhip64,hiprtc,hiprtc-builtins}.so; do
    [[ -s "$src/$file" ]] || { echo "Missing release file: $file" >&2; exit 1; }
done
install -m755 "$src/GPU-T.StressTest" "$pkg/"
cp -L "$src/libglfw.so.3" "$pkg/"
cp "$root/README.md" "$root/LICENSE" "$pkg/"
cp "$src"/payloads/d3d{,7}_stress.exe "$pkg/payloads/"
cp -a "$src"/payloads/rocm/*.so* "$pkg/payloads/rocm/"
for license in "$src"/payloads/rocm/LICENSE*; do
    if [[ -f "$license" ]]; then cp "$license" "$pkg/payloads/rocm/"; fi
done
if [[ -f "$src/payloads/libgput-hiprt.so" ]]; then
    cp "$src/payloads/libgput-hiprt.so" "$pkg/payloads/"
    test -s "$pkg/payloads/rocm/libhiprt64.so"
    cp "$src"/payloads/rocm/hiprt*{.hipfb,.bc} "$pkg/payloads/rocm/"
    cp -a "$src/payloads/rocm/include" "$pkg/payloads/rocm/"
fi
for worker in gput-xmx gput-embree gput-optix; do
    if [[ -f "$src/payloads/lib$worker.so" ]]; then
        cp "$src/payloads/lib$worker.so" "$pkg/payloads/"
        if [[ "$worker" == gput-optix ]]; then cp "$src/payloads/gput-optix.ptx" "$pkg/payloads/"; fi
    fi
done
file "$pkg/payloads/d3d7_stress.exe" | grep -q 'PE32 .*Intel 80386\|PE32 .*Intel i386'
file "$pkg/payloads/d3d_stress.exe" | grep -q 'PE32+ .*x86-64'
# Shared libraries may have executable mode bits. Count programs by format.
mapfile -t executables < <(find "$pkg" -type f -exec file {} + | grep -E ':.*(ELF .*executable|PE32.*executable)' || true)
if ((${#executables[@]} != 3)); then
    printf '%s\n' "Expected exactly three executables in the package." "${executables[@]}" >&2
    exit 1
fi
tar -C "$temp" -czf "$temp/$name.tar.gz" "$name"
tar -C "$temp/check" -xzf "$temp/$name.tar.gz"
check=$temp/check/$name
"$check/GPU-T.StressTest" --help >/dev/null
for lib in "$check"/payloads/rocm/*.so*; do test -s "$lib"; done
for file in "$check"/payloads/d3d{,7}_stress.exe; do cmp "$file" "$src/payloads/${file##*/}"; done
mv "$temp/$name.tar.gz" "$out/"
(cd "$out" && sha256sum "$name.tar.gz" >"$name.tar.gz.sha256" && sha256sum -c "$name.tar.gz.sha256")
