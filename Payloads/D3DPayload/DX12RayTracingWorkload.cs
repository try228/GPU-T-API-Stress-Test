using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

public static unsafe partial class DX12Runner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_GPU_VIRTUAL_ADDRESS_AND_STRIDE
    {
        public ulong StartAddress;
        public ulong StrideInBytes;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct D3D12_RAYTRACING_GEOMETRY_DESC
    {
        [FieldOffset(0)] public int Type; // 0 = TRIANGLES
        [FieldOffset(4)] public int Flags; // 1 = OPAQUE
        [FieldOffset(8)] public ulong Transform3x4;
        [FieldOffset(16)] public int IndexFormat; // 0 = UNKNOWN
        [FieldOffset(20)] public int VertexFormat; // 6 = R32G32B32_FLOAT
        [FieldOffset(24)] public uint IndexCount;
        [FieldOffset(28)] public uint VertexCount;
        [FieldOffset(32)] public ulong IndexBuffer;
        [FieldOffset(40)] public D3D12_GPU_VIRTUAL_ADDRESS_AND_STRIDE VertexBuffer;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
    {
        [FieldOffset(0)] public int Type; // 0 = TOP_LEVEL, 1 = BOTTOM_LEVEL
        [FieldOffset(4)] public int Flags; // 4 = PREFER_FAST_TRACE
        [FieldOffset(8)] public uint NumDescs;
        [FieldOffset(12)] public int DescsLayout; // 0 = ARRAY
        [FieldOffset(16)] public ulong InstanceDescs;
        [FieldOffset(16)] public D3D12_RAYTRACING_GEOMETRY_DESC* pGeometryDescs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO
    {
        public ulong ResultDataMaxSizeInBytes;
        public ulong ScratchDataSizeInBytes;
        public ulong UpdateScratchDataSizeInBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC
    {
        public ulong DestAccelerationStructureData;
        public D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS Inputs;
        public ulong SourceAccelerationStructureData;
        public ulong ScratchAccelerationStructureData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RAYTRACING_INSTANCE_DESC
    {
        public fixed float Transform[12];
        public uint InstanceIDAndMask;
        public uint InstanceContributionAndFlags;
        public ulong AccelerationStructure;
    }

    private sealed class RayTracingWorkload : IDisposable
    {
        private readonly string _id;
        private nint _rootSignature;
        private nint _pso;
        private nint _vertexBuffer;
        private nint _instanceBuffer;
        private nint _scratchBuffer;
        private nint _blasBuffer;
        private nint _tlasBuffer;
        private ulong _vertexVa, _instanceVa, _scratchVa, _blasVa, _tlasVa;
        private D3D12_RAYTRACING_GEOMETRY_DESC _geomDesc;
        private bool _built;

        private RayTracingWorkload(string id) => _id = id;

        public static RayTracingWorkload? Create(nint device, string id, int raytracingTier)
        {
            if (raytracingTier < 10) return null;
            string shaderName = id switch
            {
                "rt_query" => "rt_query",
                "rt_pipe" => "rt_pipe",
                "rt_pos" => "rt_pipe_pos",
                _ => string.Empty
            };
            if (shaderName.Length == 0) return null;
            byte[]? code = TryLoadShader(shaderName);
            if (code == null) return null;

            var rt = new RayTracingWorkload(id);
            try
            {
                rt.Initialize(device, code);
                return rt;
            }
            catch (Exception ex)
            {
                rt.Dispose();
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
            var qi = (delegate* unmanaged[Stdcall]<nint, in Guid, nint*, int>)dev[0];
            var createComputePso = (delegate* unmanaged[Stdcall]<nint, D3D12_COMPUTE_PIPELINE_STATE_DESC*, in Guid, nint*, int>)dev[11];
            var createRootSig = (delegate* unmanaged[Stdcall]<nint, uint, void*, nuint, in Guid, nint*, int>)dev[16];
            var createResource = (delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int>)dev[27];

            Guid dev5Guid = new("8b4f173b-2fea-4b80-8f58-4307191ab95d");
            nint dev5 = 0;
            if (qi(device, in dev5Guid, &dev5) < 0 || dev5 == 0)
                throw new InvalidOperationException("ID3D12Device5 not supported.");

            try
            {
                D3D12_ROOT_PARAMETER* rootParams = stackalloc D3D12_ROOT_PARAMETER[3];
                rootParams[0] = new D3D12_ROOT_PARAMETER
                {
                    ParameterType = 4, // UAV u0
                    Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 },
                    ShaderVisibility = 0
                };
                rootParams[1] = new D3D12_ROOT_PARAMETER
                {
                    ParameterType = 3, // SRV t0
                    Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 },
                    ShaderVisibility = 0
                };
                rootParams[2] = new D3D12_ROOT_PARAMETER
                {
                    ParameterType = 3, // SRV t7
                    Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 7, RegisterSpace = 0 },
                    ShaderVisibility = 0
                };

                D3D12_ROOT_SIGNATURE_DESC sigDesc = new() { NumParameters = 3, pParameters = rootParams, Flags = 0 };
                nint sigBlob = 0, errBlob = 0;
                if (D3D12SerializeRootSignature(&sigDesc, 1, &sigBlob, &errBlob) != 0 || sigBlob == 0)
                {
                    if (errBlob != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)errBlob)[2])(errBlob);
                    throw new InvalidOperationException("Failed to serialize DXR root signature.");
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

                // Create 1-triangle vertex buffer in upload heap
                D3D12_HEAP_PROPERTIES uploadHeap = new() { Type = 2, CreationNodeMask = 1, VisibleNodeMask = 1 };
                D3D12_HEAP_PROPERTIES defaultHeap = new() { Type = 1, CreationNodeMask = 1, VisibleNodeMask = 1 };
                Guid resGuid = new("696442be-a72e-4059-bc79-5b5c98040fad");

                nint CreateBuf(D3D12_HEAP_PROPERTIES* heap, ulong size, int state, int flags)
                {
                    D3D12_RESOURCE_DESC desc = new()
                    {
                        Dimension = 1,
                        Width = Math.Max(size, 256UL),
                        Height = 1,
                        DepthOrArraySize = 1,
                        MipLevels = 1,
                        SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                        Layout = 1,
                        Flags = flags
                    };
                    nint res = 0;
                    int r = createResource(device, heap, 0, &desc, state, null, in resGuid, &res);
                    if (r < 0 || res == 0) throw new InvalidOperationException($"CreateCommittedResource failed (0x{r:X8}).");
                    return res;
                }

                _vertexBuffer = CreateBuf(&uploadHeap, 36, D3D12_RESOURCE_STATE_GENERIC_READ, 0);
                var mapVb = (delegate* unmanaged[Stdcall]<nint, uint, void*, void**, int>)(*(nint**)_vertexBuffer)[8];
                var unmapVb = (delegate* unmanaged[Stdcall]<nint, uint, void*, void>)(*(nint**)_vertexBuffer)[9];
                var getVaVb = (delegate* unmanaged[Stdcall]<nint, ulong>)(*(nint**)_vertexBuffer)[11];
                void* pVb = null;
                D3DShaderCompiler.Check(mapVb(_vertexBuffer, 0, null, &pVb), "Map vertex buffer");
                float* verts = (float*)pVb;
                verts[0] = 0.0f; verts[1] = 0.5f; verts[2] = 0.0f;
                verts[3] = 0.5f; verts[4] = -0.5f; verts[5] = 0.0f;
                verts[6] = -0.5f; verts[7] = -0.5f; verts[8] = 0.0f;
                unmapVb(_vertexBuffer, 0, null);
                _vertexVa = getVaVb(_vertexBuffer);

                _geomDesc = new D3D12_RAYTRACING_GEOMETRY_DESC
                {
                    Type = 0,
                    Flags = 1,
                    VertexFormat = 6, // R32G32B32_FLOAT
                    VertexCount = 3,
                    VertexBuffer = new D3D12_GPU_VIRTUAL_ADDRESS_AND_STRIDE { StartAddress = _vertexVa, StrideInBytes = 12 }
                };

                var getPrebuild = (delegate* unmanaged[Stdcall]<nint, D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS*, D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO*, void>)(*(nint**)dev5)[63];
                D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO blasInfo = default, tlasInfo = default;
                fixed (D3D12_RAYTRACING_GEOMETRY_DESC* pGeom = &_geomDesc)
                {
                    D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS blasInputs = new()
                    {
                        Type = 1, // BOTTOM_LEVEL
                        Flags = 4, // PREFER_FAST_TRACE
                        NumDescs = 1,
                        DescsLayout = 0,
                        pGeometryDescs = pGeom
                    };
                    getPrebuild(dev5, &blasInputs, &blasInfo);
                }

                D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS tlasInputs = new()
                {
                    Type = 0, // TOP_LEVEL
                    Flags = 4,
                    NumDescs = 1,
                    DescsLayout = 0
                };
                getPrebuild(dev5, &tlasInputs, &tlasInfo);

                ulong scratchSize = Math.Max(blasInfo.ScratchDataSizeInBytes, tlasInfo.ScratchDataSizeInBytes);
                _scratchBuffer = CreateBuf(&defaultHeap, scratchSize, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, 4);
                _blasBuffer = CreateBuf(&defaultHeap, blasInfo.ResultDataMaxSizeInBytes, 0x400000, 4); // RAYTRACING_ACCELERATION_STRUCTURE
                _tlasBuffer = CreateBuf(&defaultHeap, tlasInfo.ResultDataMaxSizeInBytes, 0x400000, 4);
                _instanceBuffer = CreateBuf(&uploadHeap, (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC), D3D12_RESOURCE_STATE_GENERIC_READ, 0);

                _scratchVa = ((delegate* unmanaged[Stdcall]<nint, ulong>)(*(nint**)_scratchBuffer)[11])(_scratchBuffer);
                _blasVa = ((delegate* unmanaged[Stdcall]<nint, ulong>)(*(nint**)_blasBuffer)[11])(_blasBuffer);
                _tlasVa = ((delegate* unmanaged[Stdcall]<nint, ulong>)(*(nint**)_tlasBuffer)[11])(_tlasBuffer);
                _instanceVa = ((delegate* unmanaged[Stdcall]<nint, ulong>)(*(nint**)_instanceBuffer)[11])(_instanceBuffer);

                void* pInst = null;
                D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, uint, void*, void**, int>)(*(nint**)_instanceBuffer)[8])(_instanceBuffer, 0, null, &pInst), "Map instance buffer");
                D3D12_RAYTRACING_INSTANCE_DESC* inst = (D3D12_RAYTRACING_INSTANCE_DESC*)pInst;
                *inst = default;
                inst->Transform[0] = 1f; inst->Transform[5] = 1f; inst->Transform[10] = 1f;
                inst->InstanceIDAndMask = 0xFFu << 24;
                inst->AccelerationStructure = _blasVa;
                ((delegate* unmanaged[Stdcall]<nint, uint, void*, void>)(*(nint**)_instanceBuffer)[9])(_instanceBuffer, 0, null);
            }
            finally
            {
                Release(dev5);
            }
        }

        public int Record(nint cmdList, ulong vramGpuVa)
        {
            nint* vtbl = *(nint**)cmdList;
            if (!_built)
            {
                var qi = (delegate* unmanaged[Stdcall]<nint, in Guid, nint*, int>)vtbl[0];
                Guid cmd4Guid = new("8754318e-d3a9-4541-98cf-645b50dc4874");
                nint cmd4 = 0;
                if (qi(cmdList, in cmd4Guid, &cmd4) >= 0 && cmd4 != 0)
                {
                    var buildAs = (delegate* unmanaged[Stdcall]<nint, D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC*, uint, void*, void>)(*(nint**)cmd4)[72];
                    var barrier = (delegate* unmanaged[Stdcall]<nint, uint, D3D12_RESOURCE_BARRIER*, void>)vtbl[26];
                    fixed (D3D12_RAYTRACING_GEOMETRY_DESC* pGeom = &_geomDesc)
                    {
                        D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC blasDesc = new()
                        {
                            DestAccelerationStructureData = _blasVa,
                            ScratchAccelerationStructureData = _scratchVa,
                            Inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
                            {
                                Type = 1,
                                Flags = 4,
                                NumDescs = 1,
                                DescsLayout = 0,
                                pGeometryDescs = pGeom
                            }
                        };
                        buildAs(cmd4, &blasDesc, 0, null);
                    }
                    D3D12_RESOURCE_BARRIER uavB = new() { Type = 2, pUavResource = 0 };
                    barrier(cmdList, 1, &uavB);

                    D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC tlasDesc = new()
                    {
                        DestAccelerationStructureData = _tlasVa,
                        ScratchAccelerationStructureData = _scratchVa,
                        Inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
                        {
                            Type = 0,
                            Flags = 4,
                            NumDescs = 1,
                            DescsLayout = 0,
                            InstanceDescs = _instanceVa
                        }
                    };
                    buildAs(cmd4, &tlasDesc, 0, null);
                    D3D12_RESOURCE_BARRIER tlasB = new() { Type = 2, pUavResource = _tlasBuffer };
                    barrier(cmdList, 1, &tlasB);
                    Release(cmd4);
                }
                else throw new NotSupportedException("DXR requires ID3D12GraphicsCommandList4.");
                _built = true;
            }

            var dispatch = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)vtbl[14];
            var setPso = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[25];
            var setRootSig = (delegate* unmanaged[Stdcall]<nint, nint, void>)vtbl[29];
            var setRootSrv = (delegate* unmanaged[Stdcall]<nint, uint, ulong, void>)vtbl[39];
            var setRootUav = (delegate* unmanaged[Stdcall]<nint, uint, ulong, void>)vtbl[41];

            setRootSig(cmdList, _rootSignature);
            setRootUav(cmdList, 0, vramGpuVa);
            setRootSrv(cmdList, 1, _tlasVa);
            setRootSrv(cmdList, 2, _tlasVa);
            setPso(cmdList, _pso);

            const int passes = 4;
            for (int p = 0; p < passes; p++)
                dispatch(cmdList, 1024, 1, 1);
            return passes;
        }

        public void Dispose()
        {
            Release(_tlasBuffer);
            Release(_blasBuffer);
            Release(_scratchBuffer);
            Release(_instanceBuffer);
            Release(_vertexBuffer);
            Release(_pso);
            Release(_rootSignature);
            _tlasBuffer = _blasBuffer = _scratchBuffer = _instanceBuffer = _vertexBuffer = _pso = _rootSignature = 0;
        }
    }
}
