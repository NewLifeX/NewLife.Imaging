using System.Buffers;
using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>通过系统 libwebp 解码 WebP</summary>
/// <remarks>支持 VP8/VP8L、Alpha 与动画；动画解码依赖 libwebpdemux，缺失时由主包 <c>WebPCodec</c> 接管。</remarks>
public sealed class LibWebPDecoder : ImageDecoder, IImageFrameDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libwebp (WebP)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Frames;

    /// <summary>系统是否提供可用的 libwebp</summary>
    public static Boolean IsAvailable => LibWebPNative.Instance != null;

    /// <summary>已加载的 libwebp 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibWebPNative.Instance?.Version ?? "";

    /// <summary>系统是否提供可用的 libwebpdemux（动画解码）</summary>
    public static Boolean IsAnimationAvailable => LibWebPDemuxNative.Instance != null;

    /// <summary>动画不可用原因；可用时为空串</summary>
    public static String AnimationUnavailableReason => LibWebPDemuxNative.Instance == null
        ? "libwebpdemux not found. Install libwebpdemux (Linux: apt install libwebpdemux2; macOS: brew install webp; Windows: ship webpdemux.dll)."
        : "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibWebPNative.Instance == null
        ? "libwebp not found. Install libwebp (Linux: apt install libwebp7; macOS: brew install webp; Windows: ship libwebp.dll)."
        : "";

    /// <summary>识别 RIFF WEBP 容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12) return false;
        if (data[0] != (Byte)'R' || data[1] != (Byte)'I' || data[2] != (Byte)'F' || data[3] != (Byte)'F') return false;
        if (data[8] != (Byte)'W' || data[9] != (Byte)'E' || data[10] != (Byte)'B' || data[11] != (Byte)'P') return false;

        // 缺少 libwebpdemux 时，动画 WebP 仍由主包 WebPCodec 承接
        if (IsAnimation(data) && !IsAnimationAvailable) return false;

        format = "WEBP";
        return true;
    }

    internal static Boolean IsAnimation(ReadOnlySpan<Byte> data)
        => HasChunk(data, (Byte)'A', (Byte)'N', (Byte)'I', (Byte)'M') || HasChunk(data, (Byte)'A', (Byte)'N', (Byte)'M', (Byte)'F');

    private static Boolean HasChunk(ReadOnlySpan<Byte> data, Byte a, Byte b, Byte c, Byte d)
    {
        var offset = 12;
        while (offset + 8 <= data.Length)
        {
            var length = (Int32)((UInt32)data[offset + 4] | (UInt32)data[offset + 5] << 8 | (UInt32)data[offset + 6] << 16 | (UInt32)data[offset + 7] << 24);
            if (length < 0 || offset + 8L + length > data.Length) break;
            if (data[offset] == a && data[offset + 1] == b && data[offset + 2] == c && data[offset + 3] == d) return true;
            offset += 8 + length + (length & 1);
        }

        return false;
    }

    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        if (IsAnimation(data.Span) && LibWebPDemuxNative.Instance != null)
            return LibWebPDemuxNative.Instance.DecodeFirstFrame(data, options?.Format);

        var native = LibWebPNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        return native.Decode(data, options?.Format);
    }

    /// <summary>打开 WebP 多帧读取器</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new WebPFrameReader(data, options);

    /// <summary>从流异步读取多帧</summary>
    /// <param name="stream">WebP 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, 81920, cancellationToken).ConfigureAwait(false);

        return OpenFrames(buffer.ToArray(), options);
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!TryDetectFormat(data, out var format)) return false;

        if (IsAnimation(data))
        {
            if (LibWebPDemuxNative.Instance == null) return false;

            try
            {
                var (width, height, frameCount) = LibWebPDemuxNative.Instance.ReadInfo(data);
                if (width <= 0 || height <= 0) return false;

                info = new ImageFileInfo(width, height, format, frameCount);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        var native = LibWebPNative.Instance;
        if (native == null) return false;

        try
        {
            var (width, height) = native.ReadSize(data);
            if (width <= 0 || height <= 0) return false;

            info = new ImageFileInfo(width, height, format);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private sealed class WebPFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private readonly List<TimeSpan> _durations;
        private Int32 _row;

        public WebPFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

            if (IsAnimation(data.Span))
            {
                var demux = LibWebPDemuxNative.Instance ?? throw new NotSupportedException(AnimationUnavailableReason);
                var animation = demux.Decode(data, options?.MaxFrames ?? 0);
                _frames = animation.Frames;
                _durations = animation.Durations;
                LoopCount = animation.LoopCount;
                Info = new ImageFileInfo(animation.Width, animation.Height, "WEBP", _frames.Count);
            }
            else
            {
                var native = LibWebPNative.Instance ?? throw new NotSupportedException(UnavailableReason);
                var frame = native.Decode(data, options?.Format);
                _frames = [frame];
                _durations = [];
                LoopCount = null;
                Info = new ImageFileInfo(frame.Width, frame.Height, "WEBP");
            }
        }

        public ImageFileInfo Info { get; }

        public Int32 FrameCount => _frames.Count;

        public Int32? LoopCount { get; }

        public ImageFrameInfo GetFrameInfo(Int32 index)
        {
            var frame = GetFrame(index);
            var duration = index < _durations.Count ? _durations[index] : (TimeSpan?)null;

            return new ImageFrameInfo(frame.Width, frame.Height, frame.Format, duration);
        }

        public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null)
        {
            var frame = GetFrame(index);
            if (options?.Format != null && options.Format != frame.Format) return ImageProcessor.Convert(frame, options.Format);

            return frame;
        }

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            if (destination.IsEmpty || rowCount <= 0) return 0;

            var frame = _frames[0];
            if (_row >= frame.Height) return 0;

            var rows = Math.Min(rowCount, frame.Height - _row);
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            if (destination.Length < (Int64)rows * rowBytes) rows = (Int32)(destination.Length / rowBytes);
            if (rows <= 0) return 0;

            for (var i = 0; i < rows; i++)
            {
                frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
            }
            _row += rows;

            return rows;
        }

        public void Dispose() { }

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index));

            return _frames[index];
        }
    }
}

