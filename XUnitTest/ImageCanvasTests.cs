using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>图像画布与绘制原语单元测试</summary>
public class ImageCanvasTests
{
    #region 像素读写
    [Fact]
    [DisplayName("清空画布写入指定颜色")]
    public void ClearFillsColor()
    {
        var frame = ImageFrame.Create(3, 2, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);

        canvas.Clear(ImageColor.Blue);

        Assert.Same(frame, canvas.Frame);
        Assert.Equal(3, canvas.Width);
        Assert.Equal(2, canvas.Height);
        for (var i = 0; i < frame.Data.Length; i += 3)
        {
            Assert.Equal(0, frame.Data.Span[i]);
            Assert.Equal(0, frame.Data.Span[i + 1]);
            Assert.Equal(255, frame.Data.Span[i + 2]);
        }
    }

    [Fact]
    [DisplayName("各像素格式读写像素保持一致")]
    public void SetGetPixelAcrossFormats()
    {
        var rgb = new ImageCanvas(ImageFrame.Create(2, 1, PixelFormat.Rgb24));
        rgb.SetPixel(1, 0, ImageColor.FromRgb(1, 2, 3));
        Assert.Equal(ImageColor.FromRgb(1, 2, 3), rgb.GetPixel(1, 0));

        var bgr = new ImageCanvas(ImageFrame.Create(2, 1, PixelFormat.Bgr24));
        bgr.SetPixel(0, 0, ImageColor.FromRgb(200, 100, 50));
        Assert.Equal(ImageColor.FromRgb(200, 100, 50), bgr.GetPixel(0, 0));

        var bgra = new ImageCanvas(ImageFrame.Create(2, 1, PixelFormat.Bgra32));
        bgra.SetPixel(0, 0, ImageColor.FromArgb(128, 200, 100, 50));
        Assert.Equal(ImageColor.FromArgb(128, 200, 100, 50), bgra.GetPixel(0, 0));

        var gray = new ImageCanvas(ImageFrame.Create(2, 1, PixelFormat.Gray8));
        gray.SetPixel(0, 0, ImageColor.FromRgb(255, 0, 0));
        Assert.Equal((Byte)76, gray.GetPixel(0, 0).R);
        Assert.Equal((Byte)255, gray.GetPixel(0, 0).A);
    }

    [Fact]
    [DisplayName("32 位格式按 Alpha 混合叠加半透明颜色")]
    public void AlphaBlending()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var canvas = new ImageCanvas(frame);
        canvas.Clear(ImageColor.White);
        canvas.SetPixel(0, 0, ImageColor.FromArgb(128, 255, 0, 0));

        var overWhite = canvas.GetPixel(0, 0);
        Assert.Equal((Byte)255, overWhite.R);
        Assert.Equal((Byte)127, overWhite.G);
        Assert.Equal((Byte)127, overWhite.B);
        Assert.Equal((Byte)255, overWhite.A);

        // 全透明画布上叠加半透明颜色时保留源 Alpha
        var empty = new ImageCanvas(ImageFrame.Create(1, 1, PixelFormat.Rgba32));
        empty.SetPixel(0, 0, ImageColor.FromArgb(128, 255, 0, 0));
        var overEmpty = empty.GetPixel(0, 0);
        Assert.Equal((Byte)255, overEmpty.R);
        Assert.Equal((Byte)0, overEmpty.G);
        Assert.Equal((Byte)128, overEmpty.A);

