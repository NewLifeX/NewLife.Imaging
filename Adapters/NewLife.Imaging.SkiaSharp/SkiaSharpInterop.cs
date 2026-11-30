using NewLife.Imaging.Processing;
using SkiaSharp;

namespace NewLife.Imaging.Interop;

/// <summary>SkiaSharp 位图与 <see cref="ImageFrame"/> 互转</summary>
/// <remarks>
/// 中转格式固定为 RGBA8888 + 非预乘，避免 Skia 默认预乘 Alpha 造成的往返误差。
/// 输入若为预乘或其它颜色类型，先按 <see cref="SKBitmap.Copy(SKColorType)"/> 归一化再解预乘。
/// </remarks>
public static class SkiaSharpInterop
{
    #region 转换
    /// <summary>把图像帧转换为 Skia 位图</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>RGBA8888 非预乘位图，调用方负责释放</returns>
    public static SKBitmap ToSKBitmap(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var rgba = frame.Format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgba32);
        var bitmap = new SKBitmap(new SKImageInfo(rgba.Width, rgba.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = bitmap.GetPixelSpan();
        var rowBytes = bitmap.RowBytes;
        var copyBytes = rgba.Width * 4;
        for (var y = 0; y < rgba.Height; y++)
            rgba.GetRowSpan(y)[..copyBytes].CopyTo(pixels[(y * rowBytes)..]);

        return bitmap;
    }

    /// <summary>把 Skia 位图转换为图像帧</summary>
    /// <param name="bitmap">Skia 位图</param>
    /// <param name="format">目标像素格式，默认 Rgba32</param>
    /// <returns>图像帧，像素数据已复制</returns>
    public static ImageFrame ToImageFrame(SKBitmap bitmap, PixelFormat format = PixelFormat.Rgba32)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));

        var width = bitmap.Width;
        var height = bitmap.Height;
        if (width <= 0 || height <= 0) throw new ArgumentException("Bitmap has no pixel", nameof(bitmap));

        SKBitmap rgba = null;
        try
        {
            var source = bitmap;
            if (bitmap.ColorType != SKColorType.Rgba8888)
            {
                rgba = bitmap.Copy(SKColorType.Rgba8888);
                if (rgba == null || rgba.IsNull) throw new NotSupportedException($"Unsupported Skia color type {bitmap.ColorType}");
                source = rgba;
            }

            var premul = source.AlphaType == SKAlphaType.Premul;
            var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
            var pixels = source.GetPixelSpan();
            var rowBytes = source.RowBytes;
            var copyBytes = width * 4;
            for (var y = 0; y < height; y++)
            {
                var row = frame.GetRowSpan(y);
                pixels.Slice(y * rowBytes, copyBytes).CopyTo(row);
                if (premul) UnPremultiply(row, width);
            }

            return format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, format);
        }
        finally
        {
            rgba?.Dispose();
        }
    }

    /// <summary>把图像帧转换为 Skia 图像对象</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>Skia 图像，调用方负责释放</returns>
    public static SKImage ToSKImage(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var bitmap = ToSKBitmap(frame);

        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>把 Skia 图像对象转换为图像帧</summary>
    /// <param name="image">Skia 图像</param>
    /// <param name="format">目标像素格式，默认 Rgba32</param>
    /// <returns>图像帧</returns>
    public static ImageFrame ToImageFrame(SKImage image, PixelFormat format = PixelFormat.Rgba32)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (!image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
            throw new InvalidOperationException("Failed to read pixels from SKImage");

        return ToImageFrame(bitmap, format);
    }
    #endregion

    #region 辅助
    private static void UnPremultiply(Span<Byte> row, Int32 width)
    {
        for (var x = 0; x < width; x++)
        {
            var offset = x * 4;
            var alpha = row[offset + 3];
            if (alpha is 0 or 255) continue;

            row[offset] = (Byte)Math.Min(255, (row[offset] * 255 + alpha / 2) / alpha);
            row[offset + 1] = (Byte)Math.Min(255, (row[offset + 1] * 255 + alpha / 2) / alpha);
            row[offset + 2] = (Byte)Math.Min(255, (row[offset + 2] * 255 + alpha / 2) / alpha);
        }
    }
    #endregion
}
