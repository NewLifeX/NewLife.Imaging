using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>处理管线 DSL 与执行器测试</summary>
public class ProcessPipelineTests
{
    #region 辅助
    private static ImageFrame Solid(Int32 width, Int32 height, ImageColor color)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return frame;
    }

    private static ImageColor Pixel(ImageFrame frame, Int32 x, Int32 y) => new ImageCanvas(frame).GetPixel(x, y);
    #endregion

    #region 解析
    [Fact]
    [DisplayName("解析冒号后的未命名尺寸参数")]
    public void ParseResizeShortForm()
    {
        var pipeline = ProcessPipeline.Parse("resize:800x600");

        Assert.Single(pipeline.Steps);
        Assert.Equal("resize", pipeline.Steps[0].Op);
        Assert.Equal("800", pipeline.Steps[0].Get("width"));
        Assert.Equal("600", pipeline.Steps[0].Get("height"));
    }

    [Fact]
    [DisplayName("解析裁剪四点参数与键值参数")]
    public void ParseCropAndNamedArguments()
    {
        var pipeline = ProcessPipeline.Parse("crop:10,20,100,50|adjust?brightness=10&contrast=1.2");

        Assert.Equal(2, pipeline.Steps.Count);
        Assert.Equal(10, pipeline.Steps[0].GetInt32("x"));
        Assert.Equal(20, pipeline.Steps[0].GetInt32("y"));
        Assert.Equal(100, pipeline.Steps[0].GetInt32("width"));
        Assert.Equal(50, pipeline.Steps[0].GetInt32("height"));
        Assert.Equal(1.2f, pipeline.Steps[1].GetSingle("contrast"), 3);
    }

    [Fact]
    [DisplayName("空步骤被忽略，未知算子执行时报错")]
    public void ParseIgnoresEmptyAndRejectsUnknown()
    {
        var pipeline = ProcessPipeline.Parse("grayscale||sharpen");

        Assert.Equal(2, pipeline.Steps.Count);
        Assert.Throws<NotSupportedException>(() => ProcessPipeline.Parse("nope").Execute(Solid(2, 2, ImageColor.White)));
    }

    [Fact]
    [DisplayName("ToString 可回读为等价管线")]
    public void ToStringRoundTrips()
    {
        var pipeline = ProcessPipeline.Parse("resize:40x30|grayscale|quantize:16");

        var again = ProcessPipeline.Parse(pipeline.ToString());

        Assert.Equal(pipeline.Steps.Count, again.Steps.Count);
        Assert.Equal("resize", again.Steps[0].Op);
        Assert.Equal("40", again.Steps[0].Get("width"));
        Assert.Equal("16", again.Steps[2].Get("colors"));
    }
    #endregion

    #region 执行
    [Fact]
    [DisplayName("自动缩放按尺寸输出且不改输入")]
    public void ExecuteResizeKeepsSource()
    {
        var source = Solid(20, 10, ImageColor.Red);

        var output = ProcessPipeline.Parse("resize:40x20").Execute(source);

        Assert.Equal(40, output.Width);
        Assert.Equal(20, output.Height);
        Assert.Equal(20, source.Width);
    }

    [Fact]
    [DisplayName("灰度算子清除色差")]
    public void ExecuteGrayscale()
    {
        var output = new ProcessPipeline().Grayscale().Execute(Solid(4, 4, ImageColor.FromRgb(200, 40, 10)));

        var pixel = Pixel(output, 1, 1);
        Assert.Equal(pixel.R, pixel.G);
        Assert.Equal(pixel.G, pixel.B);
    }

    [Fact]
    [DisplayName("多步管线按顺序执行")]
    public void ExecuteMultipleSteps()
    {
        var pipeline = new ProcessPipeline().Crop(2, 2, 8, 8).Resize(4, 4, ImageResizeMode.Area).Grayscale();

        var output = pipeline.Execute(Solid(16, 16, ImageColor.FromRgb(10, 120, 240)));

        Assert.Equal(4, output.Width);
        Assert.Equal(4, output.Height);
        var pixel = Pixel(output, 2, 2);
        Assert.Equal(pixel.R, pixel.B);
    }

    [Fact]
    [DisplayName("格式算子切换像素格式")]
    public void ExecuteFormatSwitch()
    {
        var output = new ProcessPipeline().Format(PixelFormat.Rgb24).Execute(Solid(4, 4, ImageColor.Red));

        Assert.Equal(PixelFormat.Rgb24, output.Format);
    }
    #endregion
}
