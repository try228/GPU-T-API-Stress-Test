using System.Runtime.InteropServices;
using System.Text;
using static GPU_T.StressTest.Payloads.D3D.D3DShaderCompiler;

namespace GPU_T.StressTest.Payloads.D3D;

internal sealed unsafe class DX11RasterWorkload : IDx11Workload
{
    private const int Bc1 = 71, Rgba8 = 28, Rgba16Float = 10, Rgba32Float = 2, Depth24Stencil8 = 45;
    private const uint ShaderResourceBind = 0x08, RenderTargetBind = 0x20, DepthStencilBind = 0x40;
    private const uint FormatRenderTarget = 0x4000, FormatBlendable = 0x8000, FormatMsaaResolve = 0x40000;
    private const uint ClearDepth = 1, ClearStencil = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Viewport
    {
        public float X, Y, Width, Height, MinDepth, MaxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StencilFace
    {
        public int Fail, DepthFail, Pass, Comparison;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DepthStencilDesc
    {
        public int DepthEnable, DepthWrite, DepthFunc, StencilEnable;
        public byte ReadMask, WriteMask;
        public StencilFace Front, Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendTarget
    {
        public int Enable, Src, Dst, Op, SrcAlpha, DstAlpha, AlphaOp;
        public byte WriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendDesc
    {
        public int AlphaToCoverage, Independent;
        // With independent blending disabled, only the first entry is used.
        public BlendTarget First;
        public fixed uint Rest[7 * 8];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Subresource
    {
        public void* Data;
        public uint Pitch, SlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SamplerDesc
    {
        public int Filter, AddressU, AddressV, AddressW;
        public float MipBias;
        public uint MaxAnisotropy;
        public int Comparison;
        public fixed float Border[4];
        public float MinLod, MaxLod;
    }

    private readonly List<nint> _owned = [];
    private readonly nint[] _targets;
    private readonly string _id;
    private readonly int _format;
    private nint _vs, _ps, _color, _resolved, _depthView, _depthState, _blendState, _sourceView, _sampler;

    private DX11RasterWorkload(string id, int colors, int format)
    {
        _id = id;
        _targets = new nint[colors];
        _format = format;
    }

    public static DX11RasterWorkload? TryCreate(nint device, string id)
    {
        var (colors, format) = id switch
        {
            "rop_rgba8" or "rop_blend" or "rop_msaa" or "tmu_bdt" or "tmu_aniso" or "tmu_bc" or "tmu_3d" => (1, Rgba8),
            "rop_rgba16f" => (1, Rgba16Float),
            "rop_rgba32f" => (1, Rgba32Float),
            "rop_mrt2" => (2, Rgba8),
            "rop_mrt4" => (4, Rgba8),
            "rop_mrt8" => (8, Rgba8),
            "ds_test" or "ds_write" or "ds_earlyz" or "ds_stencil" => (0, Depth24Stencil8),
            _ => (-1, 0)
        };
        if (colors < 0) return null;

        var workload = new DX11RasterWorkload(id, colors, format);
        try
        {
            workload.Initialize(device);
            return workload;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            workload.Dispose();
            Console.Error.WriteLine($"[DX11] {id} unavailable: {ex.Message}");
            return null;
        }
    }

    private void Initialize(nint device)
    {
        nint* api = *(nint**)device;
        _vs = CreateShader(device, api[12], ReadShader(Vertex), "vs_5_0");
        if (_targets.Length == 0)
        {
            _depthView = CreateView(device, api[10], CreateTexture(device, _format, DepthStencilBind, 1));
            const int always = 8, less = 2, keep = 1, increment = 7;
            bool stencil = _id == "ds_stencil";
            StencilFace face = new() { Fail = keep, DepthFail = keep, Pass = increment, Comparison = always };
            DepthStencilDesc desc = new()
            {
                DepthEnable = stencil ? 0 : 1,
                DepthWrite = (_id is "ds_write" or "ds_earlyz") ? 1 : 0,
                DepthFunc = _id == "ds_write" ? always : less,
                StencilEnable = stencil ? 1 : 0,
                ReadMask = 0xff, WriteMask = 0xff,
                Front = face, Back = face
            };
            var create = (delegate* unmanaged[Stdcall]<nint, DepthStencilDesc*, nint*, int>)api[21];
            nint state;
            Check(create(device, &desc, &state), "CreateDepthStencilState");
            _depthState = Own(state);
            return;
        }

        bool msaa = _id == "rop_msaa";
        bool blend = _id == "rop_blend";
        var checkFormat = (delegate* unmanaged[Stdcall]<nint, int, uint*, int>)api[29];
        uint flags;
        Check(checkFormat(device, _format, &flags), "CheckFormatSupport");
        uint required = FormatRenderTarget | (blend ? FormatBlendable : 0) | (msaa ? FormatMsaaResolve : 0);
        if ((flags & required) != required)
            throw new NotSupportedException("The selected render-target format lacks the required capabilities.");

        uint samples = msaa ? 8u : 1u;
        if (msaa)
        {
            var qualityLevels = (delegate* unmanaged[Stdcall]<nint, int, uint, uint*, int>)api[30];
            uint levels;
            Check(qualityLevels(device, _format, samples, &levels), "CheckMultisampleQualityLevels");
            if (levels == 0) throw new NotSupportedException("The selected format does not support 8× MSAA.");
        }

        bool textured = _id.StartsWith("tmu_", StringComparison.Ordinal);
        string pixelSource = textured ? TextureFragment(_id) : Fragment(_targets.Length);
        _ps = CreateShader(device, api[15], ReadShader(pixelSource), "ps_5_0");
        if (textured)
            CreateTextureSource(device, api);
        for (int i = 0; i < _targets.Length; i++)
        {
            nint texture = CreateTexture(device, _format, RenderTargetBind, samples);
            _targets[i] = CreateView(device, api[9], texture);
            if (msaa) _color = texture;
        }
        if (msaa) _resolved = CreateTexture(device, _format, RenderTargetBind, 1);
        if (blend)
        {
            const int srcAlpha = 5, invSrcAlpha = 6, one = 2, add = 1;
            BlendDesc desc = new()
            {
                First = new BlendTarget
                {
                    Enable = 1, Src = srcAlpha, Dst = invSrcAlpha, Op = add,
                    SrcAlpha = one, DstAlpha = invSrcAlpha, AlphaOp = add, WriteMask = 15
                }
            };
            var create = (delegate* unmanaged[Stdcall]<nint, BlendDesc*, nint*, int>)api[20];
            nint state;
            Check(create(device, &desc, &state), "CreateBlendState");
            _blendState = Own(state);
        }
    }

    public void Run(nint context, int passes)
    {
        nint* api = *(nint**)context;
        var setVs = (delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)api[11];
        var setPs = (delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)api[9];
        var setTextures = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)api[8];
        var setSamplers = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)api[10];
        var setTopology = (delegate* unmanaged[Stdcall]<nint, int, void>)api[24];
        var setViewport = (delegate* unmanaged[Stdcall]<nint, uint, Viewport*, void>)api[44];
        var setTargets = (delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)api[33];
        var setDepth = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)api[36];
        var setBlend = (delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)api[35];
        var clearDepth = (delegate* unmanaged[Stdcall]<nint, nint, uint, float, byte, void>)api[53];
        var draw = (delegate* unmanaged[Stdcall]<nint, uint, uint, void>)api[13];
        var resolve = (delegate* unmanaged[Stdcall]<nint, nint, uint, nint, uint, int, void>)api[57];
        var clearTarget = (delegate* unmanaged[Stdcall]<nint, nint, float*, void>)api[50];

        Viewport viewport = new() { Width = PixelUiEngine.BaseWidth, Height = PixelUiEngine.BaseHeight, MaxDepth = 1 };
        setViewport(context, 1, &viewport);
        setTopology(context, 4); // TRIANGLELIST
        setVs(context, _vs, null, 0);
        setPs(context, _ps, null, 0);
        setDepth(context, _depthState, 0);
        setBlend(context, _blendState, null, uint.MaxValue);
        nint view = _sourceView, sampler = _sampler;
        if (view != 0)
        {
            setTextures(context, 0, 1, &view);
            setSamplers(context, 0, 1, &sampler);
        }

        if (_depthView != 0)
            clearDepth(context, _depthView, _id == "ds_stencil" ? ClearStencil : ClearDepth, _id == "ds_test" ? 0.25f : 1.0f, 0);
        if (_blendState != 0)
        {
            float* black = stackalloc float[4] { 0, 0, 0, 0 };
            clearTarget(context, _targets[0], black);
        }

        fixed (nint* targets = _targets)
        {
            setTargets(context, (uint)_targets.Length, targets, _depthView);
            for (int pass = 0; pass < passes; pass++)
            {
                draw(context, 3, 3u * (uint)pass);
                if (_resolved != 0)
                {
                    setTargets(context, 0, null, 0);
                    resolve(context, _resolved, 0, _color, 0, _format);
                    if (pass + 1 < passes)
                        setTargets(context, 1, targets, 0);
                }
            }
        }

        setTargets(context, 0, null, 0);
        if (view != 0)
        {
            nint empty = 0;
            setTextures(context, 0, 1, &empty);
            setSamplers(context, 0, 1, &empty);
        }
        setDepth(context, 0, 0);
        setBlend(context, 0, null, uint.MaxValue);
        setVs(context, 0, null, 0);
        setPs(context, 0, null, 0);
    }

    public void Dispose()
    {
        for (int i = _owned.Count - 1; i >= 0; i--) Release(_owned[i]);
        _owned.Clear();
    }

    private nint Own(nint obj)
    {
        _owned.Add(obj);
        return obj;
    }

    private void CreateTextureSource(nint device, nint* api)
    {
        nint texture = _id == "tmu_3d" ? CreateVolume(device, api[6]) : CreateTexture2DSource(device, api[5]);
        _sourceView = CreateView(device, api[7], texture);
        bool anisotropic = _id == "tmu_aniso";
        SamplerDesc sampler = new()
        {
            Filter = anisotropic ? 0x55 : 0x15, // ANISOTROPIC and MIN_MAG_MIP_LINEAR
            AddressU = 1, AddressV = 1, AddressW = 1,
            MaxAnisotropy = anisotropic ? 16u : 1u, Comparison = 1, MaxLod = float.MaxValue
        };
        var createSampler = (delegate* unmanaged[Stdcall]<nint, SamplerDesc*, nint*, int>)api[23];
        nint state;
        Check(createSampler(device, &sampler, &state), "CreateSamplerState");
        _sampler = Own(state);
    }

    private nint CreateTexture2DSource(nint device, nint function)
    {
        const uint size = 1024;
        bool compressed = _id == "tmu_bc", anisotropic = _id == "tmu_aniso";
        int sourceFormat = compressed ? Bc1 : Rgba8;
        uint mipCount = anisotropic ? 11u : 1u;
        uint pitch = compressed ? size / 4 * 8 : size * 4;
        uint rows = compressed ? size / 4 : size;
        byte[] image = new byte[pitch * rows * (anisotropic ? 2 : 1)];
        new Random(7).NextBytes(image);

        DX11Runner.D3D11_TEXTURE2D_DESC desc = new()
        {
            Width = size, Height = size, MipLevels = mipCount, ArraySize = 1,
            Format = sourceFormat, BindFlags = ShaderResourceBind, Usage = 1,
            SampleDesc = new DX11Runner.DXGI_SAMPLE_DESC { Count = 1 }
        };

        var createTexture = (delegate* unmanaged[Stdcall]<nint, DX11Runner.D3D11_TEXTURE2D_DESC*, Subresource*, nint*, int>)function;
        nint texture;
        fixed (byte* pixels = image)
        {
            Subresource* levels = stackalloc Subresource[(int)mipCount];
            uint offset = 0;
            for (int i = 0; i < mipCount; i++)
            {
                uint rowSize = pitch >> i, levelRows = rows >> i;
                levels[i] = new Subresource { Data = pixels + offset, Pitch = rowSize, SlicePitch = rowSize * levelRows };
                offset += levels[i].SlicePitch;
            }

            Check(createTexture(device, &desc, levels, &texture), "CreateTexture2D(texture test)");
        }
        return Own(texture);
    }

    private nint CreateVolume(nint device, nint function)
    {
        const uint size = 128;
        byte[] image = new byte[size * size * size * 4];
        new Random(7).NextBytes(image);

        // D3D11_TEXTURE3D_DESC contains nine consecutive 32-bit fields.
        uint* desc = stackalloc uint[9] { size, size, size, 1, Rgba8, 1, ShaderResourceBind, 0, 0 };
        var create = (delegate* unmanaged[Stdcall]<nint, uint*, Subresource*, nint*, int>)function;
        nint texture;
        fixed (byte* pixels = image)
        {
            Subresource initial = new() { Data = pixels, Pitch = size * 4, SlicePitch = size * size * 4 };
            Check(create(device, desc, &initial, &texture), "CreateTexture3D");
        }
        return Own(texture);
    }

    private nint CreateTexture(nint device, int format, uint bind, uint samples)
    {
        DX11Runner.D3D11_TEXTURE2D_DESC desc = new()
        {
            Width = PixelUiEngine.BaseWidth, Height = PixelUiEngine.BaseHeight,
            MipLevels = 1, ArraySize = 1, Format = format, BindFlags = bind,
            SampleDesc = new DX11Runner.DXGI_SAMPLE_DESC { Count = samples }
        };

        var create = (delegate* unmanaged[Stdcall]<nint, DX11Runner.D3D11_TEXTURE2D_DESC*, void*, nint*, int>)(*(nint**)device)[5];
        nint texture;
        Check(create(device, &desc, null, &texture), "CreateTexture2D");
        return Own(texture);
    }

    private nint CreateView(nint device, nint function, nint texture)
    {
        var create = (delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)function;
        nint view;
        Check(create(device, texture, null, &view), "CreateRenderTargetView/CreateDepthStencilView");
        return Own(view);
    }

    private nint CreateShader(nint device, nint function, byte[] source, string profile)
    {
        byte[] binary = Compile(source, _id, profile);
        var create = (delegate* unmanaged[Stdcall]<nint, byte*, nuint, nint, nint*, int>)function;
        nint shader;
        fixed (byte* bytes = binary)
            Check(create(device, bytes, (nuint)binary.Length, 0, &shader), "CreateVertexShader/CreatePixelShader");
        return Own(shader);
    }

    private static byte[] ReadShader(string source) => Encoding.UTF8.GetBytes(source);

    private const string Vertex = """
        struct VertexOutput {
            float4 position : SV_Position;
            nointerpolation float passIndex : TEXCOORD0;
        };
        VertexOutput main(uint vertex : SV_VertexID) {
            uint corner = vertex % 3;
            VertexOutput output;
            output.position = float4(corner == 1 ? 3.0 : -1.0, corner == 2 ? -3.0 : 1.0, 0.5, 1.0);
            output.passIndex = float(vertex / 3);
            return output;
        }
        """;

    private static string TextureFragment(string id)
    {
        if (id == "tmu_3d")
            return """
                Texture3D<float4> image : register(t0);
                SamplerState filterState : register(s0);
                float4 main(float4 position : SV_Position, nointerpolation float passIndex : TEXCOORD0) : SV_Target {
                    float3 uv = float3(position.xy, position.x + position.y + passIndex * 12.0) * 0.0078125;
                    return 0.25 * (
                        image.Sample(filterState, uv) +
                        image.Sample(filterState, uv + float3(0.12, 0.17, 0.23)) +
                        image.Sample(filterState, uv + float3(0.34, 0.41, 0.47)) +
                        image.Sample(filterState, uv + float3(0.57, 0.63, 0.69)));
                }
                """;

        return $$"""
            Texture2D<float4> image : register(t0);
            SamplerState filterState : register(s0);
            float4 main(float4 position : SV_Position, nointerpolation float passIndex : TEXCOORD0) : SV_Target {
                float2 uv = position.xy * {{(id == "tmu_aniso" ? "float2(0.03125, 0.001953125)" : "float2(0.00390625, 0.00390625)")}};
                uv.x += passIndex * 0.03125;
                return 0.25 * (
                    image.Sample(filterState, uv) +
                    image.Sample(filterState, uv + float2(0.12, 0.17)) +
                    image.Sample(filterState, uv + float2(0.34, 0.41)) +
                    image.Sample(filterState, uv + float2(0.57, 0.63)));
            }
            """;
    }

    private static string Fragment(int colors)
    {
        var source = new StringBuilder("struct Targets {\n");
        for (int i = 0; i < colors; i++)
            source.AppendLine($"float4 color{i} : SV_Target{i};");
        source.AppendLine("}; Targets main(float4 position : SV_Position, nointerpolation float passIndex : TEXCOORD0) { Targets result;");
        for (int i = 0; i < colors; i++)
            source.AppendLine($"result.color{i} = float4(frac(position.xy * 0.00390625), frac((passIndex + {i}.0) * 0.125), 0.5);");
        return source.Append("return result; }").ToString();
    }
}
