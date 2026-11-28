using System.ComponentModel;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>8x8 位图字体单元测试</summary>
public class BitmapFontTests
{
    [Fact]
    [DisplayName("字体覆盖数字、大小写字母与常用符号")]
    public void GlyphsCoverCommonCharacters()
    {
        const String chars = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz+-=*/:.,;!?()[]<>_";

        foreach (var ch in chars) Assert.True(BitmapFont.TryGetGlyph(ch, out var rows), ch.ToString());
    }

    [Fact]
    [DisplayName("每个字形固定为 8 行 8 列")]
    public void GlyphsHaveEightRows()
    {
        Assert.Equal(8, BitmapFont.CharWidth);
        Assert.Equal(8, BitmapFont.CharHeight);

        foreach (var ch in "0aZ?.") Assert.Equal(8, BitmapFont.GetGlyph(ch).Length);
    }

    [Fact]
    [DisplayName("未知字符回退为问号")]
    public void UnknownCharFallsBackToQuestionMark()
    {
        Assert.False(BitmapFont.TryGetGlyph('中', out var missing));
        Assert.Null(missing);
        Assert.Equal(BitmapFont.GetGlyph('?'), BitmapFont.GetGlyph('中'));
    }
}