/// <summary>通过系统 libwebp 编码 WebP</summary>
/// <remarks>
/// 默认有损/无损、Alpha 走 libwebp 单帧编码；非默认 effort、元数据与动画由主包 <c>WebPCodec</c> 生成，
/// 保证原生线在高级选项下仍输出符合请求的 WebP。
/// </remarks>
public sealed class LibWebPEncoder : ImageEncoder, IImageFrameEncoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libwebp (WebP)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode | ImageCodecCapabilities.Frames;

    /// <summary>系统是否提供可用的 libwebp</summary>
    public static Boolean IsAvailable => LibWebPNative.Instance != null;

    /// <summary>已加载的 libwebp 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibWebPNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibWebPDecoder.UnavailableReason;

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var webp = options as WebpEncodeOptions;
        if (options?.Metadata != null || (webp != null && Math.Abs(webp.Effort - 4f) > 0.001f))
        {
            new WebPCodec().Encode(frame, writer, options);
            return;
        }

        var native = LibWebPNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        writer.Write(native.Encode(frame, options?.Quality ?? 90, webp?.Lossless ?? true));
    }

    /// <summary>创建 WebP 多帧写入器；动画由主包生成</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new WebPCodec().CreateWriter(writer, options);

    /// <summary>将多帧异步写入流；动画由主包生成</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
        => new WebPCodec().EncodeFramesAsync(frames, stream, options, cancellationToken);
}

internal static class LibWebPNative
{
    private static readonly Lazy<Api> _lazy = new(Probe, true);

    public static Api Instance => _lazy.Value;

