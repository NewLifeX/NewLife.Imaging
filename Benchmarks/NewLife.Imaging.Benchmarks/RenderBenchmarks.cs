using BenchmarkDotNet.Attributes;
using NewLife;
using NewLife.Collections;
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

/// <summary>UI 级文本基准：中文/英文/SQL/C# 混排的折行排版与绘制，对比每帧耗时与托管分配</summary>
[MemoryDiagnoser]
public class UiTextBenchmarks
{
    private const Single MaxWidth = 512;

    private RenderFont _font;
    private RenderFontCollection _fonts;
    private RenderCanvas _canvas;
    private RenderPaint _paint;
    private RenderTextLayout _layout;
    private RenderTextLayout _largeLayout;
    private SKTypeface _skiaTypeface;
    private SKFont _skiaFont;
    private SKPaint _skiaPaint;

    /// <summary>40 段混排行；每段一行，绘制时按宽度折行</summary>
    public static readonly String[] Lines =
    [
        "订单创建成功，共 12 件商品，实付金额 1,299.00 元，预计 2026-12-15 前送达。",
        "SELECT Id, Name, Amount FROM Order WHERE CreateTime >= '2026-01-01' AND Status = 1 ORDER BY Id DESC;",
        "public static IList<Order> Search(DateTime start, DateTime end, String? keyword, PageParameter page) => Order.FindAll(exp, page);",
        "系统提示：磁盘剩余空间 12.4 GB，建议清理日志目录 C:\\Logs 下 7 天前的文件。",
        "The quick brown fox jumps over the lazy dog while the renderer pipelines glyph runs into spans.",
        "用户 张三 于 09:41 登录，来源 IP 10.0.12.37，已连续在线 3 小时 26 分钟。",
        "var layout = RenderTextLayout.Create(text, fonts, maxWidth, RenderTextAlignment.Left);",
        "缓存命中率 98.7%，平均响应 3.2 ms，P99 尾延迟 11.8 ms，较昨日下降 6.4%。",
        "FAIL: retry 3/5 after System.Net.Sockets.SocketException (10061): Connection refused",
        "《性能测试》文档共 42 轮优化记录，覆盖 PNG、JPEG、GIF、WebP 等格式的编解码与绘制。",
    ];

    [Params(40)]
    public Int32 ParagraphCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _font = SystemFont();        _fonts = new RenderFontCollection(_font);
        _canvas = new RenderCanvas(ImageFrame.Create((Int32)MaxWidth, 720, PixelFormat.Rgba32));
        _paint = new RenderPaint { Color = ImageColor.FromRgb(32, 32, 32) };

        var sb = Pool.StringBuilder.Get();
        for (var i = 0; i < ParagraphCount; i++)
        {
            sb.Append(Lines[i % Lines.Length]);
            sb.Append('\n');
        }
        _layout = RenderTextLayout.Create(sb.ToString(), _fonts, MaxWidth);

        // 大字号对照：同样内容用 48px 排版，覆盖点阵收益更明显的场景
        var largeFont = new RenderFont(_font.Font, 48);
        _largeLayout = RenderTextLayout.Create(sb.ToString(), new RenderFontCollection(largeFont), 896);

        // Skia 对照：同一字体同一字号，用默认排版测量与绘制
        _skiaTypeface ??= SKTypeface.FromFamilyName("Microsoft YaHei") ?? SKTypeface.Default;
        _skiaFont = new SKFont(_skiaTypeface, _font.Size);
        _skiaPaint = new SKPaint { Color = new SKColor(32, 32, 32), IsAntialias = true };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _skiaPaint?.Dispose();
        _skiaFont?.Dispose();
        _canvas = null;
    }

    [Benchmark]
    public RenderTextLayout NewLife_Layout() => RenderTextLayout.Create(JoinText(), _fonts, MaxWidth);

    [Benchmark]
    public void NewLife_DrawLayout() => _canvas.DrawTextLayout(_layout, 0, 0, _paint);

    /// <summary>逐字形轮廓栅格化（FX-5 点阵直通的对照基准）</summary>
    /// <remarks>
    /// FX-5 曾尝试把字形按像素尺寸栅格化一次、之后逐行按覆盖率合成。实测大字号下反而慢约 27%
    /// （48px、40 段文本：10.5 ms 对 8.3 ms），原因是轮廓栅格化本身已足够快，逐行覆盖率整数混合更贵，
    /// 因此未接入。该基准保留用于将来引入 SIMD 覆盖率合成后复测。
    /// </remarks>
    [Benchmark]
    public void NewLife_DrawLargeContours()
    {
        _canvas.Clear(ImageColor.White);
        _canvas.Scale(1.0001f, 1.0001f);
        _canvas.DrawTextLayout(_largeLayout, 0, 0, _paint);
        _canvas.Scale(1f / 1.0001f, 1f / 1.0001f);
    }

    [Benchmark]
    public Single Skia_MeasureLayout()
    {
        var width = 0f;
        foreach (var line in Lines) width += _skiaFont.MeasureText(line, _skiaPaint);
        return width;
    }

    private static String _joined;
    private static String JoinText()
    {
        if (_joined != null) return _joined;

        var sb = Pool.StringBuilder.Get();
        for (var i = 0; i < 40; i++)
        {
            sb.Append(Lines[i % Lines.Length]);
            if (i < 39) sb.Append('\n');
        }
        return _joined = sb.ToString();
    }

    private static RenderFont SystemFont()
    {
        // TTC 集合与 CFF 轮廓目前解析不了，按“优先中文字体、再退到西文 TrueType”的顺序尝试
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var name in new[] { "msyh.ttf", "simhei.ttf", "arialuni.ttf", "simsunb.ttf", "arial.ttf" })
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;

            try
            {
                return RenderFont.FromFile(path, 14);
            }
            catch
            {
                // 该字体不是 glyf 轮廓，继续找下一个
            }
        }

        throw new InvalidOperationException("No TrueType outline font (glyf) found in the system font folder");
    }
}
