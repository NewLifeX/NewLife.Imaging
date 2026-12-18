using System.Buffers;
using System.IO;
using NewLife.Imaging.Codecs;

namespace NewLife.Imaging;

/// <summary>轻量图像格式探测结果，不携带图像或元数据载荷</summary>
public sealed class ImageFormatMatch
{
    /// <summary>实际格式名，如 PNG、JPEG、WEBP</summary>
    public String Format { get; }

    /// <summary>按文件头识别的 MIME，如 image/png、image/jpeg、image/x-portable-pixmap；不代表已验证可解码</summary>
    public String MediaType { get; }

    /// <summary>匹配的图像解码器；可用于按格式配置进一步解析文件头，不保证其能处理完整文件</summary>
    public IImageDecoder Decoder { get; }

    /// <summary>创建格式匹配结果</summary>
    /// <param name="format">实际格式名</param>
    /// <param name="mediaType">规范 MIME</param>
    /// <param name="decoder">匹配的解码器</param>
    public ImageFormatMatch(String format, String mediaType, IImageDecoder decoder)
    {
        Format = format ?? throw new ArgumentNullException(nameof(format));
        MediaType = mediaType ?? throw new ArgumentNullException(nameof(mediaType));
        Decoder = decoder;
    }

    /// <inheritdoc />
    public override String ToString() => $"{Format} ({MediaType})";
}

/// <summary>有界预读图像文件头，按字节特征返回格式与 MIME 的轻量探测器</summary>
/// <remarks>不读取像素、不解码图像，也不将流补读至文件尾；网络和文件流共用同一解析过程。</remarks>
public sealed class ImageFormatDetector : IDisposable
{
    private readonly IImageDecoder[] _decoders;
    private readonly Byte[] _prefix;
    private Byte[] _payload;
    private Boolean _pooled;
    private Boolean _disposed;

    /// <summary>创建图像文件头探测器</summary>
    /// <param name="registry">编解码器注册表；为空时使用默认注册表，创建时固化识别者列表</param>
    /// <param name="capacity">最多预读的字节数，默认 512；容量不是单次读取大小，识别成功后立即停止</param>
    /// <param name="prefix">可复用的调用方缓冲；会写入读取结果，释放时不归还到池，原内容不保证保留</param>
    public ImageFormatDetector(ImageCodecRegistry registry = null, Int32 capacity = 512, Byte[] prefix = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (prefix != null && prefix.Length < capacity) throw new ArgumentException("The buffer is smaller than capacity.", nameof(prefix));
        _decoders = (registry ?? ImageCodecs.Default).Decoders.Where(e => e.Capabilities.HasFlag(ImageCodecCapabilities.Decode)).ToArray();
        _prefix = prefix ?? ArrayPool<Byte>.Shared.Rent(Math.Max(512, capacity));
        _pooled = prefix == null;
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
        foreach (var decoder in _decoders)
        {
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
        if (_pooled || !ReferenceEquals(_payload, _prefix))
            Array.Clear(_payload, 0, _payload.Length);
        if (_pooled)
            ArrayPool<Byte>.Shared.Return(_payload);

        _payload = null;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ImageFormatDetector));
    }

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
