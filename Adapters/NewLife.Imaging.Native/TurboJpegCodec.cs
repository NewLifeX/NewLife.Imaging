using System.Buffers;
using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>通过系统 libjpeg-turbo 解码 JPEG</summary>
/// <remarks>
/// 不随包携带原生库：运行时探测 <c>libturbojpeg.so.0</c>、<c>libturbojpeg.dylib</c>、<c>turbojpeg.dll</c>。
/// 支持基线/渐进式、灰度/RGB/CMYK、多种色度采样；输出 <see cref="PixelFormat.Gray8"/>、<see cref="PixelFormat.Rgb24"/>、
/// <see cref="PixelFormat.Rgba32"/> 或 <see cref="PixelFormat.Cmyk32"/>。
/// </remarks>
public sealed class TurboJpegDecoder : ImageDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libjpeg-turbo (JPEG)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jpg", ".jpeg", ".jpe", ".jfif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata;

    /// <summary>系统是否提供可用的 libjpeg-turbo</summary>
    public static Boolean IsAvailable => TurboJpegNative.Instance != null;

    /// <summary>已加载的 libjpeg-turbo 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => TurboJpegNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => TurboJpegNative.Instance == null
        ? "libturbojpeg not found. Install libjpeg-turbo (Linux: apt install libturbojpeg0; macOS: brew install jpeg-turbo; Windows: ship turbojpeg.dll)."
        : "";

    /// <summary>识别 JPEG SOI</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 3 || data[0] != 0xFF || data[1] != 0xD8 || data[2] != 0xFF) return false;

        format = "JPEG";
        return true;
    }

    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        var native = TurboJpegNative.Instance ?? throw new NotSupportedException(UnavailableReason);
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

        var native = TurboJpegNative.Instance;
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

    /// <summary>读取 JPEG 元数据</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => new JpegCodec().TryReadMetadata(data, out metadata);
}

/// <summary>通过系统 libjpeg-turbo 编码 JPEG</summary>
/// <remarks>支持基线/渐进式、灰度/RGB/CMYK、质量 1~100 与 4:4:4/4:2:2/4:2:0 色度采样。</remarks>
public sealed class TurboJpegEncoder : ImageEncoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libjpeg-turbo (JPEG)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jpg", ".jpeg", ".jpe", ".jfif"];

    /// <summary>系统是否提供可用的 libjpeg-turbo</summary>
    public static Boolean IsAvailable => TurboJpegNative.Instance != null;

    /// <summary>已加载的 libjpeg-turbo 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => TurboJpegNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => TurboJpegDecoder.UnavailableReason;

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var native = TurboJpegNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        var jpeg = options as JpegEncodeOptions;
        var data = native.Encode(frame, options?.Quality ?? 90, jpeg?.Subsampling ?? JpegSubsampling.Yuv420, jpeg?.Progressive == true);
        var metadata = options?.Metadata;
        if (options?.PreserveMetadata == false && metadata != null)
        {
            metadata = new ImageMetadata
            {
                Orientation = metadata.Orientation,
                DpiX = metadata.DpiX,
                DpiY = metadata.DpiY,
                Comment = metadata.Comment,
                FrameCount = metadata.FrameCount,
                FrameDelays = metadata.FrameDelays,
                LoopCount = metadata.LoopCount,
            };
        }
        if (metadata != null) data = JpegMetadataInjector.Inject(data, metadata);

        writer.Write(data);
    }
}

internal static class TurboJpegNative
{
    private static readonly Lazy<Api> _lazy = new(Probe, true);

    public static Api Instance => _lazy.Value;

    private static Api Probe()
    {
        foreach (var name in new[] { "libturbojpeg.so.0", "libturbojpeg.so", "libturbojpeg.0.dylib", "libturbojpeg.dylib", "turbojpeg.dll", "libturbojpeg.dll" })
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
        private const Int32 TjpfRgb = 0;
        private const Int32 TjpfGray = 6;
        private const Int32 TjpfRgba = 7;
        private const Int32 TjpfBgra = 8;
        private const Int32 TjpfCmyk = 11;
        private const Int32 TjsampGray = 3;
        private const Int32 TjcsGray = 2;
        private const Int32 TjcsCmyk = 3;
        private const Int32 TjcsYcck = 4;
        private const Int32 TjflagProgressive = 16384;

        private readonly IntPtr _library;
        private readonly InitFn _initDecompress;
        private readonly InitFn _initCompress;
        private readonly DestroyFn _destroy;
        private readonly HeaderFn _header;
        private readonly DecompressFn _decompress;
        private readonly CompressFn _compress;
        private readonly FreeFn _free;
        private readonly ErrorFn _error;

        public String Version { get; }

        public Api(String library, IntPtr handle)
        {
            _library = handle;
            _initDecompress = Bind<InitFn>(library, handle, "tjInitDecompress");
            _initCompress = Bind<InitFn>(library, handle, "tjInitCompress");
            _destroy = Bind<DestroyFn>(library, handle, "tjDestroy");
            _header = Bind<HeaderFn>(library, handle, "tjDecompressHeader3");
            _decompress = Bind<DecompressFn>(library, handle, "tjDecompress2");
            _compress = Bind<CompressFn>(library, handle, "tjCompress2");
            _free = Bind<FreeFn>(library, handle, "tjFree");
            _error = Bind<ErrorFn>(library, handle, "tjGetErrorStr2");
            Version = "";
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            var handle = _initDecompress();
            if (handle == IntPtr.Zero) throw new InvalidOperationException("tjInitDecompress failed");

            try
            {
                unsafe
                {
                    fixed (Byte* pointer = data)
                    {
                        if (_header(handle, (IntPtr)pointer, (UIntPtr)data.Length, out var width, out var height, out _, out _) != 0)
                            throw Error(handle);
                        return (width, height);
                    }
                }
            }
            finally
            {
                _destroy(handle);
            }
        }

        public ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? requested)
        {
            var handle = _initDecompress();
            if (handle == IntPtr.Zero) throw new InvalidOperationException("tjInitDecompress failed");

            try
            {
                var source = data.ToArray();
                var header = ReadHeader(handle, source, out var width, out var height, out var colorspace);
                var (pixelFormat, target) = SelectTarget(requested, colorspace);
                var frame = new ImageFrame(width, height, target);

                unsafe
                {
                    fixed (Byte* sourcePointer = source)
                    fixed (Byte* targetPointer = frame.GetPixelSpan())
                    {
                        var result = _decompress(handle, (IntPtr)sourcePointer, (UIntPtr)source.Length, (IntPtr)targetPointer,
                            width, frame.Stride, height, pixelFormat, 0);
                        if (result != 0) throw Error(handle);
                    }
                }

                return requested == null || frame.Format == requested ? frame : ImageProcessor.Convert(frame, requested.Value);
            }
            finally
            {
                _destroy(handle);
            }
        }

