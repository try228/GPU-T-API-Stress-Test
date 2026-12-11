using System.Runtime.InteropServices;
using static GPU_T.StressTest.Payloads.D3D.D3DShaderCompiler;

namespace GPU_T.StressTest.Payloads.D3D;

internal sealed unsafe class DX11GraphicsWorkload : IDx11Workload
{
    private readonly nint _context, _vertexShader, _pixelShader, _rasterizer, _blendState;
    private readonly nint[] _renderViews, _resources;
    private readonly string _id;
    private const int Width = 1920, Height = 1080;

    private DX11GraphicsWorkload(nint context, nint vs, nint ps, nint rs, nint blend, nint[] rtvs, nint[] resources, string id)
        => (_context, _vertexShader, _pixelShader, _rasterizer, _blendState, _renderViews, _resources, _id) = (context, vs, ps, rs, blend, rtvs, resources, id);

    public static DX11GraphicsWorkload? TryCreate(nint device, nint context, string id)
    {
        var (count, format) = id switch
        {
            "rop_rgba8" or "rop_blend" => (1, 28),
            "rop_rgba16f" => (1, 10), "rop_rgba32f" => (1, 2),
            "rop_mrt2" => (2, 28), "rop_mrt4" => (4, 28), "rop_mrt8" => (8, 28), _ => (0, 0)
        };
        if (count == 0) return null;
        byte[] vsCode, psCode;
        try
        {
            vsCode = ReadShader("vert_fullscreen");
            psCode = ReadShader(id == "rop_blend" ? "frag_rop_blend" : $"frag_{id}");
        }
        catch (InvalidOperationException) { return null; }

        nint* dev = *(nint**)device;
        var createVs = (delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)dev[12];
        var createPs = (delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)dev[15];
        var createRtv = (delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)dev[9];
        var createTexture = (delegate* unmanaged[Stdcall]<nint, DX11Runner.D3D11_TEXTURE2D_DESC*, void*, nint*, int>)dev[5];
        var createRasterizer = (delegate* unmanaged[Stdcall]<nint, int*, nint*, int>)dev[22];
        var createBlend = (delegate* unmanaged[Stdcall]<nint, void*, nint*, int>)dev[20];
        nint vs = 0, ps = 0, rs = 0, blend = 0;
        List<nint> resources = [];
        nint[] views = new nint[count];
        try
        {
            fixed (byte* v = vsCode, p = psCode)
            {
                D3DShaderCompiler.Check(createVs(device, v, (nuint)vsCode.Length, 0, &vs), "Create DX11 vertex shader");
                D3DShaderCompiler.Check(createPs(device, p, (nuint)psCode.Length, 0, &ps), "Create DX11 pixel shader");
            }
            int* rasterDesc = stackalloc int[] { 3, 1, 0, 0, 0, 0, 1, 0, 0, 0 };
            D3DShaderCompiler.Check(createRasterizer(device, rasterDesc, &rs), "Create DX11 rasterizer state");
            if (id == "rop_blend")
            {
                int* blendDesc = stackalloc int[19]; new Span<int>(blendDesc, 19).Clear();
                blendDesc[0] = 0; blendDesc[1] = 0; blendDesc[2] = 1; blendDesc[3] = 5; blendDesc[4] = 6; blendDesc[5] = 1;
                blendDesc[6] = 2; blendDesc[7] = 1; blendDesc[8] = 1; blendDesc[9] = 15;
                D3DShaderCompiler.Check(createBlend(device, blendDesc, &blend), "Create DX11 blend state");
            }
            var tex = new DX11Runner.D3D11_TEXTURE2D_DESC { Width = Width, Height = Height, MipLevels = 1, ArraySize = 1, Format = format, SampleDesc = new() { Count = 1 }, Usage = 0, BindFlags = 0x20 };
            for (int i = 0; i < count; i++)
            {
                nint resource = 0;
                D3DShaderCompiler.Check(createTexture(device, &tex, null, &resource), "Create DX11 render target");
                resources.Add(resource);
                nint view = 0;
                D3DShaderCompiler.Check(createRtv(device, resource, null, &view), "Create DX11 render view");
                views[i] = view;
                resources.Add(view);
            }
            return new DX11GraphicsWorkload(context, vs, ps, rs, blend, views, resources.ToArray(), id);
        }
        catch
        {
            foreach (nint resource in resources) D3DShaderCompiler.Release(resource);
            D3DShaderCompiler.Release(vs); D3DShaderCompiler.Release(ps); D3DShaderCompiler.Release(rs); D3DShaderCompiler.Release(blend);
            throw;
        }
    }

    private static byte[] ReadShader(string id)
    {
        using var stream = typeof(DX11GraphicsWorkload).Assembly.GetManifestResourceStream($"Shaders.DX11.{id}.hlsl")
            ?? throw new InvalidOperationException("DX11 shader resource is missing.");
        byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes); return bytes;
    }

    public void Run(nint ignored, int passes)
    {
        nint* ctx = *(nint**)_context;
        var setVs = (delegate* unmanaged[Stdcall]<nint,nint,nint*,uint,void>)ctx[11];
        var setPs = (delegate* unmanaged[Stdcall]<nint,nint,nint*,uint,void>)ctx[9];
        var setTopology = (delegate* unmanaged[Stdcall]<nint,int,void>)ctx[24];
        var setTargets = (delegate* unmanaged[Stdcall]<nint,uint,nint*,nint,void>)ctx[33];
        var clear = (delegate* unmanaged[Stdcall]<nint,nint,float*,void>)ctx[50];
        var draw = (delegate* unmanaged[Stdcall]<nint,uint,uint,void>)ctx[13];
        var setRaster = (delegate* unmanaged[Stdcall]<nint,nint,void>)ctx[43];
        var setViewport = (delegate* unmanaged[Stdcall]<nint,uint,Viewport*,void>)ctx[44];
        Viewport viewport = new() { Width = Width, Height = Height, MaxDepth = 1 };
        float* color = stackalloc float[] { 0, 0, 0, 0 };
        fixed (nint* views = _renderViews)
        {
            setVs(_context, _vertexShader, null, 0); setPs(_context, _pixelShader, null, 0); setRaster(_context, _rasterizer);
            nint* contextVtbl = *(nint**)_context;
            var setBlend = (delegate* unmanaged[Stdcall]<nint,nint,float*,uint,void>)contextVtbl[35];
            if (_blendState != 0) setBlend(_context, _blendState, color, uint.MaxValue);
            setTopology(_context, 4); setViewport(_context, 1, &viewport); setTargets(_context, (uint)_renderViews.Length, views, 0);
            for (int i = 0; i < _renderViews.Length; i++) clear(_context, _renderViews[i], color);
            for (int i = 0; i < passes; i++) draw(_context, 3, 0);
            setTargets(_context, 0, null, 0);
        }
    }
    public void Dispose() { foreach (nint item in _resources) D3DShaderCompiler.Release(item); D3DShaderCompiler.Release(_vertexShader); D3DShaderCompiler.Release(_pixelShader); D3DShaderCompiler.Release(_rasterizer); D3DShaderCompiler.Release(_blendState); }
    [StructLayout(LayoutKind.Sequential)] private struct Viewport { public float X,Y,Width,Height,MinDepth,MaxDepth; }
}
