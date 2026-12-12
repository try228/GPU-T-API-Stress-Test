using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

public static unsafe partial class DX12Runner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_DESCRIPTOR_RANGE
    {
        public int RangeType;
        public uint NumDescriptors;
        public uint BaseShaderRegister;
        public uint RegisterSpace;
        public uint OffsetInDescriptorsFromTableStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_DESCRIPTOR_TABLE
    {
        public uint NumDescriptorRanges;
        public D3D12_DESCRIPTOR_RANGE* pDescriptorRanges;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct D3D12_ROOT_PARAMETER_FULL
    {
        [FieldOffset(0)] public int ParameterType;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR_TABLE DescriptorTable;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR Descriptor;
        [FieldOffset(24)] public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_STATIC_SAMPLER_DESC
    {
        public int Filter;
        public int AddressU;
        public int AddressV;
        public int AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public int ComparisonFunc;
        public int BorderColor;
        public float MinLOD;
        public float MaxLOD;
        public uint ShaderRegister;
        public uint RegisterSpace;
        public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_SIGNATURE_DESC_FULL
    {
        public uint NumParameters;
        public D3D12_ROOT_PARAMETER_FULL* pParameters;
        public uint NumStaticSamplers;
        public D3D12_STATIC_SAMPLER_DESC* pStaticSamplers;
        public int Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct D3D12_SHADER_RESOURCE_VIEW_DESC
    {
        [FieldOffset(0)] public int Format;
        [FieldOffset(4)] public int ViewDimension;
        [FieldOffset(8)] public uint Shader4ComponentMapping;
        // Texture2D / Texture3D: MostDetailedMip=0, MipLevels=1 at offsets 12, 16
        [FieldOffset(12)] public uint MostDetailedMip;
        [FieldOffset(16)] public uint MipLevels;
    }

    private sealed class TmuWorkload : IDisposable
    {
        private readonly string _id;
        private nint _rootSignature;
        private nint _pso;
        private nint _srvHeap;
        private nint _texture;
        private ulong _srvGpuHandle;

        private TmuWorkload(string id) => _id = id;

        public static TmuWorkload? Create(nint device, string id)
        {
            if (id is not ("tmu_bdt" or "tmu_aniso" or "tmu_bc" or "tmu_3d")) return null;
            byte[]? code = TryLoadShader(id);
            if (code == null) return null;

            var workload = new TmuWorkload(id);
            try
            {
                workload.Initialize(device, code);
                return workload;
            }
            catch (Exception ex)
            {
                workload.Dispose();
                initializationError = ex.Message;
                Console.Error.WriteLine($"[DX12] {id} unavailable: {ex.Message}");
                return null;
            }
        }

        private static void Release(nint ptr)
        {
            if (ptr != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)ptr)[2])(ptr);
        }

        private void Initialize(nint device, byte[] code)
        {
            nint* dev = *(nint**)device;
            var createComputePso = (delegate* unmanaged[Stdcall]<nint, D3D12_COMPUTE_PIPELINE_STATE_DESC*, in Guid, nint*, int>)dev[11];
            var createHeap = (delegate* unmanaged[Stdcall]<nint, int*, in Guid, nint*, int>)dev[14];
            var getIncrement = (delegate* unmanaged[Stdcall]<nint, int, uint>)dev[15];
            var createRootSig = (delegate* unmanaged[Stdcall]<nint, uint, void*, nuint, in Guid, nint*, int>)dev[16];
            var createSrv = (delegate* unmanaged[Stdcall]<nint, nint, D3D12_SHADER_RESOURCE_VIEW_DESC*, nuint, void>)dev[18];
            var createResource = (delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int>)dev[27];

            D3D12_DESCRIPTOR_RANGE range = new()
            {
                RangeType = 0, // SRV
                NumDescriptors = 8,
                BaseShaderRegister = 0,
                RegisterSpace = 0,
                OffsetInDescriptorsFromTableStart = 0xffffffff
            };

            D3D12_ROOT_PARAMETER_FULL* rootParams = stackalloc D3D12_ROOT_PARAMETER_FULL[2];
            rootParams[0] = new D3D12_ROOT_PARAMETER_FULL
            {
                ParameterType = 4, // UAV
                Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 },
                ShaderVisibility = 0
            };
            rootParams[1] = new D3D12_ROOT_PARAMETER_FULL
            {
                ParameterType = 0, // DESCRIPTOR_TABLE
                DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &range },
                ShaderVisibility = 0
            };

            D3D12_STATIC_SAMPLER_DESC* samplers = stackalloc D3D12_STATIC_SAMPLER_DESC[8];
            int filter = _id == "tmu_aniso" ? 0x55 : 0x15; // ANISOTROPIC : MIN_MAG_MIP_LINEAR
            for (uint s = 0; s < 8; s++)
            {
                samplers[s] = new D3D12_STATIC_SAMPLER_DESC
                {
                    Filter = filter,
                    AddressU = 1, AddressV = 1, AddressW = 1,
                    MipLODBias = 0f,
                    MaxAnisotropy = 16,
                    ComparisonFunc = 1,
                    BorderColor = 0,
                    MinLOD = 0f,
                    MaxLOD = float.MaxValue,
                    ShaderRegister = s,
                    RegisterSpace = 0,
                    ShaderVisibility = 0
                };
            }

            D3D12_ROOT_SIGNATURE_DESC_FULL sigDesc = new()
            {
                NumParameters = 2,
                pParameters = rootParams,
                NumStaticSamplers = 8,
                pStaticSamplers = samplers,
                Flags = 0
            };

            nint sigBlob = 0, errBlob = 0;
            if (D3D12SerializeRootSignature((D3D12_ROOT_SIGNATURE_DESC*)&sigDesc, 1, &sigBlob, &errBlob) != 0 || sigBlob == 0)
            {
                if (errBlob != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)errBlob)[2])(errBlob);
                throw new InvalidOperationException("Failed to serialize TMU root signature.");
            }

            nint* bVtbl = *(nint**)sigBlob;
            void* sigPtr = ((delegate* unmanaged[Stdcall]<nint, void*>)bVtbl[3])(sigBlob);
            nuint sigSize = ((delegate* unmanaged[Stdcall]<nint, nuint>)bVtbl[4])(sigBlob);
            Guid rootSigGuid = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
            nint rootSig = 0;
            int hr = createRootSig(device, 0, sigPtr, sigSize, in rootSigGuid, &rootSig);
            _rootSignature = rootSig;
            ((delegate* unmanaged[Stdcall]<nint, uint>)bVtbl[2])(sigBlob);
            if (hr < 0 || _rootSignature == 0)
                throw new InvalidOperationException($"CreateRootSignature failed (0x{hr:X8}).");

            Guid psoGuid = new("765a30f3-f624-4c6f-a828-ace948622445");
            fixed (byte* bytes = code)
            {
                D3D12_COMPUTE_PIPELINE_STATE_DESC psoDesc = new()
                {
                    pRootSignature = _rootSignature,
                    CS = new D3D12_SHADER_BYTECODE { pShaderBytecode = bytes, BytecodeLength = (nuint)code.Length }
                };
                nint pso = 0;
                hr = createComputePso(device, &psoDesc, in psoGuid, &pso);
                _pso = pso;
                if (hr < 0 || _pso == 0)
                    throw new InvalidOperationException($"CreateComputePipelineState failed (0x{hr:X8}).");
            }

            int* heapDesc = stackalloc int[4];
            heapDesc[0] = 0; // CBV_SRV_UAV
            heapDesc[1] = 8; // NumDescriptors
            heapDesc[2] = 1; // SHADER_VISIBLE
            heapDesc[3] = 0;
            Guid heapGuid = new("8efb471d-616c-4f49-90f7-127bb763fa51");
            nint srvHeap = 0;
            hr = createHeap(device, heapDesc, in heapGuid, &srvHeap);
            _srvHeap = srvHeap;
            if (hr < 0 || _srvHeap == 0)
                throw new InvalidOperationException($"CreateDescriptorHeap failed (0x{hr:X8}).");

            bool is3d = _id == "tmu_3d";
            int texFormat = _id == "tmu_bc" ? 71 : 28; // DXGI_FORMAT_BC1_UNORM : DXGI_FORMAT_R8G8B8A8_UNORM
            D3D12_HEAP_PROPERTIES defaultHeap = new() { Type = 1, CreationNodeMask = 1, VisibleNodeMask = 1 };
            D3D12_RESOURCE_DESC texDesc = new()
            {
                Dimension = is3d ? 4 : 3, // TEXTURE3D : TEXTURE2D
                Width = is3d ? 64UL : 256UL,
                Height = is3d ? 64u : 256u,
                DepthOrArraySize = (ushort)(is3d ? 64 : 1),
                MipLevels = 1,
                Format = texFormat,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Layout = 0,
                Flags = 0
            };
            Guid resGuid = new("696442be-a72e-4059-bc79-5b5c98040fad");
            nint tex = 0;
            hr = createResource(device, &defaultHeap, 0, &texDesc, D3D12_RESOURCE_STATE_GENERIC_READ, null, in resGuid, &tex);
            _texture = tex;
            if (hr < 0 || _texture == 0)
                throw new InvalidOperationException($"CreateCommittedResource (texture) failed (0x{hr:X8}).");

            nint* heapVtbl = *(nint**)_srvHeap;
            // The Windows COM ABI returns descriptor handle structs through an output pointer.
            nuint cpuStart = 0;
            ulong gpuStart = 0;
            ((delegate* unmanaged[Stdcall]<nint, nuint*, nuint*>)heapVtbl[9])(_srvHeap, &cpuStart);
            ((delegate* unmanaged[Stdcall]<nint, ulong*, ulong*>)heapVtbl[10])(_srvHeap, &gpuStart);
            _srvGpuHandle = gpuStart;
            uint inc = getIncrement(device, 0);

            D3D12_SHADER_RESOURCE_VIEW_DESC srvDesc = new()
            {
                Format = texFormat,
                ViewDimension = is3d ? 8 : 4, // TEXTURE3D : TEXTURE2D
                Shader4ComponentMapping = 0x00001688, // D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING
                MostDetailedMip = 0,
                MipLevels = 1
            };
            for (uint i = 0; i < 8; i++)
                createSrv(device, _texture, &srvDesc, cpuStart + i * inc);
        }

        public int Record(nint cmdList, ulong vramGpuVa)
        {
            nint* vtbl = *(nint**)cmdList;
            var dispatch = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)vtbl[14];
            var setPso = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[25];
            var setHeaps = (delegate* unmanaged[Stdcall]<nint, uint, nint*, void>)vtbl[28];
            var setRootSig = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[29];
            var setRootTable = (delegate* unmanaged[Stdcall]<nint, uint, ulong, void>)vtbl[31];
            var setRootUav = (delegate* unmanaged[Stdcall]<nint, uint, ulong, void>)vtbl[41];

            nint heap = _srvHeap;
            setRootSig(cmdList, _rootSignature);
            setHeaps(cmdList, 1, &heap);
            setRootUav(cmdList, 0, vramGpuVa);
            setRootTable(cmdList, 1, _srvGpuHandle);
            setPso(cmdList, _pso);

            const int passes = 8;
            for (int p = 0; p < passes; p++)
                dispatch(cmdList, 4096, 1, 1);
            return passes;
        }

        public void Dispose()
        {
            Release(_texture);
            Release(_srvHeap);
            Release(_pso);
            Release(_rootSignature);
            _texture = _srvHeap = _pso = _rootSignature = 0;
        }
    }
}
