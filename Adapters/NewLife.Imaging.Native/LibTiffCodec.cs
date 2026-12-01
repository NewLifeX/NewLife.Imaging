using System.Buffers;
using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Native;

/// <summary>通过系统 libtiff 解码 TIFF</summary>
/// <remarks>
/// 使用 <c>TIFFReadRGBAImageOriented</c> 读取首帧并输出 RGBA8；支持常见 8 位 TIFF、LZW/Deflate/PackBits/JPEG/CCITT 解码。
/// 16 位与多页由主包 <c>TiffCodec</c> 承接；原生库缺失时跳过注册。
/// </remarks>
public sealed class LibTiffDecoder : ImageDecoder, IImageFrameDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libtiff (TIFF)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".tif", ".tiff"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Frames;

    /// <summary>系统是否提供可用的 libtiff</summary>
    public static Boolean IsAvailable => LibTiffNative.Instance != null;

    /// <summary>已加载的 libtiff 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibTiffNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibTiffNative.Instance == null
        ? "libtiff not found. Install libtiff (Linux: apt install libtiff6; macOS: brew install libtiff; Windows: ship tiff.dll)."
        : "";

    /// <summary>识别 TIFF 字节序标记</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 4) return false;
        if ((data[0] == 0x49 && data[1] == 0x49 && (data[2] == 42 || data[2] == 43) && data[3] == 0) ||
            (data[0] == 0x4D && data[1] == 0x4D && data[2] == 0 && (data[3] == 42 || data[3] == 43)))
        {
            format = "TIFF";
            return true;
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

        // 16 位样本经 RGBA 接口会降到 8 位，交给托管线保留精度
        var managed = new TiffCodec();
        if (managed.TryReadInfo(data.Span, out var info) && info.BitDepth > 8)
            return managed.Decode(data, options);

        var native = LibTiffNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        return native.Decode(data, options?.Format);
    }

    /// <summary>打开 TIFF 多帧读取器；多页由主包承接</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new TiffCodec().OpenFrames(data, options);

    /// <summary>从流异步读取 TIFF 多帧；多页由主包承接</summary>
    /// <param name="stream">TIFF 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
        => new TiffCodec().OpenFramesAsync(stream, options, cancellationToken);

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!TryDetectFormat(data, out var format)) return false;
        if (new TiffCodec().TryReadInfo(data, out info)) return true;

        var native = LibTiffNative.Instance;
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

/// <summary>通过系统 libtiff 编码 TIFF</summary>
/// <remarks>
/// 默认 8 位灰度/RGB 走 libtiff 条带编码，LZW/Deflate/PackBits/无压缩可选；
/// 16 位、CMYK、多页、BigTIFF 与元数据由主包 <c>TiffCodec</c> 生成。
/// </remarks>
public sealed class LibTiffEncoder : ImageEncoder, IImageFrameEncoder
{
    /// <summary>显示名称</summary>
    public override String Name => "libtiff (TIFF)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".tif", ".tiff"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode | ImageCodecCapabilities.Frames;

    /// <summary>系统是否提供可用的 libtiff</summary>
    public static Boolean IsAvailable => LibTiffNative.Instance != null;

    /// <summary>已加载的 libtiff 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => LibTiffNative.Instance?.Version ?? "";

    /// <summary>不可用原因；可用时为空串</summary>
    public static String UnavailableReason => LibTiffDecoder.UnavailableReason;

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        if (options?.Metadata != null || frame.Format is not (PixelFormat.Gray8 or PixelFormat.Rgb24 or PixelFormat.Bgr24))
        {
            new TiffCodec().Encode(frame, writer, options);
            return;
        }

        var native = LibTiffNative.Instance ?? throw new NotSupportedException(UnavailableReason);
        var tiff = options as TiffEncodeOptions;
        writer.Write(native.Encode(frame, tiff?.Compression ?? TiffCompression.None));
    }

    /// <summary>创建 TIFF 多帧写入器；多页由主包生成</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new TiffCodec().CreateWriter(writer, options);

    /// <summary>将多帧异步写入流；多页由主包生成</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
        => new TiffCodec().EncodeFramesAsync(frames, stream, options, cancellationToken);
}

