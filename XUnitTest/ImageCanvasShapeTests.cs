using System;
using System.ComponentModel;
using System.Linq;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>圆、椭圆、多边形与渐变填充测试</summary>
public class ImageCanvasShapeTests
{
    private static ImageCanvas CreateCanvas(Int32 width = 32, Int32 height = 32, PixelFormat format = PixelFormat.Rgb24)
    {
        var frame = TestImages.CreateSolid(width, height, format, 0, 0, 0);

        return new ImageCanvas(frame);
    }

    private static Boolean HasColor(ImageCanvas canvas, Byte r, Byte g, Byte b)
    {
        var pixels = canvas.Frame.GetPixelSpan();
        var bytes = canvas.Frame.Format.GetBytesPerPixel();
        for (var i = 0; i + bytes <= pixels.Length; i += bytes)
        {
            if (pixels[i] == r && pixels[i + 1] == g && pixels[i + 2] == b) return true;
        }

        return false;
    }

    #region 圆与椭圆
    [Fact]
    [DisplayName("DrawCircle_圆心与四端有点_中心不留")]
    public void DrawCircle_DrawsOutlineOnly()
    {
        var canvas = CreateCanvas(32, 32);

        canvas.DrawCircle(16, 16, 10, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(16 + 10, 16).R);
        Assert.Equal(255, canvas.GetPixel(16, 16 - 10).R);
        Assert.Equal(0, canvas.GetPixel(16, 16).R);
    }

    [Fact]
    [DisplayName("FillCircle_圆心与内部被填充")]
    public void FillCircle_FillsInterior()
    {
        var canvas = CreateCanvas(32, 32);

        canvas.FillCircle(16, 16, 8, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(16, 16).R);
        Assert.Equal(255, canvas.GetPixel(20, 16).R);
        Assert.Equal(0, canvas.GetPixel(16 + 9, 16).R);
    }

    [Fact]
    [DisplayName("DrawEllipse_长短轴端点被绘制")]
    public void DrawEllipse_DrawsExtremes()
    {
        var canvas = CreateCanvas(40, 40);

        canvas.DrawEllipse(20, 20, 15, 8, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(20 + 15, 20).R);
        Assert.Equal(255, canvas.GetPixel(20, 20 - 8).R);
        Assert.Equal(0, canvas.GetPixel(20, 20).R);
    }

    [Fact]
    [DisplayName("FillEllipse_水平范围大于垂直范围")]
    public void FillEllipse_FillsWideArea()
    {
        var canvas = CreateCanvas(40, 40);

        canvas.FillEllipse(20, 20, 15, 6, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(20, 20).R);
        Assert.Equal(255, canvas.GetPixel(20 + 12, 20).R);
        Assert.Equal(0, canvas.GetPixel(20, 20 + 8).R);
    }

    [Fact]
    [DisplayName("DrawCircle_负半径_不绘制")]
    public void DrawCircle_NegativeRadius_Noop()
    {
        var canvas = CreateCanvas(8, 8);

        canvas.DrawCircle(4, 4, -3, ImageColor.White);

        Assert.False(HasColor(canvas, 255, 255, 255));
    }
    #endregion

    #region 多边形
    [Fact]
    [DisplayName("DrawPolygon_三角形三条边被绘制")]
    public void DrawPolygon_DrawsEdges()
    {
        var canvas = CreateCanvas(32, 32);

        canvas.DrawPolygon([new ImagePoint(4, 4), new ImagePoint(28, 4), new ImagePoint(16, 28)], ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(16, 4).R);
        Assert.Equal(255, canvas.GetPixel(16, 28).R);
        Assert.Equal(0, canvas.GetPixel(16, 16).R);
    }

    [Fact]
    [DisplayName("FillPolygon_内部填充且外部为空")]
    public void FillPolygon_FillsInterior()
    {
        var canvas = CreateCanvas(32, 32);

        canvas.FillPolygon([new ImagePoint(4, 4), new ImagePoint(28, 4), new ImagePoint(28, 28), new ImagePoint(4, 28)], ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(16, 16).R);
        Assert.Equal(255, canvas.GetPixel(5, 5).R);
        Assert.Equal(0, canvas.GetPixel(2, 2).R);
    }

