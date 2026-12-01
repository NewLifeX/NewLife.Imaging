using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Rendering;
using SkiaSharp;
using Xunit;

namespace XUnitTest;

/// <summary>渲染引擎与 SkiaSharp 的交叉测试</summary>
/// <remarks>
/// 同一场景分别在 <see cref="RenderCanvas"/> 与 SkiaSharp CPU 画布上绘制，按像素对比。
/// 纯色与矩形裁剪要求逐像素接近；抗锯齿边缘、渐变与旋转允许少量算法差异，用平均误差约束。
/// </remarks>
public class ImageRenderingSkiaTests
{
    #region 辅助
    private const Int32 Size = 64;

    private static Byte[] RenderNewLife(Action<RenderCanvas> draw)
    {
        var frame = ImageFrame.Create(Size, Size, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.White);
        draw(canvas);

        return frame.ToArray();
    }

    private static Byte[] RenderSkia(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(255, 255, 255, 255));
        draw(canvas);
        canvas.Flush();

        return bitmap.GetPixelSpan().ToArray();
    }

    private static (Int32 R, Int32 G, Int32 B) GetPixel(Byte[] pixels, Int32 x, Int32 y)
    {
        var offset = (y * Size + x) * 4;

        return (pixels[offset], pixels[offset + 1], pixels[offset + 2]);
    }

    private static void AssertPixel(Byte[] pixels, Int32 x, Int32 y, Int32 r, Int32 g, Int32 b, Int32 tolerance = 2)
    {
        var (pr, pg, pb) = GetPixel(pixels, x, y);
        Assert.InRange(pr, r - tolerance, r + tolerance);
        Assert.InRange(pg, g - tolerance, g + tolerance);
        Assert.InRange(pb, b - tolerance, b + tolerance);
    }

    private static Double MeanAbsError(Byte[] actual, Byte[] expected)
    {
        var total = 0L;
        for (var i = 0; i < actual.Length; i += 4)
        {
            total += Math.Abs(actual[i] - expected[i]);
            total += Math.Abs(actual[i + 1] - expected[i + 1]);
            total += Math.Abs(actual[i + 2] - expected[i + 2]);
        }

        return (Double)total / (actual.Length / 4 * 3);
    }

    private static void AssertMeanError(Byte[] actual, Byte[] expected, Double maxMeanError)
    {
        var error = MeanAbsError(actual, expected);
        Assert.True(error <= maxMeanError, $"Mean absolute error {error:F2} exceeds {maxMeanError:F2}");
    }

    private static Int32 CountInk(Byte[] pixels)
    {
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] < 128) count++;
        }

        return count;
    }
    #endregion

    #region 交叉测试
    public static IEnumerable<Object[]> BlendModes =>
    [
        [RenderBlendMode.SourceOver, SKBlendMode.SrcOver],
        [RenderBlendMode.Source, SKBlendMode.Src],
        [RenderBlendMode.Clear, SKBlendMode.Clear],
        [RenderBlendMode.SrcIn, SKBlendMode.SrcIn],
        [RenderBlendMode.SrcOut, SKBlendMode.SrcOut],
        [RenderBlendMode.SrcATop, SKBlendMode.SrcATop],
        [RenderBlendMode.Destination, SKBlendMode.Dst],
        [RenderBlendMode.DestIn, SKBlendMode.DstIn],
        [RenderBlendMode.DestOut, SKBlendMode.DstOut],
        [RenderBlendMode.DestATop, SKBlendMode.DstATop],
        [RenderBlendMode.DestOver, SKBlendMode.DstOver],
        [RenderBlendMode.Xor, SKBlendMode.Xor],
        [RenderBlendMode.Plus, SKBlendMode.Plus],
        [RenderBlendMode.Multiply, SKBlendMode.Multiply],
        [RenderBlendMode.Screen, SKBlendMode.Screen],
        [RenderBlendMode.Overlay, SKBlendMode.Overlay],
        [RenderBlendMode.Darken, SKBlendMode.Darken],
        [RenderBlendMode.Lighten, SKBlendMode.Lighten],
        [RenderBlendMode.ColorDodge, SKBlendMode.ColorDodge],
        [RenderBlendMode.ColorBurn, SKBlendMode.ColorBurn],
        [RenderBlendMode.HardLight, SKBlendMode.HardLight],
        [RenderBlendMode.SoftLight, SKBlendMode.SoftLight],
        [RenderBlendMode.Difference, SKBlendMode.Difference],
        [RenderBlendMode.Exclusion, SKBlendMode.Exclusion],
        [RenderBlendMode.Hue, SKBlendMode.Hue],
        [RenderBlendMode.Saturation, SKBlendMode.Saturation],
        [RenderBlendMode.Color, SKBlendMode.Color],
        [RenderBlendMode.Luminosity, SKBlendMode.Luminosity],
    ];

    [Theory]
    [MemberData(nameof(BlendModes))]
    [DisplayName("28 种混合模式与 SkiaSharp 对拍")]
    public void BlendModeMatchesSkia(RenderBlendMode mode, SKBlendMode skiaMode)
    {
        var background = ImageColor.FromRgb(40, 120, 200);
        var source = ImageColor.FromArgb(160, 200, 100, 50);

        var actual = RenderNewLife(canvas =>
        {
            canvas.Clear(background);
            canvas.FillRect(16, 16, 32, 32, new RenderPaint { Color = source, BlendMode = mode });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.Clear(new SKColor(40, 120, 200));
            using var paint = new SKPaint
            {
                Color = new SKColor(200, 100, 50, 160),
                IsAntialias = true,
                BlendMode = skiaMode,
            };
            canvas.DrawRect(SKRect.Create(16, 16, 32, 32), paint);
        });

        var (er, eg, eb) = GetPixel(expected, 32, 32);
        var tolerance = mode >= RenderBlendMode.Hue ? 12 : 6;
        AssertPixel(actual, 32, 32, er, eg, eb, tolerance);
        AssertMeanError(actual, expected, 4);
    }

    [Fact]
    [DisplayName("纯色矩形与 SkiaSharp 逐像素一致")]
    public void SolidRectMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillRect(10, 12, 30, 20, new RenderPaint { Color = ImageColor.FromRgb(200, 60, 40) }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint { Color = new SKColor(200, 60, 40), IsAntialias = true };
            canvas.DrawRect(SKRect.Create(10, 12, 30, 20), paint);
        });

        AssertPixel(actual, 20, 20, 200, 60, 40, 1);
        AssertPixel(actual, 9, 20, 255, 255, 255, 1);
        AssertPixel(actual, 41, 20, 255, 255, 255, 1);
        AssertMeanError(actual, expected, 0.5);
    }

    [Fact]
    [DisplayName("抗锯齿圆与 SkiaSharp 边缘平均误差受控")]
    public void AntiAliasedCircleCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillOval(32, 32, 20, 20, new RenderPaint { Color = ImageColor.FromRgb(30, 90, 220) }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint { Color = new SKColor(30, 90, 220), IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawCircle(32, 32, 20, paint);
        });

        AssertPixel(actual, 32, 32, 30, 90, 220, 1);
        AssertPixel(actual, 0, 0, 255, 255, 255, 1);
        AssertMeanError(actual, expected, 6);
    }

    [Fact]
    [DisplayName("带线宽描边与 SkiaSharp 形状一致")]
    public void StrokeLineCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.DrawLine(12, 32, 52, 32, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 8,
                StrokeCap = RenderLineCap.Round,
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 8,
                StrokeCap = SKStrokeCap.Round,
            };
            canvas.DrawLine(12, 32, 52, 32, paint);
        });

        AssertPixel(actual, 32, 32, 0, 0, 0, 1);

        // 圆头向两端各延伸半个线宽，端点外 2 像素仍有墨迹
        var (capR, capG, capB) = GetPixel(actual, 10, 32);
        Assert.True(capR < 60 && capG < 60 && capB < 60);
        AssertPixel(actual, 6, 32, 255, 255, 255, 2);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("线性渐变与 SkiaSharp 采样点接近")]
    public void LinearGradientCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillRect(0, 0, 64, 64, new RenderPaint
            {
                Shader = new LinearGradientShader(
                    new ImagePointF(0, 0),
                    new ImagePointF(64, 0),
                    [new(0, ImageColor.Red), new(1, ImageColor.Blue)]),
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(64, 0),
                    [SKColors.Red, SKColors.Blue],
                    [0f, 1f],
                    SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        AssertPixel(actual, 0, 32, 255, 0, 0, 10);
        AssertPixel(actual, 32, 32, 127, 0, 127, 12);
        AssertPixel(actual, 63, 32, 0, 0, 255, 10);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("正片叠底与 SkiaSharp 结果一致")]
    public void MultiplyBlendMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            canvas.Clear(ImageColor.FromRgb(0, 255, 255));
            canvas.FillRect(0, 0, 64, 64, new RenderPaint
            {
                Color = ImageColor.FromRgb(255, 255, 0),
                BlendMode = RenderBlendMode.Multiply,
            });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.Clear(new SKColor(0, 255, 255));
            using var paint = new SKPaint
            {
                Color = new SKColor(255, 255, 0),
                IsAntialias = true,
                BlendMode = SKBlendMode.Multiply,
            };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        AssertPixel(actual, 32, 32, 0, 255, 0, 2);
        AssertMeanError(actual, expected, 2);
    }

    [Fact]
    [DisplayName("矩形裁剪与 SkiaSharp 边界一致")]
    public void ClipRectMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            canvas.ClipRect(new ImageRectF(16, 16, 32, 32));
            canvas.FillRect(0, 0, 64, 64, new RenderPaint { Color = ImageColor.Red });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.ClipRect(SKRect.Create(16, 16, 32, 32));
            using var paint = new SKPaint { Color = SKColors.Red, IsAntialias = true };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        AssertPixel(actual, 32, 32, 255, 0, 0, 1);
        AssertPixel(actual, 8, 8, 255, 255, 255, 1);
        AssertPixel(actual, 56, 56, 255, 255, 255, 1);
        AssertMeanError(actual, expected, 0.5);
    }

    [Fact]
    [DisplayName("旋转矩形与 SkiaSharp 轮廓平均误差受控")]
    public void TransformedRectCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            canvas.Translate(32, 32);
            canvas.RotateDegrees(20);
            canvas.FillRect(-20, -10, 40, 20, new RenderPaint { Color = ImageColor.FromRgb(40, 160, 80) });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.Translate(32, 32);
            canvas.RotateDegrees(20);
            using var paint = new SKPaint { Color = new SKColor(40, 160, 80), IsAntialias = true };
            canvas.DrawRect(SKRect.Create(-20, -10, 40, 20), paint);
        });

        AssertPixel(actual, 32, 32, 40, 160, 80, 1);
        AssertPixel(actual, 2, 2, 255, 255, 255, 2);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("奇偶填充规则与 SkiaSharp 一致")]
    public void EvenOddFillMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            var path = new ImagePath();
            path.AddRectangle(10, 10, 30, 30);
            path.AddRectangle(25, 25, 30, 30);
            canvas.FillPath(path, new RenderPaint { Color = ImageColor.Blue }, ImageFillRule.EvenOdd);
        });

        var expected = RenderSkia(canvas =>
        {
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            path.AddRect(SKRect.Create(10, 10, 30, 30));
            path.AddRect(SKRect.Create(25, 25, 30, 30));
            using var paint = new SKPaint { Color = SKColors.Blue, IsAntialias = true };
            canvas.DrawPath(path, paint);
        });

        AssertPixel(actual, 15, 15, 0, 0, 255, 1);
        AssertPixel(actual, 30, 30, 255, 255, 255, 1);
        AssertPixel(actual, 45, 45, 0, 0, 255, 1);
        AssertMeanError(actual, expected, 4);
    }

    [Fact]
    [DisplayName("尖角拐角与 SkiaSharp 轮廓平均误差受控")]
    public void MiterJoinCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            var path = new ImagePath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            canvas.DrawPath(path, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = RenderLineJoin.Miter,
                MiterLimit = 10,
            });
        });

        var expected = RenderSkia(canvas =>
        {
            using var path = new SKPath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = SKStrokeJoin.Miter,
                StrokeMiter = 10,
            };
            canvas.DrawPath(path, paint);
        });

        AssertPixel(actual, 25, 30, 0, 0, 0, 2);
        AssertPixel(actual, 32, 30, 255, 255, 255, 2);
        AssertPixel(actual, 32, 10, 0, 0, 0, 8);
        AssertPixel(actual, 8, 8, 255, 255, 255, 2);
        AssertMeanError(actual, expected, 12);
    }

    [Fact]
    [DisplayName("虚线与 SkiaSharp 节奏一致")]
    public void DashPatternCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.DrawLine(8, 32, 56, 32, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 4,
                DashArray = [8, 4],
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 4,
                PathEffect = SKPathEffect.CreateDash([8f, 4f], 0f),
            };
            canvas.DrawLine(8, 32, 56, 32, paint);
        });

        AssertPixel(actual, 12, 32, 0, 0, 0, 2);
        AssertPixel(actual, 18, 32, 255, 255, 255, 2);
        AssertPixel(actual, 22, 32, 0, 0, 0, 2);
        AssertMeanError(actual, expected, 10);
    }

    [Fact]
    [DisplayName("径向渐变与 SkiaSharp 采样点接近")]
    public void RadialGradientCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillRect(0, 0, 64, 64, new RenderPaint
            {
                Shader = new RadialGradientShader(
                    new ImagePointF(32, 32),
                    24,
                    [new(0, ImageColor.White), new(1, ImageColor.Black)]),
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateRadialGradient(
                    new SKPoint(32, 32),
                    24,
                    [SKColors.White, SKColors.Black],
                    null,
                    SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        AssertPixel(actual, 32, 32, 255, 255, 255, 10);
        AssertPixel(actual, 32, 56, 0, 0, 0, 10);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("最近邻图片绘制与 SkiaSharp 象限一致")]
    public void DrawImageNearestMatchesSkia()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
        var sourceCanvas = new RenderCanvas(source);
        sourceCanvas.FillRect(0, 0, 1, 1, new RenderPaint { Color = ImageColor.Red });
        sourceCanvas.FillRect(1, 0, 1, 1, new RenderPaint { Color = ImageColor.Green });
        sourceCanvas.FillRect(0, 1, 1, 1, new RenderPaint { Color = ImageColor.Blue });
        sourceCanvas.FillRect(1, 1, 1, 1, new RenderPaint { Color = ImageColor.White });

        var actual = RenderNewLife(canvas =>
            canvas.DrawImage(source, new ImageRectF(0, 0, 64, 64), sampling: RenderSamplingMode.Nearest));

        var expected = RenderSkia(canvas =>
        {
            using var bitmap = new SKBitmap(new SKImageInfo(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var pixels = bitmap.GetPixelSpan();
            pixels[0] = 255; pixels[3] = 255;                 // 红
            pixels[5] = 255; pixels[7] = 255;                 // 绿
            pixels[10] = 255; pixels[11] = 255;               // 蓝
            pixels[12] = 255; pixels[13] = 255; pixels[14] = 255; pixels[15] = 255; // 白
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, SKRect.Create(0, 0, 64, 64), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        });

        AssertPixel(actual, 16, 16, 255, 0, 0, 2);
        AssertPixel(actual, 48, 16, 0, 255, 0, 2);
        AssertPixel(actual, 16, 48, 0, 0, 255, 2);
        AssertPixel(actual, 48, 48, 255, 255, 255, 2);
        AssertMeanError(actual, expected, 2);
    }

    [Fact]
    [DisplayName("Save/Restore 变换与裁剪与 SkiaSharp 一致")]
    public void SaveRestoreMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            canvas.Save();
            canvas.Translate(10, 6);
            canvas.RotateDegrees(15);
            canvas.ClipRect(new ImageRectF(0, 0, 30, 20));
            canvas.FillRect(0, 0, 30, 20, new RenderPaint { Color = ImageColor.FromRgb(20, 160, 80) });
            canvas.Restore();

            canvas.FillRect(44, 44, 12, 12, new RenderPaint { Color = ImageColor.Red });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.Save();
            canvas.Translate(10, 6);
            canvas.RotateDegrees(15);
            canvas.ClipRect(SKRect.Create(0, 0, 30, 20));
            using (var green = new SKPaint { Color = new SKColor(20, 160, 80), IsAntialias = true })
                canvas.DrawRect(SKRect.Create(0, 0, 30, 20), green);
            canvas.Restore();

            using var red = new SKPaint { Color = SKColors.Red, IsAntialias = true };
            canvas.DrawRect(SKRect.Create(44, 44, 12, 12), red);
        });

        AssertPixel(actual, 50, 50, 255, 0, 0, 2);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("文本绘制与 SkiaSharp 字形一致")]
    public void TextMatchesSkia()
    {
        var fontBytes = TestTrueTypeFont.Build();
        using var data = SKData.CreateCopy(fontBytes);
        using var typeface = SKTypeface.FromData(data);
        Assert.NotNull(typeface);

        var renderFont = new RenderFont(TrueTypeFont.Load(fontBytes), 32);
        var positions = new[] { 8f, 8 + 19.2f, 8 + 38.4f };
        var actual = RenderNewLife(canvas =>
        {
            for (var i = 0; i < positions.Length; i++)
                canvas.DrawText(((Char)('A' + i)).ToString(), positions[i], 40, renderFont, new RenderPaint { Color = ImageColor.Black });
        });

        var expected = RenderSkia(canvas =>
        {
            using var font = new SKFont(typeface, 32);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var i = 0; i < positions.Length; i++)
                canvas.DrawText(((Char)('A' + i)).ToString(), positions[i], 40, SKTextAlign.Left, font, paint);
        });

        Assert.True(CountInk(actual) > 100, $"NewLife 渲染结果缺少墨迹：{CountInk(actual)}");
        Assert.True(CountInk(expected) > 100, $"SkiaSharp 渲染结果缺少墨迹：{CountInk(expected)}");
        AssertMeanError(actual, expected, 20);
    }

    [Fact]
    [DisplayName("方头线帽与 SkiaSharp 延伸一致")]
    public void SquareCapMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.DrawLine(12, 32, 52, 32, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 8,
                StrokeCap = RenderLineCap.Square,
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 8,
                StrokeCap = SKStrokeCap.Square,
            };
            canvas.DrawLine(12, 32, 52, 32, paint);
        });

        AssertPixel(actual, 9, 32, 0, 0, 0, 12);
        AssertPixel(actual, 6, 32, 255, 255, 255, 2);
        AssertMeanError(actual, expected, 8);
    }

    [Fact]
    [DisplayName("圆角拐角与 SkiaSharp 轮廓一致")]
    public void RoundJoinCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            var path = new ImagePath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            canvas.DrawPath(path, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = RenderLineJoin.Round,
            });
        });

        var expected = RenderSkia(canvas =>
        {
            using var path = new SKPath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = SKStrokeJoin.Round,
            };
            canvas.DrawPath(path, paint);
        });

        AssertPixel(actual, 25, 30, 0, 0, 0, 2);
        AssertPixel(actual, 32, 13, 0, 0, 0, 30);
        AssertMeanError(actual, expected, 10);
    }

    [Fact]
    [DisplayName("斜切拐角与 SkiaSharp 轮廓一致")]
    public void BevelJoinCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            var path = new ImagePath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            canvas.DrawPath(path, new RenderPaint
            {
                Color = ImageColor.Black,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = RenderLineJoin.Bevel,
            });
        });

        var expected = RenderSkia(canvas =>
        {
            using var path = new SKPath();
            path.MoveTo(16, 48);
            path.LineTo(32, 16);
            path.LineTo(48, 48);
            using var paint = new SKPaint
            {
                Color = SKColors.Black,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 10,
                StrokeJoin = SKStrokeJoin.Bevel,
            };
            canvas.DrawPath(path, paint);
        });

        AssertPixel(actual, 32, 10, 255, 255, 255, 30);
        AssertMeanError(actual, expected, 10);
    }

    [Fact]
    [DisplayName("填充加描边与 SkiaSharp 结果一致")]
    public void FillAndStrokeMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.DrawRect(new ImageRectF(14, 14, 36, 36), new RenderPaint
            {
                Color = ImageColor.FromRgb(30, 90, 220),
                Style = RenderPaintStyle.FillAndStroke,
                StrokeWidth = 4,
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                Color = new SKColor(30, 90, 220),
                IsAntialias = true,
                Style = SKPaintStyle.StrokeAndFill,
                StrokeWidth = 4,
            };
            canvas.DrawRect(SKRect.Create(14, 14, 36, 36), paint);
        });

        AssertPixel(actual, 32, 32, 30, 90, 220, 2);
        AssertMeanError(actual, expected, 4);
    }

    [Fact]
    [DisplayName("画笔不透明度与 SkiaSharp 一致")]
    public void OpacityMatchesSkia()
    {
        var actual = RenderNewLife(canvas =>
        {
            canvas.Clear(ImageColor.Blue);
            canvas.FillRect(16, 16, 32, 32, new RenderPaint { Color = ImageColor.Red, Opacity = 0.5f });
        });

        var expected = RenderSkia(canvas =>
        {
            canvas.Clear(SKColors.Blue);
            using var paint = new SKPaint { Color = new SKColor(255, 0, 0, 128), IsAntialias = true };
            canvas.DrawRect(SKRect.Create(16, 16, 32, 32), paint);
        });

        var (er, eg, eb) = GetPixel(expected, 32, 32);
        AssertPixel(actual, 32, 32, er, eg, eb, 3);
        AssertMeanError(actual, expected, 3);
    }

    [Fact]
    [DisplayName("扫掠渐变与 SkiaSharp 采样点接近")]
    public void SweepGradientCloseToSkia()
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillRect(0, 0, 64, 64, new RenderPaint
            {
                Shader = new SweepGradientShader(
                    new ImagePointF(32, 32),
                    0,
                    360,
                    [new(0, ImageColor.Red), new(1.0 / 3, ImageColor.Green), new(2.0 / 3, ImageColor.Blue), new(1, ImageColor.Red)]),
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateSweepGradient(
                    new SKPoint(32, 32),
                    [SKColors.Red, new SKColor(0, 255, 0), SKColors.Blue, SKColors.Red],
                    [0f, 1f / 3, 2f / 3, 1f]),
            };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        var (er, eg, eb) = GetPixel(expected, 56, 32);
        AssertPixel(actual, 56, 32, er, eg, eb, 12);
        AssertMeanError(actual, expected, 10);
    }

    [Theory]
    [InlineData(RenderTileMode.Repeat, SKShaderTileMode.Repeat)]
    [InlineData(RenderTileMode.Mirror, SKShaderTileMode.Mirror)]
    [DisplayName("渐变平铺模式与 SkiaSharp 一致")]
    public void GradientTilingCloseToSkia(RenderTileMode mode, SKShaderTileMode skiaMode)
    {
        var actual = RenderNewLife(canvas =>
            canvas.FillRect(0, 0, 64, 64, new RenderPaint
            {
                Shader = new LinearGradientShader(
                    new ImagePointF(0, 0),
                    new ImagePointF(16, 0),
                    [new(0, ImageColor.Red), new(1, ImageColor.Blue)],
                    mode),
            }));

        var expected = RenderSkia(canvas =>
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(16, 0),
                    [SKColors.Red, SKColors.Blue],
                    [0f, 1f],
                    skiaMode),
            };
            canvas.DrawRect(SKRect.Create(0, 0, 64, 64), paint);
        });

        var (er, eg, eb) = GetPixel(expected, 16, 32);
        AssertPixel(actual, 16, 32, er, eg, eb, 12);
        AssertMeanError(actual, expected, 10);
    }

    [Fact]
    [DisplayName("双线性图片绘制与 SkiaSharp 接近")]
    public void DrawImageBilinearCloseToSkia()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
        var sourceCanvas = new RenderCanvas(source);
        sourceCanvas.FillRect(0, 0, 1, 1, new RenderPaint { Color = ImageColor.Red });
        sourceCanvas.FillRect(1, 0, 1, 1, new RenderPaint { Color = ImageColor.Green });
        sourceCanvas.FillRect(0, 1, 1, 1, new RenderPaint { Color = ImageColor.Blue });
        sourceCanvas.FillRect(1, 1, 1, 1, new RenderPaint { Color = ImageColor.White });

        var actual = RenderNewLife(canvas =>
            canvas.DrawImage(source, new ImageRectF(0, 0, 64, 64), sampling: RenderSamplingMode.Bilinear));

        var expected = RenderSkia(canvas =>
        {
            using var bitmap = new SKBitmap(new SKImageInfo(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var pixels = bitmap.GetPixelSpan();
            pixels[0] = 255; pixels[3] = 255;
            pixels[5] = 255; pixels[7] = 255;
            pixels[10] = 255; pixels[11] = 255;
            pixels[12] = 255; pixels[13] = 255; pixels[14] = 255; pixels[15] = 255;
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, SKRect.Create(0, 0, 64, 64), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        });

        var (er, eg, eb) = GetPixel(expected, 32, 32);
        AssertPixel(actual, 32, 32, er, eg, eb, 8);
        AssertMeanError(actual, expected, 5);
    }

    [Fact]
    [DisplayName("图片绘制不透明度与 SkiaSharp 一致")]
    public void DrawImageOpacityMatchesSkia()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
        new RenderCanvas(source).Clear(ImageColor.Red);

        var actual = RenderNewLife(canvas =>
            canvas.DrawImage(source, new ImageRectF(0, 0, 64, 64), new RenderPaint { Opacity = 0.5f }, RenderSamplingMode.Nearest));

        var expected = RenderSkia(canvas =>
        {
            using var bitmap = new SKBitmap(new SKImageInfo(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var pixels = bitmap.GetPixelSpan();
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
                pixels[i + 3] = 255;
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var paint = new SKPaint { Color = new SKColor(255, 255, 255, 128) };
            canvas.DrawImage(image, SKRect.Create(0, 0, 64, 64), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
        });

        var (er, eg, eb) = GetPixel(expected, 32, 32);
        AssertPixel(actual, 32, 32, er, eg, eb, 4);
        AssertMeanError(actual, expected, 4);
    }
    #endregion
}
