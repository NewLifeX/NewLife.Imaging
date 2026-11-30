using System.Buffers;
using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>通过系统 libpng 解码 PNG</summary>
/// <remarks>
/// 使用 libpng 1.6 简化 API，支持 1/2/4/8/16 位、灰度/RGB/调色板/Alpha、tRNS 与 Adam7 隔行扫描。
/// APNG 不在本实现内，仍由主包 <c>PngCodec</c> 承接。原生库缺失时跳过注册。
/// </remarks>
public sealed class LibPngDecoder : ImageDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libpng (PNG)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".png"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>系统是否提供可用的 libpng</summary>
    public static Boolean IsAvailable => LibPngNative.Instance != null;

    /// <summary>已加载的 libpng 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibPngNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibPngNative.Instance == null
        ? "libpng not found. Install libpng (Linux: apt install libpng16-16; macOS: brew install libpng; Windows: ship libpng16.dll)."
        : "";

    /// <summary>识别 PNG 签名</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 8) return false;
        if (data[0] != 0x89 || data[1] != (Byte)'P' || data[2] != (Byte)'N' || data[3] != (Byte)'G' ||
            data[4] != 0x0D || data[5] != 0x0A || data[6] != 0x1A || data[7] != 0x0A) return false;

        // APNG 由主包 PngCodec 承接，原生线不抢
        if (HasChunk(data, (Byte)'a', (Byte)'c', (Byte)'T', (Byte)'L')) return false;

        format = "PNG";
        return true;
    }

    private static Boolean HasChunk(ReadOnlySpan<Byte> data, Byte a, Byte b, Byte c, Byte d)
    {
        var offset = 8;
        while (offset + 12 <= data.Length)
        {
            var length = (Int32)((UInt32)data[offset] << 24 | (UInt32)data[offset + 1] << 16 | (UInt32)data[offset + 2] << 8 | data[offset + 3]);
            if (length < 0 || offset + 12L + length > data.Length) break;
            if (data[offset + 4] == a && data[offset + 5] == b && data[offset + 6] == c && data[offset + 7] == d) return true;
            if (data[offset + 4] == (Byte)'I' && data[offset + 5] == (Byte)'D' && data[offset + 6] == (Byte)'A' && data[offset + 7] == (Byte)'T') break;
            offset += 12 + length;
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

        var native = LibPngNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        return native.Decode(data, options?.Format);
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!TryDetectFormat(data, out var format)) return false;

        var native = LibPngNative.Instance;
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
}

/// <summary>通过系统 libpng 编码 PNG</summary>
/// <remarks>
/// 默认走 libpng 8/16 位灰度/RGB/RGBA；索引调色板、压缩级别、Adam7 与 APNG 由主包 <c>PngCodec</c> 生成，
/// 保证原生线在高级选项下仍输出符合请求的 PNG。
/// </remarks>
public sealed class LibPngEncoder : ImageEncoder, IImageFrameEncoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libpng (PNG)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".png"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode | ImageCodecCapabilities.Frames;

    /// <summary>系统是否提供可用的 libpng</summary>
    public static Boolean IsAvailable => LibPngNative.Instance != null;

    /// <summary>已加载的 libpng 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibPngNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibPngDecoder.UnavailableReason;

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var png = options as PngEncodeOptions;
        if (options?.Metadata != null || (png != null && (png.Indexed || png.Interlaced || png.CompressionLevel != 6)))
        {
            new PngCodec().Encode(frame, writer, options);
            return;
        }

        var native = LibPngNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        writer.Write(native.Encode(frame));
    }

    /// <summary>创建 PNG 多帧写入器；APNG 由主包生成</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new PngCodec().CreateWriter(writer, options);

    /// <summary>将多帧异步写入流；APNG 由主包生成</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
        => new PngCodec().EncodeFramesAsync(frames, stream, options, cancellationToken);
}

internal static class LibPngNative
{
    private static readonly Lazy<Api> _lazy = new(Probe, true);

