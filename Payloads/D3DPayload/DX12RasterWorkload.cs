using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

public static unsafe partial class DX12Runner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct StencilOpDesc
    {
        public int StencilFailOp;
        public int StencilDepthFailOp;
        public int StencilPassOp;
        public int StencilFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DepthStencilDesc
    {
        public int DepthEnable;
        public int DepthWriteMask;
        public int DepthFunc;
        public int StencilEnable;
        public byte StencilReadMask;
        public byte StencilWriteMask;
        public StencilOpDesc FrontFace;
        public StencilOpDesc BackFace;
    }

    // Windows x64 D3D12_GRAPHICS_PIPELINE_STATE_DESC. Unused shader stages stay zero.
    [StructLayout(LayoutKind.Explicit, Size = 656)]
    private struct GraphicsPipelineDesc
    {
        [FieldOffset(0)] public nint Root;
        [FieldOffset(8)] public D3D12_SHADER_BYTECODE Vertex;
        [FieldOffset(24)] public D3D12_SHADER_BYTECODE Pixel;
        [FieldOffset(128)] public fixed int BlendTargets[80];
        [FieldOffset(448)] public uint SampleMask;
        [FieldOffset(452)] public int FillMode;
        [FieldOffset(456)] public int CullMode;
        [FieldOffset(476)] public int DepthClipEnable;
        [FieldOffset(480)] public int MultisampleEnable;
        [FieldOffset(496)] public DepthStencilDesc DepthStencil;
        [FieldOffset(572)] public int TopologyType;
        [FieldOffset(576)] public int TargetCount;
        [FieldOffset(580)] public fixed int Formats[8];
        [FieldOffset(612)] public int DsvFormat;
        [FieldOffset(616)] public DXGI_SAMPLE_DESC Samples;
    }

    private sealed class RasterWorkload : IDisposable
    {
        private const int Width = 1920, Height = 1080;
        private const int RtvHeap = 2, DsvHeap = 3, RenderTargetState = 4, DepthWriteState = 0x10;
        private const int Depth24Stencil8 = 45;
        private readonly string id;
        private readonly nint[] targets;
        private readonly bool hasDepth;
        private nint heap, dsvHeap, depthTarget, pipeline;
        private nuint firstHandle, dsvHandle;
        private uint increment;

        private RasterWorkload(string id, int targetCount, bool hasDepth)
        {
            this.id = id;
            this.hasDepth = hasDepth;
            targets = new nint[targetCount];
        }

        public static RasterWorkload? Create(nint device, nint root, string id)
        {
            var (count, format, depth) = id switch
            {
                "rop_rgba8" or "rop_blend" or "rop_msaa" => (1, 28, false),
                "rop_rgba16f" => (1, 10, false),
                "rop_rgba32f" => (1, 2, false),
                "rop_mrt2" => (2, 28, false),
                "rop_mrt4" => (4, 28, false),
                "rop_mrt8" => (8, 28, false),
                "ds_test" or "ds_write" or "ds_earlyz" or "ds_hiz" or "ds_stencil" => (1, 28, true),
                _ => (0, 0, false)
            };
            if (count == 0 || root == 0) return null;
            byte[]? vs = TryLoadShader("vert_fullscreen");
            string psName = id switch
            {
                "rop_msaa" => "frag_rop_rgba8",
                "ds_write" or "ds_stencil" => "frag_ds_earlyz",
                _ => $"frag_{id}"
            };
            byte[]? ps = TryLoadShader(psName);
            if (vs == null || ps == null) return null;

            var raster = new RasterWorkload(id, count, depth);
            try
            {
                raster.Initialize(device, root, vs, ps, format, id == "rop_blend", id == "rop_msaa" ? 4u : 1u);
                return raster;
            }
            catch (InvalidOperationException ex)
            {
                raster.Dispose();
                initializationError = ex.Message;
                Console.Error.WriteLine($"[DX12] {id} unavailable. {ex.Message}");
                return null;
            }
        }

        private void Initialize(nint device, nint root, byte[] vs, byte[] ps, int format, bool blend, uint samples)
        {
            nint* dev = *(nint**)device;
            var createPipeline = (delegate* unmanaged[Stdcall]<nint, GraphicsPipelineDesc*, in Guid, nint*, int>)dev[10];
            var createHeap = (delegate* unmanaged[Stdcall]<nint, int*, in Guid, nint*, int>)dev[14];
            var getIncrement = (delegate* unmanaged[Stdcall]<nint, int, uint>)dev[15];
            var createRtv = (delegate* unmanaged[Stdcall]<nint, nint, void*, nuint, void>)dev[20];
            var createDsv = (delegate* unmanaged[Stdcall]<nint, nint, void*, nuint, void>)dev[21];
            var createTexture = (delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int>)dev[27];

            Guid psoId = new("765a30f3-f624-4c6f-a828-ace948622445");
            nint result = 0;
            fixed (byte* vertex = vs, pixel = ps)
            {
                const int always = 8, less = 2, keep = 1, incrementOp = 7;
                bool stencil = id == "ds_stencil";
                StencilOpDesc face = new() { StencilFailOp = keep, StencilDepthFailOp = keep, StencilPassOp = incrementOp, StencilFunc = always };
                GraphicsPipelineDesc desc = new()
                {
                    Root = root,
                    Vertex = new() { pShaderBytecode = vertex, BytecodeLength = (nuint)vs.Length },
                    Pixel = new() { pShaderBytecode = pixel, BytecodeLength = (nuint)ps.Length },
                    SampleMask = uint.MaxValue, FillMode = 3, CullMode = 1, DepthClipEnable = 1,
                    MultisampleEnable = samples > 1 ? 1 : 0, TopologyType = 3, TargetCount = targets.Length,
                    DsvFormat = hasDepth ? Depth24Stencil8 : 0,
                    Samples = new() { Count = samples }
                };
                if (hasDepth)
                {
                    desc.DepthStencil = new DepthStencilDesc
                    {
                        DepthEnable = stencil ? 0 : 1,
                        DepthWriteMask = (id is "ds_write" or "ds_earlyz" or "ds_hiz") ? 1 : 0,
                        DepthFunc = id == "ds_write" ? always : less,
                        StencilEnable = stencil ? 1 : 0,
                        StencilReadMask = 0xff,
                        StencilWriteMask = 0xff,
                        FrontFace = face,
                        BackFace = face
                    };
                }
                for (int i = 0; i < targets.Length; i++)
                {
                    desc.Formats[i] = format;
                    int* target = desc.BlendTargets + i * 10;
                    target[0] = blend ? 1 : 0;
                    target[2] = blend ? 5 : 2; // SRC_ALPHA or ONE
                    target[3] = blend ? 6 : 1; // INV_SRC_ALPHA or ZERO
                    target[4] = 1; // ADD
                    target[5] = 2; // ONE
                    target[6] = 1; // ZERO
                    target[7] = 1; // ADD
                    target[9] = 15; // RGBA write mask
                }
                D3DShaderCompiler.Check(createPipeline(device, &desc, in psoId, &result), "Create DX12 graphics pipeline");
            }
            pipeline = result;

            Guid heapId = new("8efb471d-616c-4f49-90f7-127bb763fa51");
            int* heapDesc = stackalloc int[] { RtvHeap, targets.Length, 0, 0 };
            D3DShaderCompiler.Check(createHeap(device, heapDesc, in heapId, &result), "Create DX12 RTV heap");
            heap = result;
            var getHandle = (delegate* unmanaged[Stdcall]<nint, nuint*, nuint*>)(*(nint**)heap)[9];
            nuint start = 0;
            getHandle(heap, &start);
            firstHandle = start;
            increment = getIncrement(device, RtvHeap);

            Guid resourceId = new("696442be-a72e-4059-bc79-5b5c98040fad");
            D3D12_HEAP_PROPERTIES properties = new() { Type = 1, CreationNodeMask = 1, VisibleNodeMask = 1 };
            D3D12_RESOURCE_DESC texture = new()
            {
                Dimension = 3, Width = Width, Height = Height, DepthOrArraySize = 1, MipLevels = 1,
                Format = format, SampleDesc = new() { Count = samples }, Flags = 1
            };
            for (int i = 0; i < targets.Length; i++)
            {
                D3DShaderCompiler.Check(createTexture(device, &properties, 0, &texture, RenderTargetState,
                    null, in resourceId, &result), "Create DX12 render target");
                targets[i] = result;
                createRtv(device, result, null, firstHandle + (nuint)i * increment);
            }

            if (hasDepth)
            {
                int* dsvHeapDesc = stackalloc int[] { DsvHeap, 1, 0, 0 };
                D3DShaderCompiler.Check(createHeap(device, dsvHeapDesc, in heapId, &result), "Create DX12 DSV heap");
                dsvHeap = result;
                var getDsvHandle = (delegate* unmanaged[Stdcall]<nint, nuint*, nuint*>)(*(nint**)dsvHeap)[9];
                nuint dsStart = 0;
                getDsvHandle(dsvHeap, &dsStart);
                dsvHandle = dsStart;

                D3D12_RESOURCE_DESC depthTex = new()
                {
                    Dimension = 3, Width = Width, Height = Height, DepthOrArraySize = 1, MipLevels = 1,
                    Format = Depth24Stencil8, SampleDesc = new() { Count = samples }, Flags = 2 // ALLOW_DEPTH_STENCIL
                };
                D3DShaderCompiler.Check(createTexture(device, &properties, 0, &depthTex, DepthWriteState,
                    null, in resourceId, &result), "Create DX12 depth stencil target");
                depthTarget = result;
                createDsv(device, result, null, dsvHandle);
            }
        }

        public int Record(nint list, nint root)
        {
            nint* vtbl = *(nint**)list;
            var draw = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, void>)vtbl[12];
            var topology = (delegate* unmanaged[Stdcall]<nint, int, void>)vtbl[20];
            var viewport = (delegate* unmanaged[Stdcall]<nint, uint, float*, void>)vtbl[21];
            var scissor = (delegate* unmanaged[Stdcall]<nint, uint, int*, void>)vtbl[22];
            var setPipeline = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[25];
            var setRoot = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[30];
            var bind = (delegate* unmanaged[Stdcall]<nint, uint, nuint*, int, nuint*, void>)vtbl[46];
            var clearDsv = (delegate* unmanaged[Stdcall]<nint, nuint, uint, float, byte, uint, void*, void>)vtbl[47];
            var clear = (delegate* unmanaged[Stdcall]<nint, nuint, float*, uint, void*, void>)vtbl[48];

            float* viewportDesc = stackalloc float[] { 0, 0, Width, Height, 0, 1 };
            int* scissorDesc = stackalloc int[] { 0, 0, Width, Height };
            float* color = stackalloc float[] { 0, 0, 0, 0 };
            nuint handle = firstHandle;
            nuint dsHandle = dsvHandle;
            setPipeline(list, pipeline);
            setRoot(list, root);
            topology(list, 4);
            viewport(list, 1, viewportDesc);
            scissor(list, 1, scissorDesc);
            bind(list, (uint)targets.Length, &handle, 1, hasDepth ? &dsHandle : null);
            for (int i = 0; i < targets.Length; i++)
                clear(list, firstHandle + (nuint)i * increment, color, 0, null);
            if (hasDepth)
                clearDsv(list, dsHandle, id == "ds_stencil" ? 2u : 1u, id == "ds_test" ? 0.25f : 1.0f, 0, 0, null);

            const int passes = 32;
            for (int pass = 0; pass < passes; pass++)
                draw(list, 3, 1, 0, 0);
            return passes;
        }

        public void Dispose()
        {
            foreach (nint target in targets) D3DShaderCompiler.Release(target);
            D3DShaderCompiler.Release(depthTarget);
            D3DShaderCompiler.Release(dsvHeap);
            D3DShaderCompiler.Release(heap);
            D3DShaderCompiler.Release(pipeline);
        }
    }
}
