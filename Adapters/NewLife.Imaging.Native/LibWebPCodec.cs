using System.Buffers;
using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>通过系统 libwebp 解码 WebP</summary>
/// <remarks>支持 VP8/VP8L、Alpha 与静态首帧；动画仍需主包 <c>WebPCodec</c>。</remarks>
public sealed class LibWebPDecoder : ImageDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libwebp (WebP)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>系统是否提供可用的 libwebp</summary>
    public static Boolean IsAvailable => LibWebPNative.Instance != null;

    /// <summary>已加载的 libwebp 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibWebPNative.Instance?.Version ?? "";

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

        // 动画 WebP 由主包 WebPCodec 承接，原生线不抢
        if (HasChunk(data, (Byte)'A', (Byte)'N', (Byte)'I', (Byte)'M') ||
            HasChunk(data, (Byte)'A', (Byte)'N', (Byte)'M', (Byte)'F')) return false;

        format = "WEBP";
        return true;
    }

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

        var native = LibWebPNative.Instance ?? throw new NotSupportedException(UnavailableReason);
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
}

/// <summary>通过系统 libwebp 编码 WebP</summary>
/// <remarks>支持有损/无损、Alpha 与静态图；动画编码未实现。</remarks>
public sealed class LibWebPEncoder : ImageEncoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libwebp (WebP)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".webp"];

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

        var native = LibWebPNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        var webp = options as WebpEncodeOptions;
        writer.Write(native.Encode(frame, options?.Quality ?? 90, webp?.Lossless ?? true));
    }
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
