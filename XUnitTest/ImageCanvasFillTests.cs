using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>路径填充、填充规则与抗锯齿单元测试</summary>
public class ImageCanvasFillTests
{
    private static (ImageCanvas Canvas, ImageFrame Frame) CreateCanvas(Int32 width = 20, Int32 height = 20)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.White);

        return (canvas, frame);
    }

    [Fact]
    [DisplayName("填充矩形只影响内部像素")]
    public void FillRectanglePath()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(5, 5, 10, 10);

        canvas.FillPath(path, ImageColor.Red);

        Assert.Equal(ImageColor.Red, canvas.GetPixel(10, 10));
        Assert.Equal(ImageColor.White, canvas.GetPixel(2, 2));
        Assert.Equal(ImageColor.White, canvas.GetPixel(16, 16));
    }

    [Fact]
    [DisplayName("奇偶规则在同心矩形内部挖空")]
    public void EvenOddCreatesHole()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(2, 2, 16, 16);
        path.AddRectangle(6, 6, 8, 8);

        canvas.FillPath(path, ImageColor.Blue, ImageFillRule.EvenOdd);

        Assert.Equal(ImageColor.Blue, canvas.GetPixel(4, 4));
        Assert.Equal(ImageColor.White, canvas.GetPixel(10, 10));
    }

    [Fact]
    [DisplayName("非零规则下同向嵌套矩形保持实心")]
    public void NonZeroFillsSameDirectionNesting()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(2, 2, 16, 16);
        path.AddRectangle(6, 6, 8, 8);

        canvas.FillPath(path, ImageColor.Blue, ImageFillRule.NonZero);

        Assert.Equal(ImageColor.Blue, canvas.GetPixel(4, 4));
        Assert.Equal(ImageColor.Blue, canvas.GetPixel(10, 10));
    }

    [Fact]
    [DisplayName("非零规则下反向嵌套矩形形成孔洞")]
    public void NonZeroOppositeDirectionCreatesHole()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(2, 2, 16, 16);
        path.MoveTo(6, 6);
        path.LineTo(6, 14);
        path.LineTo(14, 14);
        path.LineTo(14, 6);
        path.Close();

        canvas.FillPath(path, ImageColor.Blue, ImageFillRule.NonZero);

        Assert.Equal(ImageColor.Blue, canvas.GetPixel(4, 4));
        Assert.Equal(ImageColor.White, canvas.GetPixel(10, 10));
    }

    [Fact]
    [DisplayName("斜边产生介于前景与背景之间的抗锯齿像素")]
    public void DiagonalEdgeIsAntiAliased()
    {
        var (canvas, _) = CreateCanvas(12, 12);
        var path = new ImagePath();
        path.MoveTo(0, 0);
        path.LineTo(12, 0);
        path.LineTo(0, 12);
        path.Close();

        canvas.FillPath(path, ImageColor.Black);

        // 斜边经过像素 (6,5) 的局部区域，覆盖率应处于 0 与 1 之间
        var edge = canvas.GetPixel(6, 5);
        Assert.InRange(edge.R, 1, 254);
    }

    [Fact]
    [DisplayName("仿射变换缩放并平移填充区域")]
    public void TransformScalesAndTranslates()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(0, 0, 4, 4);

        canvas.FillPath(path, ImageMatrix.CreateScale(2, 2).Multiply(ImageMatrix.CreateTranslation(2, 2)), ImageColor.Green);

        Assert.Equal(ImageColor.Green, canvas.GetPixel(6, 6));
        Assert.Equal(ImageColor.White, canvas.GetPixel(1, 1));
        Assert.Equal(ImageColor.White, canvas.GetPixel(12, 12));
    }

    [Fact]
    [DisplayName("裁剪区限制填充范围")]
    public void ClipRestrictsFill()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(0, 0, 20, 20);

        canvas.SetClip(0, 0, 5, 5);
        canvas.FillPath(path, ImageColor.Red);

        Assert.Equal(ImageColor.Red, canvas.GetPixel(3, 3));
        Assert.Equal(ImageColor.White, canvas.GetPixel(7, 7));
    }

    [Fact]
    [DisplayName("线性渐变按路径包围盒水平过渡")]
    public void GradientFillVariesAcrossBounds()
    {
        var (canvas, _) = CreateCanvas();
        var path = new ImagePath();
        path.AddRectangle(0, 0, 20, 20);

        canvas.FillPath(path, [new ImageGradientStop(0, ImageColor.Black), new ImageGradientStop(1, ImageColor.White)], false);

        var left = canvas.GetPixel(0, 10);
        var right = canvas.GetPixel(19, 10);
        Assert.True(right.R > left.R + 100);
    }

    [Fact]
    [DisplayName("贝塞尔曲线绘制出可见像素")]
    public void DrawBezierProducesPixels()
    {
        var (canvas, frame) = CreateCanvas(20, 20);

        canvas.DrawBezier(1, 18, 10, 0, 19, 18, ImageColor.Black);

        var changed = 0;
        for (var i = 0; i < frame.Data.Length; i += 3)
        {
            if (frame.Data.Span[i] < 200) changed++;
        }
        Assert.True(changed > 5);
    }

    [Fact]
    [DisplayName("DrawPath_对角折线_写入抗锯齿像素")]
    public void DrawPathDiagonalDrawsCoverage()
    {
        var (canvas, _) = CreateCanvas(8, 8);
        canvas.Clear(ImageColor.Black);

        var path = new ImagePath();
        path.MoveTo(1, 1);
        path.LineTo(6, 6);
        canvas.DrawPath(path, ImageColor.White);

        Assert.True(canvas.GetPixel(1, 1).R > 0);
        Assert.True(canvas.GetPixel(3, 3).R > 0);
        Assert.True(canvas.GetPixel(6, 6).R > 0);
        Assert.Equal(0, canvas.GetPixel(1, 6).R);
    }

    [Fact]
    [DisplayName("DrawPath_受裁剪区约束")]
    public void DrawPathRespectsClip()
    {
        var (canvas, _) = CreateCanvas(8, 8);
        canvas.Clear(ImageColor.Black);
        canvas.SetClip(0, 0, 4, 4);

        var path = new ImagePath();
        path.MoveTo(1, 1);
        path.LineTo(6, 6);
        canvas.DrawPath(path, ImageColor.White);

        Assert.True(canvas.GetPixel(2, 2).R > 0);
        Assert.Equal(0, canvas.GetPixel(6, 6).R);
    }
}
