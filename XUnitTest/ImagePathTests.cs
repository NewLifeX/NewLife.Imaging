using System.ComponentModel;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>矢量路径、折线化与仿射矩阵单元测试</summary>
public class ImagePathTests
{
    [Fact]
    [DisplayName("矩形路径折线化为四个顶点")]
    public void RectangleFlattensToFourPoints()
    {
        var path = new ImagePath();
        path.AddRectangle(1, 2, 10, 20);

        var contours = path.FlattenContours();

        Assert.Single(contours);
        Assert.Equal(4, contours[0].Length);
        Assert.Equal(new ImagePointF(1, 2), contours[0][0]);
        Assert.Equal(new ImagePointF(11, 22), contours[0][2]);
    }

    [Fact]
    [DisplayName("三次贝塞尔端点准确且容差越小顶点越多")]
    public void CubicFlattenRespectsTolerance()
    {
        var path = new ImagePath();
        path.MoveTo(0, 0);
        path.CubicTo(0, 100, 100, 100, 100, 0);

        var coarse = path.FlattenContours(4)[0];
        var fine = path.FlattenContours(0.1f)[0];

        Assert.Equal(new ImagePointF(0, 0), coarse[0]);
        Assert.Equal(new ImagePointF(100, 0), coarse[coarse.Length - 1]);
        Assert.True(fine.Length > coarse.Length);
    }

    [Fact]
    [DisplayName("仿射变换同时作用于控制点与端点")]
    public void TransformAppliesToControlPoints()
    {
        var path = new ImagePath();
        path.AddRectangle(0, 0, 10, 10);

        var bounds = path.GetBounds(ImageMatrix.CreateScale(2, 2).Multiply(ImageMatrix.CreateTranslation(5, 7)));

        Assert.Equal(5, bounds.X, 3);
        Assert.Equal(7, bounds.Y, 3);
        Assert.Equal(20, bounds.Width, 3);
        Assert.Equal(20, bounds.Height, 3);
    }

    [Fact]
    [DisplayName("逆矩阵还原变换前坐标")]
    public void InvertRestoresPoint()
    {
        var matrix = ImageMatrix.CreateRotationDegrees(30).Multiply(ImageMatrix.CreateScale(2, 3)).Multiply(ImageMatrix.CreateTranslation(10, 20));
        Assert.True(matrix.TryInvert(out var inverse));

        matrix.TransformPoint(4, 5, out var x, out var y);
        inverse.TransformPoint(x, y, out var restoredX, out var restoredY);

        Assert.Equal(4, restoredX, 4);
        Assert.Equal(5, restoredY, 4);
    }

    [Fact]
    [DisplayName("错切矩阵按 Y 偏移 X 并可求逆还原")]
    public void CreateSkew_ShouldTransformAndInvert()
    {
        var skew = ImageMatrix.CreateSkew(MathF.PI / 4, 0);
        skew.TransformPoint(0, 2, out var x, out var y);

        Assert.Equal(2, x, 3);
        Assert.Equal(2, y, 3);
        Assert.True(skew.TryInvert(out var inverse));
        inverse.TransformPoint(x, y, out var restoredX, out var restoredY);
        Assert.Equal(0, restoredX, 3);
        Assert.Equal(2, restoredY, 3);

        var singular = ImageMatrix.CreateSkew(MathF.PI / 4, MathF.PI / 4);
        Assert.False(singular.TryInvert(out _));
    }

    [Fact]
    [DisplayName("椭圆路径包围盒接近指定半径")]
    public void EllipseBounds()
    {
        var path = new ImagePath();
        path.AddEllipse(50, 60, 20, 10);

        var bounds = path.GetBounds();

        Assert.Equal(30, bounds.X, 0);
        Assert.Equal(50, bounds.Y, 0);
        Assert.Equal(40, bounds.Width, 0);
        Assert.Equal(20, bounds.Height, 0);
    }

    [Fact]
    [DisplayName("未闭合子路径在填充前仍按闭合轮廓处理")]
    public void OpenSubpathIsTreatedAsClosedForFill()
    {
        var path = new ImagePath();
        path.MoveTo(2, 2);
        path.LineTo(18, 2);
        path.LineTo(2, 18);

        var contours = path.FlattenContours();

        Assert.Single(contours);
        Assert.Equal(3, contours[0].Length);
    }
}
