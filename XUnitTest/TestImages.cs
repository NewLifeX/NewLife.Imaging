using NewLife.Imaging;
using NewLife.Imaging.Codecs;

namespace XUnitTest;

/// <summary>测试图像工厂，生成确定性的渐变、噪声与纯色帧</summary>
internal static class TestImages
{
    /// <summary>创建渐变图，按目标像素格式写入通道</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="format">像素格式</param>
    /// <param name="noise">叠加的确定性噪声幅度，0 表示纯渐变</param>
    public static ImageFrame CreateGradient(Int32 width, Int32 height, PixelFormat format = PixelFormat.Rgb24, Int32 noise = 0)
    {
        var frame = ImageFrame.Create(width, height, format);
        var bpp = format.GetBytesPerPixel();
        var seed = 12345u;

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                seed = seed * 1664525 + 1013904223;
                var n = noise > 0 ? (Int32)(seed >> 24) % noise : 0;
                var r = (Byte)Math.Min(255, x * 255 / Math.Max(1, width - 1) + n);
                var g = (Byte)Math.Min(255, y * 255 / Math.Max(1, height - 1) + n);
                var b = (Byte)Math.Min(255, (x + y) * 255 / Math.Max(1, width + height - 2) + n);

                var i = x * bpp;
                switch (format)
                {
                    case PixelFormat.Gray8:
                        row[i] = (Byte)((r + g + b) / 3);
                        break;
                    case PixelFormat.Rgb24:
                        row[i] = r;
                        row[i + 1] = g;
                        row[i + 2] = b;
                        break;
                    case PixelFormat.Bgr24:
                        row[i] = b;
                        row[i + 1] = g;
                        row[i + 2] = r;
                        break;
                    case PixelFormat.Rgba32:
                        row[i] = r;
                        row[i + 1] = g;
                        row[i + 2] = b;
                        row[i + 3] = 255;
                        break;
                    case PixelFormat.Bgra32:
                        row[i] = b;
                        row[i + 1] = g;
                        row[i + 2] = r;
                        row[i + 3] = 255;
                        break;
                }
            }
        }

        return frame;
    }

    /// <summary>创建高熵噪声图，用于触发调色板量化与 LZW 字典重置</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="format">像素格式</param>
    public static ImageFrame CreateNoise(Int32 width, Int32 height, PixelFormat format = PixelFormat.Rgb24) => CreateGradient(width, height, format, 64);

    /// <summary>创建纯色帧</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="format">像素格式</param>
    /// <param name="r">红</param>
    /// <param name="g">绿</param>
    /// <param name="b">蓝</param>
    /// <param name="a">透明</param>
    public static ImageFrame CreateSolid(Int32 width, Int32 height, PixelFormat format, Byte r, Byte g, Byte b, Byte a = 255)
    {
        var frame = ImageFrame.Create(width, height, format);
        var bpp = format.GetBytesPerPixel();

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var i = x * bpp;
                switch (format)
                {
                    case PixelFormat.Gray8:
                        row[i] = (Byte)((r + g + b) / 3);
                        break;
                    case PixelFormat.Rgb24:
                        row[i] = r;
                        row[i + 1] = g;
                        row[i + 2] = b;
                        break;
                    case PixelFormat.Bgr24:
                        row[i] = b;
                        row[i + 1] = g;
                        row[i + 2] = r;
                        break;
                    case PixelFormat.Rgba32:
                        row[i] = r;
                        row[i + 1] = g;
                        row[i + 2] = b;
                        row[i + 3] = a;
                        break;
                    case PixelFormat.Bgra32:
                        row[i] = b;
                        row[i + 1] = g;
                        row[i + 2] = r;
                        row[i + 3] = a;
                        break;
                }
            }
        }

        return frame;
    }

    /// <summary>按 RGBA32 展开整幅帧</summary>
    public static Byte[] ToRgba32(ImageFrame frame)
    {
        var width = frame.Width;
        var height = frame.Height;
        var row = new Byte[width * 4];
        var result = new Byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            ImageFrameRgb.ReadRowRgba(frame, y, row);
            row.AsSpan(0, width * 4).CopyTo(result.AsSpan(y * width * 4));
        }

        return result;
    }

    /// <summary>按 RGB24 展开整幅帧</summary>
    public static Byte[] ToRgb24(ImageFrame frame) => ImageFrameRgb.ToRgb24(frame);
}
