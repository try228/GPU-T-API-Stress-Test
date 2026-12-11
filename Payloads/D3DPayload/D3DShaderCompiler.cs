using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

internal static unsafe partial class D3DShaderCompiler
{
    [LibraryImport("d3dcompiler_47.dll", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int D3DCompile(byte* code, nuint length, string sourceName,
        nint defines, nint include, string entryPoint, string target, uint flags, uint effectFlags,
        nint* bytecode, nint* errors);

    public static byte[] Compile(byte[] source, string name, string target)
    {
        nint bytecode = 0, errors = 0;
        try
        {
            fixed (byte* code = source)
            {
                int hr = D3DCompile(code, (nuint)source.Length, name, 0, 0, "main", target, 0x8000, 0, &bytecode, &errors);
                if (hr < 0)
                {
                    string? diagnostic = errors == 0 ? null : Marshal.PtrToStringAnsi((nint)Pointer(errors));
                    throw new InvalidOperationException($"D3DCompile failed for {name} (0x{hr:X8}). {diagnostic}");
                }
            }

            var size = (delegate* unmanaged[Stdcall]<nint, nuint>)(*(nint**)bytecode)[4];
            return new ReadOnlySpan<byte>(Pointer(bytecode), checked((int)size(bytecode))).ToArray();
        }
        finally
        {
            Release(bytecode);
            Release(errors);
        }
    }

    private static void* Pointer(nint blob) => ((delegate* unmanaged[Stdcall]<nint, void*>)(*(nint**)blob)[3])(blob);

    public static void Check(int result, string call)
    {
        if (result < 0) throw new InvalidOperationException($"{call} failed (0x{result:X8}).");
    }

    public static void Release(nint obj)
    {
        if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)obj)[2])(obj);
    }
}

internal interface IDx11Workload : IDisposable
{
    void Run(nint context, int passes);
}
