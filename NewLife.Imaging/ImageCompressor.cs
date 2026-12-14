using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging;

/// <summary>图像压缩选项</summary>
public sealed class ImageCompressOptions
{
    /// <summary>最大宽度；0 表示不限制</summary>
    public Int32 MaxWidth { get; init; }

    /// <summary>最大高度；0 表示不限制</summary>
    public Int32 MaxHeight { get; init; }

    /// <summary>最低质量，默认 30</summary>
    public Int32 MinQuality { get; init; } = 30;

    /// <summary>质量降到最低仍超目标时，是否允许继续缩小尺寸，默认 true</summary>
    public Boolean AllowResize { get; init; } = true;
}

/// <summary>图像压缩助手</summary>
/// <remarks>
/// 按目标体积自动选择质量与尺寸：JPEG/WebP 搜索质量，PNG/GIF 搜索调色板颜色数；
/// 仍超目标时按 0.8 逐级缩小。PNG 索引压缩与 GIF 减色是有损的，照片优先 JPEG/WebP。
/// 无法达到目标时返回当前最小结果，调用方可用 <see cref="ImageInfo"/> 检查尺寸。
/// </remarks>
/// <example>
/// <code>
/// var frame = ImageFile.Load("photo.jpg");
/// var data = ImageCompressor.Compress(frame, "jpg", 200 * 1024);
/// File.WriteAllBytes("photo-small.jpg", data);
/// </code>
/// </example>
public static class ImageCompressor
{
    #region 常量
    private static readonly Int32[] _paletteSizes = [256, 128, 64, 32, 16, 8, 4, 2];
    #endregion

    #region 压缩
    /// <summary>把图像压缩到目标字节数以内</summary>
    /// <param name="frame">源图像帧</param>
    /// <param name="format">目标格式，支持 jpg/jpeg、png、gif、webp、avif</param>
    /// <param name="maxBytes">目标最大字节数</param>
    /// <param name="options">压缩选项；为空时使用默认值</param>
    /// <returns>编码后的图像数据；无法达到目标时返回当前最小结果</returns>
    public static Byte[] Compress(ImageFrame frame, String format, Int64 maxBytes, ImageCompressOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (format == null) throw new ArgumentNullException(nameof(format));
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, "Max bytes must be positive.");

        options ??= new ImageCompressOptions();
        if (options.MinQuality < 1 || options.MinQuality > 100) throw new ArgumentOutOfRangeException(nameof(options), options.MinQuality, "Min quality must be in [1, 100].");

        var normalized = Normalize(format);
        var current = ApplyLimits(frame, options);
        Byte[] best = null;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            best = TryEncode(current, normalized, maxBytes, options);
            if (best != null && best.Length <= maxBytes) return best;

            if (!options.AllowResize) break;

            var width = Math.Max(1, (Int32)Math.Round(current.Width * 0.8));
            var height = Math.Max(1, (Int32)Math.Round(current.Height * 0.8));
            if (width == current.Width && height == current.Height) break;

            current = ImageProcessor.Resize(current, width, height, ImageResizeMode.Area);
        }

        return best ?? Encode(current, normalized, options.MinQuality);
    }
    #endregion

    #region 编码
    /// <summary>在质量或颜色数空间里寻找不超过目标体积的最大参数</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="format">规范格式名</param>
    /// <param name="maxBytes">目标字节数</param>
    /// <param name="options">压缩选项</param>
    /// <returns>最接近目标的编码结果；没有更小结果时返回最小参数的结果</returns>
    private static Byte[] TryEncode(ImageFrame frame, String format, Int64 maxBytes, ImageCompressOptions options)
    {
        if (format is "jpg" or "webp" or "avif")
        {
            var low = options.MinQuality;
            var high = 95;
            Byte[] best = null;
            Byte[] smallest = null;
            while (low <= high)
            {
                var quality = (low + high) / 2;
                var data = Encode(frame, format, quality);
                if (data.Length <= maxBytes)
                {
                    best = data;
                    low = quality + 1;
                }
                else
                {
                    smallest = data;
                    high = quality - 1;
                }
            }

            return best ?? smallest ?? Encode(frame, format, options.MinQuality);
        }

        if (format is "png" or "gif")
        {
            Byte[] best = null;
            Byte[] smallest = null;
            foreach (var colors in _paletteSizes)
            {
                var data = EncodePalette(frame, format, colors);
                smallest = data;
                if (data.Length > maxBytes) continue;

                best = data;
                break;
            }

            return best ?? smallest;
        }

        return Encode(frame, format, 90);
    }

    /// <summary>按格式编码</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="format">规范格式名</param>
    /// <param name="quality">质量 1~100</param>
    /// <returns>编码结果</returns>
    private static Byte[] Encode(ImageFrame frame, String format, Int32 quality) => format switch
    {
        "jpg" => ImageCodecs.Encode(frame, "jpg", new JpegEncodeOptions { Quality = quality }),
        "webp" => ImageCodecs.Encode(frame, "webp", new WebpEncodeOptions { Lossless = false, Quality = quality }),
        "avif" => ImageCodecs.Encode(frame, "avif", new ImageEncodeOptions { Quality = quality }),
        "png" => ImageCodecs.Encode(frame, "png", new PngEncodeOptions { CompressionLevel = 9 }),
        "gif" => ImageCodecs.Encode(frame, "gif", new GifEncodeOptions { Colors = 256 }),
        _ => ImageCodecs.Encode(frame, format),
    };

    /// <summary>按调色板颜色数编码 PNG/GIF</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="format">规范格式名</param>
    /// <param name="colors">调色板颜色数</param>
    /// <returns>编码结果</returns>
    private static Byte[] EncodePalette(ImageFrame frame, String format, Int32 colors) => format switch
    {
        "png" => ImageCodecs.Encode(frame, "png", new PngEncodeOptions { Indexed = true, Colors = colors, CompressionLevel = 9 }),
        "gif" => ImageCodecs.Encode(frame, "gif", new GifEncodeOptions { Colors = colors, Dither = true }),
        _ => throw new NotSupportedException($"Format does not support palette compression: {format}."),
    };
    #endregion

    #region 辅助
    /// <summary>按选项限制最大尺寸</summary>
    /// <param name="frame">源图像帧</param>
    /// <param name="options">压缩选项</param>
    /// <returns>限制后的图像帧</returns>
    private static ImageFrame ApplyLimits(ImageFrame frame, ImageCompressOptions options)
    {
        if (options.MaxWidth <= 0 && options.MaxHeight <= 0) return frame;

        var maxWidth = options.MaxWidth > 0 ? options.MaxWidth : frame.Width;
        var maxHeight = options.MaxHeight > 0 ? options.MaxHeight : frame.Height;

        return ImageProcessor.CreateThumbnail(frame, maxWidth, maxHeight);
    }

    /// <summary>规范格式名</summary>
    /// <param name="format">格式名或扩展名</param>
    /// <returns>小写格式名</returns>
    private static String Normalize(String format)
    {
        var value = format.Trim().TrimStart('.').ToLowerInvariant();

        return value == "jpeg" ? "jpg" : value;
    }
    #endregion
}
