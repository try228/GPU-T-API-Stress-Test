using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

public static unsafe partial class DX12Runner
{
    private const string D3D12Lib = "d3d12.dll";
    private const string DxgiLib = "dxgi.dll";

    public const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    public const int D3D12_RESOURCE_STATE_PRESENT = 0;
    public const int D3D12_RESOURCE_STATE_COPY_DEST = 0x400;
    public const int D3D12_RESOURCE_STATE_UNORDERED_ACCESS = 0x8;
    public const int D3D12_RESOURCE_STATE_GENERIC_READ = 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800;

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SAMPLE_DESC { public uint Count; public uint Quality; }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_COMMAND_QUEUE_DESC { public int Type; public int Priority; public int Flags; public uint NodeMask; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SWAP_CHAIN_DESC1
    {
        public uint Width; public uint Height; public int Format; public int Stereo;
        public DXGI_SAMPLE_DESC SampleDesc; public uint BufferUsage; public uint BufferCount;
        public int Scaling; public int SwapEffect; public int AlphaMode; public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_HEAP_PROPERTIES
    {
        public int Type; public int CPUPageProperty; public int MemoryPoolPreference;
        public uint CreationNodeMask; public uint VisibleNodeMask;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    public struct D3D12_RESOURCE_DESC
    {
        [FieldOffset(0)]  public int Dimension;
        [FieldOffset(8)]  public ulong Alignment;
        [FieldOffset(16)] public ulong Width;
        [FieldOffset(24)] public uint Height;
        [FieldOffset(28)] public ushort DepthOrArraySize;
        [FieldOffset(30)] public ushort MipLevels;
        [FieldOffset(32)] public int Format;
        [FieldOffset(36)] public DXGI_SAMPLE_DESC SampleDesc;
        [FieldOffset(44)] public int Layout;
        [FieldOffset(48)] public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_RESOURCE_TRANSITION_BARRIER { public nint pResource; public uint Subresource; public int StateBefore; public int StateAfter; }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    public struct D3D12_RESOURCE_BARRIER
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(4)] public int Flags;
        [FieldOffset(8)] public D3D12_RESOURCE_TRANSITION_BARRIER Transition;
        [FieldOffset(8)] public nint pUavResource;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_PLACED_SUBRESOURCE_FOOTPRINT
    {
        public ulong Offset; public int Format; public uint Width; public uint Height; public uint Depth; public uint RowPitch;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    public struct D3D12_TEXTURE_COPY_LOCATION
    {
        [FieldOffset(0)]  public nint pResource;
        [FieldOffset(8)]  public int Type;
        [FieldOffset(16)] public D3D12_PLACED_SUBRESOURCE_FOOTPRINT PlacedFootprint;
        [FieldOffset(16)] public uint SubresourceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_ROOT_DESCRIPTOR { public uint ShaderRegister; public uint RegisterSpace; }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    public struct D3D12_ROOT_PARAMETER
    {
        [FieldOffset(0)] public int ParameterType;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR Descriptor;
        [FieldOffset(24)] public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_ROOT_SIGNATURE_DESC
    {
        public uint NumParameters; public D3D12_ROOT_PARAMETER* pParameters;
        public uint NumStaticSamplers; public void* pStaticSamplers; public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_SHADER_BYTECODE { public void* pShaderBytecode; public nuint BytecodeLength; }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_CACHED_PIPELINE_STATE { public void* pCachedBlob; public nuint CachedBlobSizeInBytes; }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_COMPUTE_PIPELINE_STATE_DESC
    {
        public nint pRootSignature; public D3D12_SHADER_BYTECODE CS;
        public uint NodeMask; public D3D12_CACHED_PIPELINE_STATE CachedPSO; public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_FEATURE_DATA_D3D12_OPTIONS
    {
        public int DoublePrecisionFloatShaderOps; public int OutputMergerLogicOp; public int MinPrecisionSupport;
        public int TiledResourcesTier; public int ResourceBindingTier; public int PSSpecifiedStencilRefSupported;
        public int TypedUAVLoadAdditionalFormats; public int ROVsSupported; public int ConservativeRasterizationTier;
        public uint MaxGPUVirtualAddressBitsPerResource; public int StandardSwizzle64KBSupported; public int CrossNodeSharingTier;
        public int CrossAdapterRowMajorTextureSupported; public int VPAndRTArrayIndexFromAnyShaderFeedingRasterizerSupportedWithoutGSEmulation;
        public int ResourceHeapTier;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_FEATURE_DATA_D3D12_OPTIONS4
    {
        public int MSAA64KBAlignedTextureSupported; public int SharedResourceCompatibilityTier; public int Native16BitShaderOpsSupported;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_FEATURE_DATA_D3D12_OPTIONS5
    {
        public int SRVOnlyTiledResourceTier3; public int RenderPassesTier; public int RaytracingTier;
    }

    [LibraryImport(D3D12Lib, EntryPoint = "D3D12CreateDevice")]
    public static partial int D3D12CreateDevice(nint pAdapter, uint MinimumFeatureLevel, in Guid riid, nint* ppDevice);

    [LibraryImport(DxgiLib, EntryPoint = "CreateDXGIFactory1")]
    public static partial int CreateDXGIFactory1(in Guid riid, nint* ppFactory);

    [LibraryImport(D3D12Lib, EntryPoint = "D3D12SerializeRootSignature")]
    public static partial int D3D12SerializeRootSignature(D3D12_ROOT_SIGNATURE_DESC* pRootSignature, int Version, nint* ppBlob, nint* ppErrorBlob);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW")]
    public static partial nint CreateEventW(void* lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, void* lpName);

    [LibraryImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
    public static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", EntryPoint = "CloseHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint hObject);

    private static string? initializationError;

    public static void Run(int durationSec, string? workload = null)
    {
        Guid id3d12DeviceGuid = new("189819f1-1db6-4b57-be54-1821339b85f7");
        nint device = nint.Zero;
        int res = D3D12CreateDevice(nint.Zero, 0xb000, in id3d12DeviceGuid, &device);
        if (res < 0 || device == nint.Zero)
            throw new InvalidOperationException($"D3D12CreateDevice failed: 0x{res:X8}");

        if (workload == "vid_dec_h264")
        {
            initializationError = null;
            using var video = VideoWorkload.Create(device, workload)
                ?? throw new NotSupportedException(initializationError ?? "DX12 H.264 decode is unavailable.");
            var timer = Stopwatch.StartNew();
            long frames = 0;
            do { frames += video.RecordAndSubmit(); }
            while (durationSec == 0 || timer.Elapsed.TotalSeconds < durationSec);
            Program.Report($"[DX12] H.264 1920x1088: {frames} decoded frames in {timer.Elapsed.TotalSeconds:F2}s ({frames / timer.Elapsed.TotalSeconds:F1} FPS).");
            D3DShaderCompiler.Release(device);
            return;
        }

        nint hwnd = Win32Window.Create("GPU-T Direct3D 12 Stress Test", PixelUiEngine.BaseWidth, PixelUiEngine.BaseHeight);
        nint* devVtbl = *(nint**)device;

        delegate* unmanaged[Stdcall]<nint, D3D12_COMMAND_QUEUE_DESC*, in Guid, nint*, int> createCommandQueue =
            (delegate* unmanaged[Stdcall]<nint, D3D12_COMMAND_QUEUE_DESC*, in Guid, nint*, int>)devVtbl[8];
        delegate* unmanaged[Stdcall]<nint, int, in Guid, nint*, int> createCmdAlloc =
            (delegate* unmanaged[Stdcall]<nint, int, in Guid, nint*, int>)devVtbl[9];
        delegate* unmanaged[Stdcall]<nint, D3D12_COMPUTE_PIPELINE_STATE_DESC*, in Guid, nint*, int> createComputePSO =
            (delegate* unmanaged[Stdcall]<nint, D3D12_COMPUTE_PIPELINE_STATE_DESC*, in Guid, nint*, int>)devVtbl[11];
        delegate* unmanaged[Stdcall]<nint, uint, int, nint, nint, in Guid, nint*, int> createCmdList =
            (delegate* unmanaged[Stdcall]<nint, uint, int, nint, nint, in Guid, nint*, int>)devVtbl[12];
        delegate* unmanaged[Stdcall]<nint, int, void*, uint, int> checkFeatureSupport =
            (delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)devVtbl[13];
        delegate* unmanaged[Stdcall]<nint, uint, void*, nuint, in Guid, nint*, int> createRootSignature =
            (delegate* unmanaged[Stdcall]<nint, uint, void*, nuint, in Guid, nint*, int>)devVtbl[16];
        delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int> createCommittedResource =
            (delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int>)devVtbl[27];

        // 1. Hardware Features
        bool hasFp64 = false;
        D3D12_FEATURE_DATA_D3D12_OPTIONS opt0 = default;
        if (checkFeatureSupport(device, 0, &opt0, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS)) == 0)
            hasFp64 = opt0.DoublePrecisionFloatShaderOps != 0;

        bool has16Bit = false;
        D3D12_FEATURE_DATA_D3D12_OPTIONS4 opt4 = default;
        if (checkFeatureSupport(device, 23, &opt4, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS4)) == 0)
            has16Bit = opt4.Native16BitShaderOpsSupported != 0;

        bool hasRayQuery = false;
        D3D12_FEATURE_DATA_D3D12_OPTIONS5 opt5 = default;
        if (checkFeatureSupport(device, 27, &opt5, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS5)) == 0)
            hasRayQuery = opt5.RaytracingTier >= 0xb; // D3D12_RAYTRACING_TIER_1_1

        var testRegistry = new D3DTestRegistry(hasFp64, has16Bit, hasRayQuery);
        testRegistry.ApplyPreset(StressPreset.DefaultFP32);

        // 2. Queue & Swapchain
        D3D12_COMMAND_QUEUE_DESC queueDesc = new() { Type = 0, Priority = 0, Flags = 0, NodeMask = 0 };
        Guid id3d12CommandQueueGuid = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
        nint commandQueue = nint.Zero;
        createCommandQueue(device, &queueDesc, in id3d12CommandQueueGuid, &commandQueue);

        Guid idxgiFactory2Guid = new("7b7166ec-21c7-44ae-b21a-c9ae321ae369");
        nint factory = nint.Zero;
        CreateDXGIFactory1(in idxgiFactory2Guid, &factory);

        string gpuName = "Direct3D 12 GPU";
        nint* fact1Vtbl = *(nint**)factory;
        delegate* unmanaged[Stdcall]<nint, uint, nint*, int> enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)fact1Vtbl[12];
        nint adapter = nint.Zero;
        if (enumAdapters1(factory, 0, &adapter) == 0 && adapter != nint.Zero)
        {
            nint* adapterVtbl = *(nint**)adapter;
            delegate* unmanaged[Stdcall]<nint, DX11Runner.DXGI_ADAPTER_DESC*, int> getDesc =
                (delegate* unmanaged[Stdcall]<nint, DX11Runner.DXGI_ADAPTER_DESC*, int>)adapterVtbl[8];
            DX11Runner.DXGI_ADAPTER_DESC desc;
            if (getDesc(adapter, &desc) == 0) gpuName = new string(desc.Description);
        }

        DXGI_SWAP_CHAIN_DESC1 scDesc = new()
        {
            Width = (uint)PixelUiEngine.BaseWidth, Height = (uint)PixelUiEngine.BaseHeight,
            Format = DXGI_FORMAT_B8G8R8A8_UNORM, BufferCount = 2, BufferUsage = 0x20,
            Scaling = 0, SwapEffect = 4, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 }
        };

        delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, void*, nint, nint*, int> createSwapChainForHwnd =
            (delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, void*, nint, nint*, int>)fact1Vtbl[15];

        nint swapChain = nint.Zero;
        createSwapChainForHwnd(factory, commandQueue, hwnd, &scDesc, null, nint.Zero, &swapChain);

        nint* scVtbl = *(nint**)swapChain;
        delegate* unmanaged[Stdcall]<nint, uint, in Guid, nint*, int> getBuffer = (delegate* unmanaged[Stdcall]<nint, uint, in Guid, nint*, int>)scVtbl[9];
        delegate* unmanaged[Stdcall]<nint, uint, uint, int> present = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)scVtbl[8];

        Guid id3d12ResourceGuid = new("696442be-a72e-4059-bc79-5b5c98040fad");
        nint* backBuffers = stackalloc nint[2];
        getBuffer(swapChain, 0, in id3d12ResourceGuid, &backBuffers[0]);
        getBuffer(swapChain, 1, in id3d12ResourceGuid, &backBuffers[1]);

        // 3. Command List & Allocator
        Guid id3d12CommandAllocGuid = new("6102dee4-af59-4b09-b999-b44d73f09b24");
        Guid id3d12CommandListGuid = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");

        nint cmdAlloc = nint.Zero, cmdList = nint.Zero;
        createCmdAlloc(device, 0, in id3d12CommandAllocGuid, &cmdAlloc);
        createCmdList(device, 0, 0, cmdAlloc, nint.Zero, in id3d12CommandListGuid, &cmdList);

        nint* listVtbl = *(nint**)cmdList;
        delegate* unmanaged[Stdcall]<nint, int> closeList = (delegate* unmanaged[Stdcall]<nint, int>)listVtbl[9];
        delegate* unmanaged[Stdcall]<nint, nint, nint, int> resetList = (delegate* unmanaged[Stdcall]<nint, nint, nint, int>)listVtbl[10];
        delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void> dispatch = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)listVtbl[14];
        delegate* unmanaged[Stdcall]<nint, D3D12_TEXTURE_COPY_LOCATION*, uint, uint, uint, D3D12_TEXTURE_COPY_LOCATION*, void*, void> copyTextureRegion =
            (delegate* unmanaged[Stdcall]<nint, D3D12_TEXTURE_COPY_LOCATION*, uint, uint, uint, D3D12_TEXTURE_COPY_LOCATION*, void*, void>)listVtbl[16];
        delegate* unmanaged[Stdcall]<nint, nint, void> setPipelineState = (delegate* unmanaged[Stdcall]<nint, nint, void>)listVtbl[25];
        delegate* unmanaged[Stdcall]<nint, uint, D3D12_RESOURCE_BARRIER*, void> resourceBarrier =
            (delegate* unmanaged[Stdcall]<nint, uint, D3D12_RESOURCE_BARRIER*, void>)listVtbl[26];
        delegate* unmanaged[Stdcall]<nint, nint, void> setComputeRootSignature = (delegate* unmanaged[Stdcall]<nint, nint, void>)listVtbl[29];
        delegate* unmanaged[Stdcall]<nint, uint, ulong, void> setComputeRootUAV = (delegate* unmanaged[Stdcall]<nint, uint, ulong, void>)listVtbl[41];

        nint* allocVtbl = *(nint**)cmdAlloc;
        delegate* unmanaged[Stdcall]<nint, int> resetAlloc = (delegate* unmanaged[Stdcall]<nint, int>)allocVtbl[8];

        nint* qVtbl = *(nint**)commandQueue;
        delegate* unmanaged[Stdcall]<nint, uint, nint*, void> executeCommandLists = (delegate* unmanaged[Stdcall]<nint, uint, nint*, void>)qVtbl[10];

        // Fence & Event for CPU-GPU synchronization
        Guid id3d12FenceGuid = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
        nint fence = nint.Zero;
        ulong fenceValue = 1;
        delegate* unmanaged[Stdcall]<nint, ulong, int, in Guid, nint*, int> createFence =
            (delegate* unmanaged[Stdcall]<nint, ulong, int, in Guid, nint*, int>)devVtbl[36];
        createFence(device, 0, 0, in id3d12FenceGuid, &fence);

        nint fenceEvent = CreateEventW(null, false, false, null);

        nint* fenceVtbl = fence != nint.Zero ? *(nint**)fence : null;
        delegate* unmanaged[Stdcall]<nint, ulong> getCompletedValue =
            fenceVtbl != null ? (delegate* unmanaged[Stdcall]<nint, ulong>)fenceVtbl[8] : null;
        delegate* unmanaged[Stdcall]<nint, ulong, nint, int> setEventOnCompletion =
            fenceVtbl != null ? (delegate* unmanaged[Stdcall]<nint, ulong, nint, int>)fenceVtbl[9] : null;

        delegate* unmanaged[Stdcall]<nint, nint, ulong, int> queueSignal =
            (delegate* unmanaged[Stdcall]<nint, nint, ulong, int>)qVtbl[14];

        // 4. Root Signature with 3 UAV descriptors (u0, u1, u2)
        D3D12_ROOT_PARAMETER* rootParams = stackalloc D3D12_ROOT_PARAMETER[3];
        for (uint u = 0; u < 3; u++)
        {
            rootParams[u] = new D3D12_ROOT_PARAMETER
            {
                ParameterType = 4, // D3D12_ROOT_PARAMETER_TYPE_UAV
                Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = u, RegisterSpace = 0 },
                ShaderVisibility = 0
            };
        }
        D3D12_ROOT_SIGNATURE_DESC sigDesc = new() { NumParameters = 3, pParameters = rootParams, Flags = 0 };

        nint sigBlob = nint.Zero, errBlob = nint.Zero;
        nint rootSignature = nint.Zero;
        if (D3D12SerializeRootSignature(&sigDesc, 1, &sigBlob, &errBlob) == 0 && sigBlob != nint.Zero)
        {
            nint* bVtbl = *(nint**)sigBlob;
            delegate* unmanaged[Stdcall]<nint, void*> getPtr = (delegate* unmanaged[Stdcall]<nint, void*>)bVtbl[3];
            delegate* unmanaged[Stdcall]<nint, nuint> getSize = (delegate* unmanaged[Stdcall]<nint, nuint>)bVtbl[4];
            delegate* unmanaged[Stdcall]<nint, uint> releaseBlob = (delegate* unmanaged[Stdcall]<nint, uint>)bVtbl[2];

            Guid id3d12RootSignatureGuid = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
            createRootSignature(device, 0, getPtr(sigBlob), getSize(sigBlob), in id3d12RootSignatureGuid, &rootSignature);
            releaseBlob(sigBlob);
        }

        // 5. 256MB VRAM Buffer
        ulong stressBufferSize = 256 * 1024 * 1024;
        D3D12_HEAP_PROPERTIES defaultHeap = new() { Type = 1, CreationNodeMask = 1, VisibleNodeMask = 1 };
        D3D12_RESOURCE_DESC vramDesc = new()
        {
            Dimension = 1, Width = stressBufferSize, Height = 1, DepthOrArraySize = 1, MipLevels = 1,
            Format = 0, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 }, Layout = 1, Flags = 0x4
        };

        nint vramBuffer = nint.Zero;
        createCommittedResource(device, &defaultHeap, 0, &vramDesc, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, null, in id3d12ResourceGuid, &vramBuffer);
        ulong vramGpuVa = 0;
        if (vramBuffer != nint.Zero)
        {
            nint* vVtbl = *(nint**)vramBuffer;
            delegate* unmanaged[Stdcall]<nint, ulong> getGpuVa = (delegate* unmanaged[Stdcall]<nint, ulong>)vVtbl[11];
            vramGpuVa = getGpuVa(vramBuffer);
        }

        // Upload buffer for UI
        uint uploadPitch = (uint)((PixelUiEngine.BaseWidth * 4 + 255) & ~255);
        ulong uploadSize = (ulong)uploadPitch * (ulong)PixelUiEngine.BaseHeight;

        D3D12_HEAP_PROPERTIES uploadHeap = new() { Type = 2, CreationNodeMask = 1, VisibleNodeMask = 1 };
        D3D12_RESOURCE_DESC uploadDesc = new()
        {
            Dimension = 1, Width = uploadSize, Height = 1, DepthOrArraySize = 1, MipLevels = 1,
            Format = 0, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 }, Layout = 1, Flags = 0
        };

        nint uploadBuffer = nint.Zero;
        createCommittedResource(device, &uploadHeap, 0, &uploadDesc, D3D12_RESOURCE_STATE_GENERIC_READ, null, in id3d12ResourceGuid, &uploadBuffer);
        nint* upVtbl = *(nint**)uploadBuffer;
        delegate* unmanaged[Stdcall]<nint, uint, void*, void**, int> map = (delegate* unmanaged[Stdcall]<nint, uint, void*, void**, int>)upVtbl[8];
        void* pMappedUpload = null;
        map(uploadBuffer, 0, null, &pMappedUpload);

        closeList(cmdList);

        // 6. Compute Pipelines
        Guid id3d12PsoGuid = new("765a30f3-f624-4c6f-a828-ace948622445");
        Dictionary<string, nint> pipelines = new();
        Dictionary<string, RasterWorkload> rasterWorkloads = new();
        Dictionary<string, TmuWorkload> tmuWorkloads = new();
        Dictionary<string, RayTracingWorkload> rtWorkloads = new();
        Dictionary<string, VideoWorkload> videoWorkloads = new();

        nint computeRoot = rootSignature, computeDevice = device;
        nint CreatePipeline(string id)
        {
            byte[]? code = TryLoadShader(id);
            if (code == null || computeRoot == 0) return 0;
            fixed (byte* bytes = code)
            {
                D3D12_COMPUTE_PIPELINE_STATE_DESC desc = new()
                {
                    pRootSignature = computeRoot,
                    CS = new D3D12_SHADER_BYTECODE { pShaderBytecode = bytes, BytecodeLength = (nuint)code.Length }
                };
                nint pso = 0;
                return createComputePSO(computeDevice, &desc, in id3d12PsoGuid, &pso) >= 0 ? pso : 0;
            }
        }

        initializationError = null;
        nint initializer = CreatePipeline("init_buffer");
        foreach (var item in testRegistry.Items)
        {
            if ((workload == null || item.Id == workload) && RasterWorkload.Create(device, rootSignature, item.Id) is { } raster)
            {
                rasterWorkloads.Add(item.Id, raster);
                item.IsSupported = true;
                continue;
            }
            if ((workload == null || item.Id == workload) && TmuWorkload.Create(device, item.Id) is { } tmu)
            {
                tmuWorkloads.Add(item.Id, tmu);
                item.IsSupported = true;
                continue;
            }
            if ((workload == null || item.Id == workload) && RayTracingWorkload.Create(device, item.Id, opt5.RaytracingTier) is { } rt)
            {
                rtWorkloads.Add(item.Id, rt);
                item.IsSupported = true;
                continue;
            }
            if ((workload == null || item.Id == workload) && VideoWorkload.Create(device, item.Id) is { } vid)
            {
                videoWorkloads.Add(item.Id, vid);
                item.IsSupported = true;
                continue;
            }

            bool implemented = (item.Id.StartsWith("alu_", StringComparison.Ordinal) || item.Id is "mem_bw" or "mem_lat") &&
                (workload == null || item.Id == workload);
            nint pipeline = implemented && initializer != 0 && vramGpuVa != 0 && item.IsSupported
                ? CreatePipeline(item.Id) : 0;
            item.IsSupported = pipeline != 0;
            item.IsChecked &= item.IsSupported;
            if (pipeline != 0) pipelines.Add(item.Id, pipeline);
        }
        if (workload != null && !pipelines.ContainsKey(workload) && !rasterWorkloads.ContainsKey(workload) &&
            !tmuWorkloads.ContainsKey(workload) && !rtWorkloads.ContainsKey(workload) && !videoWorkloads.ContainsKey(workload))
            throw new NotSupportedException($"Direct3D 12 workload '{workload}' could not be initialized on this device. {initializationError}");
        if (pipelines.Count == 0 && rasterWorkloads.Count == 0 && tmuWorkloads.Count == 0 && rtWorkloads.Count == 0 && videoWorkloads.Count == 0)
            throw new InvalidOperationException("No supported Direct3D 12 workload could be initialized.");
        if (fence == 0 || fenceEvent == 0)
            throw new InvalidOperationException("Direct3D 12 could not initialize frame synchronization.");
        if (!testRegistry.HasActiveTests())
            testRegistry.Items.First(item => item.IsSupported).IsChecked = true;

        // Initialize the first 64 MiB of the UAV before any stress shader reads it.
        bool initializeBuffer = pipelines.Count != 0 || tmuWorkloads.Count != 0 || rtWorkloads.Count != 0;
        bool isBenchmarking = true;
        int targetDuration = durationSec;
        string customText = durationSec > 0 ? durationSec.ToString() : "";
        bool isCustomFocused = false;
        bool isSettingsOpen = false;

        var benchTimer = Stopwatch.StartNew();
        var fpsTimer = Stopwatch.StartNew();
        ulong totalOperations = 0, lastOperations = 0;
        double currentDps = 0.0;
        float animTime = 0f;
        uint[] uiPixels = new uint[PixelUiEngine.BaseWidth * PixelUiEngine.BaseHeight];
        uint currentBufferIndex = 0;

        Win32Window.OnMouseClick = (mx, my) =>
        {
            if (isSettingsOpen)
            {
                PixelUiEngine.HandleSettingsClick(mx, my, testRegistry, ref isSettingsOpen, isBenchmarking);
                return;
            }

            if (PixelUiEngine.BtnSettings.Contains(mx, my)) { isSettingsOpen = true; return; }

            if (PixelUiEngine.BtnStartStop.Contains(mx, my))
            {
                isCustomFocused = false;
                isBenchmarking = !isBenchmarking && testRegistry.HasActiveTests();
                if (isBenchmarking) { totalOperations = 0; lastOperations = 0; benchTimer.Restart(); }
                else benchTimer.Stop();
            }
            else if (PixelUiEngine.Btn10s.Contains(mx, my)) { targetDuration = 10; customText = "10"; isCustomFocused = false; }
            else if (PixelUiEngine.Btn30s.Contains(mx, my)) { targetDuration = 30; customText = "30"; isCustomFocused = false; }
            else if (PixelUiEngine.Btn60s.Contains(mx, my)) { targetDuration = 60; customText = "60"; isCustomFocused = false; }
            else if (PixelUiEngine.BtnUnlimited.Contains(mx, my)) { targetDuration = 0; customText = ""; isCustomFocused = false; }
            else if (PixelUiEngine.InputCustom.Contains(mx, my)) { isCustomFocused = true; }
            else if (PixelUiEngine.BtnMinus.Contains(mx, my)) { targetDuration = Math.Max(1, targetDuration - 5); customText = targetDuration.ToString(); isCustomFocused = false; }
            else if (PixelUiEngine.BtnPlus.Contains(mx, my)) { targetDuration += 5; customText = targetDuration.ToString(); isCustomFocused = false; }
            else { isCustomFocused = false; }
        };

        Win32Window.OnCharInput = c =>
        {
            if (isCustomFocused && char.IsDigit(c) && customText.Length < 5)
            {
                customText += c;
                if (int.TryParse(customText, out int val)) targetDuration = val;
            }
        };

        Win32Window.OnKeyDown = k =>
        {
            if (isCustomFocused && k == Win32Window.VK_BACK && customText.Length > 0)
            {
                customText = customText[..^1];
                targetDuration = int.TryParse(customText, out int val) ? val : 0;
            }
            else if (k == Win32Window.VK_SPACE)
            {
                if (isSettingsOpen) { isSettingsOpen = false; return; }
                isBenchmarking = !isBenchmarking && testRegistry.HasActiveTests();
                if (isBenchmarking) { totalOperations = 0; lastOperations = 0; benchTimer.Restart(); }
                else benchTimer.Stop();
            }
            else if (k == Win32Window.VK_ESCAPE)
            {
                if (isSettingsOpen) isSettingsOpen = false;
                else Win32Window.IsRunning = false;
            }
        };

        while (Win32Window.ProcessMessages())
        {
            if (isBenchmarking && targetDuration > 0 && benchTimer.Elapsed.TotalSeconds >= targetDuration)
            {
                if (durationSec > 0)
                {
                    Console.WriteLine($"[DX12] {workload ?? "default"}: {totalOperations} completed operations in {benchTimer.Elapsed.TotalSeconds:F2}s.");
                    break;
                }
                isBenchmarking = false;
                benchTimer.Stop();
            }

            if (isBenchmarking) animTime += 0.02f;
            double elapsed = isBenchmarking ? benchTimer.Elapsed.TotalSeconds : 0.0;

            nint currentBackBuffer = backBuffers[currentBufferIndex];

            // Render Dashboard
            fixed (uint* pUi = uiPixels)
            {
                PixelUiEngine.Render(
                    pUi, PixelUiEngine.BaseWidth, PixelUiEngine.BaseHeight,
                    "Direct3D 12 Stress Test", gpuName, isBenchmarking, targetDuration,
                    customText, isCustomFocused, elapsed, currentDps, 0,
                    ThemePalette.Vkd3d,
                    Win32Window.MouseX, Win32Window.MouseY, animTime,
                    isSettingsOpen, testRegistry);

                for (int row = 0; row < PixelUiEngine.BaseHeight; row++)
                {
                    byte* pDst = (byte*)pMappedUpload + ((uint)row * uploadPitch);
                    byte* pSrc = (byte*)pUi + (row * (PixelUiEngine.BaseWidth * 4));
                    Buffer.MemoryCopy(pSrc, pDst, PixelUiEngine.BaseWidth * 4, PixelUiEngine.BaseWidth * 4);
                }
            }

            D3DShaderCompiler.Check(resetAlloc(cmdAlloc), "Reset DX12 allocator");
            D3DShaderCompiler.Check(resetList(cmdList, cmdAlloc, nint.Zero), "Reset DX12 command list");

            if (isBenchmarking && pipelines.Count != 0)
            {
                setComputeRootSignature(cmdList, rootSignature);
                setComputeRootUAV(cmdList, 0, vramGpuVa);
                setComputeRootUAV(cmdList, 1, vramGpuVa + 64 * 1024 * 1024);
                setComputeRootUAV(cmdList, 2, vramGpuVa + 128 * 1024 * 1024);

                D3D12_RESOURCE_BARRIER uavBarrier = new() { Type = 2, pUavResource = vramBuffer };
                if (initializeBuffer)
                {
                    setPipelineState(cmdList, initializer);
                    for (uint region = 0; region < 8; region++)
                    {
                        setComputeRootUAV(cmdList, 0, vramGpuVa + region * 8u * 1024 * 1024);
                        dispatch(cmdList, 32768, 1, 1);
                    }
                    setComputeRootUAV(cmdList, 0, vramGpuVa);
                    resourceBarrier(cmdList, 1, &uavBarrier);
                    initializeBuffer = false;
                }

                foreach (var item in testRegistry.Items)
                {
                    if (!item.IsChecked || !pipelines.TryGetValue(item.Id, out nint pso)) continue;
                    setPipelineState(cmdList, pso);
                    int passes = item.Id == "mem_lat" ? 4 : item.Id == "mem_bw" ? 16 : 36;
                    // mem_bw reads and writes 64 * 8 * 16 bytes per group, per 64 MiB region.
                    uint groups = item.Id == "mem_lat" ? 1u : item.Id == "mem_bw" ? 8192u : 65535u;
                    for (int pass = 0; pass < passes; pass++)
                    {
                        dispatch(cmdList, groups, 1, 1);
                        resourceBarrier(cmdList, 1, &uavBarrier);
                        totalOperations++;
                    }
                }
            }

            if (isBenchmarking)
            {
                foreach (var item in testRegistry.Items)
                {
                    if (!item.IsChecked) continue;
                    if (rasterWorkloads.TryGetValue(item.Id, out var raster))
                        totalOperations += (uint)raster.Record(cmdList, rootSignature);
                    else if (tmuWorkloads.TryGetValue(item.Id, out var tmu))
                        totalOperations += (uint)tmu.Record(cmdList, vramGpuVa);
                    else if (rtWorkloads.TryGetValue(item.Id, out var rt))
                        totalOperations += (uint)rt.Record(cmdList, vramGpuVa);
                    else if (videoWorkloads.TryGetValue(item.Id, out var vid))
                        totalOperations += (uint)vid.RecordAndSubmit();
                }
            }

            // Blit UI
            D3D12_RESOURCE_BARRIER b1 = new()
            {
                Type = 0, Flags = 0,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = currentBackBuffer, Subresource = 0,
                    StateBefore = D3D12_RESOURCE_STATE_PRESENT, StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                }
            };
            resourceBarrier(cmdList, 1, &b1);

            D3D12_TEXTURE_COPY_LOCATION dstLoc = new() { pResource = currentBackBuffer, Type = 0, SubresourceIndex = 0 };
            D3D12_TEXTURE_COPY_LOCATION srcLoc = new()
            {
                pResource = uploadBuffer, Type = 1,
                PlacedFootprint = new()
                {
                    Format = DXGI_FORMAT_B8G8R8A8_UNORM,
                    Width = (uint)PixelUiEngine.BaseWidth, Height = (uint)PixelUiEngine.BaseHeight, Depth = 1, RowPitch = uploadPitch
                }
            };
            copyTextureRegion(cmdList, &dstLoc, 0, 0, 0, &srcLoc, null);

            D3D12_RESOURCE_BARRIER b2 = new()
            {
                Type = 0, Flags = 0,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = currentBackBuffer, Subresource = 0,
                    StateBefore = D3D12_RESOURCE_STATE_COPY_DEST, StateAfter = D3D12_RESOURCE_STATE_PRESENT
                }
            };
            resourceBarrier(cmdList, 1, &b2);

