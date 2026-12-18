using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging;

/// <summary>图像文件便捷入口</summary>
/// <remarks>
/// 只做“路径 → 字节 → 解码/编码”的薄封装，默认按 EXIF 方向旋正；需要精细控制时直接使用 <see cref="ImageCodecs"/>。
/// 文件读写不属于核心编解码契约，保留在门面层。
/// </remarks>
/// <example>
/// <code>
/// var frame = ImageFile.Load("photo.jpg");
/// var thumb = ImageFile.LoadThumbnail("photo.jpg", 256, 256);
/// ImageFile.Save(thumb, "thumb.jpg", 85);
/// </code>
/// </example>
public static class ImageFile
{
    #region 常量
    /// <summary>文件头前缀默认读取长度（64KB）</summary>
    public const Int32 DefaultPrefixLength = 64 * 1024;
    #endregion

    #region 加载
    /// <summary>加载图像文件</summary>
    /// <param name="path">文件路径</param>
    /// <param name="options">解码选项；为空时按 EXIF 方向自动旋正</param>
    /// <returns>解码后的图像帧</returns>
    public static ImageFrame Load(String path, ImageDecodeOptions options = null)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        var data = File.ReadAllBytes(path);
        options ??= new ImageDecodeOptions { ApplyOrientation = true };

        return ImageCodecs.Decode(data, options);
    }

    /// <summary>异步加载图像文件</summary>
    /// <param name="path">文件路径</param>
    /// <param name="options">解码选项；为空时按 EXIF 方向自动旋正</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解码后的图像帧</returns>
    public static async Task<ImageFrame> LoadAsync(String path, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        using var stream = File.OpenRead(path);
        options ??= new ImageDecodeOptions { ApplyOrientation = true };

        return await ImageCodecs.DecodeAsync(stream, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>加载并生成缩略图</summary>
    /// <param name="path">文件路径</param>
    /// <param name="maxWidth">最大宽度</param>
    /// <param name="maxHeight">最大高度</param>
    /// <param name="fill">为 true 时覆盖缩放后居中裁剪，用于头像等固定尺寸场景</param>
    /// <param name="options">解码选项；为空时按 EXIF 方向自动旋正</param>
    /// <returns>缩略图帧</returns>
    public static ImageFrame LoadThumbnail(String path, Int32 maxWidth, Int32 maxHeight, Boolean fill = false, ImageDecodeOptions options = null)
    {
        var frame = Load(path, options);

        return ImageProcessor.CreateThumbnail(frame, maxWidth, maxHeight, ImageResizeMode.Area, fill);
    }
    #endregion

    #region 保存
    /// <summary>保存图像文件，格式由扩展名决定</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="path">文件路径</param>
    /// <param name="options">编码选项；为空时使用格式默认值</param>
    public static void Save(ImageFrame frame, String path, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (path == null) throw new ArgumentNullException(nameof(path));

        var format = GetFormat(path);
        var data = ImageCodecs.Encode(frame, format, options);
        File.WriteAllBytes(path, data);
    }

    /// <summary>保存图像文件，并指定编码质量</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="path">文件路径</param>
    /// <param name="quality">编码质量 0~100；JPEG/WebP 有损编码有效，其他格式忽略</param>
    public static void Save(ImageFrame frame, String path, Int32 quality)
    {
        var format = GetFormat(path);
        ImageEncodeOptions options = format.ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => new JpegEncodeOptions { Quality = quality },
            "webp" => new WebpEncodeOptions { Lossless = false, Quality = quality },
            _ => new ImageEncodeOptions { Quality = quality },
        };

        Save(frame, path, options);
    }
    #endregion

    #region 信息
    /// <summary>读取文件头信息，不解码像素</summary>
    /// <param name="path">文件路径</param>
    /// <returns>文件头信息；无法识别或不在 64KB 文件头窗口内时返回空，不回读整个文件</returns>
    /// <remarks>要识别格式本身只需几个字节，用 ImageCodecs.TryDetectFormatAsync 可指定预读容量。此方法返回尺寸、格式等模型，不会返回 MIME。</remarks>
    public static ImageFileInfo GetInfo(String path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        using var stream = File.OpenRead(path);
        var prefix = ReadPrefix(stream, DefaultPrefixLength);
        return ImageCodecs.TryReadInfo(prefix, out var info) ? info : null;
    }

    /// <summary>读取元数据，不解码像素</summary>
    /// <param name="path">文件路径</param>
    /// <returns>元数据；没有或不在 64KB 文件头窗口内时返回空，不回读整个文件</returns>
    /// <remarks>只解析文件头窗口，不加载整图。元数据在文件尾时，可从对应尾部窗口用 ImageCodecs.TryReadMetadata 解析；大流请用 ReadMetadataAsync。</remarks>
    public static ImageMetadata GetMetadata(String path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        using var stream = File.OpenRead(path);
        var prefix = ReadPrefix(stream, DefaultPrefixLength);

        return ImageCodecs.TryReadMetadata(prefix, out var metadata) ? metadata : null;
    }
    #endregion

    #region 辅助
    /// <summary>按扩展名取得编码格式</summary>
    /// <param name="path">文件路径</param>
    /// <returns>不带前导点的扩展名</returns>
    private static String GetFormat(String path)
    {
        var extension = Path.GetExtension(path);
        if (String.IsNullOrEmpty(extension)) throw new ArgumentException("The file path must include an extension.", nameof(path));

        return extension.TrimStart('.');
    }

    /// <summary>读取不超过指定长度的前缀</summary>
    /// <param name="stream">图像流</param>
    /// <param name="length">最大字节数</param>
    /// <returns>读到的前缀，可能短于请求长度</returns>
    private static Byte[] ReadPrefix(Stream stream, Int32 length)
    {
        var buffer = new Byte[length];
        var offset = 0;
        while (offset < length)
        {
            var count = stream.Read(buffer, offset, length - offset);
            if (count <= 0) break;

            offset += count;
        }

        if (offset == length) return buffer;

        var result = new Byte[offset];
        Buffer.BlockCopy(buffer, 0, result, 0, offset);

        return result;
    }
    #endregion
}