    public static Api Instance => _lazy.Value;

    private static Api Probe()
    {
        foreach (var name in new[] { "libpng16.so.16", "libpng16.so", "libpng16.dylib", "libpng.dylib", "libpng16.dll", "libpng.dll" })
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
        private const Int32 ImageSize = 104;
        private const Int32 VersionOffset = 8;
        private const Int32 WidthOffset = 12;
        private const Int32 HeightOffset = 16;
        private const Int32 FormatOffset = 20;
        private const Int32 MessageOffset = 36;

        private const UInt32 FormatGray = 0;
        private const UInt32 FormatRgb = 2;
        private const UInt32 FormatRgba = 3;
        private const UInt32 FormatLinearGray = 4;
        private const UInt32 FormatLinearRgb = 6;
        private const UInt32 FormatLinearRgba = 7;

        private readonly IntPtr _library;
        private readonly BeginReadFn _beginRead;
        private readonly FinishReadFn _finishRead;
        private readonly WriteMemoryFn _writeMemory;
        private readonly FreeFn _free;
        private readonly VersionFn _version;

        public String Version { get; }

        public Api(String library, IntPtr handle)
        {
            _library = handle;
            _beginRead = Bind<BeginReadFn>(library, handle, "png_image_begin_read_from_memory");
            _finishRead = Bind<FinishReadFn>(library, handle, "png_image_finish_read");
            _writeMemory = Bind<WriteMemoryFn>(library, handle, "png_image_write_to_memory");
            _free = Bind<FreeFn>(library, handle, "png_image_free");
            _version = Bind<VersionFn>(library, handle, "png_access_version_number");

            var version = _version();
            Version = $"{(version >> 16) & 0xFF}.{(version >> 8) & 0xFF}.{version & 0xFF}";
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            var image = CreateImage();
            try
            {
                Read(image, data);
                return (Marshal.ReadInt32(image, WidthOffset), Marshal.ReadInt32(image, HeightOffset));
            }
            finally
            {
                _free(image);
                Marshal.FreeHGlobal(image);
            }
        }

        public ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? requested)
        {
            var source = data.ToArray();
            var image = CreateImage();
            try
            {
                Read(image, source);
                var width = Marshal.ReadInt32(image, WidthOffset);
                var height = Marshal.ReadInt32(image, HeightOffset);
                var (format, target) = SelectTarget(requested, Marshal.ReadInt32(image, FormatOffset));
                Marshal.WriteInt32(image, FormatOffset, (Int32)format);

                var frame = new ImageFrame(width, height, target);
                var rowStride = target is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64 ? frame.Stride / 2 : frame.Stride;
                unsafe
                {
                    fixed (Byte* pointer = frame.GetPixelSpan())
                    {
                        if (_finishRead(image, IntPtr.Zero, (IntPtr)pointer, rowStride, IntPtr.Zero) == 0)
                            throw Error(image);
                    }
                }

                return requested == null || frame.Format == requested ? frame : ImageProcessor.Convert(frame, requested.Value);
            }
            finally
            {
                _free(image);
                Marshal.FreeHGlobal(image);
            }
        }

