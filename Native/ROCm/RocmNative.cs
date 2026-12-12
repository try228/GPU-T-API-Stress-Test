using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Native.ROCm;

/// <summary>
/// Direct P/Invoke bindings for AMD ROCm / HIP Runtime (libamdhip64.so, libhiprtc.so).
/// </summary>
public static unsafe partial class RocmNative
{
    private const string HipLib = "gput-hip";
    private const string RtcLib = "gput-hiprtc";

    static RocmNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(RocmNative).Assembly, ResolveLibrary);
    }

    private static nint ResolveLibrary(string name, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        string? libFile = name switch
        {
            HipLib => "libamdhip64.so",
            RtcLib => "libhiprtc.so",
            _ => null
        };
        if (libFile is null) return 0;

        if (NativeLibrary.TryLoad(libFile, assembly, searchPath, out nint systemHandle))
            return systemHandle;

        string[] candidatePaths =
        [
            Path.Combine("/opt/rocm/lib", libFile),
            Path.Combine(AppContext.BaseDirectory, "payloads", "rocm", libFile),
            Path.Combine(AppContext.BaseDirectory, "payloads", libFile),
            Path.Combine(AppContext.BaseDirectory, libFile)
        ];

        foreach (string path in candidatePaths)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out nint handle))
                return handle;
        }

        return 0;
    }

    /// <summary>HIP API success status code.</summary>
    public const int HIP_SUCCESS = 0;

    /// <summary>HIPRTC API success status code.</summary>
    public const int HIPRTC_SUCCESS = 0;

    [LibraryImport(HipLib, EntryPoint = "hipInit")]
    public static partial int hipInit(uint flags);

    [LibraryImport(HipLib, EntryPoint = "hipGetDeviceCount")]
    public static partial int hipGetDeviceCount(int* count);

    [LibraryImport(HipLib, EntryPoint = "hipGetDevice")]
    public static partial int hipGetDevice(int* deviceId);

    [LibraryImport(HipLib, EntryPoint = "hipSetDevice")]
    public static partial int hipSetDevice(int deviceId);

    [LibraryImport(HipLib, EntryPoint = "hipDeviceGetName")]
    public static partial int hipDeviceGetName(byte* name, int len, int deviceId);

    [LibraryImport(HipLib, EntryPoint = "hipDeviceReset")]
    public static partial int hipDeviceReset();

    [LibraryImport(HipLib)]
    public static partial int hipMemcpy(nint dst, nint src, nuint bytes, int kind);

    [LibraryImport(HipLib)]
    public static partial int hipMemset(nint dst, int value, nuint bytes);

    [LibraryImport(HipLib, EntryPoint = "hipMalloc")]
    public static partial int hipMalloc(nint* ptr, nuint size);

    [LibraryImport(HipLib, EntryPoint = "hipFree")]
    public static partial int hipFree(nint ptr);

    [LibraryImport(HipLib, EntryPoint = "hipModuleLoadData")]
    public static partial int hipModuleLoadData(nint* module, void* image);

    [LibraryImport(HipLib, EntryPoint = "hipModuleUnload")]
    public static partial int hipModuleUnload(nint module);

    [LibraryImport(HipLib, EntryPoint = "hipModuleGetFunction")]
    public static partial int hipModuleGetFunction(nint* function, nint module, byte* kname);

    [LibraryImport(HipLib, EntryPoint = "hipModuleLaunchKernel")]
    public static partial int hipModuleLaunchKernel(
        nint f,
        uint gridDimX, uint gridDimY, uint gridDimZ,
        uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes,
        nint stream,
        void** kernelParams,
        void** extra);

    [LibraryImport(HipLib, EntryPoint = "hipDeviceSynchronize")]
    public static partial int hipDeviceSynchronize();

    [LibraryImport(RtcLib, EntryPoint = "hiprtcCreateProgram")]
    public static partial int hiprtcCreateProgram(nint* prog, byte* src, byte* name, int numHeaders, byte** headers, byte** includeNames);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcDestroyProgram")]
    public static partial int hiprtcDestroyProgram(nint* prog);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcCompileProgram")]
    public static partial int hiprtcCompileProgram(nint prog, int numOptions, byte** options);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcGetCodeSize")]
    public static partial int hiprtcGetCodeSize(nint prog, nuint* codeSize);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcGetCode")]
    public static partial int hiprtcGetCode(nint prog, byte* code);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcGetProgramLogSize")]
    public static partial int hiprtcGetProgramLogSize(nint prog, nuint* logSize);

    [LibraryImport(RtcLib, EntryPoint = "hiprtcGetProgramLog")]
    public static partial int hiprtcGetProgramLog(nint prog, byte* log);
}
