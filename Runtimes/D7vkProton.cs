using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GPU_T.StressTest.Runtimes;

internal static partial class D7vkProton
{
    [GeneratedRegex(@"^(?:GE-Proton|Proton-GE)[- ]?(?<major>\d+)-\d+", RegexOptions.IgnoreCase)]
    private static partial Regex GeVersion();

    public static string? GetEnableFlag(RuntimeEnvironment runtime)
    {
        if (runtime.Type != RuntimeType.Proton)
            return null;

        var ge = GeVersion().Match(runtime.Name);
        bool isGe = ge.Success && int.TryParse(ge.Groups["major"].Value, out int major) && major >= 11;
        bool isCachy = runtime.Name.Contains("cachyos", StringComparison.OrdinalIgnoreCase);
        if (!isGe && !isCachy)
            return null;

        // Verify the installed launcher rather than selecting older releases by name alone.
        string launcher;
        try { launcher = File.ReadAllText(runtime.ExecutablePath); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        if (isCachy)
            return launcher.Contains("PROTON_D7VK_DDRAW", StringComparison.Ordinal) ? "PROTON_D7VK_DDRAW" :
                   launcher.Contains("PROTON_DXVK_DDRAW", StringComparison.Ordinal) ? "PROTON_DXVK_DDRAW" : null;

        if (launcher.Contains("PROTON_NO_D7VK", StringComparison.Ordinal))
            return string.Empty;
        return launcher.Contains("PROTON_USE_D7VK", StringComparison.Ordinal) ? "PROTON_USE_D7VK" : null;
    }

    public static void Configure(ProcessStartInfo process, string flag)
    {
        process.Environment.Remove("PROTON_USE_WINED3D");
        process.Environment.Remove("PROTON_NO_D7VK");
        process.Environment.Remove("PROTON_USE_D7VK");
        process.Environment.Remove("PROTON_D7VK_DDRAW");
        process.Environment.Remove("PROTON_DXVK_DDRAW");
        process.Environment.Remove("WINEDLLOVERRIDES");
        if (flag.Length > 0)
            process.Environment[flag] = "1";
    }
}
