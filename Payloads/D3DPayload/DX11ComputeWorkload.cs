using System.Runtime.InteropServices;
using System.Text;
using static GPU_T.StressTest.Payloads.D3D.D3DShaderCompiler;

namespace GPU_T.StressTest.Payloads.D3D;

internal sealed unsafe class DX11ComputeWorkload : IDx11Workload
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc
    {
        public uint Size, Usage, BindFlags, CpuAccess, MiscFlags, Stride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InitialData
    {
        public void* Data;
        public uint Pitch, SlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferViewDesc
    {
        public uint Format, Dimension, FirstElement, ElementCount, Flags;
    }

    internal const int ChaseSteps = 65536;
    private const int ChaseNodes = 1 << 24;
    private const string ChaseShader = """
        RWBuffer<uint> nodes : register(u0);
        [numthreads(1, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID) {
            uint node = nodes[16777216];
            [loop] for (uint i = 0; i < 65536; i++)
                node = nodes[node];
            nodes[16777216] = node;
        }
        """;

    private readonly nint _shader;
    private readonly nint[] _views;
    private readonly uint _groups;

    private DX11ComputeWorkload(nint shader, nint[] views, uint groups)
    {
        _shader = shader;
        _views = views;
        _groups = groups;
    }

    public static DX11ComputeWorkload? TryCreate(nint device, string id)
    {
        // Each shader gets initialized buffers with the stride required by its UAV bindings.
        var (groups, elements, stride, count) = id switch
        {
            "alu_fp32" or "alu_fp64" or "alu_int32" => (2048u, 131072u, id == "alu_fp64" ? 8u : 4u, 1),
            "mem_bw" => (16384u, 8388608u, 16u, 2),
            "mem_lat" => (1u, (uint)ChaseNodes + 1u, 4u, 1),
            _ => (0u, 0u, 0u, 0)
        };
        if (count == 0) return null;

        var views = new nint[count];
        nint shader = 0;
        bool ready = false;
        try
        {
            byte[] source;
            if (id == "mem_lat")
            {
                source = Encoding.UTF8.GetBytes(ChaseShader);
            }
            else
            {
                using var stream = typeof(DX11ComputeWorkload).Assembly.GetManifestResourceStream($"Shaders.DX11.{id}.hlsl")
                    ?? throw new InvalidOperationException("Embedded HLSL resource is missing.");
                source = new byte[checked((int)stream.Length)];
                stream.ReadExactly(source);
            }
            byte[] binary = Compile(source, id, "cs_5_0");
            nint* table = *(nint**)device;
            var createShader = (delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)table[18];
            fixed (byte* code = binary)
                Check(createShader(device, code, (nuint)binary.Length, 0, &shader), "CreateComputeShader");

            var createBuffer = (delegate* unmanaged[Stdcall]<nint, BufferDesc*, InitialData*, nint*, int>)table[3];
            var createView = (delegate* unmanaged[Stdcall]<nint, nint, BufferViewDesc*, nint*, int>)table[8];
            bool typed = id == "mem_lat";
            BufferDesc desc = new()
            {
                Size = elements * stride,
                BindFlags = 0x80,
                MiscFlags = typed ? 0u : 0x40,
                Stride = typed ? 0 : stride
            };
            byte[] seed = new byte[desc.Size];
            if (id == "alu_fp64")
                MemoryMarshal.Cast<byte, double>(seed.AsSpan()).Fill(0.125);
            else if (id == "alu_fp32")
                MemoryMarshal.Cast<byte, float>(seed.AsSpan()).Fill(0.125f);
            else if (id == "mem_lat")
            {
                var nodes = MemoryMarshal.Cast<byte, uint>(seed.AsSpan());
                for (uint i = 0; i < ChaseNodes; i++)
                    nodes[(int)i] = (i + 65521u) & (ChaseNodes - 1);
            }
            else
            {
                new Random(1).NextBytes(seed);
            }

            fixed (byte* data = seed)
            fixed (nint* output = views)
            {
                InitialData initial = new() { Data = data };
                BufferViewDesc view = new() { Format = typed ? 42u : 0u, Dimension = 1, ElementCount = elements }; // R32_UINT for typed nodes
                for (int i = 0; i < count; i++)
                {
                    nint buffer = 0;
                    try
                    {
                        Check(createBuffer(device, &desc, i == 0 ? &initial : null, &buffer), "CreateBuffer");
                        Check(createView(device, buffer, &view, &output[i]), "CreateUnorderedAccessView");
                    }
                    finally { Release(buffer); }
                }
            }

            ready = true;
            return new DX11ComputeWorkload(shader, views, groups);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine($"[DX11] {id} unavailable: {ex.Message}");
            return null;
        }
        finally
        {
            if (!ready)
            {
                Release(shader);
                foreach (nint view in views) Release(view);
            }
        }
    }

    public void Run(nint context, int passes)
    {
        nint* table = *(nint**)context;
        var setShader = (delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)table[69];
        var setViews = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, uint*, void>)table[68];
        var dispatch = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)table[41];

        setShader(context, _shader, null, 0);
        fixed (nint* views = _views)
            setViews(context, 0, (uint)_views.Length, views, null);
        for (int pass = 0; pass < passes; pass++)
            dispatch(context, _groups, 1, 1);

        nint* empty = stackalloc nint[3];
        new Span<nint>(empty, 3).Clear();
        setViews(context, 0, (uint)_views.Length, empty, null);
        setShader(context, 0, null, 0);
    }

    public void Dispose()
    {
        Release(_shader);
        foreach (nint view in _views) Release(view);
    }
}
