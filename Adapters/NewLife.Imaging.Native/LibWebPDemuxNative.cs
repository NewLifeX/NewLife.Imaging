using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>libwebpdemux 动画解码绑定</summary>
/// <remarks>libwebpdemux 与 libwebp 分开分发；缺失时静态 WebP 仍可解码，动画回退主包托管实现。</remarks>
internal static class LibWebPDemuxNative
{
    private static readonly Lazy<Api> _lazy = new(Probe, true);

    public static Api Instance => _lazy.Value;

    private static Api Probe()
    {
        foreach (var name in new[] { "libwebpdemux.so.2", "libwebpdemux.so", "libwebpdemux.2.dylib", "libwebpdemux.dylib", "webpdemux.dll", "libwebpdemux.dll" })
        {
            if (!NativeLibrary.TryLoad(name, out var handle)) continue;

            try
            {
                return new Api(name, handle);
            }
            catch (Exception)
            {
                NativeLibrary.Free(handle);
            }
        }

        return null;
    }

    internal sealed class Api
    {
        private readonly NewFn _new;
        private readonly GetInfoFn _getInfo;
        private readonly GetNextFn _getNext;
        private readonly DeleteFn _delete;

        public Api(String library, IntPtr handle)
        {
            _new = Bind<NewFn>(library, handle, "WebPAnimDecoderNew");
            _getInfo = Bind<GetInfoFn>(library, handle, "WebPAnimDecoderGetInfo");
            _getNext = Bind<GetNextFn>(library, handle, "WebPAnimDecoderGetNext");
            _delete = Bind<DeleteFn>(library, handle, "WebPAnimDecoderDelete");
        }

        public (Int32 Width, Int32 Height, Int32 FrameCount) ReadInfo(ReadOnlySpan<Byte> data)
        {
            var payload = data.ToArray();
            unsafe
            {
                fixed (Byte* pointer = payload)
                {
                    var webp = new WebPData { Bytes = (IntPtr)pointer, Size = (UIntPtr)payload.Length };
                    var options = new AnimOptions { ColorMode = 1, UseThreads = 1 };
                    var decoder = _new(ref webp, ref options);
                    if (decoder == IntPtr.Zero) throw new InvalidDataException("WebPAnimDecoderNew failed");

                    try
                    {
                        if (_getInfo(decoder, out var info) == 0) throw new InvalidDataException("WebPAnimDecoderGetInfo failed");

                        return ((Int32)info.CanvasWidth, (Int32)info.CanvasHeight, (Int32)info.FrameCount);
                    }
                    finally
                    {
                        _delete(decoder);
                    }
                }
            }
        }

        public (List<ImageFrame> Frames, List<TimeSpan> Durations, Int32 Width, Int32 Height, Int32? LoopCount) Decode(ReadOnlyMemory<Byte> data, Int32 maxFrames)
        {
            var payload = data.ToArray();
            unsafe
            {
                fixed (Byte* pointer = payload)
                {
                    var webp = new WebPData { Bytes = (IntPtr)pointer, Size = (UIntPtr)payload.Length };
                    var options = new AnimOptions { ColorMode = 1, UseThreads = 1 };
                    var decoder = _new(ref webp, ref options);
                    if (decoder == IntPtr.Zero) throw new InvalidDataException("WebPAnimDecoderNew failed");

                    try
                    {
                        if (_getInfo(decoder, out var info) == 0) throw new InvalidDataException("WebPAnimDecoderGetInfo failed");
                        if (info.CanvasWidth <= 0 || info.CanvasHeight <= 0) throw new InvalidDataException("The WebP animation has an invalid canvas size.");
                        if (info.FrameCount == 0) throw new InvalidDataException("The WebP animation contains no frames.");

                        var frames = new List<ImageFrame>((Int32)Math.Min(info.FrameCount, 64));
                        var durations = new List<TimeSpan>((Int32)Math.Min(info.FrameCount, 64));
                        var previous = 0;
                        while (maxFrames <= 0 || frames.Count < maxFrames)
                        {
                            if (_getNext(decoder, out var buffer, out var timestamp) == 0) break;
                            if (buffer == IntPtr.Zero) throw new InvalidDataException("WebPAnimDecoderGetNext returned an empty frame.");

                            var frame = new ImageFrame((Int32)info.CanvasWidth, (Int32)info.CanvasHeight, PixelFormat.Rgba32);
                            var rowBytes = frame.Width * 4;
                            for (var y = 0; y < frame.Height; y++)
                            {
                                var row = new ReadOnlySpan<Byte>((void*)(buffer + y * rowBytes), rowBytes);
                                row.CopyTo(frame.GetRowSpan(y));
                            }
                            frames.Add(frame);
                            durations.Add(TimeSpan.FromMilliseconds(Math.Max(1, timestamp - previous)));
                            previous = timestamp;
                        }

                        if (frames.Count == 0) throw new InvalidDataException("WebPAnimDecoderGetNext failed");

                        return (frames, durations, (Int32)info.CanvasWidth, (Int32)info.CanvasHeight, (Int32)info.LoopCount);
                    }
                    finally
                    {
                        _delete(decoder);
                    }
                }
            }
        }

        public ImageFrame DecodeFirstFrame(ReadOnlyMemory<Byte> data, PixelFormat? requested)
        {
            var result = Decode(data, 1);
            var frame = result.Frames[0];

            return requested == null || requested == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, requested.Value);
        }

        private static T Bind<T>(String library, IntPtr handle, String symbol) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out var address))
                throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WebPData
        {
            public IntPtr Bytes;
            public UIntPtr Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimOptions
        {
            public Int32 ColorMode;
            public Int32 UseThreads;
            public UInt32 Pad0;
            public UInt32 Pad1;
            public UInt32 Pad2;
            public UInt32 Pad3;
            public UInt32 Pad4;
            public UInt32 Pad5;
            public UInt32 Pad6;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimInfo
        {
            public UInt32 CanvasWidth;
            public UInt32 CanvasHeight;
            public UInt32 LoopCount;
            public UInt32 BackgroundColor;
            public UInt32 FrameCount;
            public UInt32 Pad0;
            public UInt32 Pad1;
            public UInt32 Pad2;
            public UInt32 Pad3;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr NewFn(ref WebPData data, ref AnimOptions options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 GetInfoFn(IntPtr decoder, out AnimInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 GetNextFn(IntPtr decoder, out IntPtr buffer, out Int32 timestamp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DeleteFn(IntPtr decoder);
    }
}