        public Byte[] Encode(ImageFrame frame, Int32 quality, JpegSubsampling subsampling, Boolean progressive)
        {
            var (source, pixelFormat, subsamp) = Prepare(frame, subsampling);
            var handle = _initCompress();
            if (handle == IntPtr.Zero) throw new InvalidOperationException("tjInitCompress failed");

            var output = IntPtr.Zero;
            try
            {
                UInt64 size = 0;
                unsafe
                {
                    fixed (Byte* sourcePointer = source.GetPixelSpan())
                    {
                        var result = _compress(handle, (IntPtr)sourcePointer, source.Width, source.Stride, source.Height,
                            pixelFormat, out output, ref size, subsamp, Math.Clamp(quality, 1, 100), progressive ? TjflagProgressive : 0);
                        if (result != 0) throw Error(handle);
                    }
                }

                var data = new Byte[(Int32)size];
                Marshal.Copy(output, data, 0, data.Length);

                return data;
            }
            finally
            {
                if (output != IntPtr.Zero) _free(output);
                _destroy(handle);
            }
        }

        private (Int32 PixelFormat, PixelFormat Target) SelectTarget(PixelFormat? requested, Int32 colorspace)
        {
            if (requested == PixelFormat.Gray8) return (TjpfGray, PixelFormat.Gray8);
            if (requested == PixelFormat.Cmyk32 && (colorspace == TjcsCmyk || colorspace == TjcsYcck)) return (TjpfCmyk, PixelFormat.Cmyk32);
            if (requested == PixelFormat.Rgb24) return (TjpfRgb, PixelFormat.Rgb24);
            if (requested == PixelFormat.Rgba32) return (TjpfRgba, PixelFormat.Rgba32);
            if (requested == PixelFormat.Bgra32) return (TjpfBgra, PixelFormat.Bgra32);

            return colorspace == TjcsGray ? (TjpfGray, PixelFormat.Gray8) : (TjpfRgba, PixelFormat.Rgba32);
        }

        private static (ImageFrame Frame, Int32 PixelFormat, Int32 Subsampling) Prepare(ImageFrame frame, JpegSubsampling subsampling)
        {
            var subsamp = subsampling switch
            {
                JpegSubsampling.Yuv444 => 0,
                JpegSubsampling.Yuv422 => 1,
                _ => 2,
            };

            switch (frame.Format)
            {
                case PixelFormat.Gray8:
                    return (frame, TjpfGray, TjsampGray);
                case PixelFormat.Rgb24:
                    return (frame, TjpfRgb, subsamp);
                case PixelFormat.Rgba32:
                    return (frame, TjpfRgba, subsamp);
                case PixelFormat.Cmyk32:
                    return (frame, TjpfCmyk, subsamp);
                case PixelFormat.Bgr24:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), TjpfRgb, subsamp);
                case PixelFormat.Bgra32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), TjpfRgba, subsamp);
                default:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), TjpfRgba, subsamp);
            }
        }

        private (Int32 Width, Int32 Height) ReadHeader(IntPtr handle, Byte[] data, out Int32 width, out Int32 height, out Int32 colorspace)
        {
            unsafe
            {
                fixed (Byte* pointer = data)
                {
                    if (_header(handle, (IntPtr)pointer, (UIntPtr)data.Length, out width, out height, out _, out colorspace) != 0)
                        throw Error(handle);
                }
            }

            return (width, height);
        }

        private Exception Error(IntPtr handle)
        {
            var pointer = _error(handle);
            var message = pointer == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(pointer);

            return new InvalidDataException($"libjpeg-turbo failed: {message}");
        }

        private static T Bind<T>(String library, IntPtr handle, String symbol) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out var address))
                throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr InitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 DestroyFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 HeaderFn(IntPtr handle, IntPtr data, UIntPtr size, out Int32 width, out Int32 height, out Int32 subsamp, out Int32 colorspace);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 DecompressFn(IntPtr handle, IntPtr data, UIntPtr size, IntPtr output, Int32 width, Int32 pitch, Int32 height, Int32 pixelFormat, Int32 flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 CompressFn(IntPtr handle, IntPtr source, Int32 width, Int32 pitch, Int32 height, Int32 pixelFormat, out IntPtr output, ref UInt64 size, Int32 subsamp, Int32 quality, Int32 flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeFn(IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ErrorFn(IntPtr handle);
    }
}
