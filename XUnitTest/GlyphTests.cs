using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>字形来源、字形绘制与波形扭曲单元测试</summary>
public class GlyphTests
{
    [Fact]
    [DisplayName("内置点阵字体提供 8x8 覆盖率字形")]
    public void BitmapFontProvidesGlyph()
    {
        var source = BitmapFont.GlyphSource;

        Assert.True(source.TryGetGlyph('A', out var glyph));
        Assert.Equal(8, glyph.Width);
        Assert.Equal(8, glyph.Height);
        Assert.Equal(8, glyph.Advance);
        Assert.Contains(glyph.Coverage, v => v == 255);

        // 未知字符回退为 '?'
        Assert.True(source.TryGetGlyph('\u4E2D', out var fallback));
        Assert.Equal(BitmapFont.GetGlyph('?'), BitmapFont.GetGlyph('\u4E2D'));
        Assert.Equal(8, fallback.Width);
    }

    [Fact]
    [DisplayName("中文字形子集提供 16x16 字形并拒绝子集外字符")]
    public void ChineseGlyphsProvideGlyph()
    {
        Assert.Contains('人', ChineseGlyphs.Chars);
        Assert.True(ChineseGlyphs.GlyphSource.TryGetGlyph('人', out var glyph));
        Assert.Equal(16, glyph.Width);
        Assert.Equal(16, glyph.Height);
        Assert.Contains(glyph.Coverage, v => v == 255);

        Assert.False(ChineseGlyphs.GlyphSource.TryGetGlyph('龘', out _));

        // 非中文区间回退到内置点阵字体，支持中英数混排
        Assert.True(ChineseGlyphs.GlyphSource.TryGetGlyph('A', out var ascii));
        Assert.Equal(8, ascii.Width);
    }

    [Fact]
    [DisplayName("按字形来源绘制文本并返回占用宽度")]
    public void DrawTextAdvancesByGlyph()
    {
        var frame = ImageFrame.Create(40, 12, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.White);

        var size = canvas.DrawText("AB", BitmapFont.GlyphSource, 2, 2, ImageColor.Black);

        Assert.Equal(16, size.Width);
        Assert.Equal(8, size.Height);
        Assert.True(frame.Data.Span.ToArray().Count(v => v < 128) > 5);
    }

    [Fact]
    [DisplayName("旋转字形产生非空像素且不抛异常")]
    public void RotatedGlyphDraws()
    {
        var frame = ImageFrame.Create(40, 40, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.White);

        Assert.True(canvas.DrawGlyph(BitmapFont.GlyphSource, 'M', 10, 10, ImageColor.Black, 3, 45, 0.2f, 0));

        Assert.True(frame.Data.Span.ToArray().Count(v => v < 128) > 5);
    }

    [Fact]
    [DisplayName("字形越界或无效参数安全忽略")]
    public void GlyphOutsideCanvasIsIgnored()
    {
        var frame = ImageFrame.Create(4, 4, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.White);

        Assert.True(canvas.DrawGlyph(BitmapFont.GlyphSource, 'A', -100, -100, ImageColor.Black));
        Assert.False(canvas.DrawGlyph(BitmapFont.GlyphSource, 'A', 0, 0, ImageColor.Black, 0));
    }

    [Fact]
    [DisplayName("波形扭曲改变图像像素并保留尺寸")]
    public void DistortWaveChangesPixels()
    {
        var frame = ImageFrame.Create(32, 32, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
                canvas.SetPixel(x, y, (x & 1) == 0 ? ImageColor.Black : ImageColor.White);
        }

        var before = frame.Data.ToArray();
        canvas.DistortWave(3, 2);

        Assert.Equal(32, frame.Width);
        Assert.Equal(32, frame.Height);
        Assert.NotEqual(before, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("波形扭曲对半透明帧直接写入不重复合成")]
    public void DistortWavePreservesAlpha()
    {
        var frame = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.FromArgb(128, 10, 20, 30));

        canvas.DistortWave(1, 1);

        var pixel = canvas.GetPixel(4, 4);
        Assert.Equal((Byte)128, pixel.A);
        Assert.Equal((Byte)10, pixel.R);
        Assert.Equal((Byte)20, pixel.G);
        Assert.Equal((Byte)30, pixel.B);
    }

    [Fact]
    [DisplayName("内置数学符号提供 8x8 字形")]
    public void MathSymbolsProvideGlyphs()
    {
        foreach (var ch in "×÷±√∑∫π≠≤≥∞")
        {
            Assert.True(BitmapFont.GlyphSource.TryGetGlyph(ch, out var glyph), ch.ToString());
            Assert.Equal(8, glyph.Width);
            Assert.Equal(8, glyph.Height);
            Assert.Contains(glyph.Coverage, v => v == 255);
        }
    }

    [Fact]
    [DisplayName("中文字形字符集数量与字形一致")]
    public void ChineseGlyphCountMatchesSubset()
    {
        Assert.Equal(347, ChineseGlyphs.Chars.Length);
        Assert.Equal(347, ChineseGlyphs.Chars.Distinct().Count());
        foreach (var ch in ChineseGlyphs.Chars)
            Assert.True(ChineseGlyphs.GlyphSource.TryGetGlyph(ch, out _), ch.ToString());
    }
}
