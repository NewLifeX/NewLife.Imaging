namespace NewLife.Imaging.Drawing;

/// <summary>位图字形</summary>
/// <remarks>
/// 覆盖率为 8 位灰度，按行紧密排列（<c>Stride = Width</c>），0 表示完全透明、255 表示完全覆盖。
/// 字形不携带矢量轮廓与字体元数据，只描述某个字符在固定点阵下的像素形状。
/// </remarks>
public readonly struct BitmapGlyph
{
    /// <summary>字形宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>字形高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>步进宽度（像素），用于字符串排版时推进光标</summary>
    public Int32 Advance { get; }

    /// <summary>覆盖率数据，长度至少为 <see cref="Width"/> × <see cref="Height"/></summary>
    public Byte[] Coverage { get; }

    /// <summary>创建位图字形</summary>
    /// <param name="width">字形宽度（像素）</param>
    /// <param name="height">字形高度（像素）</param>
    /// <param name="advance">步进宽度（像素）</param>
    /// <param name="coverage">覆盖率数据，按行紧密排列</param>
    public BitmapGlyph(Int32 width, Int32 height, Int32 advance, Byte[] coverage)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");
        if (coverage == null) throw new ArgumentNullException(nameof(coverage));
        if (coverage.Length < width * height) throw new ArgumentException("Coverage length must be at least width * height", nameof(coverage));

        Width = width;
        Height = height;
        Advance = advance > 0 ? advance : width;
        Coverage = coverage;
    }

    /// <summary>读取指定位置的覆盖率</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <returns>覆盖率，越界返回 0</returns>
    public Byte GetCoverage(Int32 x, Int32 y)
    {
        if ((UInt32)x >= (UInt32)Width || (UInt32)y >= (UInt32)Height) return 0;

        return Coverage[y * Width + x];
    }
}

/// <summary>字形来源</summary>
/// <remarks>
/// 调用方可以提供任意字集（例如中文子集或业务专用字形），画布与验证码只依赖该契约。
/// 实现应保证线程安全，且同一字符多次查询返回一致结果。
/// </remarks>
public interface IGlyphSource
{
    /// <summary>行高（像素）</summary>
    Int32 LineHeight { get; }

    /// <summary>尝试获取字符字形</summary>
    /// <param name="ch">字符</param>
    /// <param name="glyph">字形</param>
    /// <returns>字符存在时返回 true</returns>
    Boolean TryGetGlyph(Char ch, out BitmapGlyph glyph);
}

/// <summary>基于内置 8x8 点阵字体的字形来源</summary>
public sealed class BitmapFontGlyphSource : IGlyphSource
{
    /// <summary>行高（像素）</summary>
    public Int32 LineHeight => BitmapFont.CharHeight;

    /// <summary>尝试获取字符字形，未知字符回退为 '?'</summary>
    /// <param name="ch">字符</param>
    /// <param name="glyph">字形</param>
    /// <returns>始终返回 true，未知字符使用 '?' 字形</returns>
    public Boolean TryGetGlyph(Char ch, out BitmapGlyph glyph)
    {
        var rows = BitmapFont.GetGlyph(ch);
        var width = BitmapFont.CharWidth;
        var height = BitmapFont.CharHeight;
        var coverage = new Byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var bits = rows[y];
            for (var x = 0; x < width; x++)
            {
                // 最高位为最左像素
                if ((bits & (0x80 >> x)) != 0) coverage[y * width + x] = 255;
            }
        }

        glyph = new BitmapGlyph(width, height, width, coverage);

        return true;
    }
}
