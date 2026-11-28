using BenchmarkDotNet.Attributes;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

/// <summary>绘制与像素批处理基准：验证 32 位整行填充快路径</summary>
[MemoryDiagnoser]
public class DrawBenchmarks
{
    private ImageFrame _frame;

    [GlobalSetup]
    public void Setup() => _frame = ImageFrame.Create(256, 256, PixelFormat.Rgba32);

    [Benchmark]
    public void Canvas_ClearOpaque() => new ImageCanvas(_frame).Clear(new ImageColor(10, 20, 30, 255));

    [Benchmark]
    public void Canvas_ClearTranslucent() => new ImageCanvas(_frame).Clear(new ImageColor(10, 20, 30, 128));

    [Benchmark]
    public void Canvas_FillRectangleOpaque() => new ImageCanvas(_frame).FillRectangle(16, 16, 200, 200, new ImageColor(200, 100, 50, 255));

    [Benchmark]
    public void Canvas_FillRectangleTranslucent() => new ImageCanvas(_frame).FillRectangle(16, 16, 200, 200, new ImageColor(200, 100, 50, 128));

    [Benchmark]
    public ImageFrame Processor_ToGrayscale() => ImageProcessor.ToGrayscale(_frame);

    [Benchmark]
    public ImageFrame Processor_Binarize() => ImageProcessor.Binarize(_frame, 128);
}
