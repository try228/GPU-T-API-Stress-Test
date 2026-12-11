using System.Diagnostics;
using System.Text;
using GPU_T.StressTest.Core;

namespace GPU_T.StressTest.Native.Compute;

internal sealed record ComputeWorkload(string Id, string Kernel, int Bytes, uint Groups, uint GroupSize,
    long Units, string Unit, string? InitKernel = null)
{
    public const uint StreamGroups = 16384;
    public const uint StreamGroupSize = 64;
    private const int LatencyBytes = (1 << 24) * sizeof(uint);
    private const int AluThreads = 1 << 18;

    public static ComputeWorkload? Parse(string? id) => id switch
    {
        "alu_fp32" => new(id, "bench_fp32", AluThreads * sizeof(float), AluThreads / 64, 64,
            AluThreads * 256L * 12, "GFLOP/s"),
        "alu_int32" => new(id, "bench_int32", AluThreads * sizeof(uint), AluThreads / 64, 64,
            AluThreads * 256L * 16, "GIOP/s"),
        "mem_stream" => new(id, "bench_stream", 2 * MemoryCopyBenchmark.Bytes, StreamGroups, StreamGroupSize,
            2 * MemoryCopyBenchmark.Bytes, "GB/s", "init_stream"),
        "mem_lat" => new(id, "bench_chase", LatencyBytes + sizeof(uint), 1, 1, 1 << 18, "ns/access", "init_chase"),
        _ => null
    };

    public static ComputeWorkload HardwareMatrix { get; } =
        new("mat_fp16", "bench_matrix", AluThreads * sizeof(float), AluThreads / 64, 64, 1, "dispatch/s");

    // The delegate must return after the device has completed the dispatch.
    public void Run(CancellationToken ct, int duration, Action<string, uint, uint, uint> dispatch)
    {
        if (ct.IsCancellationRequested) return;
        if (InitKernel != null) dispatch(InitKernel, StreamGroups, StreamGroupSize, 0);
        dispatch(Kernel, Groups, GroupSize, 0);

        Console.WriteLine($"[Compute] {Id}, {Bytes / (1024.0 * 1024):F1} MiB storage.");
        var clock = Stopwatch.StartNew();
        var sample = Stopwatch.StartNew();
        long launches = 0, sampledLaunches = 0;
        while (!ct.IsCancellationRequested && (duration <= 0 || clock.Elapsed.TotalSeconds < duration))
        {
            dispatch(Kernel, Groups, GroupSize, unchecked((uint)++launches));
            ++sampledLaunches;
            if (sample.Elapsed.TotalSeconds >= 1)
            {
                Report(sampledLaunches, sample.Elapsed.TotalSeconds);
                sampledLaunches = 0;
                sample.Restart();
            }
        }
        if (sampledLaunches > 0) Report(sampledLaunches, sample.Elapsed.TotalSeconds);
    }

    private void Report(long launches, double seconds)
    {
        double operations = (double)Units * launches;
        double result = Id switch
        {
            "mem_lat" => seconds * 1e9 / operations,
            "mat_fp16" => launches / seconds,
            _ => operations / seconds / 1e9
        };
        Console.WriteLine($"[Compute] {Id}: {result:F3} {Unit} over {launches} completed dispatches (host clock, includes synchronization).");
    }

    public static byte[] ReadResource(string name)
    {
        using var stream = typeof(ComputeWorkload).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing benchmark kernel resource '{name}'.");
        byte[] code = new byte[checked((int)stream.Length)];
        stream.ReadExactly(code);
        return code;
    }

    public static string OpenClSource => Encoding.UTF8.GetString(ReadResource("Compute.bench.cl"));
    public static string CudaSource(bool matrix) =>
        Encoding.UTF8.GetString(ReadResource(matrix ? "Compute.matrix_cuda.ptx" : "Compute.bench.ptx"));

    public static string HipSource(bool matrix) =>
        matrix ? Encoding.UTF8.GetString(ReadResource("Compute.matrix_hip.hip")) : "#define GPUT_HIP 1\n" + OpenClSource;
}
