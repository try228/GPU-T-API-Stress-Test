using System.Diagnostics;
using GPU_T.StressTest.Core;
using GPU_T.StressTest.Native.OpenGL;
using GPU_T.StressTest.Native.OpenCL;
using GPU_T.StressTest.Native.Vulkan;
using GPU_T.StressTest.Native.CUDA;
using GPU_T.StressTest.Native.Compute;
using GPU_T.StressTest.Native.ROCm;
using GPU_T.StressTest.Native.OneAPI;
using GPU_T.StressTest.Native.DirectX.Common;
using GPU_T.StressTest.Native.DirectX.DX9;
using GPU_T.StressTest.Native.DirectX.DX11;
using GPU_T.StressTest.Native.DirectX.DX12;
using GPU_T.StressTest.Runtimes;
using Silk.NET.Windowing.Glfw;
using Silk.NET.Input.Glfw;

namespace GPU_T.StressTest;

/// <summary>
/// Main entry point for the GPU-T Stress Test sidecar agent.
/// Parses CLI arguments, configures environment overrides, and routes execution to selected backend.
/// </summary>
public static class Program
{
    /// <summary>
    /// Application main execution entry point.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>Process exit code (0 on success, 1 on fatal error).</returns>
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--native-worker")
        {
            try { return NativeGpuWorker.RunModule(args); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }

        if (args.Length > 0 && args[0] == "--gl-worker")
            return RunGlWorker(args);

        // 1. Isolated ROCm compute worker process
        if (args.Length > 0 && args[0] == "--rocm-worker")
        {
            int workerGpu = 0;
            if (args.Length > 1 && int.TryParse(args[1], out int parsedGpu)) workerGpu = parsedGpu;

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
            try { RocmStressBenchmark.RunWorkerProcess(cts.Token, workerGpu); }
            catch (Exception ex) { Console.Error.WriteLine($"[ROCm] {ex.Message}"); return 1; }
            return 0;
        }

        // 2. CLI Argument Parsing
        string? backendStr = Environment.GetEnvironmentVariable("API_backend");
        string? gpuArg = null;
        string? workload = null;
        int duration = 0;
        bool useNativeD3D = false;
        bool enableDebug = false;
        bool allowExtended = false;
        MockGpuTarget mockGpu = MockGpuTarget.None;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if ((arg is "--backend" or "-b" or "--api" or "-a") && i + 1 < args.Length) backendStr = args[++i];
            else if (arg.StartsWith("-b=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--backend=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--api=", StringComparison.OrdinalIgnoreCase))
                backendStr = arg.Substring(arg.IndexOf('=') + 1);
            else if (arg is "--duration" or "-d" || arg.StartsWith("-d=") || arg.StartsWith("--duration="))
            {
                string? value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : ++i < args.Length ? args[i] : null;
                if (!int.TryParse(value, out duration) || duration < 0)
                {
                    Console.Error.WriteLine("Duration must be a non-negative integer in seconds.");
                    return 1;
                }
            }
            else if (arg == "--workload" && i + 1 < args.Length) workload = args[++i].ToLowerInvariant();
            else if (arg.StartsWith("--workload=", StringComparison.OrdinalIgnoreCase)) workload = arg["--workload=".Length..].ToLowerInvariant();
            else if (arg == "--workload") { Console.Error.WriteLine("Missing workload name."); return 1; }
            else if ((arg is "--gpu" or "-g" or "--device") && i + 1 < args.Length) gpuArg = args[++i];
            else if (arg.StartsWith("-g=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--gpu=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--device=", StringComparison.OrdinalIgnoreCase))
                gpuArg = arg.Substring(arg.IndexOf('=') + 1);
            else if ((arg is "--mock-gpu" or "-m") && i + 1 < args.Length)
            {
                mockGpu = ParseMockGpuTarget(args[++i]);
            }
            else if (arg.StartsWith("--mock-gpu=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("-m=", StringComparison.OrdinalIgnoreCase))
            {
                mockGpu = ParseMockGpuTarget(arg.Substring(arg.IndexOf('=') + 1));
            }
            else if ((arg is "--runtime" or "-r") && i + 1 < args.Length)
            {
                Environment.SetEnvironmentVariable("GPUT_RUNTIME", args[++i]);
            }
            else if (arg.StartsWith("-r=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--runtime=", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("GPUT_RUNTIME", arg.Substring(arg.IndexOf('=') + 1));
            }
            else if (arg is "--extended" or "--experimental" or "--allow-experimental" or "-exp")
            {
                allowExtended = true;
            }
            else if (arg is "--debug" or "-dbg" or "--vk-debug")
            {
                enableDebug = true;
            }
            else if (arg == "--list-gpus")
            {
                GpuDeviceManager.PrintGpuList();
                return 0;
            }
            else if (arg is "--help" or "-h")
            {
                PrintHelp();
                return 0;
            }
            else
            {
                Console.Error.WriteLine($"Unknown option or missing argument: {arg}");
                return 1;
            }
        }

        if (Environment.GetEnvironmentVariable("GPUT_EXTENDED") == "1" ||
            Environment.GetEnvironmentVariable("GPUT_EXPERIMENTAL") == "1" ||
            Environment.GetEnvironmentVariable("GPUT_EXPERIMENTAL_D3D") == "1")
        {
            allowExtended = true;
        }

        if (Environment.GetEnvironmentVariable("GPUT_DEBUG") == "1")
        {
            enableDebug = true;
        }

        // Default to Vulkan if no backend is specified
        if (string.IsNullOrWhiteSpace(backendStr))
        {
            backendStr = AppConfig.EnableVulkanSupport ? "vk" : "dx12";
        }

        try
        {
            var backend = BackendRouter.ParseBackend(backendStr);

            // Verify killswitches / feature flags
            if (!AppConfig.IsBackendEnabled(backend, allowExtended))
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"\n[Agent] Backend '{backend}' is currently disabled by AppConfig killswitch.");
                Console.WriteLine($"[Agent] Current status: {AppConfig.GetBackendStatus(backend)}");
                Console.WriteLine("[Agent] To force execution of extended backends, pass '--extended' or set GPUT_EXTENDED=1.\n");
                Console.ResetColor();
                return 1;
            }

            bool compute = (ComputeWorkload.Parse(workload) != null || workload == "mem_bw") &&
                backend is TargetBackend.Cl or TargetBackend.MesaCl or TargetBackend.Rocm or TargetBackend.Cuda;
            bool hardware = (backend == TargetBackend.Rocm && workload is "mat_fp16" or "rt_query") ||
                (backend == TargetBackend.Oapi && workload is "alu_fp32" or "alu_int32" or "mat_fp16" or "rt_query") ||
                (backend == TargetBackend.Cuda && workload is "mat_fp16" or "rt_pipe");
            bool gl = backend is TargetBackend.Gl or TargetBackend.Gles or TargetBackend.Zink or TargetBackend.ZinkEs
                && OpenGlStressBenchmark.Supports(workload);
            bool dx7 = backend is TargetBackend.D7vk or TargetBackend.WineD3d7
                && workload is "rop_rgba8" or "rop_blend" or "tmu_bdt" or "ds_earlyz";
            bool dx9 = backend is TargetBackend.Dxvk9 or TargetBackend.Wd3d9
                && workload is "rop_rgba8" or "rop_blend";
            bool dx11 = (backend is TargetBackend.Dxvk11 or TargetBackend.Wd3d11) && workload is
                "alu_fp32" or "alu_fp64" or "alu_int32" or "mem_bw" or "mem_lat" or "rop_rgba8" or "rop_rgba16f" or "rop_rgba32f"
                or "rop_blend" or "rop_mrt2" or "rop_mrt4" or "rop_mrt8" or "rop_msaa" or "ds_test" or "ds_write" or "ds_earlyz" or "ds_stencil" or "tmu_bdt" or "tmu_aniso" or "tmu_bc" or "tmu_3d";
            bool dx12 = backend is TargetBackend.Vkd3d or TargetBackend.Vkd3dP && workload is
                "alu_fp32" or "alu_fp16" or "alu_fp64" or "alu_int32" or "alu_int16" or "alu_int64" or "mem_bw" or "mem_lat"
                or "rop_rgba8" or "rop_rgba16f" or "rop_rgba32f" or "rop_blend" or "rop_mrt2" or "rop_mrt4" or "rop_mrt8" or "rop_msaa"
                or "ds_test" or "ds_write" or "ds_earlyz" or "ds_hiz" or "ds_stencil"
                or "tmu_bdt" or "tmu_aniso" or "tmu_bc" or "tmu_3d"
                or "rt_query" or "rt_pipe" or "rt_pos" or "vid_dec_h264";
            if (workload != null && !gl && !dx7 && !dx9 && !dx12 && !compute && !hardware && !dx11 && backend != TargetBackend.Vk)
                throw new ArgumentException($"Workload '{workload}' is unavailable for backend '{backend}'.");

            BackendRouter.ApplyEnvironmentOverrides(backend);

            var detectedGpus = GpuDeviceManager.EnumerateGpus();
            int selectedGpuIndex = GpuDeviceManager.ResolveGpuIndex(gpuArg, detectedGpus);
            var targetGpu = detectedGpus.Count > 0 ? detectedGpus[selectedGpuIndex] : null;

            GlfwWindowing.RegisterPlatform();
            GlfwInput.RegisterPlatform();

            Console.WriteLine("=== GPU-T Benchmark & Stress Test Sidecar (Native AOT) ===");
            Console.WriteLine($"[Agent] Target Backend: {backend}");
            if (allowExtended)
            {
                Console.ForegroundColor = ConsoleColor.DarkYellow;
                Console.WriteLine("[Agent] Extended backends override is ACTIVE.");
                Console.ResetColor();
            }
            if (enableDebug)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine("[Agent] Vulkan Debug Messenger Active (VK_EXT_debug_utils)");
                Console.ResetColor();
            }
            if (mockGpu != MockGpuTarget.None)
            {
                Console.ForegroundColor = ConsoleColor.Magenta;
                Console.WriteLine($"[Agent] Virtual Mock GPU Active: {mockGpu}");
                Console.ResetColor();
            }
            if (targetGpu != null && (gpuArg != null || backend is not (TargetBackend.Cl or TargetBackend.MesaCl or TargetBackend.Oapi or TargetBackend.Cuda or TargetBackend.Rocm)))
                Console.WriteLine($"[Agent] Target Device:  [{selectedGpuIndex}] {targetGpu.Name} ({targetGpu.Vendor})");

            using var lifecycle = new LifecycleManager(0);

            // Direct execution dispatch
            switch (backend)
            {
                case TargetBackend.Gl:
                case TargetBackend.Zink:
                case TargetBackend.Gles:
                case TargetBackend.ZinkEs:
                    RunOpenGl(lifecycle.Token, backend, duration, workload, selectedGpuIndex, gpuArg == null ? null : targetGpu);
                    break;
                case TargetBackend.Vk:
                    VulkanStressBenchmark.Run(lifecycle.Token, duration, selectedGpuIndex, mockGpu, enableDebug, workload);
                    break;
                case TargetBackend.Cl:
                case TargetBackend.MesaCl:
                    OpenClStressBenchmark.Run(lifecycle.Token, duration, isRusticl: backend == TargetBackend.MesaCl, gpuArg, selectedGpuIndex, workload);
                    break;
                case TargetBackend.Cuda:
                    CudaStressBenchmark.Run(lifecycle.Token, duration, selectedGpuIndex, workload, targetGpu: gpuArg == null ? null : targetGpu);
                    break;
                case TargetBackend.Rocm:
                    RocmStressBenchmark.Run(lifecycle.Token, duration, selectedGpuIndex, workload, targetGpu: gpuArg == null ? null : targetGpu);
                    break;
                case TargetBackend.Oapi:
                    OneApiStressBenchmark.Run(lifecycle.Token, duration, selectedGpuIndex, workload, targetGpu: gpuArg == null ? null : targetGpu);
                    break;

                case TargetBackend.D7vk:
                    var d7Runtime = BackendRouter.ResolveRuntime(backend, RuntimeScanner.DiscoverAll());
                    if (d7Runtime == null) throw new InvalidOperationException("No D7VK-capable Proton installation found.");
                    DirectXRunner.LaunchPayload(d7Runtime, "dx7", D3DTranslationLayer.Dxvk, targetGpu, duration, lifecycle.Token, workload: workload);
                    break;
                case TargetBackend.WineD3d7:
                    var wd7Runtime = BackendRouter.ResolveRuntime(backend, RuntimeScanner.DiscoverAll());
                    if (wd7Runtime == null) throw new InvalidOperationException("Wine runtime not found.");
                    DirectXRunner.LaunchPayload(wd7Runtime, "dx7", D3DTranslationLayer.WineD3D, targetGpu, duration, lifecycle.Token, workload: workload);
                    break;

                // Direct3D 9
                case TargetBackend.Dxvk9:
                    Dx9StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.Dxvk, targetGpu, useNativeD3D, workload);
                    break;
                case TargetBackend.Wd3d9:
                    Dx9StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.WineD3D, targetGpu, useNativeD3D, workload);
                    break;

