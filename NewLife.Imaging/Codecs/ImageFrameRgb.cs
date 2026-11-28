namespace NewLife.Imaging.Codecs;

/// <summary>图像帧像素格式转换辅助</summary>
/// <remarks>把各种像素格式统一转换为紧密排列的 RGB24，供编码器共用。</remarks>
internal static class ImageFrameRgb
{
    #region 方法
    /// <summary>读取指定行并转换为紧密排列的 RGB24</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="y">行号，从 0 开始</param>
    /// <param name="destination">目标行缓冲，长度不小于宽度乘三</param>
    /// <exception cref="NotSupportedException">像素格式无法转换为 RGB24</exception>
    public static void ReadRow(ImageFrame frame, Int32 y, Span<Byte> destination)
    {
        var width = frame.Width;
        var needed = width * 3;
        if (destination.Length < needed) throw new ArgumentException("Destination row buffer is smaller than the row requires", nameof(destination));

        var source = frame.GetRowSpan(y);
        switch (frame.Format)
        {
            case PixelFormat.Rgb24:
                source.CopyTo(destination);
                break;

            case PixelFormat.Bgr24:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 3;
                    var d = x * 3;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                }
                break;

            case PixelFormat.Rgba32:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 3;
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                }
                break;

            case PixelFormat.Bgra32:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 3;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                }
                break;

            case PixelFormat.Gray8:
                for (var x = 0; x < width; x++)
                {
                    var value = source[x];
                    var d = x * 3;
                    destination[d] = value;
                    destination[d + 1] = value;
                    destination[d + 2] = value;
                }
                break;

            default:
                throw new NotSupportedException($"Pixel format {frame.Format} cannot be converted to RGB24.");
        }
    }

    /// <summary>读取指定行并转换为 RGBA32</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="y">行号，从 0 开始</param>
    /// <param name="destination">目标行缓冲，长度不小于宽度乘四</param>
    public static void ReadRowRgba(ImageFrame frame, Int32 y, Span<Byte> destination)
    {
        var width = frame.Width;
        var needed = width * 4;
        if (destination.Length < needed) throw new ArgumentException("Destination row buffer is smaller than the row requires", nameof(destination));

        var source = frame.GetRowSpan(y);
        switch (frame.Format)
        {
            case PixelFormat.Rgba32:
                source.CopyTo(destination);
                break;

            case PixelFormat.Bgra32:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 4;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = source[s + 3];
                }
                break;

            case PixelFormat.Rgb24:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 3;
                    var d = x * 4;
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                    destination[d + 3] = 255;
                }
                break;

            case PixelFormat.Bgr24:
                for (var x = 0; x < width; x++)
                {
                    var s = x * 3;
                    var d = x * 4;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = 255;
                }
                break;

            case PixelFormat.Gray8:
                for (var x = 0; x < width; x++)
                {
                    var value = source[x];
                    var d = x * 4;
                    destination[d] = value;
                    destination[d + 1] = value;
                    destination[d + 2] = value;
                    destination[d + 3] = 255;
                }
                break;

            default:
                throw new NotSupportedException($"Pixel format {frame.Format} cannot be converted to RGBA32.");
        }
    }

    /// <summary>将图像帧转换为紧密排列的 RGB24 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <returns>紧密排列的 RGB24 像素数据，长度为宽度乘高度乘三</returns>
    public static Byte[] ToRgb24(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var format = frame.Format;
        var bytesPerPixel = format switch
        {
            PixelFormat.Gray8 => 1,
            PixelFormat.Rgb24 or PixelFormat.Bgr24 => 3,
            PixelFormat.Rgba32 or PixelFormat.Bgra32 => 4,
            _ => throw new NotSupportedException($"Pixel format {format} cannot be converted to RGB24."),
        };

        var width = frame.Width;
        var height = frame.Height;
        if (width <= 0 || height <= 0) throw new ArgumentException("Image size must be positive", nameof(frame));

        var stride = frame.Stride;
        var rowBytes = width * bytesPerPixel;
        if (stride < rowBytes) throw new ArgumentException("Image stride is smaller than the row size", nameof(frame));

        var data = frame.GetPixelSpan();
        var required = (Int64)stride * (height - 1) + rowBytes;
        if (data.Length < required) throw new ArgumentException("Image pixel data is incomplete", nameof(frame));

        var rgb = new Byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            var src = y * stride;
            var dstRow = y * width * 3;
            switch (format)
            {
                case PixelFormat.Rgb24:
                    data.Slice(src, rowBytes).CopyTo(rgb.AsSpan(dstRow, rowBytes));
                    break;

                case PixelFormat.Bgr24:
                    for (var x = 0; x < width; x++)
                    {
                        var s = src + x * 3;
                        var d = dstRow + x * 3;
                        rgb[d] = data[s + 2];
                        rgb[d + 1] = data[s + 1];
                        rgb[d + 2] = data[s];
                    }
                    break;

                case PixelFormat.Rgba32:
                    for (var x = 0; x < width; x++)
                    {
                        var s = src + x * 4;
                        var d = dstRow + x * 3;
                        rgb[d] = data[s];
                        rgb[d + 1] = data[s + 1];
                        rgb[d + 2] = data[s + 2];
                    }
                    break;

                case PixelFormat.Bgra32:
                    for (var x = 0; x < width; x++)
                    {
                        var s = src + x * 4;
                        var d = dstRow + x * 3;
                        rgb[d] = data[s + 2];
                        rgb[d + 1] = data[s + 1];
                        rgb[d + 2] = data[s];
                    }
                    break;

                default:
                    for (var x = 0; x < width; x++)
                    {
                        var v = data[src + x];
                        var d = dstRow + x * 3;
                        rgb[d] = v;
                        rgb[d + 1] = v;
                        rgb[d + 2] = v;
                    }
                    break;
            }
        }

        return rgb;
    }
    #endregion
}
