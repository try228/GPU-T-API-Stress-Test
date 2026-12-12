# GPU-T Stress Test & Benchmark Sidecar

Standalone Native AOT GPU benchmark and compute/graphics stress test for **GPU-T**.

## Run the Linux x64 package

Keep the executable, `libglfw.so.3` and `payloads/` together. From the extracted directory run

```bash
./GPU-T.StressTest --list-gpus
./GPU-T.StressTest -b vk -d 10
./GPU-T.StressTest -b dx7 -d 10
./GPU-T.StressTest -b dx11 --workload alu_fp32 -d 10
./GPU-T.StressTest -b dx12 --workload rop_rgba8 -d 10
./GPU-T.StressTest -b rocm --workload mem_bw -d 10
./GPU-T.StressTest --extended -b cl --workload alu_fp32 -d 10
```

The default backend is Vulkan. Use a positive duration for an automatic run. Vulkan and HIP timed runs work without a window. Other interactive backends may require a desktop session. With no duration, open the interactive controls or stop a continuous workload with Ctrl+C.

Direct3D uses an installed Wine or Proton runtime. For DX7 use a D7VK-capable build such as GE-Proton 11. Select a runtime with `--runtime GE-Proton`. When stdin is redirected the launcher prefers GE-Proton, then another compatible Proton, then Wine. Proton data lives under `~/.local/share/GPU-T/proton`.

The HIP bundle supplies the HIP runtime, HIPRTC and builtins. The host needs a compatible AMD driver, access to /dev/kfd and the render node, HSA, COMGR and their runtime dependencies. Check missing dependencies with `ldd payloads/rocm/libamdhip64.so`. HIP RT requires a supported RDNA device and a package built with the optional HIP RT worker.

Use `--extended` for OpenCL, Rusticl, oneAPI, CUDA, GLES and Zink. OpenCL enumerates its own devices. Check the active device printed by the backend. CUDA requires an installed CUDA driver or a separately configured compatible translation layer. Hardware and driver support determine which workloads can run.

---

## Prerequisites

### 1. Build Tools & Runtime
* **.NET 10.0 SDK** (or later)
* **Native AOT toolchain & system libraries**:
  * **Ubuntu / Debian**: `sudo apt install -y build-essential clang zlib1g-dev libgl1-mesa-dev libvulkan-dev glslang-tools spirv-tools`
  * **Arch Linux**: `sudo pacman -S base-devel clang zlib mesa vulkan-icd-loader glslang spirv-tools`
  * **Fedora**: `sudo dnf install -y clang gcc zlib-devel mesa-libGL-devel vulkan-loader-devel glslang spirv-tools`
* **Shader Compilers & Assemblers**:
  * **Slang Compiler (`slangc`)**: Must be installed and available in `$PATH`. Compiles compute, graphics (ROP/Depth), memory, modern Khronos/NV2 cooperative matrix, and Hardware Ray Tracing shaders into SPIR-V (profiles `spirv_1_0`, `spirv_1_3`, and `spirv_1_4`).
  * **GLSL Validator (`glslangValidator`)**: Must be installed and available in `$PATH`. Compiles legacy NVIDIA Cooperative Matrix 1 (`GL_NV_cooperative_matrix`) and Legacy Ray Tracing (`rt_nv.comp`) compute shaders into native SPIR-V.
  * **SPIR-V Assembler (`spirv-as`)**: Must be installed and available in `$PATH` (provided by `spirv-tools`). Used by the build target to assemble raw SPIR-V 1.3 assembly shaders (`.spvasm`) for specialized matrix/tensor instructions.
  * *(Note: Hardware Video workloads operate directly on fixed-function ASIC silicon and do not require SPIR-V shaders.)*

