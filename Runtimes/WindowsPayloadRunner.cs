using System.Diagnostics;

namespace GPU_T.StressTest.Runtimes;

/// <summary>
/// Executes Direct3D stress-testing payloads inside Wine or Proton prefixes.
/// </summary>
public static class WindowsPayloadRunner
{
    /// <summary>
    /// Launches a Windows payload (.exe) inside the selected runtime environment.
    /// </summary>
    /// <param name="runtime">The target Wine/Proton runtime.</param>
    /// <param name="payloadExePath">Path to the Windows D3D executable.</param>
    /// <param name="ct">Cancellation token for process lifecycle.</param>
    public static void Launch(RuntimeEnvironment runtime, string payloadExePath, CancellationToken ct)
    {
        Console.WriteLine($"[PayloadRunner] Launching {Path.GetFileName(payloadExePath)} via {runtime.Name}...");

        ProcessStartInfo psi = new()
        {
            FileName = runtime.ExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (runtime.Type == RuntimeType.Proton)
        {
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string compatData = Path.Combine(Path.GetTempPath(), "gput_proton_prefix");
            Directory.CreateDirectory(compatData);

            psi.Environment["STEAM_COMPAT_DATA_PATH"] = compatData;
            psi.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = Path.Combine(userHome, ".local/share/Steam");
            psi.ArgumentList.Add("run");
        }
        psi.ArgumentList.Add(payloadExePath);

        if (Path.GetFileName(payloadExePath).Equals("d3d7_stress.exe", StringComparison.OrdinalIgnoreCase) &&
            D7vkProton.GetEnableFlag(runtime) is string d7vkFlag)
        {
            D7vkProton.Configure(psi, d7vkFlag);
        }

        // Inject D3D Overlay / HUD options
        psi.Environment["DXVK_HUD"] = "fps,frametimes,gpuload";
        psi.Environment["VKD3D_CONFIG"] = "dxr11,dxr";

        using var process = Process.Start(psi);
        if (process == null) throw new InvalidOperationException("Failed to launch runner process.");

        while (!process.WaitForExit(100))
        {
            if (ct.IsCancellationRequested)
            {
                Console.WriteLine("[PayloadRunner] Stopping runner process tree...");
                process.Kill(entireProcessTree: true);
                break;
            }
        }
    }
}