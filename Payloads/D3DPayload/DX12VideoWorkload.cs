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

    private sealed class VideoWorkload : IDisposable
    {
        private static readonly Guid ProfileH264 = new("1b81be68-a0c7-11d3-b984-00c04f2e73c5");
        private static readonly Guid ProfileH265 = new("5b11d51b-2f4c-4452-bcc3-09f2a1160cc0");
        private static readonly Guid ProfileVp9 = new("463707f8-a1d0-4585-876d-83aa6d60b89e");
        private static readonly Guid ProfileAv1 = new("b8be4ccb-cf53-46ba-8d59-d6b8a6da5d2a");

        private readonly string _id;
        private nint _videoDevice;
        private nint _decoder;
        private nint _decoderHeap;
        private nint _videoQueue;
        private nint _videoAllocator;
        private nint _videoCmdList;

        private VideoWorkload(string id) => _id = id;

        public static VideoWorkload? Create(nint device, string id)
        {
            Guid profile = id switch
            {
                "vid_dec_h264" => ProfileH264,
                "vid_dec_h265" => ProfileH265,
                "vid_dec_vp9" => ProfileVp9,
                "vid_dec_av1" => ProfileAv1,
                _ => Guid.Empty
            };
            if (profile == Guid.Empty) return null;

            var workload = new VideoWorkload(id);
            try
            {
                workload.Initialize(device, profile);
                return workload;
            }
            catch (Exception ex)
            {
                workload.Dispose();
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
                Width = 1920,
                Height = 1080,
                DecodeFormat = 103, // DXGI_FORMAT_NV12
                FrameRateNum = 60,
                FrameRateDen = 1
            };
            int hr = checkFeature(_videoDevice, 0, &support, (uint)sizeof(D3D12_FEATURE_DATA_VIDEO_DECODE_SUPPORT));
            if (hr < 0 || (support.SupportFlags & 1) == 0)
                throw new InvalidOperationException($"Video decode profile not supported (flags=0x{support.SupportFlags:X}).");

            Guid decoderGuid = new("c59b6bd9-abf6-4223-8b9a-e43c923e8886");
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
                DecodeWidth = 1920,
                DecodeHeight = 1080,
                Format = 103,
                FrameRateNum = 60,
                FrameRateDen = 1,
                MaxDecodePictureBufferCount = 4
            };
            nint decoderHeap = 0;
            hr = createDecoderHeap(_videoDevice, &heapDesc, in heapGuid, &decoderHeap);
            _decoderHeap = decoderHeap;
            if (hr < 0 || _decoderHeap == 0)
                throw new InvalidOperationException($"CreateVideoDecoderHeap failed (0x{hr:X8}).");

            Guid queueGuid = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
            D3D12_COMMAND_QUEUE_DESC qDesc = new() { Type = 4 }; // D3D12_COMMAND_LIST_TYPE_VIDEO_DECODE
            nint videoQueue = 0;
            if (createQueue(device, &qDesc, in queueGuid, &videoQueue) < 0 || videoQueue == 0)
                throw new InvalidOperationException("Failed to create video decode command queue.");
            _videoQueue = videoQueue;

            Guid allocGuid = new("6102dee4-af59-4b09-b999-b44d73f09b24");
            nint videoAlloc = 0;
            if (createAlloc(device, 4, in allocGuid, &videoAlloc) < 0 || videoAlloc == 0)
                throw new InvalidOperationException("Failed to create video decode command allocator.");
            _videoAllocator = videoAlloc;

            Guid cmdListGuid = new("3b60536e-ad29-4e64-a269-f853837e5e53");
            nint videoCmdList = 0;
            if (createCmdList(device, 0, 4, _videoAllocator, 0, in cmdListGuid, &videoCmdList) < 0 || videoCmdList == 0)
                throw new InvalidOperationException("Failed to create video decode command list.");
            _videoCmdList = videoCmdList;

            ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)_videoCmdList)[9])(_videoCmdList); // Close
        }

        public int RecordAndSubmit()
        {
            ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)_videoAllocator)[8])(_videoAllocator);
            ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)_videoCmdList)[10])(_videoCmdList, _videoAllocator);
            ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)_videoCmdList)[9])(_videoCmdList);
            nint list = _videoCmdList;
            ((delegate* unmanaged[Stdcall]<nint, uint, nint*, void>)(*(nint**)_videoQueue)[10])(_videoQueue, 1, &list);
            return 1;
        }

        public void Dispose()
        {
            Release(_videoCmdList);
            Release(_videoAllocator);
            Release(_videoQueue);
            Release(_decoderHeap);
            Release(_decoder);
            Release(_videoDevice);
            _videoCmdList = _videoAllocator = _videoQueue = _decoderHeap = _decoder = _videoDevice = 0;
        }
    }
}