### 2. Runtime Drivers & Optional Tools
* **Vulkan 1.0+** capable driver and loader (`vulkan-tools`, Mesa / NVIDIA / Intel compute drivers). Requires instance extension `VK_KHR_get_physical_device_properties2`.
* **Hardware Ray Tracing** requires driver support for `VK_KHR_acceleration_structure`, `VK_KHR_buffer_device_address`, and `VK_KHR_ray_query` / `VK_KHR_ray_tracing_pipeline`.
* **Hardware Video Engines** require driver support for `VK_KHR_video_queue`, `VK_KHR_video_decode_queue`, and/or `VK_KHR_video_encode_queue`.
* **FFmpeg (`ffmpeg`)**: Recommended on Linux with VA-API support (`ffmpeg -hwaccel vaapi`) for workloads that use hardware media engines (AMD VCN, Intel QuickSync, NVIDIA NVENC/NVDEC).
* **Wine / Proton** (required only for Windows Direct3D backends via DXVK / VKD3D).
* **Vulkan Validation Layers** (`vulkan-validation-layers`), optional, for `--debug`.

---

## Build

### Linux release archive

The Linux build of the Windows payload uses a self-contained .NET executable. It needs Slang with the DXC library available. CI builds the same Windows project with Native AOT on Windows. Use a fresh output directory.

```bash
out=$(mktemp -d)
dotnet publish -c Release -r linux-x64 -o "$out"
dotnet publish Payloads/D3DPayload -c Release -r win-x64 -o "$out/payloads"
i686-w64-mingw32-gcc -O2 Payloads/DX7Payload/dx7_stress.c -o "$out/payloads/d3d7_stress.exe" -lddraw -ldxguid -luser32
bash scripts/bundle_rocm_runtime.sh "$out" /opt/rocm/lib
bash scripts/package_release.sh "$out"
bash scripts/smoke_release.sh artifacts/GPU-T.StressTest-linux-x64.tar.gz vk:alu_fp32 dx7 dx11 dx12 rocm
```

The archive has three launchable files: the Linux sidecar, the x86 DX7 payload and the x64 DX9/11/12 payload. Optional Linux native modules are shared libraries.

For HIP RT, configure `Payloads/GpuWorkers` with CMake and `-DGPUT_HIPRT=ON -DCMAKE_PREFIX_PATH=/opt/rocm`. Build and install it into the output directory before bundling. Set `HIPRT_LIB` if HIP RT is installed separately. The packager verifies both PE architectures, extracts the archive, runs the help command and generates a SHA-256 checksum. The smoke script takes an optional list of hardware tests. Each runs for two seconds plus startup and shutdown.

## Usage

```bash
./bin/Release/net10.0/linux-x64/publish/GPU-T.StressTest [options]
```

### Options

| Option                          | Description                                                                                          |
| ------------------------------- | ---------------------------------------------------------------------------------------------------- |
| `-b, --backend <api>`           | Target backend API. Default: `vk`.                                                                   |
| `-g, --gpu <index\|name>`       | Target GPU by numeric index (`0`, `1`) or vendor/device substring (`amd`, `intel`, `nvidia`).        |
| `-d, --duration <sec>`          | Test duration in seconds (`0` for unlimited). Default: `0`.                                          |
| `-m, --mock-gpu <target>`       | Override hardware detection profile: `nvidia` (RTX 5090), `intel` (Arc B580), `rdna3` (RX 7900 GRE), `pascal` (GTX 1080). |
| `--extended`                    | Enable additional backends.                                                             |
| `--debug`, `-dbg`, `--vk-debug` | Enable Vulkan debug messenger (`VK_EXT_debug_utils`) with colorized console output.                  |
| `--list-gpus`                   | List detected GPUs and PCI IDs, then exit.                                                           |
| `-h, --help`                    | Show help and exit.                                                                                  |

> **Tip:** You can also select the backend using the `API_backend` environment variable:
>
> ```bash
> API_backend=vk ./GPU-T.StressTest
> ```
>
> And select unfinished backends via `GPUT_EXPERIMENTAL=1` environment variable:
> ```bash
> GPUT_EXPERIMENTAL=1 ./GPU-T.StressTest
> ```
>
> CLI flags override environment variables.

---

## Supported Backends

### Native Linux

