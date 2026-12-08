using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>瓦片金字塔与矢量场景写出测试</summary>
public class TileAndVectorTests
{
    #region 辅助
    private static ImageFrame Solid(Int32 width, Int32 height, ImageColor color)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return frame;
    }
    #endregion

    #region 瓦片
    [Fact]
    [DisplayName("金字塔逐级减半并切出瓦片")]
    public void PyramidHalvesAndSlices()
    {
        var pyramid = new TilePyramid(Solid(100, 60, ImageColor.Red), 32, 16);

        Assert.True(pyramid.LevelCount >= 3);
        Assert.Equal(100, pyramid.GetLevel(0).Width);
        Assert.Equal(50, pyramid.GetLevel(1).Width);
        Assert.Equal(2, pyramid.GetLevel(1).Height == 30 ? 2 : 0);
        Assert.Equal(4, pyramid.GetColumns(0));
        Assert.Equal(2, pyramid.GetRows(0));

        var tile = pyramid.GetTile(0, 3, 1);
        Assert.Equal(4, tile.Width);
        Assert.Equal(28, tile.Height);
    }

    [Fact]
    [DisplayName("越界瓦片返回 null")]
    public void TileOutOfRangeReturnsNull()
    {
        var pyramid = new TilePyramid(Solid(20, 20, ImageColor.Red), 16, 8);

        Assert.Null(pyramid.GetTile(0, 5, 0));
        Assert.Null(pyramid.GetTile(0, -1, 0));
    }

    [Fact]
    [DisplayName("按区域取缩略视图输出指定尺寸")]
    public void RenderRegionResizes()
    {
        var pyramid = new TilePyramid(Solid(256, 256, ImageColor.Blue), 64, 8);

        var view = pyramid.RenderRegion(128, 128, 128, 128, 32, 32);

        Assert.Equal(32, view.Width);
        Assert.Equal(32, view.Height);
    }
    #endregion

    #region 矢量写出
    [Fact]
    [DisplayName("SVG 包含画布尺寸、路径与文字")]
    public void SvgContainsPathAndText()
    {
        var scene = new VectorScene(100, 50);
        var path = new ImagePath();
        path.AddRectangle(10, 10, 20, 20);
        scene.FillPath(path, ImageColor.FromRgb(255, 0, 0));
        scene.AddText("Hello & <World>", 5, 45, 12, ImageColor.Black);

        var svg = scene.ToSvg();

        Assert.Contains("viewBox=\"0 0 100 50\"", svg);
        Assert.Contains("<path d=\"M ", svg);
        Assert.Contains("fill=\"#FF0000\"", svg);
        Assert.Contains("Hello &amp; &lt;World&gt;", svg);
        Assert.EndsWith("</svg>" + Environment.NewLine, svg);
    }

    [Fact]
    [DisplayName("PDF 写出合法文件头与交叉引用")]
    public void PdfHasValidStructure()
    {
        var scene = new VectorScene(80, 40);
        var path = new ImagePath();
        path.AddEllipse(40, 20, 10, 8);
        scene.FillPath(path, ImageColor.Blue);
        scene.AddImage(Solid(4, 4, ImageColor.Green), 4, 4, 8, 8);

        var bytes = scene.ToPdf();
        var text = Encoding.ASCII.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Subtype /Image", text);
        Assert.Contains("startxref", text);
        Assert.EndsWith("%%EOF\n", text);
        // 交叉引用表指向的对象偏移必须落在文件内
        var xrefIndex = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var offset = Int32.Parse(text.Substring(xrefIndex + 10).Trim().Split('\n')[0]);
        Assert.True(offset > 0 && offset < bytes.Length);
        Assert.StartsWith("xref", text.Substring(offset));
    }
    #endregion
}
