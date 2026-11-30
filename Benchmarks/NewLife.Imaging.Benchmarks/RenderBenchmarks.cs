using BenchmarkDotNet.Attributes;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using SkiaSharp;

/// <summary>渲染引擎基准：同一场景对比 NewLife 渲染画布与 SkiaSharp CPU 光栅化</summary>
[MemoryDiagnoser]
public class RenderBenchmarks
{
    private const Int32 Size = 256;

    private ImageFrame _frame;
    private RenderCanvas _canvas;
    private ImagePath _circle;
    private LinearGradientShader _gradient;
    private RenderPaint _fill;
    private RenderPaint _stroke;
    private RenderPaint _gradientPaint;

    private SKBitmap _skiaBitmap;
    private SKCanvas _skiaCanvas;
    private SKPath _skiaCircle;
    private SKPaint _skiaFill;
    private SKPaint _skiaStroke;
    private SKPaint _skiaGradient;

    [GlobalSetup]
    public void Setup()
    {
        _frame = ImageFrame.Create(Size, Size, PixelFormat.Rgba32);
        _canvas = new RenderCanvas(_frame);
        _canvas.Clear(ImageColor.White);

        _circle = new ImagePath();
        _circle.AddEllipse(Size / 2f, Size / 2f, 100, 100);

        _gradient = new LinearGradientShader(
            new ImagePointF(0, 0),
            new ImagePointF(Size, Size),
            [new(0, ImageColor.Red), new(0.5, ImageColor.Green), new(1, ImageColor.Blue)]);

        _fill = new RenderPaint { Color = ImageColor.FromRgb(200, 100, 50) };
        _stroke = new RenderPaint { Color = ImageColor.Black, Style = RenderPaintStyle.Stroke, StrokeWidth = 4 };
        _gradientPaint = new RenderPaint { Shader = _gradient };

        _skiaBitmap = new SKBitmap(Size, Size, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        _skiaCanvas = new SKCanvas(_skiaBitmap);
        _skiaCanvas.Clear(SKColors.White);

        _skiaCircle = new SKPath();
        _skiaCircle.AddCircle(Size / 2f, Size / 2f, 100);

        _skiaFill = new SKPaint { Color = new SKColor(200, 100, 50), IsAntialias = true, Style = SKPaintStyle.Fill };
        _skiaStroke = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        _skiaGradient = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(Size, Size),
                [SKColors.Red, SKColors.Green, SKColors.Blue],
                [0f, 0.5f, 1f],
                SKShaderTileMode.Clamp),
        };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _skiaGradient?.Dispose();
        _skiaStroke?.Dispose();
        _skiaFill?.Dispose();
        _skiaCircle?.Dispose();
        _skiaCanvas?.Dispose();
        _skiaBitmap?.Dispose();
    }

    [Benchmark]
    public void RenderCanvas_FillRectOpaque() => _canvas.FillRect(16, 16, 200, 200, _fill);

    [Benchmark]
    public void RenderCanvas_FillCircleAA() => _canvas.FillPath(_circle, _fill);

    [Benchmark]
    public void RenderCanvas_StrokeLineWidth4() => _canvas.DrawLine(16, 128, 240, 128, _stroke);

    [Benchmark]
    public void RenderCanvas_LinearGradientFill() => _canvas.FillRect(16, 16, 200, 200, _gradientPaint);

    [Benchmark]
    public void Skia_FillRectOpaque() => _skiaCanvas.DrawRect(16, 16, 200, 200, _skiaFill);

    [Benchmark]
    public void Skia_FillCircleAA() => _skiaCanvas.DrawPath(_skiaCircle, _skiaFill);

    [Benchmark]
    public void Skia_StrokeLineWidth4() => _skiaCanvas.DrawLine(16, 128, 240, 128, _skiaStroke);

    [Benchmark]
    public void Skia_LinearGradientFill() => _skiaCanvas.DrawRect(16, 16, 200, 200, _skiaGradient);
}
