using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>封面留白模式与长图切片测试</summary>
public class CoverFitAndSlicerTests
{
    #region 辅助
    private static ImageColor Pixel(ImageFrame frame, Int32 x, Int32 y) => new ImageCanvas(frame).GetPixel(x, y);

    private static ImageFrame Solid(Int32 width, Int32 height, ImageColor color)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return frame;
    }

    private static String TempDir() => Path.Combine(Path.GetTempPath(), "nlslicer-" + Guid.NewGuid().ToString("N"));
    #endregion

    [Fact]
    [DisplayName("留白模式完整显示原图并填充背景")]
    public void ContainKeepsWholeImage()
    {
        var batch = new BatchCoverBuilder(TempDir())
        {
            Width = 200,
            Height = 200,
            TitleHeight = 0,
            FitMode = CoverFitMode.Contain,
            Background = ImageColor.FromRgb(0, 0, 255),
        };
        var source = Solid(200, 100, ImageColor.Red);

        var cover = batch.Render(source);

        // 图片居中缩成 200x100，上下露出蓝色背景，中间保持红色
        var top = Pixel(cover, 100, 10);
        Assert.True(top.B > 200, $"top B={top.B}");
        var middle = Pixel(cover, 100, 100);
        Assert.True(middle.R > 200 && middle.B < 50, $"middle R={middle.R} B={middle.B}");
    }

    [Fact]
    [DisplayName("切片等高等宽且末段裁齐")]
    public void SlicesAreUniform()
    {
        var dir = TempDir();
        try
        {
            var slicer = new LongImageSlicer(100, dir);
            var index = slicer.Build("长图.png", Solid(80, 250, ImageColor.Green));

            Assert.Equal(3, index.Slices.Count);
            Assert.Equal([100, 100, 50], index.Slices.Select(x => x.Height).ToArray());
            Assert.Equal([0, 100, 200], index.Slices.Select(x => x.Top).ToArray());
            Assert.StartsWith("长图-", index.Slices[0].File);
            foreach (var slice in index.Slices) Assert.True(File.Exists(Path.Combine(dir, slice.File)));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("切片拼回与原图逐像素一致")]
    public void JoinRestoresPixels()
    {
        var dir = TempDir();
        try
        {
            var source = ImageFrame.Create(60, 210, PixelFormat.Rgba32);
            var canvas = new RenderCanvas(source);
            canvas.FillRect(0, 0, 60, 210, new RenderPaint
            {
                Shader = new LinearGradientShader(
                    new ImagePointF(0, 0),
                    new ImagePointF(0, 210),
                    [new(0, ImageColor.FromRgb(10, 20, 30)), new(1, ImageColor.FromRgb(200, 180, 160))]),
            });

            var slicer = new LongImageSlicer(64, dir);
            var index = slicer.Build("gradient", source);

            var joined = LongImageSlicer.Join(index.Slices.Select(x => ImageCodecs.Decode(File.ReadAllBytes(Path.Combine(dir, x.File)))));

            Assert.Equal(source.Width, joined.Width);
            Assert.Equal(source.Height, joined.Height);
            Assert.Equal(source.ToArray(), joined.ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("智能切片在内容空白行断开且能拼回原图")]
    public void SmartSlicesAtBlankRows()
    {
        var dir = TempDir();
        try
        {
            // 三块 60 像素高的内容，块之间留 30 像素纯白间隙
            var source = ImageFrame.Create(40, 240, PixelFormat.Rgba32);
            var canvas = new RenderCanvas(source);
            canvas.Clear(ImageColor.White);
            canvas.FillRect(0, 0, 40, 60, new RenderPaint { Color = ImageColor.Black });
            canvas.FillRect(0, 90, 40, 60, new RenderPaint { Color = ImageColor.Black });
            canvas.FillRect(0, 180, 40, 60, new RenderPaint { Color = ImageColor.Black });

            var slicer = new LongImageSlicer(80, dir) { Mode = SliceMode.Smart, BreakSearchStart = 0.5f };
            var index = slicer.Build("text", source);

            Assert.Equal(3, index.Slices.Count);
            // 断点落在段高上限（80），恰好在第一块内容的白色间隙内
            Assert.Equal([0, 80, 160], index.Slices.Select(x => x.Top).ToArray());
            Assert.Equal([80, 80, 80], index.Slices.Select(x => x.Height).ToArray());

            var joined = LongImageSlicer.Join(index.Slices.Select(x => ImageCodecs.Decode(File.ReadAllBytes(Path.Combine(dir, x.File)))));
            Assert.Equal(source.ToArray(), joined.ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("无空白可断时退回固定段高")]
    public void SmartFallsBackToFixedHeight()
    {
        var dir = TempDir();
        try
        {
            var slicer = new LongImageSlicer(100, dir) { Mode = SliceMode.Smart };
            var index = slicer.Build("solid", Solid(20, 350, ImageColor.Red));

            Assert.Equal(4, index.Slices.Count);
            Assert.Equal([100, 100, 100, 50], index.Slices.Select(x => x.Height).ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("圆角裁掉四角并沿边缘描边")]
    public void RoundedCornersAndBorder()
    {
        var batch = new BatchCoverBuilder(TempDir())
        {
            Width = 100,
            Height = 100,
            TitleHeight = 0,
            CornerRadius = 20,
            BorderWidth = 4,
            BorderColor = ImageColor.FromRgb(255, 0, 0),
            Background = ImageColor.FromRgb(0, 0, 255),
        };

        var cover = batch.Render(Solid(100, 100, ImageColor.FromRgb(0, 0, 255)));

        // 四角被裁掉，变成透明或底色；边缘中部被描边覆盖
        var corner = Pixel(cover, 0, 0);
        Assert.True(corner.R < 20 && corner.B < 20, $"corner={corner}");
        var edge = Pixel(cover, 50, 1);
        Assert.True(edge.R > 150 && edge.B < 100, $"edge={edge}");
        var inside = Pixel(cover, 50, 20);
        Assert.True(inside.B > 200, $"inside={inside}");
    }

    [Fact]
    [DisplayName("圆角与描边都不设时原样返回")]
    public void NoRoundingKeepsFrame()
    {
        var batch = new BatchCoverBuilder(TempDir());
        var frame = Solid(4, 4, ImageColor.Green);

        Assert.Same(frame, batch.ApplyRoundCorners(frame));
    }

    [Fact]
    [DisplayName("切片索引 JSON 含全部段落信息")]
    public void SliceIndexJson()
    {
        var dir = TempDir();
        try
        {
            var index = new LongImageSlicer(100, dir).Build("a\\b.png", Solid(10, 150, ImageColor.Black));

            var json = index.ToJson();

            Assert.Contains("\"source\": \"a\\\\b.png\"", json);
            Assert.Contains("\"sourceHeight\": 150", json);
            Assert.Contains("\"index\": 1", json);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
