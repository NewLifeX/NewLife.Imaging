using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>渲染引擎文本度量、排版与字形绘制单元测试</summary>
public class ImageRenderingTextTests
{
    #region 辅助
    private static RenderFont CreateFont(Single size = 100, Boolean bold = false, Boolean italic = false) =>
        new(TrueTypeFont.Load(TestTrueTypeFont.Build()), size, bold, italic);

    private static ImageFrame CreateWhite(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(ImageColor.White);

        return frame;
    }

    private static Int32 CountRed(ImageFrame frame, Int32 left, Int32 top, Int32 right, Int32 bottom)
    {
        var canvas = new ImageCanvas(frame);
        var count = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var color = canvas.GetPixel(x, y);
                if (color.R > 200 && color.G < 60 && color.B < 60) count++;
            }
        }

        return count;
    }
    #endregion

    #region 度量
    [Fact]
    [DisplayName("测量宽度按步进宽度与字距累加")]
    public void MeasureTextUsesAdvancesAndKerning()
    {
        var font = CreateFont();

        Assert.Equal(60, font.GetAdvance(1), 3);
        Assert.Equal(-10, font.GetKerning(1, 2), 3);

        var canvas = new RenderCanvas(ImageFrame.Create(10, 10, PixelFormat.Rgba32));
        Assert.Equal(60, canvas.MeasureText("A", font), 3);
        Assert.Equal(110, canvas.MeasureText("AB", font), 3);
    }

    [Fact]
    [DisplayName("合成加粗增加步进宽度")]
    public void BoldAddsAdvance()
    {
        var font = CreateFont(100, bold: true);

        Assert.InRange(font.GetAdvance(1), 63, 66);
        Assert.True(font.BoldOffset >= 1);
    }

    [Fact]
    [DisplayName("字体集合按码点回退到默认字体")]
    public void FontCollectionFallsBackToDefault()
    {
        var font = CreateFont();
        var fonts = new RenderFontCollection(font);

        Assert.Same(font, fonts.FindFont('A'));
        Assert.Same(font, fonts.FindFont(0x4E00));
        Assert.Same(font, fonts.DefaultFont);
    }
    #endregion

    #region 排版
    [Fact]
    [DisplayName("按宽度在空格处换行")]
    public void LayoutWrapsAtSpace()
    {
        var font = CreateFont();
        var layout = RenderTextLayout.Create("A B", new RenderFontCollection(font), 100);

        Assert.Equal(2, layout.Lines.Count);
        Assert.Equal(60, layout.Lines[0].Width, 3);
        Assert.Equal(60, layout.Lines[1].Width, 3);
        Assert.Single(layout.Lines[1].Glyphs);
    }

    [Fact]
    [DisplayName("换行结果与逐字全量测量一致")]
    public void LayoutWrapMatchesFullMeasure()
    {
        var font = CreateFont(size: 10);
        var fonts = new RenderFontCollection(font);
        var text = "Hello world NewLife Imaging";

        foreach (var width in new[] { 12f, 20f, 35f, 60f, 1000f })
        {
            var layout = RenderTextLayout.Create(text, fonts, width);
            foreach (var line in layout.Lines)
            {
                var expected = 0f;
                RenderFont previous = null;
                var previousGlyph = -1;
                foreach (var glyph in line.Glyphs)
                {
                    if (previous == glyph.Font) expected += glyph.Font.GetKerning(previousGlyph, glyph.GlyphIndex);
                    expected += glyph.Font.GetCachedAdvance(glyph.GlyphIndex);

                    previous = glyph.Font;
                    previousGlyph = glyph.GlyphIndex;
                }

                Assert.Equal(expected, line.Width, 3);
            }
        }
    }

    [Fact]
    [DisplayName("超宽单字成行后剩余字符仍从行首开始")]
    public void LayoutBreaksLongWordAndRestartsAtLineStart()
    {
        var font = CreateFont(size: 10);
        var layout = RenderTextLayout.Create("AAAA BBBB", new RenderFontCollection(font), 45);

        Assert.True(layout.Lines.Count >= 2);
        foreach (var line in layout.Lines)
        {
            Assert.True(line.Width <= 45.001f);
            Assert.Equal(0, line.Glyphs[0].X, 3);
        }
    }

    [Fact]
    [DisplayName("长文本排版耗时随长度线性增长")]
    public void LayoutTimeGrowsLinearly()
    {
        var font = CreateFont(size: 2);
        var fonts = new RenderFontCollection(font);
        var layout = RenderTextLayout.Create(new String('A', 32), fonts, 40);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 400; i++) RenderTextLayout.Create(new String('A', 32), fonts, 40);
        var small = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        for (var i = 0; i < 400; i++) RenderTextLayout.Create(new String('A', 512), fonts, 40);
        var large = watch.Elapsed.TotalMilliseconds;

        // 长度 16 倍，改前每加一个字就重测整行呈平方增长，改后应接近线性
        Assert.True(large < small * 60, $"32 字 {small:F1} ms，512 字 {large:F1} ms，疑似仍为平方复杂度");
        Assert.True(layout.Lines.Count > 1);
        Assert.All(layout.Lines, line => Assert.True(line.Width <= 40.001f));
    }

    [Fact]
    [DisplayName("居中与右对齐移动行首")]
    public void LayoutAlignmentOffsetsLines()
    {
        var font = CreateFont();
        var fonts = new RenderFontCollection(font);

        var center = RenderTextLayout.Create("A\nBB", fonts, Single.MaxValue, RenderTextAlignment.Center);
        var right = RenderTextLayout.Create("A\nBB", fonts, Single.MaxValue, RenderTextAlignment.Right);

        Assert.Equal(30, center.Lines[0].X, 3);
        Assert.Equal(60, right.Lines[0].X, 3);
    }

    [Fact]
    [DisplayName("换行符分段并保留空行")]
    public void LayoutHandlesParagraphs()
    {
        var font = CreateFont();
        var layout = RenderTextLayout.Create("A\n\nB", new RenderFontCollection(font));

        Assert.Equal(3, layout.Lines.Count);
        Assert.Empty(layout.Lines[1].Glyphs);
    }

    [Fact]
    [DisplayName("空文本排版宽度为零")]
    public void EmptyTextLayoutIsEmpty()
    {
        var layout = RenderTextLayout.Create("", new RenderFontCollection(CreateFont()));

        Assert.Empty(layout.Lines);
        Assert.Equal(0, layout.Width);
        Assert.Equal(0, layout.Height);
    }
    #endregion

    #region 绘制
    [Fact]
    [DisplayName("绘制文字把字形轮廓填成像素")]
    public void DrawTextFillsGlyphContours()
    {
        var frame = CreateWhite(80, 80);
        var canvas = new RenderCanvas(frame);

        canvas.DrawText("A", 10, 40, CreateFont(), new RenderPaint { Color = ImageColor.Red });

        var glyphPixels = CountRed(frame, 0, 0, 55, 80);
        Assert.True(glyphPixels > 50);
        Assert.Equal(0, CountRed(frame, 60, 0, 80, 80));
    }





    [Fact]
    [DisplayName("绘制文字把基线放在指定纵坐标")]
    public void DrawTextAlignsBaseline()
    {
        var frame = CreateWhite(80, 80);
        var canvas = new RenderCanvas(frame);

        canvas.DrawText("A", 10, 40, CreateFont(32), new RenderPaint { Color = ImageColor.Red });

        var source = new ImageCanvas(frame);
        var top = Int32.MaxValue;
        var bottom = Int32.MinValue;
        for (var y = 0; y < 80; y++)
        {
            for (var x = 0; x < 80; x++)
            {
                if (source.GetPixel(x, y).G >= 250) continue;

                if (y < top) top = y;
                if (y > bottom) bottom = y;
            }
        }

        // 字形高 700/1000 em，字号 32 即基线以上 22.4 像素
        Assert.Equal(17, top);
        Assert.Equal(39, bottom);
    }

    [Fact]
    [DisplayName("描边文字只画轮廓不填内部")]
    public void DrawTextStrokeDrawsOutline()
    {
        var frame = CreateWhite(80, 80);
        var canvas = new RenderCanvas(frame);

        canvas.DrawText("A", 10, 40, CreateFont(), new RenderPaint
        {
            Color = ImageColor.Red,
            Style = RenderPaintStyle.Stroke,
            StrokeWidth = 2,
        });

        var outlinePixels = CountRed(frame, 0, 0, 55, 80);
        var center = new ImageCanvas(frame).GetPixel(16, 29);

        Assert.True(outlinePixels > 20);
        Assert.True(center.R > 200 && center.G > 200 && center.B > 200);
    }

    [Fact]
    [DisplayName("排版结果按行与对齐绘制")]
    public void DrawTextLayoutRendersAllLines()
    {
        var frame = CreateWhite(120, 120);
        var canvas = new RenderCanvas(frame);
        var font = CreateFont(40);
        var layout = RenderTextLayout.Create("A B", new RenderFontCollection(font), 40, RenderTextAlignment.Left);

        canvas.DrawTextLayout(layout, 5, 5, new RenderPaint { Color = ImageColor.Red });

        Assert.Equal(2, layout.Lines.Count);
        Assert.True(CountRed(frame, 0, 0, 120, 60) > 10);
        Assert.True(CountRed(frame, 0, 60, 120, 120) > 10);
    }
    #endregion
}
