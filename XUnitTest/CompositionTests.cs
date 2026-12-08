using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>合成文档、拼版、水印与时间轴测试</summary>
public class CompositionTests
{
    #region 辅助
    private static ImageColor Pixel(ImageFrame frame, Int32 x, Int32 y) => new ImageCanvas(frame).GetPixel(x, y);

    private static ImageFrame Solid(Int32 width, Int32 height, ImageColor color)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return frame;
    }

    private static void AssertColor(ImageColor expected, ImageColor actual, Int32 tolerance = 2)
    {
        Assert.InRange(actual.R, expected.R - tolerance, expected.R + tolerance);
        Assert.InRange(actual.G, expected.G - tolerance, expected.G + tolerance);
        Assert.InRange(actual.B, expected.B - tolerance, expected.B + tolerance);
    }
    #endregion

    #region 合成文档
    [Fact]
    [DisplayName("合成按位置输出图层像素")]
    public void RenderPlacesLayers()
    {
        var doc = new CompositionDocument(20, 20) { Background = ImageColor.White };
        doc.Add(new CompositionLayer { Image = Solid(4, 4, ImageColor.Red), X = 2, Y = 3 });

        var output = doc.Render();

        AssertColor(ImageColor.Red, Pixel(output, 3, 4));
        AssertColor(ImageColor.White, Pixel(output, 1, 4));
        AssertColor(ImageColor.White, Pixel(output, 7, 4));
    }

    [Fact]
    [DisplayName("ZIndex 决定叠放顺序")]
    public void ZIndexControlsOrder()
    {
        var doc = new CompositionDocument(10, 10) { Background = ImageColor.White };
        doc.Add(new CompositionLayer { Image = Solid(6, 6, ImageColor.Red), ZIndex = 2 });
        doc.Add(new CompositionLayer { Image = Solid(4, 4, ImageColor.Blue), ZIndex = 1 });

        var output = doc.Render();

        // 红图层后画，覆盖在蓝图层之上
        AssertColor(ImageColor.Red, Pixel(output, 2, 2));
    }

    [Fact]
    [DisplayName("不可见图层不参与合成")]
    public void HiddenLayerIsSkipped()
    {
        var doc = new CompositionDocument(8, 8) { Background = ImageColor.White };
        doc.Add(new CompositionLayer { Image = Solid(8, 8, ImageColor.Red), Visible = false });

        var output = doc.Render();

        AssertColor(ImageColor.White, Pixel(output, 4, 4));
    }

    [Fact]
    [DisplayName("图层不透明度按比例混合背景")]
    public void OpacityBlendsBackground()
    {
        var doc = new CompositionDocument(4, 4) { Background = ImageColor.White };
        doc.Add(new CompositionLayer { Image = Solid(4, 4, ImageColor.Black), Opacity = 0.5f });

        var pixel = Pixel(doc.Render(), 2, 2);

        Assert.InRange(pixel.R, 126, 130);
    }

    [Fact]
    [DisplayName("图层包围盒包含旋转后的四角")]
    public void BoundsIncludeRotation()
    {
        var layer = new CompositionLayer { Image = Solid(10, 10, ImageColor.Red), X = 10, Y = 10, Rotation = 45 };
        var bounds = layer.GetBounds(0, 0, 100, 100);

        Assert.True(bounds.Width > 10);
        Assert.True(bounds.Height > 10);
        Assert.True(bounds.X < 10);
    }

    [Fact]
    [DisplayName("增量重绘只更新脏区且结果与整幅重绘一致")]
    public void IncrementalMatchesFullRender()
    {
        var doc = new CompositionDocument(32, 32) { Background = ImageColor.White };
        var layer = doc.Add(new CompositionLayer { Image = Solid(8, 8, ImageColor.Red), X = 2, Y = 2 });
        var frame = doc.Render();

        layer.X = 20;
        var dirty = doc.RenderIncremental(frame);

        Assert.True(dirty.Width > 0);
        var full = doc.Render();
        Assert.Equal(full.ToArray(), frame.ToArray());
    }

    [Fact]
    [DisplayName("大图层挪动后增量重绘与整幅一致且脏区收敛")]
    public void IncrementalLargeLayerMatches()
    {
        var doc = new CompositionDocument(640, 400) { Background = ImageColor.FromRgb(24, 28, 36) };
        var hero = doc.Add(new CompositionLayer { Name = "Hero", Image = Solid(560, 240, ImageColor.Red), X = 40, Y = 40 });
        var frame = doc.Render();

        hero.X = 60;
        hero.Y = 60;
        var dirty = doc.RenderIncremental(frame);
        var full = doc.Render();

        Assert.Equal(full.ToArray(), frame.ToArray());
        Assert.InRange(dirty.X, 39, 41);
        Assert.InRange(dirty.Width, 560, 583);
    }

    [Fact]
    [DisplayName("无改动时增量重绘返回空区域")]
    public void IncrementalWithoutChangesIsEmpty()
    {
        var doc = new CompositionDocument(16, 16);
        doc.Add(new CompositionLayer { Image = Solid(4, 4, ImageColor.Red) });
        var frame = doc.Render();

        // 首次 Render 已整幅提交，随后未改动时脏区应为空
        var dirty = doc.RenderIncremental(frame);

        Assert.Equal(0, dirty.Width);
    }
    #endregion

    #region 拼版
    [Fact]
    [DisplayName("网格拼版按行列等分出格")]
    public void CollageGridPlacesCells()
    {
        var collage = new CollageBuilder(40, 40, 2) { Padding = 2, Spacing = 2, Background = ImageColor.Black };
        collage.Add(Solid(10, 10, ImageColor.Green));
        collage.Add(Solid(10, 10, ImageColor.Blue));

        var output = collage.Build();
        var doc = collage.ToDocument();
        var cell1 = doc.Layers[0];

        // 左格中心必须为绿色；图层布局按行列等分，格子间距与内边距生效
        var left = Pixel(output, (Int32)(cell1.X + cell1.Width / 2), (Int32)(cell1.Y + cell1.Height / 2));
        Assert.True(left.G > 200, $"left={left} x={cell1.X} y={cell1.Y} w={cell1.Width} h={cell1.Height}");
        Assert.True(doc.Layers[1].X > cell1.X + cell1.Width);
    }

    [Fact]
    [DisplayName("自由布局按给定位置摆放")]
    public void CollageFreeUsesCoordinates()
    {
        var collage = new CollageBuilder(20, 20);
        collage.AddAt(Solid(4, 4, ImageColor.Blue), 12, 10);

        var output = collage.Build();

        AssertColor(ImageColor.Blue, Pixel(output, 13, 11));
    }
    #endregion

    #region 水印
    [Fact]
    [DisplayName("图片水印按位置叠加到原图")]
    public void WatermarkImageOverlays()
    {
        var source = Solid(40, 40, ImageColor.White);
        var mark = Solid(8, 8, ImageColor.Black);

        var output = WatermarkBuilder.WithImage(mark).At(WatermarkPosition.TopLeft).WithMargin(2).WithOpacity(1).Apply(source);

        AssertColor(ImageColor.Black, Pixel(output, 4, 4));
        AssertColor(ImageColor.White, Pixel(output, 30, 30));
    }

    [Fact]
    [DisplayName("平铺水印覆盖多处且不超出画布")]
    public void WatermarkTileRepeats()
    {
        var source = Solid(60, 60, ImageColor.White);
        var mark = Solid(4, 4, ImageColor.Black);

        var output = WatermarkBuilder.WithImage(mark).At(WatermarkPosition.Tile).WithMargin(2).WithOpacity(1).Apply(source);

        AssertColor(ImageColor.Black, Pixel(output, 3, 3));
        AssertColor(ImageColor.Black, Pixel(output, 55, 55));    }
    #endregion

    #region 时间轴
    [Fact]
    [DisplayName("关键帧之间线性插值")]
    public void KeyframeInterpolates()
    {
        var timeline = new CompositionTimeline(100, 20) { Duration = 1000, Background = ImageColor.White };
        var layer = timeline.Add(Solid(10, 10, ImageColor.Red));
        layer.AddKeyframe(new CompositionKeyframe { Time = 0, X = 0, Opacity = 0 });
        layer.AddKeyframe(new CompositionKeyframe { Time = 1000, X = 90, Opacity = 1 });

        var middle = layer.CreateLayer(500);

        Assert.Equal(45, middle.X, 1);
        Assert.Equal(0.5f, middle.Opacity, 2);
    }

    [Fact]
    [DisplayName("按帧率导出等尺寸帧序列")]
    public void RenderFramesAreUniform()
    {
        var timeline = new CompositionTimeline(16, 16) { Duration = 1000, Fps = 5 };
        var layer = timeline.Add(Solid(4, 4, ImageColor.Red));
        layer.AddKeyframe(new CompositionKeyframe { Time = 0, X = 0 });
        layer.AddKeyframe(new CompositionKeyframe { Time = 1000, X = 12 });

        var frames = timeline.RenderFrames();

        Assert.Equal(5, frames.Count);
        foreach (var frame in frames) Assert.Equal(16, frame.Width);
        Assert.NotEqual(frames[0].ToArray(), frames[4].ToArray());
    }
    #endregion
}