internal static class LibTiffNative
{
    private const UInt32 TagImageWidth = 256;
    private const UInt32 TagImageLength = 257;
    private const UInt32 TagBitsPerSample = 258;
    private const UInt32 TagCompression = 259;
    private const UInt32 TagPhotometric = 262;
    private const UInt32 TagSamplesPerPixel = 277;
    private const UInt32 TagRowsPerStrip = 278;
    private const UInt32 TagPlanarConfig = 284;
    private const UInt32 PhotometricRgb = 2;
    private const UInt32 PhotometricMinIsBlack = 1;
    private const UInt32 PlanarContig = 1;
    private const Int32 OrientationTopLeft = 1;

    private static readonly Lazy<Api> _lazy = new(Probe, true);

    public static Api Instance => _lazy.Value;

    private static Api Probe()
    {
        foreach (var name in new[] { "libtiff.so.6", "libtiff.so", "libtiff.6.dylib", "libtiff.dylib", "tiff.dll", "libtiff.dll" })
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
        private readonly OpenFn _open;
        private readonly CloseFn _close;
        private readonly GetFieldFn _getField;
        private readonly SetFieldIntFn _setFieldInt;
        private readonly SetFieldUIntFn _setFieldUInt;
        private readonly ReadRgbaFn _readRgba;
        private readonly WriteStripFn _writeStrip;
        private readonly VersionFn _version;

        public String Version { get; }

        public Api(String library, IntPtr handle)
        {
            _library = handle;
            _open = Bind<OpenFn>(library, handle, "TIFFOpen");
            _close = Bind<CloseFn>(library, handle, "TIFFClose");
            _getField = Bind<GetFieldFn>(library, handle, "TIFFGetField");
            _setFieldInt = Bind<SetFieldIntFn>(library, handle, "TIFFSetField");
            _setFieldUInt = Bind<SetFieldUIntFn>(library, handle, "TIFFSetField");
            _readRgba = Bind<ReadRgbaFn>(library, handle, "TIFFReadRGBAImageOriented");
            _writeStrip = Bind<WriteStripFn>(library, handle, "TIFFWriteEncodedStrip");
            _version = Bind<VersionFn>(library, handle, "TIFFGetVersion");

            var pointer = _version();
            Version = pointer == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(pointer) ?? "";
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            var path = WriteTemp(data, ".tif");
            try
            {
                return ReadSize(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        public ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? requested)
        {
            var path = WriteTemp(data.ToArray(), ".tif");
            try
            {
                var (frame, _) = Read(path);
                return requested == null || requested == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, requested.Value);
            }
            finally
            {
                File.Delete(path);
            }
        }

        public Byte[] Encode(ImageFrame frame, TiffCompression compression)
        {
            var (source, samples, photometric) = Prepare(frame);
            var path = Path.Combine(Path.GetTempPath(), $"newlife-imaging-{Guid.NewGuid():N}.tif");
            var pathPointer = Marshal.StringToCoTaskMemUTF8(path);
            var modePointer = Marshal.StringToCoTaskMemUTF8("w");
            var tif = IntPtr.Zero;
            try
            {
                tif = _open(pathPointer, modePointer);
                if (tif == IntPtr.Zero) throw new InvalidOperationException("TIFFOpen for write failed");

                if (_setFieldUInt(tif, TagImageWidth, (UInt32)source.Width) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagImageWidth)}) failed, {Version}");
                if (_setFieldUInt(tif, TagImageLength, (UInt32)source.Height) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagImageLength)}) failed, {Version}");
                if (_setFieldUInt(tif, TagRowsPerStrip, (UInt32)source.Height) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagRowsPerStrip)}) failed, {Version}");
                if (_setFieldInt(tif, TagBitsPerSample, 8) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagBitsPerSample)}) failed, {Version}");
                if (_setFieldInt(tif, TagSamplesPerPixel, samples) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagSamplesPerPixel)}) failed, {Version}");
                if (_setFieldInt(tif, TagPhotometric, (Int32)photometric) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagPhotometric)}) failed, {Version}");
                if (_setFieldInt(tif, TagPlanarConfig, (Int32)PlanarContig) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagPlanarConfig)}) failed, {Version}");
                if (_setFieldInt(tif, TagCompression, (Int32)compression) == 0)
                    throw new InvalidDataException($"TIFFSetField({TagName(TagCompression)}) failed, {Version}");

                var rowBytes = source.Width * samples;
                var pixels = new Byte[rowBytes * source.Height];
                for (var y = 0; y < source.Height; y++)
                    source.GetRowSpan(y).Slice(0, rowBytes).CopyTo(pixels.AsSpan(y * rowBytes, rowBytes));

                unsafe
                {
                    fixed (Byte* pointer = pixels)
                    {
                        var written = _writeStrip(tif, 0, (IntPtr)pointer, (IntPtr)pixels.Length);
                        if (written == (IntPtr)(-1)) throw new InvalidDataException("TIFFWriteEncodedStrip failed");
                    }
                }

                _close(tif);
                tif = IntPtr.Zero;

                return File.ReadAllBytes(path);
            }
            finally
            {
                if (tif != IntPtr.Zero) _close(tif);
                Marshal.FreeCoTaskMem(pathPointer);
                Marshal.FreeCoTaskMem(modePointer);
                try { File.Delete(path); } catch { }
            }
        }

        private static String TagName(UInt32 tag) => tag switch
        {
            TagImageWidth => nameof(TagImageWidth),
            TagImageLength => nameof(TagImageLength),
            TagRowsPerStrip => nameof(TagRowsPerStrip),
            TagBitsPerSample => nameof(TagBitsPerSample),
            TagSamplesPerPixel => nameof(TagSamplesPerPixel),
            TagPhotometric => nameof(TagPhotometric),
            TagPlanarConfig => nameof(TagPlanarConfig),
            TagCompression => nameof(TagCompression),
            _ => tag.ToString(),
        };

        private (Int32 Width, Int32 Height) ReadSize(String path)
        {
            var tif = Open(path, "r");
            try
            {
                return ReadSize(tif);
            }
            finally
            {
                _close(tif);
            }
        }

        private (ImageFrame Frame, Int32 Width) Read(String path)
        {
            var tif = Open(path, "r");
            var raster = IntPtr.Zero;
            try
            {
                var (width, height) = ReadSize(tif);
                raster = Marshal.AllocHGlobal(width * height * 4);
                if (_readRgba(tif, (UInt32)width, (UInt32)height, raster, OrientationTopLeft, 0) == 0)
                    throw new InvalidDataException("TIFFReadRGBAImageOriented failed");

                var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
                unsafe
                {
                    for (var y = 0; y < height; y++)
                    {
                        var row = new ReadOnlySpan<Byte>((void*)(raster + y * width * 4), width * 4);
                        row.CopyTo(frame.GetRowSpan(y));
                    }
                }

                return (frame, width);
            }
            finally
            {
                if (raster != IntPtr.Zero) Marshal.FreeHGlobal(raster);
                _close(tif);
            }
        }

        private (Int32 Width, Int32 Height) ReadSize(IntPtr tif)
        {
            if (_getField(tif, TagImageWidth, out var width) == 0 || _getField(tif, TagImageLength, out var height) == 0 ||
                width == 0 || height == 0)
                throw new InvalidDataException("TIFFGetField failed");

            return ((Int32)width, (Int32)height);
        }

        private IntPtr Open(String path, String mode)
        {
            var pathPointer = Marshal.StringToCoTaskMemUTF8(path);
            var modePointer = Marshal.StringToCoTaskMemUTF8(mode);
            try
            {
                var tif = _open(pathPointer, modePointer);
                if (tif == IntPtr.Zero) throw new InvalidOperationException($"TIFFOpen({mode}) failed");

                return tif;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPointer);
                Marshal.FreeCoTaskMem(modePointer);
            }
        }

        private static (ImageFrame Frame, Int32 Samples, UInt32 Photometric) Prepare(ImageFrame frame)
        {
            if (frame.Format == PixelFormat.Gray8) return (frame, 1, PhotometricMinIsBlack);
            if (frame.Format == PixelFormat.Rgb24) return (frame, 3, PhotometricRgb);

            return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), 3, PhotometricRgb);
        }

        private static String WriteTemp(ReadOnlySpan<Byte> data, String extension)
        {
            var path = Path.Combine(Path.GetTempPath(), $"newlife-imaging-{Guid.NewGuid():N}{extension}");
            using var stream = File.Create(path);
            stream.Write(data);
            return path;
        }

        private static T Bind<T>(String library, IntPtr handle, String symbol) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out var address))
                throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr OpenFn(IntPtr path, IntPtr mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CloseFn(IntPtr tif);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 GetFieldFn(IntPtr tif, UInt32 tag, out UInt32 value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetFieldIntFn(IntPtr tif, UInt32 tag, Int32 value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetFieldUIntFn(IntPtr tif, UInt32 tag, UInt32 value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 ReadRgbaFn(IntPtr tif, UInt32 width, UInt32 height, IntPtr raster, Int32 orientation, Int32 stopOnError);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr WriteStripFn(IntPtr tif, UInt32 strip, IntPtr data, IntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr VersionFn();
    }
}