                // Direct3D 11
                case TargetBackend.Dxvk11:
                    Dx11StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.Dxvk, targetGpu, useNativeD3D, workload);
                    break;
                case TargetBackend.Wd3d11:
                    Dx11StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.WineD3D, targetGpu, useNativeD3D, workload);
                    break;

                // Direct3D 12
                case TargetBackend.Vkd3d:
                    Dx12StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.Vkd3d, targetGpu, useNativeD3D, workload);
                    break;
                case TargetBackend.Vkd3dP:
                    Dx12StressBenchmark.Run(lifecycle.Token, duration, D3DTranslationLayer.Vkd3dProton, targetGpu, useNativeD3D, workload);
                    break;
            }

            Console.WriteLine("[Agent] Execution completed successfully. Exit code 0.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[Fatal Error] {ex.Message}");
            Console.ResetColor();
            return 1;
        }
    }

    private static MockGpuTarget ParseMockGpuTarget(string val) => val.ToLowerInvariant() switch
    {
        "nvidia" or "blackwell" or "nv" or "rtx" => MockGpuTarget.NvidiaBlackwell,
        "intel" or "battlemage" or "arc" or "xmx" => MockGpuTarget.IntelBattlemage,
        "amd" or "rdna3" or "radeon" => MockGpuTarget.AmdRdna3,
        "pascal" or "legacy" or "gtx" => MockGpuTarget.LegacyPascal,
        _ => MockGpuTarget.None
    };

    private static void RunOpenGl(CancellationToken ct, TargetBackend backend, int duration,
        string? workload, int selectedIndex, GpuDeviceDescriptor? target)
    {
        if (target == null)
        {
            OpenGlStressBenchmark.Run(ct, duration, backend is TargetBackend.Gles or TargetBackend.ZinkEs,
                backend is TargetBackend.Zink or TargetBackend.ZinkEs, selectedIndex, workload);
            return;
        }

        // Mesa can cache offload selection when Vulkan enumerates devices. Give the
        // GL context a new process with DRI_PRIME present from the start.
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Could not locate the GPU-T process.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        string entry = Environment.GetCommandLineArgs()[0];
        if (Path.GetExtension(entry).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(entry));

        start.ArgumentList.Add("--gl-worker");
        start.ArgumentList.Add(backend.ToString());
        start.ArgumentList.Add(duration.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add(workload ?? "");
        start.ArgumentList.Add(target.Vendor);
        start.Environment["DRI_PRIME"] = $"{target.VendorId:x4}:{target.DeviceId:x4}";
        if (backend is TargetBackend.Zink or TargetBackend.ZinkEs)
        {
            start.Environment["MESA_LOADER_DRIVER_OVERRIDE"] = "zink";
            start.Environment["GALLIUM_DRIVER"] = "zink";
        }
        if (target.VendorId == 0x10de)
        {
            start.Environment["__NV_PRIME_RENDER_OFFLOAD"] = "1";
            start.Environment["__GLX_VENDOR_LIBRARY_NAME"] = "nvidia";
        }

        using var worker = Process.Start(start) ?? throw new InvalidOperationException("Could not start the OpenGL worker.");
        while (!worker.WaitForExit(100))
        {
            if (!ct.IsCancellationRequested) continue;
            try { worker.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (worker.HasExited) { }
            worker.WaitForExit();
            return;
        }

        if (!ct.IsCancellationRequested && worker.ExitCode != 0)
            throw new InvalidOperationException($"OpenGL worker exited with code {worker.ExitCode}.");
    }

    private static int RunGlWorker(string[] args)
    {
        if (args.Length != 5 || !Enum.TryParse(args[1], out TargetBackend backend) || !int.TryParse(args[2], out int duration))
            return 1;
        try
        {
            using var lifecycle = new LifecycleManager(0);
            OpenGlStressBenchmark.Run(lifecycle.Token, duration, backend is TargetBackend.Gles or TargetBackend.ZinkEs,
                backend is TargetBackend.Zink or TargetBackend.ZinkEs, workload: args[3].Length == 0 ? null : args[3]);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OpenGL] {ex.Message}");
            return 1;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: GPU-T.StressTest [options]");
        Console.WriteLine("Options:");
        Console.WriteLine("  -b, --backend <api>     Select backend (default: vk)");
        Console.WriteLine("                         vk, gl, rocm, dx7, dx9, dx11, dx12, vkd3d, wined3d7/9/11");
        Console.WriteLine("                         --extended enables gles, zink, zink_es, cl, mesa_cl, cuda, oapi");
        Console.WriteLine("      --workload <id>    Vulkan: run one supported workload without a window");
        Console.WriteLine("                         OpenCL/HIP/CUDA: alu_fp32, alu_int32, mem_stream, mem_lat, mem_bw");
        Console.WriteLine("                         HIP: mat_fp16 or rt_query on supported GPUs");
        Console.WriteLine("                         oneAPI: alu_fp32 or alu_int32");
        Console.WriteLine("                         GL/GLES/Zink: mem_bw, rop_rgba8, rop_blend, rop_mrt2/4/8, rop_msaa, ds_stencil");
        Console.WriteLine("                         DX7: rop_rgba8, rop_blend, tmu_bdt, ds_earlyz");
        Console.WriteLine("                         DX9: rop_rgba8, rop_blend");
        Console.WriteLine("                         DX11 supports ROP, MRT, MSAA, depth/stencil and ALU tests");
        Console.WriteLine("                         DX12 supports ROP, MRT, MSAA, ALU, VRAM and vid_dec_h264");
        Console.WriteLine("  -g, --gpu <index|name>  Select target GPU device by numeric index (0, 1) or name substring");
        Console.WriteLine("  -r, --runtime <name|idx> Select Wine/Proton runtime (e.g. wine, proton, 1, 2)");
        Console.WriteLine("  -d, --duration <sec>    Initial test duration in seconds (0 = unlimited)");
        Console.WriteLine("  -m, --mock-gpu <vendor> Simulate virtual GPU architecture (nvidia, intel, rdna3, pascal)");
        Console.WriteLine("      --extended          Enable extended APIs and backends");
        Console.WriteLine("      --debug, -dbg       Enable Vulkan debug messenger (VK_EXT_debug_utils) callback logging");
        Console.WriteLine("      --list-gpus         Print list of all detected GPU devices and exit");
        Console.WriteLine("  -h, --help              Show this help information");
    }
}
