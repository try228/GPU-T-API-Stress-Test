#!/usr/bin/env bash
# Run only explicitly requested hardware tests. Each case is backend[:workload].
set -euo pipefail
archive=${1:?usage: smoke_release.sh archive.tar.gz [vk:alu_fp32 dx7 dx11 rocm ...]}
shift
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
tar -xzf "$archive" -C "$temp"
cd "$temp/GPU-T.StressTest-linux-x64"
app=./GPU-T.StressTest
"$app" --help >/dev/null
for bad in '--duration=-1' '--duration=invalid' '--backend=invalid'; do
    if timeout -k 2 5 "$app" "$bad" >check.log 2>&1; then
        echo "Accepted invalid argument $bad" >&2
        exit 1
    else
        test "$?" -eq 1
    fi
done
if (($#)); then "$app" --list-gpus; fi
failed=0
for spec in "$@"; do
    api=${spec%%:*}
    args=()
    if [[ "$spec" == *:* ]]; then args=(--workload "${spec#*:}"); fi
    case "$api" in
        cl|mesa_cl|cuda|oapi|gles|zink|zink_es) args+=(--extended) ;;
    esac
    if timeout -k 3 100 "$app" -b "$api" -d 2 "${args[@]}" </dev/null >case.log 2>&1 &&
        grep -q 'Execution completed successfully' case.log &&
        ! grep -Eq 'VK_ERROR_DEVICE_LOST|Fatal Error|Unhandled exception' case.log; then
        echo "PASS $spec"
        grep -E '^\[(Compute|Vulkan|ROCm|Level Zero|VRAM)\]|MRays/s|Payload:|Active Compute GPU:' case.log | tail -3 || true
    else
        echo "FAIL $spec" >&2
        tail -c 1000 case.log >&2
        failed=1
    fi
done
exit "$failed"
