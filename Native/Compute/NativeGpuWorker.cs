using System.Runtime.InteropServices;
using System.Diagnostics;

namespace GPU_T.StressTest.Native.Compute;

internal static unsafe class NativeGpuWorker
{
    private static string GetModulePath(string worker) =>
        Path.Combine(AppContext.BaseDirectory, "payloads", $"lib{worker}.so");

    public static int RunModule(string[] args)
    {
        if (args.Length != 4 || args[1] is not ("gput-hiprt" or "gput-optix" or "gput-xmx" or "gput-embree"))
            return 1;
        string path = GetModulePath(args[1]);
        nint module = NativeLibrary.Load(path);
        var run = (delegate* unmanaged[Cdecl]<int, nint*, int>)NativeLibrary.GetExport(module, "gput_run");
        nint* argv = stackalloc nint[4];
        argv[0] = Marshal.StringToCoTaskMemUTF8(path);
        argv[1] = Marshal.StringToCoTaskMemUTF8(args[2]);
        argv[2] = Marshal.StringToCoTaskMemUTF8(args[3]);
        argv[3] = 0;
        try { return run(3, argv); }
        finally
        {
            for (int i = 0; i < 3; i++) Marshal.FreeCoTaskMem(argv[i]);
            // The child exits immediately. GPU libraries may still have runtime threads.
        }
    }

    public static void Run(string worker, string device, int duration, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        string path = GetModulePath(worker);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Build the optional {worker} target from Payloads/GpuWorkers and install it in '{Path.GetDirectoryName(path)}'.", path);

        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        string entry = Environment.GetCommandLineArgs()[0];
        if (Path.GetExtension(entry).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(entry));
        start.ArgumentList.Add("--native-worker");
        start.ArgumentList.Add(worker);
        if (worker == "gput-hiprt")
        {
            string runtime = Path.Combine(AppContext.BaseDirectory, "payloads", "rocm");
            string? existing = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
            start.Environment["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(existing) ? runtime : runtime + Path.PathSeparator + existing;
        }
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