            D3DShaderCompiler.Check(closeList(cmdList), "Close DX12 command list");

            nint pExecList = cmdList;
            executeCommandLists(commandQueue, 1, &pExecList);
            present(swapChain, 0, 0);

            if (fence != nint.Zero && fenceVtbl != null)
            {
                ulong currentFenceValue = fenceValue++;
                D3DShaderCompiler.Check(queueSignal(commandQueue, fence, currentFenceValue), "Signal DX12 frame fence");

                if (getCompletedValue(fence) < currentFenceValue)
                {
                    D3DShaderCompiler.Check(setEventOnCompletion(fence, currentFenceValue, fenceEvent), "Set DX12 frame event");
                    if (WaitForSingleObject(fenceEvent, 10000) != 0)
                        throw new TimeoutException("Direct3D 12 did not complete the current GPU batch.");
                }
            }

            currentBufferIndex = 1 - currentBufferIndex;

            if (fpsTimer.ElapsedMilliseconds >= 250)
            {
                double dt = fpsTimer.Elapsed.TotalSeconds;
                currentDps = isBenchmarking ? (totalOperations - lastOperations) / dt : 0;
                lastOperations = totalOperations;
                fpsTimer.Restart();
            }

            if (!isBenchmarking) Thread.Sleep(16);
        }

        if (fence != nint.Zero && fenceVtbl != null && fenceEvent != nint.Zero)
        {
            ulong exitFenceValue = fenceValue++;
            queueSignal(commandQueue, fence, exitFenceValue);
            if (getCompletedValue(fence) < exitFenceValue)
            {
                setEventOnCompletion(fence, exitFenceValue, fenceEvent);
                WaitForSingleObject(fenceEvent, 3000);
            }
            CloseHandle(fenceEvent);
        }
        foreach (var raster in rasterWorkloads.Values) raster.Dispose();
        foreach (var tmu in tmuWorkloads.Values) tmu.Dispose();
        foreach (var rt in rtWorkloads.Values) rt.Dispose();
        foreach (var vid in videoWorkloads.Values) vid.Dispose();
    }

    private static byte[]? TryLoadShader(string name)
    {
        string fileName = name switch
        {
            "mem_l1l2" => "mem_l2",
            _ => name
        };
        var asm = typeof(DX12Runner).Assembly;
        string resName = $"Shaders.{fileName}.dxil";
        using var stream = asm.GetManifestResourceStream(resName);
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}