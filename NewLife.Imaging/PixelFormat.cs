namespace NewLife.Imaging;

/// <summary>像素格式</summary>
public enum PixelFormat
{
    /// <summary>8 位灰度，每像素 1 字节</summary>
    Gray8 = 1,

    /// <summary>24 位 RGB，每像素 3 字节，顺序 R/G/B</summary>
    Rgb24 = 2,

    /// <summary>24 位 BGR，每像素 3 字节，顺序 B/G/R</summary>
    Bgr24 = 3,

    /// <summary>32 位 RGB 带 Alpha，每像素 4 字节，顺序 R/G/B/A</summary>
    Rgba32 = 4,

    /// <summary>32 位 BGR 带 Alpha，每像素 4 字节，顺序 B/G/R/A</summary>
    Bgra32 = 5,

    /// <summary>16 位灰度，每像素 2 字节，小端</summary>
    Gray16 = 6,

    /// <summary>48 位 RGB，每像素 6 字节，顺序 R/G/B，小端</summary>
    Rgb48 = 7,

    /// <summary>64 位 RGB 带 Alpha，每像素 8 字节，顺序 R/G/B/A，小端</summary>
    Rgba64 = 8,

    /// <summary>32 位浮点 RGB，每像素 12 字节，顺序 R/G/B，范围 0~1</summary>
    RgbFloat32 = 9,

    /// <summary>32 位浮点 RGB 带 Alpha，每像素 16 字节，顺序 R/G/B/A，范围 0~1</summary>
    RgbaFloat32 = 10,

    /// <summary>32 位 CMYK，每像素 4 字节，顺序 C/M/Y/K</summary>
    Cmyk32 = 11,

    /// <summary>32 位浮点灰度，每像素 4 字节，范围 0~1</summary>
    GrayFloat32 = 12,
}

/// <summary>像素格式辅助方法</summary>
public static class PixelFormatHelper
{
    /// <summary>获取每个像素占用的字节数</summary>
    /// <param name="format">像素格式</param>
    /// <returns>每像素字节数</returns>
    public static Int32 GetBytesPerPixel(this PixelFormat format) => format switch
    {
        PixelFormat.Gray8 => 1,
        PixelFormat.Rgb24 => 3,
        PixelFormat.Bgr24 => 3,
        PixelFormat.Rgba32 => 4,
        PixelFormat.Bgra32 => 4,
        PixelFormat.Gray16 => 2,
        PixelFormat.Rgb48 => 6,
        PixelFormat.Rgba64 => 8,
        PixelFormat.RgbFloat32 => 12,
        PixelFormat.RgbaFloat32 => 16,
        PixelFormat.Cmyk32 => 4,
        PixelFormat.GrayFloat32 => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported pixel format"),
    };
}
