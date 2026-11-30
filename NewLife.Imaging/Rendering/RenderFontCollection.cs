namespace NewLife.Imaging.Rendering;

/// <summary>字体集合，按 Unicode 码点选择第一个收录该字符的字体</summary>
/// <remarks>
/// 回退规则：依次检查每个字体的 cmap，取第一个字形索引大于 0 的字体；
/// 所有字体都未收录时退回第一个字体并绘制 .notdef 字形，便于暴露缺字问题。
/// </remarks>
public sealed class RenderFontCollection
{
    #region 属性
    /// <summary>字体列表，第一个为默认字体</summary>
    public IReadOnlyList<RenderFont> Fonts { get; }

    /// <summary>默认字体</summary>
    public RenderFont DefaultFont => Fonts[0];
    #endregion

    #region 构造
    /// <summary>用一组字体创建集合</summary>
    /// <param name="fonts">字体列表，至少 1 个，第一个为默认字体</param>
    public RenderFontCollection(params RenderFont[] fonts)
    {
        if (fonts == null) throw new ArgumentNullException(nameof(fonts));
        if (fonts.Length == 0) throw new ArgumentException("At least one font is required", nameof(fonts));

        Fonts = fonts;
    }
    #endregion

    #region 方法
    /// <summary>按码点查找字体，全部未收录时返回默认字体</summary>
    /// <param name="codePoint">Unicode 码点</param>
    /// <returns>收录该码点的第一个字体</returns>
    public RenderFont FindFont(Int32 codePoint)
    {
        foreach (var font in Fonts)
        {
            if (font.GetGlyphIndex(codePoint) > 0) return font;
        }

        return Fonts[0];
    }
    #endregion
}
