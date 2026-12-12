using System.Diagnostics;
using GPU_T.StressTest.Core;
using GPU_T.StressTest.Runtimes;

namespace GPU_T.StressTest.Native.DirectX.Common;

public enum D3DTranslationLayer
{
    Dxvk,
    WineD3D,
    Vkd3d,
    Vkd3dProton
}

public static class DirectXRunner
{
    private const string ManagedPayload = "d3d_stress.exe";
    private const string NativePayload = "d3d_stress_native.exe";

    public static void LaunchPayload(
        RuntimeEnvironment runtime,
        string apiIdentifier,
        D3DTranslationLayer layer,
        GpuDeviceDescriptor? targetGpu,
        int durationSec,
        CancellationToken ct,
        bool useNativePayload = false,
        string? workload = null)
    {
        string targetExe = apiIdentifier == "dx7" ? "d3d7_stress.exe" : useNativePayload ? NativePayload : ManagedPayload;
        string payloadPath = Path.Combine(AppContext.BaseDirectory, targetExe);

        if (!File.Exists(payloadPath))
        {
            string subPath = Path.Combine(AppContext.BaseDirectory, "payloads", targetExe);
            payloadPath = File.Exists(subPath) ? subPath : payloadPath;
        }

        // Fallback to managed payload if native payload binary is missing
        if (!File.Exists(payloadPath) && useNativePayload)
        {
            Console.WriteLine($"[DirectXRunner] Native payload '{NativePayload}' not found. Falling back to managed '{ManagedPayload}'.");
            payloadPath = Path.Combine(AppContext.BaseDirectory, "payloads", ManagedPayload);
            useNativePayload = false;
        }

        if (!File.Exists(payloadPath))
        {
            throw new FileNotFoundException(
                $"Direct3D payload executable was not found!\n" +
                $"Build managed: 'dotnet publish Payloads/D3DPayload -c Release -r win-x64 -o {Path.GetDirectoryName(payloadPath)}'\n" +
                $"Build native C: 'bash Payloads/D3DPayload/NativeD3D/build_native.sh'");
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"\n[DirectXRunner] Runtime:           [{runtime.Type}] {runtime.Name}");
        Console.WriteLine($"[DirectXRunner] Direct3D API:      {apiIdentifier.ToUpperInvariant()} ({layer})");
        Console.WriteLine($"[DirectXRunner] Payload:           {Path.GetFileName(payloadPath)}");
        if (targetGpu != null)
        {
            Console.WriteLine($"[DirectXRunner] Target GPU Filter: [{targetGpu.Index}] {targetGpu.Name}");
        }
        Console.WriteLine($"[DirectXRunner] Duration:          {(durationSec > 0 ? $"{durationSec}s" : "Unlimited")}\n");
        Console.ResetColor();

        ProcessStartInfo psi = new()
        {
            FileName = runtime.ExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        if (runtime.Type == RuntimeType.Proton)
        {
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string compatData = Path.Combine(userHome, ".local", "share", "GPU-T", "proton");
            Directory.CreateDirectory(compatData);

            psi.Environment["STEAM_COMPAT_DATA_PATH"] = compatData;
            psi.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = Path.Combine(userHome, ".local/share/Steam");
            psi.ArgumentList.Add("run");
        }

        psi.ArgumentList.Add(payloadPath);
        psi.ArgumentList.Add("--api");
        psi.ArgumentList.Add(apiIdentifier);

        if (durationSec > 0)
        {
            psi.ArgumentList.Add("--duration");
            psi.ArgumentList.Add(durationSec.ToString());
        }

        psi.Environment["GPUT_CLI"] = "1";
        if (workload != null)
        {
            psi.ArgumentList.Add("--workload");
            psi.ArgumentList.Add(workload);
        }
        ApplyLayerEnvironment(psi, layer, targetGpu);
        if (apiIdentifier == "dx7" && layer == D3DTranslationLayer.Dxvk && D7vkProton.GetEnableFlag(runtime) is string flag)
        {
            D7vkProton.Configure(psi, flag);
            psi.Environment.TryAdd("DXVK_CONFIG", "dxvk.enablePresentWait = False");
        }

        string reportFile = $"gput-result-{Guid.NewGuid():N}.log";
        if (apiIdentifier != "dx7") psi.Environment["GPUT_RESULT_PATH"] = reportFile;
        var launchTime = DateTime.UtcNow;
        using var process = Process.Start(psi);
        if (process == null)
        {
            throw new InvalidOperationException($"Failed to spawn runtime process: {runtime.ExecutablePath}");
        }

        var timer = Stopwatch.StartNew();

        while (!process.WaitForExit(100))
        {
            if (ct.IsCancellationRequested || (durationSec > 0 && timer.Elapsed.TotalSeconds >= durationSec + 90.0))
            {
                Console.WriteLine("\n[DirectXRunner] Stopping Direct3D workload process tree...");
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited) { }
                if (!ct.IsCancellationRequested)
                    throw new TimeoutException("Direct3D payload exceeded the startup and execution timeout.");
                break;
            }
        }

        if (!ct.IsCancellationRequested && process.ExitCode != 0)
        {
            const string log = "d3d_payload_crash.log";
            if (apiIdentifier != "dx7" && File.Exists(log) && File.GetLastWriteTimeUtc(log) >= launchTime)
                Console.Error.WriteLine(File.ReadLines(log).FirstOrDefault(line => line.StartsWith("Message:")));
            throw new InvalidOperationException($"Direct3D payload process failed with exit code: {process.ExitCode}");
        }

        if (File.Exists(reportFile))
        {
            try { Console.Write(File.ReadAllText(reportFile)); }
            finally { File.Delete(reportFile); }
        }
        Console.WriteLine("[DirectXRunner] Direct3D execution completed successfully.");
    }

