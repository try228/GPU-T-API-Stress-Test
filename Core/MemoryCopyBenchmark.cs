using System.Diagnostics;

namespace GPU_T.StressTest.Core;

internal static class MemoryCopyBenchmark
{
    public const int Bytes = 128 * 1024 * 1024;

    public static void Check(int result, string operation)
    {
        if (result != 0)
            throw new InvalidOperationException($"{operation} failed (0x{result:X8}).");
    }

    public static void Run(CancellationToken ct, int duration, Action copyAndWait)
    {
        Console.WriteLine("[VRAM] Device buffer copy, 128 MiB source + 128 MiB destination.");
        ct.ThrowIfCancellationRequested();
        copyAndWait();

        var clock = Stopwatch.StartNew();
        double last = 0;
        long copies = 0;
        while (!ct.IsCancellationRequested && (duration <= 0 || last < duration))
        {
            copyAndWait();
            copies++;
            last = clock.Elapsed.TotalSeconds;
        }

        if (copies != 0)
            Console.WriteLine($"[VRAM] {copies * (2.0 * Bytes) / last / 1e9:F2} GB/s read + write ({copies} completed copies in {last:F2}s).");
    }
}
