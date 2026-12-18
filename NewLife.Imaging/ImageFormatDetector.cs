using System.Buffers;
using System.IO;
using NewLife.Imaging.Codecs;

namespace NewLife.Imaging;

/// <summary>轻量图像格式探测结果，不携带图像或元数据载荷</summary>
public sealed class ImageFormatMatch
{
    /// <summary>实际格式名，如 PNG、JPEG、WEBP</summary>
    public String Format { get; }

    /// <summary>规范 IANA MIME，如 image/png、image/jpeg、image/x-portable-pixmap；专用格式用 image/x-*</summary>
    public String MediaType { get; }

    /// <summary>是否为带完整识别签名的输入；false 时 MediaType 仅供排错，不要用于发送、解码或安全放行</summary>
    public Boolean IsComplete { get; }

    /// <summary>匹配的图像解码器；可用于按格式配置进一步解析文件头，不保证其能处理完整文件</summary>
    public IImageDecoder Decoder { get; }

    /// <summary>创建格式匹配结果</summary>
    /// <param name="format">实际格式名</param>
    /// <param name="mediaType">规范 MIME</param>
    /// <param name="decoder">匹配的解码器</param>
    /// <param name="isComplete">是否具有完整签名</param>
    public ImageFormatMatch(String format, String mediaType, IImageDecoder decoder, Boolean isComplete = true)
    {
        Format = format ?? throw new ArgumentNullException(nameof(format));
        MediaType = mediaType ?? throw new ArgumentNullException(nameof(mediaType));
        Decoder = decoder;
        IsComplete = isComplete;
    }

    /// <inheritdoc />
    public override String ToString() => IsComplete ? $"{Format} ({MediaType})" : $"{Format} (partial)";
}

/// <summary>有界预读图像文件头，按字节特征返回格式与 MIME 的轻量探测器</summary>
/// <remarks>不读取像素、不解码图像，也不将流补读至文件尾；网络和文件流共用同一解析过程。</remarks>
public sealed class ImageFormatDetector : IDisposable
{
    private static readonly Byte[] _minimumSignature = [
        0xFF, 0x0A,
        0xFF, 0x4F, 0xFF, 0x51,
        0xFF, 0xD8, 0xFF,
    ];

    private readonly ImageCodecRegistry _registry;
    private readonly Byte[] _prefix;
    private Byte[] _payload;
    private Boolean _disposed;

    /// <summary>创建图像文件头探测器</summary>
    /// <param name="registry">编解码器注册表；为空时使用默认注册表，创建时固化识别者列表</param>
    /// <param name="capacity">最小预读字节数；默认 512；不足的特征字节会继续读取，仅认得的格式才申请更大缓冲</param>
    /// <param name="prefix">外部缓冲；不读取其中已有内容，由探测器重新读取图像头</param>
    public ImageFormatDetector(ImageCodecRegistry registry = null, Int32 capacity = 512, Byte[] prefix = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (prefix != null && prefix.Length < capacity) throw new ArgumentException("The buffer is smaller than capacity.", nameof(prefix));
        _registry = registry ?? ImageCodecs.Default;
        _prefix = prefix ?? ArrayPool<Byte>.Shared.Rent(Math.Max(512, capacity));
        Capacity = capacity;
        _payload = _prefix;
    }

    /// <summary>创建时要求的预读大小</summary>
    public Int32 Capacity { get; }

    /// <summary>尝试从流的当前位置识别一个图片，只在文件头范围内执行，不尝试定位尾部</summary>
    /// <param name="stream">只读图像流，异步读取支持非 Seek 流</param>
    /// <param name="cancel">取消令牌</param>
    /// <returns>匹配时含实际格式和 MIME；无匹配、数据不足或格式未登记 MIME 时为空</returns>
    /// <remarks>按注册顺序探测；不根据文件扩展名推断 MIME，有歧义的容器需另外验证其实际编码。</remarks>
    public async Task<ImageFormatMatch> DetectAsync(Stream stream, CancellationToken cancel = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead) throw new ArgumentException("The stream must be readable.", nameof(stream));
        ThrowIfDisposed();

