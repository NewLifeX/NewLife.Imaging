#if WINDOWS
using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using NewLife.Imaging.Processing;

using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

using WinRT;

namespace NewLife.Imaging.Codecs;

/// <summary>Windows 系统图像管线（WIC）编解码器</summary>
/// <remarks>
/// 直接调用系统自带的 Windows.Graphics.Imaging，不随包分发任何原生资产：
/// JPEG/PNG/BMP/GIF/TIFF 用系统编解码器；HEIC/AVIF 在系统装了 HEIF/AV1 扩展时可用。
/// 只在 Windows 10 19041+ 的目标框架里编译；其它平台、旧框架与需要纯托管兜底的场景继续使用内置实现。
/// 每个实例只负责一种格式，便于按格式单独决定"系统优先"还是"托管优先"。
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WindowsImagingCodec : ImageCodec
{
    #region 属性
    private readonly String _format;
    private readonly Guid _encoderId;
    private readonly Boolean _canEncode;

    /// <summary>显示名称</summary>
    public override String Name => $"Windows Imaging ({_format})";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; }

    /// <inheritdoc />
    public override String MediaType => _format switch
    {
        "jpeg" => "image/jpeg",
        "png" => "image/png",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        "tiff" => "image/tiff",
        "heic" => "image/heic",
        "avif" => "image/avif",
        _ => null,
    };

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | (_canEncode ? ImageCodecCapabilities.Encode : 0);

    /// <summary>从流预读文件头，不要求 Seek，也不使用系统像素解码</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>可由当前格式头解析的模型信息；无法识别或仅支持系统完整头时返回空</returns>
    public override async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        if (_format == "png") return await new PngCodec().ReadInfoAsync(stream, cancellationToken).ConfigureAwait(false);
        if (_format == "jpeg") return await new JpegCodec().ReadInfoAsync(stream, cancellationToken).ConfigureAwait(false);
        if (_format == "gif") return await new GifCodec().ReadInfoAsync(stream, cancellationToken).ConfigureAwait(false);
        if (_format == "bmp") return await new BmpCodec().ReadInfoAsync(stream, cancellationToken).ConfigureAwait(false);
        if (_format == "tiff") return await new TiffCodec().ReadInfoAsync(stream, cancellationToken).ConfigureAwait(false);

        return null;
    }

    /// <summary>当前系统是否可用</summary>
    public static Boolean IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
    #endregion

    #region 构造
    private WindowsImagingCodec(String format, String[] extensions, Guid encoderId)
    {
        _format = format;
        Extensions = extensions;
        _encoderId = encoderId;
        _canEncode = encoderId != Guid.Empty;
    }

    /// <summary>按格式名创建编解码器</summary>
    /// <param name="format">格式名：jpeg/png/bmp/gif/tiff/heic/avif/ico</param>
    /// <returns>编解码器实例；未知格式返回空</returns>
    public static WindowsImagingCodec Create(String format)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));

        switch (format.TrimStart('.').ToLowerInvariant())
        {
            case "jpg":
            case "jpeg": return new WindowsImagingCodec("jpeg", [".jpg", ".jpeg"], BitmapEncoder.JpegEncoderId);
            case "png": return new WindowsImagingCodec("png", [".png"], BitmapEncoder.PngEncoderId);
            case "bmp": return new WindowsImagingCodec("bmp", [".bmp"], BitmapEncoder.BmpEncoderId);
            case "gif": return new WindowsImagingCodec("gif", [".gif"], BitmapEncoder.GifEncoderId);
            case "tif":
            case "tiff": return new WindowsImagingCodec("tiff", [".tif", ".tiff"], BitmapEncoder.TiffEncoderId);
            case "heic":
            case "heif": return new WindowsImagingCodec("heic", [".heic", ".heif"], BitmapEncoder.HeifEncoderId);
            case "avif": return new WindowsImagingCodec("avif", [".avif"], Guid.Empty);
            case "ico": return new WindowsImagingCodec("ico", [".ico"], Guid.Empty);
            default: return null;
        }
    }

    /// <summary>把系统优先的格式注册到全局编解码器表，替换同名扩展的既有实现</summary>
    /// <param name="formats">格式名列表</param>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <returns>实际注册的编解码器</returns>
    public static WindowsImagingCodec[] RegisterAll(IEnumerable<String> formats, Int32 priority = 10)
    {
        if (!IsSupported) return [];

        var list = new List<WindowsImagingCodec>();
        foreach (var item in formats)
        {
            var codec = Create(item);
            if (codec == null) continue;

            // 替换按类型生效，只有首个实例能清掉既有系统实现；后续实例直接追加，避免同类型互相删除
            ImageCodecs.Register(codec, priority, list.Count == 0);
            list.Add(codec);
        }

        return [.. list];
    }

    #endregion
    #region 识别
    /// <summary>识别本实例负责的格式</summary>
    /// <param name="data">待检测的数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (_format is "heic" or "avif")
            return Heif.HeifImageSignature.TryDetect(data, out format) && format == _format.ToUpperInvariant();
        if (!Match(data)) return false;

        format = _format.ToUpperInvariant();

        return true;
    }

    private Boolean Match(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 4) return false;

        switch (_format)
        {
            case "jpeg":
                return data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
            case "png":
                return data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;
            case "gif":
                return data[0] == (Byte)'G' && data[1] == (Byte)'I' && data[2] == (Byte)'F' && data[3] == (Byte)'8';
            case "bmp":
                return data[0] == (Byte)'B' && data[1] == (Byte)'M';
            case "tiff":
                return (data[0] == (Byte)'I' && data[1] == (Byte)'I' && data[2] == 42 && data[3] == 0) ||
                       (data[0] == (Byte)'M' && data[1] == (Byte)'M' && data[2] == 0 && data[3] == 42);
            case "ico":
                return data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0;
            default:
                return false;
        }
    }
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        using var stream = ToStream(data.Span);
        var decoder = CreateDecoder(stream);
        var frame = Run(() => decoder.GetFrameAsync(0).AsTask());

        // 交给系统做 EXIF 方向纠正与 BGRA 直通 Alpha 转换
        var transform = new BitmapTransform();
        using var bitmap = Run(() => frame.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Straight,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask());

        var bgra = CopyPixels(bitmap);
        var format = options?.Format ?? PixelFormat.Bgra32;

        return ImageProcessor.Convert(bgra, format);
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!Match(data)) return false;

        try
        {
            using var stream = ToStream(data);
            var decoder = Run(() => BitmapDecoder.CreateAsync(stream).AsTask());
            var width = (Int32)decoder.PixelWidth;
            var height = (Int32)decoder.PixelHeight;
            if (width <= 0 || height <= 0) return false;

            info = new ImageFileInfo(width, height, _format.ToUpperInvariant());

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>创建系统解码器，缺失系统编解码器时翻译成明确的异常</summary>
    private BitmapDecoder CreateDecoder(IRandomAccessStream stream)
    {
        try
        {
            return Run(() => BitmapDecoder.CreateAsync(stream).AsTask());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 0xC00D5212 = MF_E_TOPO_CODEC_NOT_FOUND，0x88982F50 = WINCODEC_ERR_COMPONENTNOTFOUND
            if (ex.HResult is unchecked((Int32)0xC00D5212) or unchecked((Int32)0x88982F50))
                throw new NotSupportedException(
                    $"Windows Imaging has no {_format} decoder installed; install the HEIF/AV1 image extension for {_format.ToUpperInvariant()} support.", ex);

            throw new InvalidDataException($"Windows Imaging failed to decode {_format} data: {ex.Message}", ex);
        }
    }

    private static ImageFrame CopyPixels(SoftwareBitmap bitmap)
    {
        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        var frame = ImageFrame.Create(width, height, PixelFormat.Bgra32);
        var stride = width * 4;
        var row = new Byte[stride];

        using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        var plane = buffer.GetPlaneDescription(0);
        using var reference = buffer.CreateReference();
        reference.As<IMemoryBufferByteAccess>().GetBuffer(out var address, out _);

        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(address + plane.StartIndex + y * plane.Stride, row, 0, stride);
            row.AsSpan(0, stride).CopyTo(frame.GetRowSpan(y));
        }

        return frame;
    }
    #endregion

    #region 编码
    /// <summary>编码到目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (!_canEncode) throw new NotSupportedException($"Windows Imaging does not provide a {_format} encoder.");

        var bgra = frame.Format == PixelFormat.Bgra32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Bgra32);
        var width = bgra.Width;
        var height = bgra.Height;
        var stride = width * 4;
        var pixels = new Byte[stride * height];
        for (var y = 0; y < height; y++) bgra.GetRowSpan(y)[..stride].CopyTo(pixels.AsSpan(y * stride));

        using var stream = new InMemoryRandomAccessStream();
        var quality = Math.Clamp(options?.Quality ?? 90, 1, 100);

        // ImageQuality 只有 JPEG/HEIF 编码器认；其它编码器带上它会直接 E_FAIL
        var properties = _format switch
        {
            "jpeg" or "heic" => new BitmapPropertySet
            {
                { "ImageQuality", new BitmapTypedValue(quality / 100f, global::Windows.Foundation.PropertyType.Single) },
            },
            // TIFF 默认压缩对 Bgra8 会降质，显式指定 ZIP 无损（WICTiffCompressionOption: 6 = ZIP）
            "tiff" => new BitmapPropertySet
            {
                { "TiffCompressionMethod", new BitmapTypedValue(6, global::Windows.Foundation.PropertyType.UInt8) },
            },
            _ => null,
        };

        BitmapEncoder encoder;
        try
        {
            // WinRT 投影不接受 null 属性集，没有选项时走两参数重载
            encoder = properties == null
                ? Run(() => BitmapEncoder.CreateAsync(_encoderId, stream).AsTask())
                : Run(() => BitmapEncoder.CreateAsync(_encoderId, stream, properties).AsTask());
        }
        catch (Exception ex)
        {
            throw new NotSupportedException($"Windows Imaging cannot create a {_format} encoder; the system codec may be missing. {ex.Message}", ex);
        }

        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (UInt32)width, (UInt32)height, 96, 96, pixels);
        Run(() => encoder.FlushAsync().AsTask());

        var bytes = ReadStream(stream);
        writer.WriteBytes(bytes);
    }

    private static Byte[] ReadStream(InMemoryRandomAccessStream stream)
    {
        var size = (Int32)stream.Size;
        stream.Seek(0);
        var bytes = new Byte[size];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        Run(() => reader.LoadAsync((UInt32)size).AsTask());
        reader.ReadBytes(bytes);

        return bytes;
    }
    #endregion

    #region 辅助
    private static InMemoryRandomAccessStream ToStream(ReadOnlySpan<Byte> data)
    {
        var stream = new InMemoryRandomAccessStream();
        var bytes = data.ToArray();
        var writer = new DataWriter(stream);
        writer.WriteBytes(bytes);
        Run(() => writer.StoreAsync().AsTask());
        writer.DetachStream();
        stream.Seek(0);

        return stream;
    }

    /// <summary>把 WinRT 异步操作同步化，放到线程池执行以避开 UI 同步上下文死锁</summary>
    private static T Run<T>(Func<Task<T>> func) => Task.Run(func).GetAwaiter().GetResult();

    private static void Run(Func<Task> func) => Task.Run(func).GetAwaiter().GetResult();

    /// <summary>WinRT 内存缓冲的 COM 视图</summary>
    [ComImport, Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        void GetBuffer(out IntPtr buffer, out UInt32 capacity);
    }
    #endregion
}
#endif