        // 源全透明时目标保持不变
        empty.SetPixel(0, 0, ImageColor.Transparent);
        Assert.Equal((Byte)255, empty.GetPixel(0, 0).R);
    }
    #endregion

    #region 图形绘制
    [Fact]
    [DisplayName("绘制直线经过两个端点并裁剪越界部分")]
    public void DrawLineSetsPixels()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(8, 8, PixelFormat.Gray8));

        canvas.DrawLine(0, 0, 7, 7, ImageColor.White);
        for (var i = 0; i < 8; i++) Assert.Equal((Byte)255, canvas.GetPixel(i, i).R);
        Assert.Equal((Byte)0, canvas.GetPixel(7, 0).R);

        canvas.DrawLine(-5, -5, 20, 20, ImageColor.White);
        Assert.Equal((Byte)255, canvas.GetPixel(0, 0).R);
    }

    [Fact]
    [DisplayName("绘制矩形边框只填充四条边")]
    public void DrawRectangleOnlyDrawsBorder()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(10, 10, PixelFormat.Gray8));

        canvas.DrawRectangle(1, 1, 4, 3, ImageColor.White);

        Assert.Equal((Byte)255, canvas.GetPixel(1, 1).R);
        Assert.Equal((Byte)255, canvas.GetPixel(4, 1).R);
        Assert.Equal((Byte)255, canvas.GetPixel(1, 3).R);
        Assert.Equal((Byte)255, canvas.GetPixel(4, 3).R);
        Assert.Equal((Byte)0, canvas.GetPixel(2, 2).R);
        Assert.Equal((Byte)0, canvas.GetPixel(0, 0).R);
    }

    [Fact]
    [DisplayName("填充矩形覆盖整个区域并按边界裁剪")]
    public void FillRectangleFillsArea()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(10, 10, PixelFormat.Gray8));

        canvas.FillRectangle(2, 2, 3, 3, ImageColor.White);

        Assert.Equal((Byte)255, canvas.GetPixel(2, 2).R);
        Assert.Equal((Byte)255, canvas.GetPixel(4, 4).R);
        Assert.Equal((Byte)0, canvas.GetPixel(5, 5).R);
        Assert.Equal((Byte)0, canvas.GetPixel(1, 2).R);

        canvas.FillRectangle(-4, -4, 6, 6, ImageColor.White);
        Assert.Equal((Byte)255, canvas.GetPixel(0, 0).R);
    }
    #endregion

    #region 文字与图像
    [Fact]
    [DisplayName("绘制文本产生可见像素并返回占用尺寸")]
    public void DrawTextProducesPixels()
    {
        var frame = ImageFrame.Create(32, 24, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);

        var size = canvas.DrawText("A1", 0, 0, ImageColor.White);

        Assert.Equal(16, size.Width);
        Assert.Equal(8, size.Height);

        var lit = 0;
        foreach (var value in frame.Data.Span)
        {
            if (value != 0) lit++;
        }
        Assert.True(lit > 0);
    }

    [Fact]
    [DisplayName("绘制文本支持换行与放大倍数")]
    public void DrawTextSupportsNewlineAndScale()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(64, 32, PixelFormat.Gray8));

        var multiline = canvas.DrawText("A\nB", 0, 0, ImageColor.White);
        Assert.Equal(8, multiline.Width);
        Assert.Equal(16, multiline.Height);

        var scaled = canvas.DrawText("1", 0, 20, ImageColor.White, 3);
        Assert.Equal(24, scaled.Width);
        Assert.Equal(24, scaled.Height);
        Assert.True(canvas.GetPixel(9, 20).R > 0);
    }

    [Fact]
    [DisplayName("未收录字符回退为问号且不抛出异常")]
    public void DrawTextUnknownCharFallsBack()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(16, 8, PixelFormat.Gray8));

        var size = canvas.DrawText("中", 0, 0, ImageColor.White);

        Assert.Equal(8, size.Width);
        // '?' 首行 0x3C，右起第 2~5 列为亮点
        Assert.Equal((Byte)255, canvas.GetPixel(2, 0).R);
        Assert.Equal((Byte)0, canvas.GetPixel(0, 0).R);
    }

    [Fact]
    [DisplayName("绘制图像按目标格式转换并裁剪越界")]
    public void DrawImageBlitsSource()
    {
        var source = ImageFrame.Create(2, 2, PixelFormat.Gray8);
        source.Data.Span[0] = 10;
        source.Data.Span[1] = 20;
        source.Data.Span[2] = 30;
        source.Data.Span[3] = 40;

        var canvas = new ImageCanvas(ImageFrame.Create(4, 4, PixelFormat.Rgb24));
        canvas.DrawImage(source, 1, 1);

        var pixel = canvas.GetPixel(1, 1);
        Assert.Equal((Byte)10, pixel.R);
        Assert.Equal((Byte)10, pixel.G);
        Assert.Equal((Byte)10, pixel.B);
        Assert.Equal((Byte)40, canvas.GetPixel(2, 2).R);
        Assert.Equal((Byte)0, canvas.GetPixel(0, 0).R);

        canvas.DrawImage(source, -1, -1);
        Assert.Equal((Byte)40, canvas.GetPixel(0, 0).R);
    }
    #endregion

    #region 边界
    [Fact]
    [DisplayName("越界绘制自动裁剪且不抛出异常")]
    public void OutOfBoundsDrawingIsClipped()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(4, 4, PixelFormat.Gray8));

        canvas.SetPixel(-1, 0, ImageColor.White);
        canvas.SetPixel(4, 4, ImageColor.White);
        canvas.DrawText("X", -10, -10, ImageColor.White);
        canvas.DrawRectangle(-5, -5, 100, 100, ImageColor.White);
        canvas.FillRectangle(-2, -2, 3, 3, ImageColor.White);

        Assert.Equal(ImageColor.Transparent, canvas.GetPixel(-1, 0));
        Assert.Equal(ImageColor.Transparent, canvas.GetPixel(4, 4));
        Assert.Equal((Byte)255, canvas.GetPixel(0, 0).R);
    }

    [Fact]
    [DisplayName("空文本与非法参数的处理")]
    public void DrawTextValidatesArguments()
    {
        var canvas = new ImageCanvas(ImageFrame.Create(8, 8, PixelFormat.Gray8));

        Assert.Equal((0, 0), canvas.DrawText("", 0, 0, ImageColor.White));
        Assert.Throws<ArgumentNullException>(() => canvas.DrawText(null, 0, 0, ImageColor.White));
        Assert.Throws<ArgumentOutOfRangeException>(() => canvas.DrawText("A", 0, 0, ImageColor.White, 0));
        Assert.Throws<ArgumentNullException>(() => new ImageCanvas(null));
    }
    #endregion
}