| Identifier           | Target API                                                               |
| -------------------- | ------------------------------------------------------------------------ |
| `gl`, `opengl`       | Desktop OpenGL 3.3 Core                                    |
| `gles`, `opengles`   | OpenGL ES 3.0                                                            |
| `vk`, `vulkan`       | Vulkan 1.0/1.3 Compute, Matrix, Hardware RT, Graphics & Video Pipelines  |
| `zink`               | OpenGL over Vulkan (Mesa Zink)                                           |
| `zink_es`            | OpenGL ES over Vulkan (Mesa Zink)                                        |
| `cl`, `opencl`       | OpenCL 1.2+ Compute                                                      |
| `mesa_cl`, `rusticl` | Mesa Rusticl (Rust-based OpenCL)                                         |
| `cuda`               | NVIDIA CUDA Driver API (native or via ZLUDA on AMD/Intel)                |
| `rocm`, `hip`        | AMD ROCm / HIP Runtime                                                   |
| `oapi`, `oneapi`     | Intel oneAPI Level Zero                                                  |

### Direct3D via Wine / Proton

| Identifier                   | Translation Layer                                     |
| ---------------------------- | ----------------------------------------------------- |
| `dx7`, `d7vk`, `wd3d_7`       | Direct3D 7 over D7VK or WineD3D                       |
| `dxvk_9`, `dx9`              | Direct3D 9 over Vulkan (DXVK)                         |
| `wd3d_9`                     | Direct3D 9 over OpenGL (WineD3D)                      |
| `dxvk_11`, `dx11`, `dxvk`    | Direct3D 11 over Vulkan (DXVK)                        |
| `wd3d_11`, `wd3d`, `wined3d` | Direct3D 11 over OpenGL (WineD3D)                     |
| `vkd3d`                      | Direct3D 12 over Vulkan (upstream Wine VKD3D)         |
| `vkd3d_p`, `dx12`            | Direct3D 12 over Vulkan (Valve VKD3D-Proton)          |

---

## Technical Notes

### Workloads

* Vulkan supports individual workloads such as `alu_fp32`, `mem_bw` and `rt_query` according to the device capabilities.
* HIP, CUDA and OpenCL support `alu_fp32`, `alu_int32`, `mem_bw`, `mem_stream` and `mem_lat`. HIP also supports `mat_fp16` and optionally `rt_query`. CUDA supports `mat_fp16` on compatible hardware. OptiX, XMX and Embree require separately built workers.
* DX7 supports `rop_rgba8`, `rop_blend`, `tmu_bdt` and `ds_earlyz`. DX9 supports `rop_rgba8` and `rop_blend`.
* GL, GLES and Zink support `mem_bw`, `rop_rgba8`, `rop_blend`, `rop_mrt2`, `rop_mrt4`, `rop_mrt8`, `rop_msaa` and `ds_stencil` subject to context capabilities.
* Level Zero supports `alu_fp32` and `alu_int32`.
* DX11 and DX12 offer ALU, ROP, texture and depth tests. DX12 exposes `vid_dec_h264` on drivers with D3D12 Video Decode and decode statistics. It repeats a synthetic H.264 IDR and reports successfully decoded frames. Use `--help` for command-line options.

### Mock Profiles

Use `--mock-gpu` to test device probing, UI layout, and RT matrix locking without specific physical hardware:

```bash
./GPU-T.StressTest -b vk -m nvidia   # RTX 5090 Blackwell profile (128 MB L2, SER, OMM, PosFetch, Full Tensor)
./GPU-T.StressTest -b vk -m rdna3    # RX 7900 GRE RDNA 3 profile (Infinity Cache, Ray Query, PosFetch, WMMA)
./GPU-T.StressTest -b vk -m intel    # Arc B580 Battlemage profile (Intel XMX / Int4, Hardware RT)
./GPU-T.StressTest -b vk -m pascal   # GTX 1080 Legacy Pascal profile (2 MB L2, No L3, Legacy NV_RT 2018)
```

### Multi-GPU Selection Limitations

* **Vulkan, OpenCL, CUDA, ROCm, Level Zero, DXVK, and VKD3D** can bind directly to any GPU via `-g <index|name>`.
* **Native OpenGL (`gl`, `gles`) and WineD3D (`wd3d_*`)** cannot reliably switch GPUs via `-g` because context creation depends on the default display server screen.
* To target a secondary GPU with OpenGL, use Zink:

  ```bash
  ./GPU-T.StressTest -b zink -g 1
  ```

*(There is no WineD3D-over-Zink path, as chaining WineD3D → OpenGL → Zink → Vulkan adds unnecessary overhead.)*
