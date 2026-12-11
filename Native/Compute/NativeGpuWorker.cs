using System.Diagnostics;

namespace GPU_T.StressTest.Native.Compute;

internal static class NativeGpuWorker
{
    public static void Run(string worker, string device, int duration, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        string path = Path.Combine(AppContext.BaseDirectory, "payloads", worker);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Build the optional {worker} target from Payloads/GpuWorkers and install it in '{Path.GetDirectoryName(path)}'.", path);

        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        start.ArgumentList.Add(device);
        start.ArgumentList.Add(Math.Max(0, duration).ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {worker}.");
        while (!process.WaitForExit(100))
        {
            if (!ct.IsCancellationRequested) continue;
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            process.WaitForExit();
            return;
        }

        if (process.ExitCode != 0 && !ct.IsCancellationRequested)
            throw new InvalidOperationException($"{worker} failed (exit code {process.ExitCode}).");
    }
}
