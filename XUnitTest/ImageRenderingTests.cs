using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>渲染引擎核心、着色器、混合模式与图片绘制单元测试</summary>
public class ImageRenderingTests
{
    #region 辅助
    private static ImageColor Pixel(ImageFrame frame, Int32 x, Int32 y) => new ImageCanvas(frame).GetPixel(x, y);

    private static void AssertColor(ImageColor expected, ImageColor actual, Int32 tolerance = 2)
    {
        Assert.InRange(actual.R, expected.R - tolerance, expected.R + tolerance);
        Assert.InRange(actual.G, expected.G - tolerance, expected.G + tolerance);
        Assert.InRange(actual.B, expected.B - tolerance, expected.B + tolerance);
    }

    private static ImageFrame CreateWhite(Int32 width, Int32 height) 
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(ImageColor.White);

        return frame;
    }
    #endregion

    #region 清空与填充
    [Fact]
    [DisplayName("清空画布写入指定颜色")]
    public void ClearWritesAllPixels()
    {
        var frame = ImageFrame.Create(5, 4, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(ImageColor.Blue);

        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 5; x++)
                AssertColor(ImageColor.Blue, Pixel(frame, x, y));
        }
    }

    [Fact]
    [DisplayName("整数矩形填充精确覆盖目标像素")]
    public void FillRectIntegerCoversExactPixels()
    {
        var frame = CreateWhite(8, 8);
        var canvas = new RenderCanvas(frame);

        canvas.FillRect(2, 3, 3, 2, new RenderPaint { Color = ImageColor.Red });

        AssertColor(ImageColor.Red, Pixel(frame, 2, 3));
        AssertColor(ImageColor.Red, Pixel(frame, 4, 4));
        AssertColor(ImageColor.White, Pixel(frame, 1, 3));
        AssertColor(ImageColor.White, Pixel(frame, 5, 3));
        AssertColor(ImageColor.White, Pixel(frame, 2, 2));
        AssertColor(ImageColor.White, Pixel(frame, 2, 5));
    }

    [Fact]
    [DisplayName("小数矩形边缘产生抗锯齿覆盖")]
    public void FillRectFractionalAntiAliases()
    {
        var frame = CreateWhite(8, 8);
        var canvas = new RenderCanvas(frame);

        canvas.FillRect(2.5f, 2.5f, 2, 2, new RenderPaint { Color = ImageColor.Red });

        // 左上角像素覆盖 1/4，红色与白色按 25% 混合
        var corner = Pixel(frame, 2, 2);
        Assert.Equal(255, corner.R);
        Assert.InRange(corner.G, 185, 198);
        Assert.InRange(corner.B, 185, 198);

        AssertColor(ImageColor.Red, Pixel(frame, 3, 3));
    }

    [Fact]
    [DisplayName("关闭抗锯齿后边缘按阈值取整")]
    public void AntiAliasOffSnapsCoverage()
    {
        var frame = CreateWhite(8, 8);
        var canvas = new RenderCanvas(frame);

        canvas.FillRect(2.25f, 2, 2, 2, new RenderPaint { Color = ImageColor.Red, AntiAlias = false });

        // 左侧像素覆盖 75% 高于阈值保留，右侧边缘像素覆盖 25% 被丢弃
        AssertColor(ImageColor.Red, Pixel(frame, 2, 2));
        AssertColor(ImageColor.White, Pixel(frame, 4, 2));
    }
    #endregion

    #region 描边
    [Fact]
    [DisplayName("线宽生效并保持内部不透明")]
    public void StrokeWidthChangesThickness()
    {
        var frame = CreateWhite(24, 16);
        var canvas = new RenderCanvas(frame);
        var paint = new RenderPaint { Color = ImageColor.Red, Style = RenderPaintStyle.Stroke, StrokeWidth = 4 };

        canvas.DrawLine(1, 8, 20, 8, paint);

        AssertColor(ImageColor.Red, Pixel(frame, 10, 6));
        AssertColor(ImageColor.Red, Pixel(frame, 10, 9));
        AssertColor(ImageColor.White, Pixel(frame, 10, 5));
        AssertColor(ImageColor.White, Pixel(frame, 10, 10));
    }

    [Fact]
    [DisplayName("方头线帽向端点外延伸半个线宽")]
    public void SquareCapExtendsBeyondEndpoint()
    {
        var butt = CreateWhite(20, 16);
        new RenderCanvas(butt).DrawLine(5, 8, 15, 8, new RenderPaint
        {
            Color = ImageColor.Red,
            Style = RenderPaintStyle.Stroke,
            StrokeWidth = 4,
            StrokeCap = RenderLineCap.Butt,
        });

        var square = CreateWhite(20, 16);
        new RenderCanvas(square).DrawLine(5, 8, 15, 8, new RenderPaint
        {
            Color = ImageColor.Red,
            Style = RenderPaintStyle.Stroke,
            StrokeWidth = 4,
            StrokeCap = RenderLineCap.Square,
        });

        AssertColor(ImageColor.White, Pixel(butt, 3, 8));
        AssertColor(ImageColor.Red, Pixel(square, 3, 8));
        AssertColor(ImageColor.Red, Pixel(square, 16, 8));
    }

    [Fact]
    [DisplayName("填充加描边按先填充后描边绘制")]
    public void FillAndStrokeDrawsBoth()
    {
        var frame = CreateWhite(20, 20);
        var canvas = new RenderCanvas(frame);
        var path = new ImagePath();
        path.AddRectangle(5, 5, 10, 10);

        canvas.DrawPath(path, new RenderPaint
        {
            Color = ImageColor.Blue,
            Style = RenderPaintStyle.FillAndStroke,
            StrokeWidth = 2,
        });

        AssertColor(ImageColor.Blue, Pixel(frame, 10, 10));
        AssertColor(ImageColor.Blue, Pixel(frame, 5, 10));
        AssertColor(ImageColor.White, Pixel(frame, 2, 2));
    }
    #endregion

    #region 状态栈与裁剪
    [Fact]
    [DisplayName("Save/Restore 恢复变换")]
    public void SaveRestoreRestoresTransform()
    {
        var frame = CreateWhite(20, 20);
        var canvas = new RenderCanvas(frame);
        var paint = new RenderPaint { Color = ImageColor.Red };

        canvas.Save();
        canvas.Translate(10, 0);
        canvas.FillRect(0, 0, 2, 2, paint);
        canvas.Restore();

        canvas.FillRect(0, 0, 2, 2, paint);

        AssertColor(ImageColor.Red, Pixel(frame, 10, 0));
        AssertColor(ImageColor.Red, Pixel(frame, 0, 0));
        AssertColor(ImageColor.White, Pixel(frame, 5, 5));
        Assert.Equal(0, canvas.SaveCount);
    }

    [Fact]
    [DisplayName("矩形裁剪限制绘制范围")]
    public void ClipRectLimitsDrawing()
    {
        var frame = CreateWhite(16, 16);
        var canvas = new RenderCanvas(frame);

        canvas.ClipRect(new ImageRectF(4, 4, 4, 4));
        canvas.FillRect(0, 0, 16, 16, new RenderPaint { Color = ImageColor.Red });

        AssertColor(ImageColor.Red, Pixel(frame, 5, 5));
        AssertColor(ImageColor.White, Pixel(frame, 3, 5));
        AssertColor(ImageColor.White, Pixel(frame, 8, 5));
    }

    [Fact]
    [DisplayName("路径裁剪支持圆形蒙版")]
    public void ClipPathLimitsDrawing()
    {
        var frame = CreateWhite(16, 16);
        var canvas = new RenderCanvas(frame);
        var clip = new ImagePath();
        clip.AddEllipse(8, 8, 4, 4);

        canvas.ClipPath(clip);
        canvas.FillRect(0, 0, 16, 16, new RenderPaint { Color = ImageColor.Red });

        AssertColor(ImageColor.Red, Pixel(frame, 8, 8));
        AssertColor(ImageColor.White, Pixel(frame, 1, 1));
    }

    [Fact]
    [DisplayName("Save/Restore 同时恢复裁剪区")]
    public void SaveRestoreRestoresClip()
    {
        var frame = CreateWhite(16, 16);
        var canvas = new RenderCanvas(frame);

        canvas.Save();
        canvas.ClipRect(new ImageRectF(0, 0, 4, 4));
        canvas.FillRect(0, 0, 16, 16, new RenderPaint { Color = ImageColor.Red });
        canvas.Restore();

        canvas.FillRect(0, 0, 16, 16, new RenderPaint { Color = ImageColor.Blue });

        AssertColor(ImageColor.Blue, Pixel(frame, 8, 8));
    }

    [Fact]
    [DisplayName("轴对齐缩放后矩形填充走专用路径")]
    public void FillRectWithScaleUsesAxisAlignedPath()
    {
        var frame = CreateWhite(20, 20);
        var canvas = new RenderCanvas(frame);
        canvas.Translate(4, 4);
        canvas.Scale(2, 2);

        canvas.FillRect(1, 1, 2, 2, new RenderPaint { Color = ImageColor.Red });

        // 用户空间 (1,1)-(3,3) 映射到设备空间 (6,6)-(10,10)
        AssertColor(ImageColor.Red, Pixel(frame, 6, 6));
        AssertColor(ImageColor.Red, Pixel(frame, 9, 9));
        AssertColor(ImageColor.White, Pixel(frame, 5, 6));
        AssertColor(ImageColor.White, Pixel(frame, 10, 6));
    }

    [Fact]
    [DisplayName("负缩放矩形填充保持方向正确")]
    public void FillRectNegativeScale()
    {
        var frame = CreateWhite(20, 20);
        var canvas = new RenderCanvas(frame);
        canvas.Translate(10, 0);
        canvas.Scale(-1, 1);

        canvas.FillRect(2, 2, 4, 4, new RenderPaint { Color = ImageColor.Red });

        // X 轴镜像后落在设备空间 (4,2)-(8,6)
        AssertColor(ImageColor.Red, Pixel(frame, 7, 3));
        AssertColor(ImageColor.White, Pixel(frame, 9, 3));
    }

    [Fact]
    [DisplayName("非零与奇偶规则对重叠区域结果不同")]
    public void FillRuleChangesOverlap()
    {
        var path = new ImagePath();
        path.AddRectangle(2, 2, 8, 8);
        path.AddRectangle(5, 5, 8, 8);

        var nonZero = CreateWhite(16, 16);
        new RenderCanvas(nonZero).FillPath(path, new RenderPaint { Color = ImageColor.Red }, ImageFillRule.NonZero);

        var evenOdd = CreateWhite(16, 16);
        new RenderCanvas(evenOdd).FillPath(path, new RenderPaint { Color = ImageColor.Red }, ImageFillRule.EvenOdd);

        AssertColor(ImageColor.Red, Pixel(nonZero, 7, 7));
        AssertColor(ImageColor.White, Pixel(evenOdd, 7, 7));
        AssertColor(ImageColor.Red, Pixel(evenOdd, 3, 3));
        AssertColor(ImageColor.Red, Pixel(evenOdd, 12, 12));
    }
    #endregion

    #region 渐变与混合
    [Fact]
    [DisplayName("线性渐变沿起点到终点插值")]
    public void LinearGradientInterpolates()
    {
        var frame = ImageFrame.Create(100, 1, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        var shader = new LinearGradientShader(
            new ImagePointF(0, 0),
            new ImagePointF(100, 0),
            [new(0, ImageColor.Red), new(1, ImageColor.Blue)]);

        canvas.FillRect(0, 0, 100, 1, new RenderPaint { Shader = shader });

        var left = Pixel(frame, 0, 0);
        var middle = Pixel(frame, 50, 0);
        var right = Pixel(frame, 99, 0);

        Assert.True(left.R > 245 && left.B < 10);
        Assert.InRange(middle.R, 120, 135);
        Assert.InRange(middle.B, 120, 135);
        Assert.True(right.B > 245 && right.R < 10);
    }

    [Fact]
    [DisplayName("径向渐变按半径插值")]
    public void RadialGradientInterpolates()
    {
        var frame = ImageFrame.Create(21, 21, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        var shader = new RadialGradientShader(
            new ImagePointF(10, 10),
            10,
            [new(0, ImageColor.White), new(1, ImageColor.Black)]);

        canvas.FillRect(0, 0, 21, 21, new RenderPaint { Shader = shader });

        var center = Pixel(frame, 10, 10);
        var edge = Pixel(frame, 20, 10);

        Assert.True(center.R > 230);
        Assert.True(edge.R < 20);
    }

    [Fact]
    [DisplayName("正片叠底按通道相乘")]
    public void MultiplyBlendsChannels()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.FromRgb(0, 255, 255));

        canvas.FillRect(0, 0, 1, 1, new RenderPaint { Color = ImageColor.FromRgb(255, 255, 0), BlendMode = RenderBlendMode.Multiply });

        AssertColor(ImageColor.FromRgb(0, 255, 0), Pixel(frame, 0, 0));
    }

    [Fact]
    [DisplayName("滤色提亮暗部")]
    public void ScreenBlendsChannels()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.FromRgb(0, 0, 255));

        canvas.FillRect(0, 0, 1, 1, new RenderPaint { Color = ImageColor.FromRgb(0, 0, 255), BlendMode = RenderBlendMode.Screen });

        AssertColor(ImageColor.FromRgb(0, 0, 255), Pixel(frame, 0, 0));
    }

    [Fact]
    [DisplayName("Plus 模式按钳制后的 Alpha 还原颜色")]
    public void PlusBlendsPremultipliedAndClampsAlpha()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.Blue);

        // 半透明红叠加到不透明蓝：预乘相加后 Alpha 钳制到 1，颜色按直通还原为 (128,0,255)
        canvas.FillRect(0, 0, 1, 1, new RenderPaint
        {
            Color = ImageColor.FromArgb(128, 255, 0, 0),
            BlendMode = RenderBlendMode.Plus,
        });

        AssertColor(ImageColor.FromRgb(128, 0, 255), Pixel(frame, 0, 0), 2);
    }
    #endregion

    #region 图片绘制
    [Fact]
    [DisplayName("渲染结果可直接编码为 PNG")]
    public void RenderCanvasOutputsPng()
    {
        var frame = ImageFrame.Create(64, 48, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.White);

        var path = new ImagePath();
        path.AddEllipse(32, 24, 20, 12);
        canvas.DrawPath(path, new RenderPaint
        {
            Shader = new LinearGradientShader(
                new ImagePointF(12, 12),
                new ImagePointF(52, 36),
                [new(0, ImageColor.Red), new(1, ImageColor.Blue)]),
            Style = RenderPaintStyle.FillAndStroke,
            StrokeWidth = 2,
        });

        var png = ImageCodecs.Encode(frame, "png");
        var decoded = new PngCodec().Decode(png);

        Assert.Equal(64, decoded.Width);
        Assert.Equal(48, decoded.Height);
    }

    [Fact]
    [DisplayName("最近邻缩放绘制按象限展开")]
    public void DrawImageNearestScales()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
        var sourceCanvas = new RenderCanvas(source);
        sourceCanvas.FillRect(0, 0, 1, 1, new RenderPaint { Color = ImageColor.Red });
        sourceCanvas.FillRect(1, 0, 1, 1, new RenderPaint { Color = ImageColor.Green });
        sourceCanvas.FillRect(0, 1, 1, 1, new RenderPaint { Color = ImageColor.Blue });
        sourceCanvas.FillRect(1, 1, 1, 1, new RenderPaint { Color = ImageColor.White });

        var frame = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
        new RenderCanvas(frame).DrawImage(source, new ImageRectF(0, 0, 8, 8), sampling: RenderSamplingMode.Nearest);

        AssertColor(ImageColor.Red, Pixel(frame, 1, 1));
        AssertColor(ImageColor.Green, Pixel(frame, 6, 1));
        AssertColor(ImageColor.Blue, Pixel(frame, 1, 6));
        AssertColor(ImageColor.White, Pixel(frame, 6, 6));
    }

    [Fact]
    [DisplayName("画笔不透明度作用于图片绘制")]
    public void DrawImageRespectsOpacity()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
        new RenderCanvas(source).Clear(ImageColor.Red);

        var frame = CreateWhite(4, 4);
        new RenderCanvas(frame).DrawImage(source, new ImageRectF(0, 0, 4, 4), new RenderPaint { Opacity = 0.5f }, RenderSamplingMode.Nearest);

        var pixel = Pixel(frame, 2, 2);
        Assert.InRange(pixel.R, 250, 255);
        Assert.InRange(pixel.G, 120, 135);
    }
    #endregion
}