    private static Api Probe()
    {
        foreach (var name in new[] { "libwebp.so.7", "libwebp.so", "libwebp.7.dylib", "libwebp.dylib", "libwebp.dll", "webp.dll" })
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
        private readonly IntPtr _library;
        private readonly GetInfoFn _getInfo;
        private readonly DecodeRgbaFn _decodeRgba;
        private readonly FreeFn _free;
        private readonly EncodeRgbaFn _encodeRgba;
        private readonly EncodeRgbFn _encodeRgb;
        private readonly EncodeLosslessRgbaFn _encodeLosslessRgba;
        private readonly EncodeLosslessRgbFn _encodeLosslessRgb;
        private readonly VersionFn _decoderVersion;
        private readonly VersionFn _encoderVersion;

        public String Version { get; }

        public Api(String library, IntPtr handle)
        {
            _library = handle;
            _getInfo = Bind<GetInfoFn>(library, handle, "WebPGetInfo");
            _decodeRgba = Bind<DecodeRgbaFn>(library, handle, "WebPDecodeRGBA");
            _free = Bind<FreeFn>(library, handle, "WebPFree");
            _encodeRgba = Bind<EncodeRgbaFn>(library, handle, "WebPEncodeRGBA");
            _encodeRgb = Bind<EncodeRgbFn>(library, handle, "WebPEncodeRGB");
            _encodeLosslessRgba = Bind<EncodeLosslessRgbaFn>(library, handle, "WebPEncodeLosslessRGBA");
            _encodeLosslessRgb = Bind<EncodeLosslessRgbFn>(library, handle, "WebPEncodeLosslessRGB");
            _decoderVersion = Bind<VersionFn>(library, handle, "WebPGetDecoderVersion");
            _encoderVersion = Bind<VersionFn>(library, handle, "WebPGetEncoderVersion");

            var version = _decoderVersion();
            Version = $"{(version >> 16) & 0xFF}.{(version >> 8) & 0xFF}.{version & 0xFF}";
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            unsafe
            {
                fixed (Byte* pointer = data)
                {
                    if (_getInfo((IntPtr)pointer, (UIntPtr)data.Length, out var width, out var height) == 0)
                        throw new InvalidDataException("WebPGetInfo failed");
                    return (width, height);
                }
            }
        }

        public ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? requested)
        {
            var source = data.ToArray();
            IntPtr pixels;
            Int32 width;
            Int32 height;
            unsafe
            {
                fixed (Byte* pointer = source)
                {
                    pixels = _decodeRgba((IntPtr)pointer, (UIntPtr)source.Length, out width, out height);
                }
            }
            if (pixels == IntPtr.Zero) throw new InvalidDataException("WebPDecodeRGBA failed");

            try
            {
                var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
                unsafe
                {
                    for (var y = 0; y < height; y++)
                    {
                        var row = new ReadOnlySpan<Byte>((void*)(pixels + y * width * 4), width * 4);
                        row.CopyTo(frame.GetRowSpan(y));
                    }
                }

                return requested == null || requested == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, requested.Value);
            }
            finally
            {
                _free(pixels);
            }
        }

        public Byte[] Encode(ImageFrame frame, Int32 quality, Boolean lossless)
        {
            var source = frame.Format is PixelFormat.Rgba32 ? frame
                : frame.Format is PixelFormat.Rgb24 ? frame
                : ImageProcessor.Convert(frame, frame.Format is PixelFormat.Gray8 or PixelFormat.Gray16 ? PixelFormat.Rgb24 : PixelFormat.Rgba32);

            IntPtr output;
            UIntPtr size;
            unsafe
            {
                fixed (Byte* pointer = source.GetPixelSpan())
                {
                    if (source.Format == PixelFormat.Rgba32)
                    {
                        size = lossless
                            ? _encodeLosslessRgba((IntPtr)pointer, source.Width, source.Height, source.Stride, out output)
                            : _encodeRgba((IntPtr)pointer, source.Width, source.Height, source.Stride, quality, out output);
                    }
                    else
                    {
                        size = lossless
                            ? _encodeLosslessRgb((IntPtr)pointer, source.Width, source.Height, source.Stride, out output)
                            : _encodeRgb((IntPtr)pointer, source.Width, source.Height, source.Stride, quality, out output);
                    }
                }
            }
            if (output == IntPtr.Zero || (UInt64)size == 0) throw new InvalidDataException("WebPEncode failed");

            try
            {
                var data = new Byte[(Int32)size];
                Marshal.Copy(output, data, 0, data.Length);
                return data;
            }
            finally
            {
                _free(output);
            }
        }

        private static T Bind<T>(String library, IntPtr handle, String symbol) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out var address))
                throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 GetInfoFn(IntPtr data, UIntPtr size, out Int32 width, out Int32 height);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr DecodeRgbaFn(IntPtr data, UIntPtr size, out Int32 width, out Int32 height);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeFn(IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr EncodeRgbaFn(IntPtr rgba, Int32 width, Int32 height, Int32 stride, Single quality, out IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr EncodeRgbFn(IntPtr rgb, Int32 width, Int32 height, Int32 stride, Single quality, out IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr EncodeLosslessRgbaFn(IntPtr rgba, Int32 width, Int32 height, Int32 stride, out IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr EncodeLosslessRgbFn(IntPtr rgb, Int32 width, Int32 height, Int32 stride, out IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 VersionFn();
    }
}