        public Byte[] Encode(ImageFrame frame)
        {
            var (source, format) = Prepare(frame);
            var image = CreateImage();
            try
            {
                Marshal.WriteInt32(image, WidthOffset, source.Width);
                Marshal.WriteInt32(image, HeightOffset, source.Height);
                Marshal.WriteInt32(image, FormatOffset, (Int32)format);

                UIntPtr size = UIntPtr.Zero;
                var data = Array.Empty<Byte>();
                var rowStride = format is FormatLinearGray or FormatLinearRgb or FormatLinearRgba ? source.Stride / 2 : source.Stride;
                unsafe
                {
                    fixed (Byte* sourcePointer = source.GetPixelSpan())
                    {
                        if (_writeMemory(image, IntPtr.Zero, ref size, 0, (IntPtr)sourcePointer, rowStride, IntPtr.Zero) == 0)
                            throw Error(image);

                        // 首次调用只给估算值，16 位线性格式可能低估，预留两倍空间
                        var capacity = (UIntPtr)(((UInt64)size + 1024) * 2);
                        data = new Byte[(Int32)capacity];
                        fixed (Byte* target = data)
                        {
                            if (_writeMemory(image, (IntPtr)target, ref capacity, 0, (IntPtr)sourcePointer, rowStride, IntPtr.Zero) == 0)
                                throw Error(image);
                        }
                        if ((Int32)capacity != data.Length) data = data.AsSpan(0, (Int32)capacity).ToArray();
                    }
                }

                return data;
            }
            finally
            {
                _free(image);
                Marshal.FreeHGlobal(image);
            }
        }

        private static (UInt32 Format, PixelFormat Target) SelectTarget(PixelFormat? requested, Int32 sourceFormat)
        {
            if (requested == PixelFormat.Gray8) return (FormatGray, PixelFormat.Gray8);
            if (requested == PixelFormat.Gray16) return (FormatLinearGray, PixelFormat.Gray16);
            if (requested == PixelFormat.Rgb24) return (FormatRgb, PixelFormat.Rgb24);
            if (requested == PixelFormat.Rgb48) return (FormatLinearRgb, PixelFormat.Rgb48);
            if (requested == PixelFormat.Rgba32) return (FormatRgba, PixelFormat.Rgba32);
            if (requested == PixelFormat.Rgba64) return (FormatLinearRgba, PixelFormat.Rgba64);

            var alpha = (sourceFormat & 0x01) != 0;
            return alpha ? (FormatRgba, PixelFormat.Rgba32) : (FormatRgb, PixelFormat.Rgb24);
        }

        private static (ImageFrame Frame, UInt32 Format) Prepare(ImageFrame frame)
        {
            switch (frame.Format)
            {
                case PixelFormat.Gray8:
                    return (frame, FormatGray);
                case PixelFormat.Gray16:
                    return (frame, FormatLinearGray);
                case PixelFormat.Rgb24:
                    return (frame, FormatRgb);
                case PixelFormat.Rgb48:
                    return (frame, FormatLinearRgb);
                case PixelFormat.Rgba32:
                    return (frame, FormatRgba);
                case PixelFormat.Rgba64:
                    return (frame, FormatLinearRgba);
                case PixelFormat.Bgr24:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), FormatRgb);
                case PixelFormat.Bgra32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), FormatRgba);
                default:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), FormatRgba);
            }
        }

        private void Read(IntPtr image, ReadOnlySpan<Byte> data)
        {
            unsafe
            {
                fixed (Byte* pointer = data)
                {
                    if (_beginRead(image, (IntPtr)pointer, (UIntPtr)data.Length) == 0) throw Error(image);
                }
            }
        }

        private static IntPtr CreateImage()
        {
            var image = Marshal.AllocHGlobal(ImageSize);
            for (var i = 0; i < ImageSize; i += 4) Marshal.WriteInt32(image, i, 0);
            Marshal.WriteInt32(image, VersionOffset, 1);
            return image;
        }

        private Exception Error(IntPtr image, String detail = null)
        {
            var message = Marshal.PtrToStringAnsi(image + MessageOffset);
            return new InvalidDataException($"libpng failed: {message} {detail}");
        }

        private static T Bind<T>(String library, IntPtr handle, String symbol) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out var address))
                throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 BeginReadFn(IntPtr image, IntPtr data, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 FinishReadFn(IntPtr image, IntPtr background, IntPtr buffer, Int32 rowStride, IntPtr colormap);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 WriteMemoryFn(IntPtr image, IntPtr memory, ref UIntPtr size, Int32 convertTo8Bit, IntPtr buffer, Int32 rowStride, IntPtr colormap);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UInt32 VersionFn();
    }
}
