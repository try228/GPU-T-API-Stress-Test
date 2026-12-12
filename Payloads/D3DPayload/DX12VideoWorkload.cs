using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GPU_T.StressTest.Payloads.D3D;

public static unsafe partial class DX12Runner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_VIDEO_DECODE_CONFIGURATION
    {
        public Guid DecodeProfile;
        public int BitstreamEncryption;
        public int InterlaceType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_FEATURE_DATA_VIDEO_DECODE_SUPPORT
    {
        public uint NodeIndex;
        public D3D12_VIDEO_DECODE_CONFIGURATION Configuration;
        public uint Width;
        public uint Height;
        public int DecodeFormat;
        public uint FrameRateNum;
        public uint FrameRateDen;
        public uint BitRate;
        public int SupportFlags;
        public int ConfigurationFlags;
        public int Tier;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_VIDEO_DECODER_DESC
    {
        public uint NodeMask;
        public D3D12_VIDEO_DECODE_CONFIGURATION Configuration;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_VIDEO_DECODER_HEAP_DESC
    {
        public uint NodeMask;
        public D3D12_VIDEO_DECODE_CONFIGURATION Configuration;
        public uint DecodeWidth;
        public uint DecodeHeight;
        public int Format;
        public uint FrameRateNum;
        public uint FrameRateDen;
        public uint BitRate;
        public uint MaxDecodePictureBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DecodeArgument
    {
        public uint Type, Size;
        public void* Data;
    }

    [InlineArray(10)]
    private struct DecodeArguments { private DecodeArgument element; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DecodeInput
    {
        public uint ArgumentCount;
        public DecodeArguments Arguments;
        public uint ReferenceCount;
        public nint ReferenceTextures, ReferenceSubresources, ReferenceHeaps;
        public nint Bitstream;
        public ulong Offset, Size;
        public nint Heap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DecodeOutput
    {
        public nint Texture;
        public uint Subresource;
        public int Convert;
        public nint ReferenceTexture;
        public uint ReferenceSubresource;
        public int OutputColorSpace, DecodeColorSpace;
    }

    [StructLayout(LayoutKind.Explicit, Size = 1040, Pack = 1)]
    private struct H264PictureParameters
    {
        [FieldOffset(0)] public ushort WidthInMacroblocksMinusOne;
        [FieldOffset(2)] public ushort HeightInMacroblocksMinusOne;
        [FieldOffset(4)] public byte CurrentPicture;
        [FieldOffset(6)] public ushort Flags;
        [FieldOffset(10)] public ushort Reserved;
        [FieldOffset(12)] public uint Feedback;
        [FieldOffset(16)] public fixed byte ReferencePictures[16];
        [FieldOffset(169)] public sbyte ChromaQpOffset;
        [FieldOffset(170)] public sbyte SecondChromaQpOffset;
        [FieldOffset(171)] public byte Continuation;
        [FieldOffset(217)] public byte PictureOrderCountType;
        [FieldOffset(220)] public byte Direct8x8Inference;
        [FieldOffset(225)] public byte DeblockingControlPresent;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct H264Slice { public uint Offset, Size; public ushort Chopping; }

    private sealed class VideoWorkload : IDisposable
    {
        private const int Width = 1920, Height = 1088, Nv12 = 103;
        private const int DecodeQueue = 4, DecodeWrite = 0x20000, DecodeStatistics = 8;
        private nint _videoDevice, _decoder, _decoderHeap, _videoQueue, _videoAllocator, _videoCmdList;
        private nint _bitstream, _output, _readback, _queryHeap, _fence, _event;
        private ulong _fenceValue, _bitstreamSize;

        public static VideoWorkload? Create(nint device, string id)
        {
            if (id != "vid_dec_h264") return null;
            var workload = new VideoWorkload();
            try
            {
                workload.Initialize(device, new Guid("1b81be68-a0c7-11d3-b984-00c04f2e73c5"));
                workload.RecordAndSubmit();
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

        private void Initialize(nint device, Guid profile)
        {
            nint* dev = *(nint**)device;
            var qi = (delegate* unmanaged[Stdcall]<nint, in Guid, nint*, int>)dev[0];
            var createQueue = (delegate* unmanaged[Stdcall]<nint, D3D12_COMMAND_QUEUE_DESC*, in Guid, nint*, int>)dev[8];
            var createAlloc = (delegate* unmanaged[Stdcall]<nint, int, in Guid, nint*, int>)dev[9];
            var createCmdList = (delegate* unmanaged[Stdcall]<nint, uint, int, nint, nint, in Guid, nint*, int>)dev[12];

            Guid videoDevGuid = new("1f052807-0b46-4acc-8a89-364f793718a4");
            nint videoDevice = 0;
            if (qi(device, in videoDevGuid, &videoDevice) < 0 || videoDevice == 0)
                throw new InvalidOperationException("ID3D12VideoDevice not supported.");
            _videoDevice = videoDevice;

            nint* vtbl = *(nint**)_videoDevice;
            var checkFeature = (delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)vtbl[3];
            var createDecoder = (delegate* unmanaged[Stdcall]<nint, D3D12_VIDEO_DECODER_DESC*, in Guid, nint*, int>)vtbl[4];
            var createDecoderHeap = (delegate* unmanaged[Stdcall]<nint, D3D12_VIDEO_DECODER_HEAP_DESC*, in Guid, nint*, int>)vtbl[5];

            D3D12_VIDEO_DECODE_CONFIGURATION cfg = new() { DecodeProfile = profile };
            D3D12_FEATURE_DATA_VIDEO_DECODE_SUPPORT support = new()
            {
                Configuration = cfg,
                Width = Width,
                Height = Height,
                DecodeFormat = Nv12,
                FrameRateNum = 60,
                FrameRateDen = 1,
                BitRate = 50_000_000
            };
            int hr = checkFeature(_videoDevice, 0, &support, (uint)sizeof(D3D12_FEATURE_DATA_VIDEO_DECODE_SUPPORT));
            if (hr < 0 || (support.SupportFlags & 1) == 0 || (support.ConfigurationFlags & 4) != 0)
                throw new InvalidOperationException($"Video decode profile not supported (flags=0x{support.SupportFlags:X}).");

            Guid decoderGuid = new("c59b6bdc-7720-4074-a136-17a156037470");
            D3D12_VIDEO_DECODER_DESC decDesc = new() { NodeMask = 0, Configuration = cfg };
            nint decoder = 0;
            hr = createDecoder(_videoDevice, &decDesc, in decoderGuid, &decoder);
            _decoder = decoder;
            if (hr < 0 || _decoder == 0)
                throw new InvalidOperationException($"CreateVideoDecoder failed (0x{hr:X8}).");

            Guid heapGuid = new("0946b7c9-ebf6-4047-bb73-8683e27dbb1f");
            D3D12_VIDEO_DECODER_HEAP_DESC heapDesc = new()
            {
                NodeMask = 0,
                Configuration = cfg,
                DecodeWidth = Width,
                DecodeHeight = Height,
                Format = Nv12,
                FrameRateNum = 60,
                FrameRateDen = 1,
                BitRate = 50_000_000,
                MaxDecodePictureBufferCount = 1
            };
            nint decoderHeap = 0;
            hr = createDecoderHeap(_videoDevice, &heapDesc, in heapGuid, &decoderHeap);
            _decoderHeap = decoderHeap;
            if (hr < 0 || _decoderHeap == 0)
                throw new InvalidOperationException($"CreateVideoDecoderHeap failed (0x{hr:X8}).");

            Guid queueGuid = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
            D3D12_COMMAND_QUEUE_DESC qDesc = new() { Type = DecodeQueue };
            nint videoQueue = 0;
            if (createQueue(device, &qDesc, in queueGuid, &videoQueue) < 0 || videoQueue == 0)
                throw new InvalidOperationException("Failed to create video decode command queue.");
            _videoQueue = videoQueue;

            Guid allocGuid = new("6102dee4-af59-4b09-b999-b44d73f09b24");
            nint videoAlloc = 0;
            if (createAlloc(device, DecodeQueue, in allocGuid, &videoAlloc) < 0 || videoAlloc == 0)
                throw new InvalidOperationException("Failed to create video decode command allocator.");
            _videoAllocator = videoAlloc;

            Guid cmdListGuid = new("3b60536e-ad29-4e64-a269-f853837e5e53");
            nint videoCmdList = 0;
            if (createCmdList(device, 0, DecodeQueue, _videoAllocator, 0, in cmdListGuid, &videoCmdList) < 0 || videoCmdList == 0)
                throw new InvalidOperationException("Failed to create video decode command list.");
            _videoCmdList = videoCmdList;

            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)_videoCmdList)[9])(_videoCmdList), "Close video command list");

            using var stream = typeof(VideoWorkload).Assembly.GetManifestResourceStream("Media.H264Idr")
                ?? throw new InvalidOperationException("The embedded H.264 sample is missing.");
            var contents = new byte[((int)stream.Length + 127) & ~127];
            stream.ReadExactly(contents.AsSpan(0, (int)stream.Length));
            _bitstreamSize = (ulong)contents.Length;
            _bitstream = Allocate(device, 2, Buffer(_bitstreamSize), D3D12_RESOURCE_STATE_GENERIC_READ);
            contents.CopyTo(new Span<byte>(Map(_bitstream), contents.Length));
            Unmap(_bitstream);

            _output = Allocate(device, 1, new D3D12_RESOURCE_DESC
            {
                Dimension = 3, Width = Width, Height = Height, DepthOrArraySize = 1,
                MipLevels = 1, Format = Nv12, SampleDesc = new() { Count = 1 }
            }, 0);
            _readback = Allocate(device, 3, Buffer(32), 0x400); // COPY_DEST
            Guid queryGuid = new("0d9658ae-ed45-469e-a61d-970ec583cab4");
            uint* queryDesc = stackalloc uint[] { 4, 1, 0 }; // VIDEO_DECODE_STATISTICS, one slot
            nint query = 0;
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, uint*, in Guid, nint*, int>)dev[39])
                (device, queryDesc, in queryGuid, &query), "Create video statistics query heap");
            _queryHeap = query;

            Guid fenceGuid = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
            nint fence = 0;
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, ulong, int, in Guid, nint*, int>)dev[36])
                (device, 0, 0, in fenceGuid, &fence), "Create video fence");
            _fence = fence;
            _event = CreateEventW(null, false, false, null);
            if (_event == 0) throw new InvalidOperationException("Create video fence event failed.");
        }

        private static D3D12_RESOURCE_DESC Buffer(ulong size) => new()
        {
            Dimension = 1, Width = size, Height = 1, DepthOrArraySize = 1, MipLevels = 1,
            SampleDesc = new() { Count = 1 }, Layout = 1
        };

        private static nint Allocate(nint device, int heapType, D3D12_RESOURCE_DESC desc, int state)
        {
            var heap = new D3D12_HEAP_PROPERTIES { Type = heapType, CreationNodeMask = 1, VisibleNodeMask = 1 };
            Guid id = new("696442be-a72e-4059-bc79-5b5c98040fad");
            nint resource = 0;
            var create = (delegate* unmanaged[Stdcall]<nint, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, int, void*, in Guid, nint*, int>)(*(nint**)device)[27];
            D3DShaderCompiler.Check(create(device, &heap, 0, &desc, state, null, in id, &resource), "Allocate video resource");
            return resource;
        }

        private static void* Map(nint resource)
        {
            void* data = null;
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, uint, void*, void**, int>)(*(nint**)resource)[8])
                (resource, 0, null, &data), "Map video resource");
            return data;
        }

        private static void Unmap(nint resource) =>
            ((delegate* unmanaged[Stdcall]<nint, uint, void*, void>)(*(nint**)resource)[9])(resource, 0, null);

        public int RecordAndSubmit()
        {
            var list = _videoCmdList;
            nint* api = *(nint**)list;
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)_videoAllocator)[8])(_videoAllocator), "Reset video allocator");
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)api[10])(list, _videoAllocator), "Reset video command list");

            var picture = new H264PictureParameters
            {
                WidthInMacroblocksMinusOne = Width / 16 - 1,
                HeightInMacroblocksMinusOne = Height / 16 - 1,
                Flags = 0xd850, // Intra reference picture, consecutive macroblocks, progressive 4:2:0
                Reserved = 3,
                Feedback = (uint)(_fenceValue % uint.MaxValue + 1),
                ChromaQpOffset = -2, SecondChromaQpOffset = -2, Continuation = 1,
                PictureOrderCountType = 2, Direct8x8Inference = 1, DeblockingControlPresent = 1
            };
            new Span<byte>(picture.ReferencePictures, 16).Fill(0xff);
            byte* matrices = stackalloc byte[224];
            new Span<byte>(matrices, 224).Fill(16);
            var slice = new H264Slice { Size = (uint)_bitstreamSize };
            var input = new DecodeInput { ArgumentCount = 3, Bitstream = _bitstream, Size = _bitstreamSize, Heap = _decoderHeap };
            input.Arguments[0] = new DecodeArgument { Type = 0, Data = &picture, Size = (uint)sizeof(H264PictureParameters) };
            input.Arguments[1] = new DecodeArgument { Type = 1, Data = matrices, Size = 224 };
            input.Arguments[2] = new DecodeArgument { Type = 2, Data = &slice, Size = (uint)sizeof(H264Slice) };
            var output = new DecodeOutput { Texture = _output };

            var barrier = new D3D12_RESOURCE_BARRIER
            {
                Transition = new() { pResource = _output, Subresource = uint.MaxValue, StateAfter = DecodeWrite }
            };
            var transition = (delegate* unmanaged[Stdcall]<nint, uint, D3D12_RESOURCE_BARRIER*, void>)api[12];
            transition(list, 1, &barrier);
            ((delegate* unmanaged[Stdcall]<nint, nint, DecodeOutput*, DecodeInput*, void>)api[21])(list, _decoder, &output, &input);
            ((delegate* unmanaged[Stdcall]<nint, nint, int, uint, void>)api[15])(list, _queryHeap, DecodeStatistics, 0);
            ((delegate* unmanaged[Stdcall]<nint, nint, int, uint, uint, nint, ulong, void>)api[16])
                (list, _queryHeap, DecodeStatistics, 0, 1, _readback, 0);
            barrier.Transition.StateBefore = DecodeWrite;
            barrier.Transition.StateAfter = 0;
            transition(list, 1, &barrier);
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, int>)api[9])(list), "Close video commands");

            nint* queue = *(nint**)_videoQueue;
            ((delegate* unmanaged[Stdcall]<nint, uint, nint*, void>)queue[10])(_videoQueue, 1, &list);
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, nint, ulong, int>)queue[14])
                (_videoQueue, _fence, ++_fenceValue), "Signal video fence");
            D3DShaderCompiler.Check(((delegate* unmanaged[Stdcall]<nint, ulong, nint, int>)(*(nint**)_fence)[9])
                (_fence, _fenceValue, _event), "Wait for video fence");
            if (WaitForSingleObject(_event, 10000) != 0)
                throw new TimeoutException("The DX12 decode queue did not complete.");

            uint status = *(uint*)Map(_readback);
            Unmap(_readback);
            if (status != 0) throw new InvalidOperationException($"DX12 H.264 decode returned status {status}.");
            return 1;
        }

        public void Dispose()
        {
            Release(_videoCmdList);
            Release(_videoAllocator);
            Release(_videoQueue);
            Release(_queryHeap);
            Release(_fence);
            Release(_readback);
            Release(_output);
            Release(_bitstream);
            Release(_decoderHeap);
            Release(_decoder);
            Release(_videoDevice);
            if (_event != 0) CloseHandle(_event);
        }
    }
}