    [Fact]
    [DisplayName("FillPolygon_凹多边形_凹口不填充")]
    public void FillPolygon_Concave_LeavesNotch()
    {
        var canvas = CreateCanvas(32, 32);

        // U 形：中间上方留空
        canvas.FillPolygon(
        [
            new ImagePoint(4, 4), new ImagePoint(10, 4), new ImagePoint(10, 24),
            new ImagePoint(22, 24), new ImagePoint(22, 4), new ImagePoint(28, 4),
            new ImagePoint(28, 28), new ImagePoint(4, 28),
        ], ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(6, 26).R);
        Assert.Equal(255, canvas.GetPixel(26, 26).R);
        Assert.Equal(0, canvas.GetPixel(16, 10).R);
    }

    [Fact]
    [DisplayName("FillPolygon_顶点不足_忽略")]
    public void FillPolygon_TooFewPoints_Noop()
    {
        var canvas = CreateCanvas(8, 8);

        canvas.FillPolygon([new ImagePoint(1, 1), new ImagePoint(6, 1)], ImageColor.White);

        Assert.False(HasColor(canvas, 255, 255, 255));
    }
    #endregion

    #region 渐变
    [Fact]
    [DisplayName("FillLinearGradient_水平_两端为起止色")]
    public void FillLinearGradient_Horizontal_Interpolates()
    {
        var canvas = CreateCanvas(16, 4);

        canvas.FillLinearGradient(0, 0, 16, 4, ImageColor.Black, ImageColor.White);

        Assert.True(canvas.GetPixel(0, 1).R < 40);
        Assert.True(canvas.GetPixel(8, 1).R > 100);
        Assert.True(canvas.GetPixel(15, 1).R > 210);
    }

    [Fact]
    [DisplayName("FillLinearGradient_垂直_每行颜色一致")]
    public void FillLinearGradient_Vertical_SameWithinRow()
    {
        var canvas = CreateCanvas(8, 16);

        canvas.FillLinearGradient(0, 0, 8, 16, ImageColor.Black, ImageColor.White, true);

        var first = canvas.GetPixel(0, 0).R;
        var last = canvas.GetPixel(0, 15).R;
        Assert.True(last > first);
        for (var x = 0; x < 8; x++) Assert.Equal(canvas.GetPixel(x, 5).R, canvas.GetPixel(0, 5).R);
    }

    [Fact]
    [DisplayName("FillLinearGradient_多色标_中段取中间色")]
    public void FillLinearGradient_MultiStop_HitsMiddleColor()
    {
        var canvas = CreateCanvas(21, 2);

        canvas.FillLinearGradient(0, 0, 21, 2,
        [
            new ImageGradientStop(0, ImageColor.FromRgb(255, 0, 0)),
            new ImageGradientStop(0.5, ImageColor.FromRgb(0, 255, 0)),
            new ImageGradientStop(1, ImageColor.FromRgb(0, 0, 255)),
        ]);

        var middle = canvas.GetPixel(10, 0);
        Assert.True(middle.G > 200);
        Assert.True(middle.R < 40);
    }

    [Fact]
    [DisplayName("FillRadialGradient_圆心与边缘颜色不同_外部保持不变")]
    public void FillRadialGradient_InterpolatesByDistance()
    {
        var canvas = CreateCanvas(32, 32);

        canvas.FillRadialGradient(16, 16, 10, ImageColor.White, ImageColor.FromRgb(0, 0, 255));

        Assert.True(canvas.GetPixel(16, 16).R > 230);
        Assert.True(canvas.GetPixel(16 + 9, 16).B > 200);
        Assert.Equal(0, canvas.GetPixel(0, 0).B);
    }

    [Fact]
    [DisplayName("FillLinearGradient_色标为空_抛出异常")]
    public void FillLinearGradient_EmptyStops_Throws()
    {
        var canvas = CreateCanvas(8, 8);

        Assert.Throws<ArgumentException>(() => canvas.FillLinearGradient(0, 0, 8, 8, []));
    }
    #endregion
}