        var read = 0;
        while (read < Capacity)
        {
            var requested = Capacity - read;
            var count = await stream.ReadAsync(_payload, read, requested, cancel).ConfigureAwait(false);
            if (count <= 0) break;
            if (count > requested) throw new InvalidDataException("The stream returned more bytes than requested.");

            read += count;
            if (TryMatch(_payload.AsSpan(0, read), out var result)) return result;
        }

        return null;
    }

    private Boolean TryMatch(ReadOnlySpan<Byte> data, out ImageFormatMatch match)
    {
        foreach (var decoder in _registry.Decoders)
        {
            if (!decoder.Capabilities.HasFlag(ImageCodecCapabilities.Decode)) continue;
            if (!decoder.TryDetectFormat(data, out var format) || String.IsNullOrEmpty(format)) continue;

            var mediaType = GetMediaType(format, decoder);
            if (mediaType != null)
            {
                match = new ImageFormatMatch(format, mediaType, decoder);
                return true;
            }
        }

        match = null;
        return false;
    }

    /// <summary>释放文件头缓冲，不关闭调用方提供的流或缓冲</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(_payload, _prefix))
        {
            if (_prefix != null) ArrayPool<Byte>.Shared.Return(_prefix);
        }
        else if (_payload != null)
        {
            Array.Clear(_payload, 0, _payload.Length);
            ArrayPool<Byte>.Shared.Return(_payload);
        }

        _payload = null;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ImageFormatDetector));
    }

    private static Boolean LooksLikeImage(Byte[] data, Int32 length) =>
        data[0] == 0xFF || data[0] == 0x89 ||
        data[0] == (Byte)'G' && data[1] == (Byte)'I' && data[2] == (Byte)'F' ||
        data[0] == (Byte)'B' && data[1] == (Byte)'M' ||
        data[0] == (Byte)'R' && data[1] == (Byte)'I' && data[2] == (Byte)'F' && data[3] == (Byte)'F' && data[8] == (Byte)'W' && data[9] == (Byte)'E' && data[10] == (Byte)'B' && data[11] == (Byte)'P' ||
        data[0] == (Byte)'I' && data[1] == (Byte)'I' || data[0] == (Byte)'M' && data[1] == (Byte)'M' ||
        data[4] == (Byte)'f' && data[5] == (Byte)'t' && data[6] == (Byte)'y' && data[7] == (Byte)'p' ||
        data[0] == 0 && data[1] == 0 && data[2] == 0 && (data[3] == 0x0C || data[3] == 0x10);

    private static Boolean HasSignature(ReadOnlySpan<Byte> data, Int32 read, String format)
    {
        if (format == "JPEG") return read >= 3;
        if (format == "PNG") return read >= 8;
        if (format == "JXL") return read >= 2;
        if (format is "J2K" or "TIFF") return read >= 4;
        if (format is "HEIC" or "AVIF") return read >= 12;
        return read >= data.Length;
    }

    private IImageDecoder FindDecoder(String format) => _registry.FindDecoder(format);

    private static String GetMediaType(String format, IImageDecoder decoder)
    {
        if (!String.IsNullOrEmpty(decoder.MediaType)) return decoder.MediaType;
        if (format.Length > 1 && Char.IsUpper(format[0]) && !String.Equals(format, decoder.Name, StringComparison.OrdinalIgnoreCase)) return null;

        return format switch
        {
            "PNG" => "image/png",
            "JPEG" => "image/jpeg",
            "GIF" => "image/gif",
            "BMP" => "image/bmp",
            "TIFF" => "image/tiff",
            "WEBP" => "image/webp",
            "AVIF" => "image/avif",
            "HEIC" => "image/heic",
            "ICO" => "image/x-icon",
            "CUR" => "image/x-icon",
            "J2K" => "image/x-j2k",
            "JXL" => "image/jxl",
            "QOI" => "image/x-qoi",
            "PSD" => "image/vnd.adobe.photoshop",
            "JBIG2" => "image/x-jbig2",
            "HDR" => "image/vnd.radiance",
            "EXR" => "image/x-exr",
            "PBM" => "image/x-portable-bitmap",
            "PGM" => "image/x-portable-graymap",
            "PPM" => "image/x-portable-pixmap",
            "PAM" => "image/x-portable-anymap",
            "PFM" => "image/x-portable-floatmap",
            "TGA" => "image/x-tga",
            "ANI" => "image/x-ani",
            "HEIF" => "image/heif",
            _ => null,
        };
    }
}
