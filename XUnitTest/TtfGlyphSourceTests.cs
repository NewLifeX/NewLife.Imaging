using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using Xunit;

namespace XUnitTest;

/// <summary>TrueType 字体解析与字形栅格化测试</summary>
/// <remarks>字体由 <see cref="TestTrueTypeFont"/> 现场构造，测试不依赖系统字体。</remarks>
public class TtfGlyphSourceTests
{
    #region 解析
    [Fact]
    [DisplayName("读取字体度量与字形数量")]
    public void ParsesFontMetrics()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.Equal(TestTrueTypeFont.UnitsPerEm, font.UnitsPerEm);
        Assert.Equal(5, font.GlyphCount);
        Assert.Equal(TestTrueTypeFont.Ascender, font.Ascender);
        Assert.Equal(TestTrueTypeFont.Descender, font.Descender);
        Assert.True(font.HasOutlines);
    }

    [Fact]
    [DisplayName("cmap 按码点映射字形，未收录返回 0")]
    public void MapsCodePoints()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.Equal(1, font.GetGlyphIndex('A'));
        Assert.Equal(2, font.GetGlyphIndex('B'));
        Assert.Equal(3, font.GetGlyphIndex('C'));
        Assert.Equal(4, font.GetGlyphIndex(' '));
        Assert.Equal(0, font.GetGlyphIndex('Z'));
        Assert.Equal(0, font.GetGlyphIndex(0x4E2D));
    }

    [Fact]
    [DisplayName("hmtx 给出步进宽度，尾部字形沿用最后一条")]
    public void ReadsAdvances()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.Equal(600, font.GetAdvanceWidth(1));
        Assert.Equal(400, font.GetAdvanceWidth(4));
        Assert.Equal(0, font.GetAdvanceWidth(9));
    }

    [Fact]
    [DisplayName("曲线上点生成闭环路径，包围盒与字形一致")]
    public void BuildsStraightPath()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.True(font.TryGetPath(1, out var path));
        var contours = path.FlattenContours();
        Assert.Single(contours);
        Assert.True(contours[0].Length >= 4);

        var bounds = path.GetBounds();
        Assert.Equal(100, bounds.X, 1);
        Assert.Equal(0, bounds.Y, 1);
        Assert.Equal(400, bounds.Width, 1);
        Assert.Equal(700, bounds.Height, 1);
    }

    [Fact]
    [DisplayName("控制点生成二次贝塞尔段")]
    public void BuildsQuadraticPath()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.True(font.TryGetPath(2, out var path));
        // MoveTo + QuadTo + LineTo + Close
        Assert.Equal(4, path.CommandCount);

        // 控制点 (300,700) 与两端 (100,0)/(500,0) 构成的二次曲线顶点高度约为一半
        var bounds = path.GetBounds();
        Assert.Equal(100, bounds.X, 1);
        Assert.Equal(400, bounds.Width, 1);
        Assert.Equal(350, bounds.Height, 2);
    }

    [Fact]
    [DisplayName("复合字形按偏移量叠加分量")]
    public void AppliesCompositeOffset()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.True(font.TryGetPath(3, out var path));
        var bounds = path.GetBounds();
        Assert.Equal(150, bounds.X, 1);
        Assert.Equal(400, bounds.Width, 1);
        Assert.Equal(700, bounds.Height, 1);
    }

    [Fact]
    [DisplayName("空字形返回空路径")]
    public void EmptyGlyphHasNoContour()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.True(font.TryGetPath(0, out var path));
        Assert.Equal(0, path.CommandCount);
    }

    [Fact]
    [DisplayName("非法数据抛出可识别异常")]
    public void RejectsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.Load([1, 2, 3]));
        Assert.Throws<NotSupportedException>(() =>
        {
            var data = new Byte[12];
            data[0] = (Byte)'t';
            data[1] = (Byte)'t';
            data[2] = (Byte)'c';
            data[3] = (Byte)'f';
            return TrueTypeFont.Load(data);
        });
    }
    #endregion

    #region 栅格化
    [Fact]
    [DisplayName("字形按字号栅格化，覆盖率与轮廓面积相符")]
    public void RasterizesGlyph()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 20);

        Assert.Equal(20, source.LineHeight);
        Assert.True(source.TryGetGlyph('A', out var glyph));

        Assert.Equal(20, glyph.Height);
        Assert.Equal(8, glyph.Width);
        Assert.Equal(12, glyph.Advance);

        var covered = 0;
        var sum = 0;
        for (var y = 0; y < glyph.Height; y++)
        {
            for (var x = 0; x < glyph.Width; x++)
            {
                var value = glyph.GetCoverage(x, y);
                sum += value;
                if (value > 128) covered++;
            }
        }

        // 方形 400×700 单位，20 px 字号即 8×14 px，约占 112 个像素
        Assert.InRange(covered, 95, 125);
        Assert.True(sum > 112 * 200, $"sum={sum}");
    }

    [Fact]
    [DisplayName("空格无墨迹但占步进宽度")]
    public void SpaceHasNoInk()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 20);

        Assert.True(source.TryGetGlyph(' ', out var glyph));
        Assert.Equal(8, glyph.Advance);

        var sum = 0;
        foreach (var value in glyph.Coverage) sum += value;
        Assert.Equal(0, sum);
    }

    [Fact]
    [DisplayName("未收录字符返回 false")]
    public void MissingCharReturnsFalse()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 16);

        Assert.False(source.TryGetGlyph('Z', out var glyph));
        Assert.Equal(0, glyph.Width);
    }

    [Fact]
    [DisplayName("合成加粗增加墨迹覆盖")]
    public void BoldAddsInk()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var normal = new TtfGlyphSource(font, 24);
        var bold = new TtfGlyphSource(font, 24, true);

        Assert.True(normal.TryGetGlyph('A', out var normalGlyph));
        Assert.True(bold.TryGetGlyph('A', out var boldGlyph));

        Assert.True(boldGlyph.Width > normalGlyph.Width);
        Assert.True(boldGlyph.Advance > normalGlyph.Advance);
        Assert.True(Sum(boldGlyph) > Sum(normalGlyph));
    }

    [Fact]
    [DisplayName("合成倾斜让字顶右移")]
    public void ItalicShearsTop()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var normal = new TtfGlyphSource(font, 32);
        var italic = new TtfGlyphSource(font, 32, false, true);

        Assert.True(normal.TryGetGlyph('A', out var normalGlyph));
        Assert.True(italic.TryGetGlyph('A', out var italicGlyph));

        var italicCenter = CenterOfMass(italicGlyph, true);
        var normalCenter = CenterOfMass(normalGlyph, true);
        Assert.True(italicCenter > normalCenter + 1, $"italic={italicCenter:F2} normal={normalCenter:F2} iw={italicGlyph.Width} nw={normalGlyph.Width}");
    }

    [Fact]
    [DisplayName("字形按码点缓存，重复查询返回同一份覆盖率")]
    public void CachesRenderedGlyph()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 18);

        Assert.True(source.TryGetGlyph('A', out var first));
        Assert.True(source.TryGetGlyph('A', out var second));
        Assert.Same(first.Coverage, second.Coverage);
    }

    [Fact]
    [DisplayName("测量文本宽度等于各字符步进之和")]
    public void MeasuresText()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 20);

        Assert.Equal(0, source.MeasureText(""));
        Assert.Equal(12 * 2 + 8, source.MeasureText("A C"));
        Assert.Equal(12, source.MeasureText("AZ"));
    }

    [Fact]
    [DisplayName("非法字号被拒绝")]
    public void RejectsInvalidPixelSize()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());

        Assert.Throws<ArgumentOutOfRangeException>(() => new TtfGlyphSource(font, 0));
        Assert.Throws<ArgumentNullException>(() => new TtfGlyphSource(null!, 12));
    }

    [Fact]
    [DisplayName("按字号、颜色、加粗倾斜把文字画到画布")]
    public void DrawsTextOnCanvas()
    {
        var font = TrueTypeFont.Load(TestTrueTypeFont.Build());
        var source = new TtfGlyphSource(font, 24, bold: true, italic: true);
        var frame = ImageFrame.Create(160, 64, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);

        var size = canvas.DrawText("A", source, 8, 8, ImageColor.Red);

        Assert.True(size.Width > 0);
        Assert.True(size.Height > 0);

        var pixels = frame.GetPixelSpan();
        var ink = 0;
        for (var i = 0; i < pixels.Length; i += 3)
        {
            if (pixels[i] > 200 && pixels[i + 1] < 60 && pixels[i + 2] < 60) ink++;
        }

        Assert.True(ink > 20, $"ink={ink}");
    }
    #endregion

    private static Int32 Sum(BitmapGlyph glyph)
    {
        var sum = 0;
        foreach (var value in glyph.Coverage) sum += value;

        return sum;
    }

    private static Double CenterOfMass(BitmapGlyph glyph, Boolean topHalf)
    {
        var start = topHalf ? 0 : glyph.Height / 2;
        var end = topHalf ? glyph.Height / 2 : glyph.Height;
        var weight = 0.0;
        var sum = 0.0;
        for (var y = start; y < end; y++)
        {
            for (var x = 0; x < glyph.Width; x++)
            {
                var value = glyph.GetCoverage(x, y);
                weight += value;
                sum += value * x;
            }
        }

        return weight <= 0 ? 0 : sum / weight;
    }
}