    private static void ApplyLayerEnvironment(ProcessStartInfo psi, D3DTranslationLayer layer, GpuDeviceDescriptor? targetGpu)
    {
        switch (layer)
        {
            case D3DTranslationLayer.Dxvk:
                psi.Environment["WINEDLLOVERRIDES"] = "d3d11,dxgi,d3d9=n,b";
                psi.Environment["PROTON_USE_WINED3D"] = "0";
                psi.Environment["DXVK_HUD"] = "fps,gpuload,version";
                if (targetGpu != null)
                {
                    psi.Environment["DXVK_FILTER_DEVICE_NAME"] = targetGpu.Name;
                }
                break;

            case D3DTranslationLayer.WineD3D:
                psi.Environment["WINEDLLOVERRIDES"] = "d3d11,dxgi,d3d9=b";
                psi.Environment["PROTON_USE_WINED3D"] = "1";
                break;

            case D3DTranslationLayer.Vkd3dProton:
                psi.Environment["WINEDLLOVERRIDES"] = "d3d12=n,b";
                psi.Environment["VKD3D_CONFIG"] = "dxr11,dxr";
                if (targetGpu != null)
                {
                    psi.Environment["VKD3D_FILTER_DEVICE_NAME"] = targetGpu.Name;
                }
                break;

            case D3DTranslationLayer.Vkd3d:
                psi.Environment["WINEDLLOVERRIDES"] = "d3d12=b";
                break;
        }

        if (targetGpu != null)
        {
            string pciTag = $"{targetGpu.VendorId:x4}:{targetGpu.DeviceId:x4}";
            psi.Environment["MESA_VK_DEVICE_SELECT"] = pciTag;

            if (targetGpu.VendorId == 0x10DE)
            {
                psi.Environment["__NV_PRIME_RENDER_OFFLOAD"] = "1";
                psi.Environment["__VK_LAYER_NV_optimus"] = "NVIDIA_only";
                psi.Environment["__GLX_VENDOR_LIBRARY_NAME"] = "nvidia";
            }
        }
    }
}
