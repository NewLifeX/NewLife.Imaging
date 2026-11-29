using System;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>裁剪区域、蒙版、图像绘制、合成模式与方向旋正测试</summary>
public class ImageCanvasAdvancedTests
{
    #region 裁剪区域
    [Fact]
    [DisplayName("SetClip_区域外不绘制")]
    public void SetClip_OutsideNotDrawn()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 16, PixelFormat.Rgb24, 0, 0, 0));

        canvas.SetClip(4, 4, 4, 4);
        canvas.FillRectangle(0, 0, 16, 16, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(5, 5).R);
        Assert.Equal(0, canvas.GetPixel(2, 2).R);
        Assert.Equal(0, canvas.GetPixel(9, 9).R);
    }

    [Fact]
    [DisplayName("ResetClip_恢复整幅绘制")]
    public void ResetClip_RestoresFullCanvas()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0));

        canvas.SetClip(0, 0, 2, 2);
        canvas.ResetClip();
        canvas.FillRectangle(0, 0, 8, 8, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(7, 7).R);
        Assert.Equal((0, 0, 8, 8), canvas.Clip);
    }

    [Fact]
    [DisplayName("SetClip_线条与文字也受限")]
    public void SetClip_AppliesToLineAndText()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 32, PixelFormat.Rgb24, 0, 0, 0));

        canvas.SetClip(0, 0, 16, 32);
        canvas.DrawLine(0, 16, 31, 16, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(10, 16).R);
        Assert.Equal(0, canvas.GetPixel(20, 16).R);
    }
    #endregion

    #region 蒙版
    [Fact]
    [DisplayName("SetMask_一半黑一半白_黑色侧不绘制")]
    public void SetMask_HalfBlack_SkipsHalf()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 4, PixelFormat.Rgba32, 0, 0, 0, 0));
        var mask = TestImages.CreateSolid(16, 4, PixelFormat.Gray8, 0, 0, 0);
        var maskPixels = mask.GetPixelSpan();
        for (var y = 0; y < 4; y++)
        {
            for (var x = 8; x < 16; x++) maskPixels[y * mask.Stride + x] = 255;
        }

        canvas.SetMask(mask);
        canvas.FillRectangle(0, 0, 16, 4, ImageColor.White);

        Assert.Equal(0, canvas.GetPixel(2, 1).A);
        Assert.Equal(255, canvas.GetPixel(12, 1).A);
    }

    [Fact]
    [DisplayName("SetMask_半透明蒙版_按比例衰减Alpha")]
    public void SetMask_HalfCoverage_HalvesAlpha()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 0, 0, 0, 0));
        var mask = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 128, 128, 128);

        canvas.SetMask(mask);
        canvas.FillRectangle(0, 0, 4, 4, ImageColor.White);

        Assert.InRange(canvas.GetPixel(1, 1).A, 127, 129);
    }

    [Fact]
    [DisplayName("SetMask_尺寸或格式不符_抛出异常")]
    public void SetMask_InvalidMask_Throws()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0));

        Assert.Throws<ArgumentException>(() => canvas.SetMask(TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0)));
        Assert.Throws<ArgumentException>(() => canvas.SetMask(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0)));
        Assert.Throws<ArgumentNullException>(() => canvas.SetMask(null));
    }

    [Fact]
    [DisplayName("ClearMask_恢复完整绘制")]
    public void ClearMask_RestoresDrawing()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 0, 0, 0, 0));
        canvas.SetMask(TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0));
        canvas.ClearMask();

        canvas.FillRectangle(0, 0, 4, 4, ImageColor.White);

        Assert.Equal(255, canvas.GetPixel(0, 0).A);
    }
    #endregion

    #region 图像绘制
    [Fact]
    [DisplayName("DrawImage_缩放绘制_目标区域内被填充")]
    public void DrawImage_Scaled_FillsTarget()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 16, PixelFormat.Rgb24, 0, 0, 0));
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgb24, 200, 100, 50);

        canvas.DrawImage(source, 4, 4, 8, 8);

        Assert.Equal(200, canvas.GetPixel(6, 6).R);
        Assert.Equal(0, canvas.GetPixel(1, 1).R);
    }

    [Fact]
    [DisplayName("DrawImage_区域绘制_只拷贝指定区域")]
    public void DrawImage_Region_CopiesSubset()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0));
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        for (var y = 2; y < 4; y++)
        {
            for (var x = 2; x < 4; x++) pixels[y * source.Stride + x * 3] = 255;
        }

        canvas.DrawImage(source, 2, 2, 2, 2, 0, 0);

        Assert.Equal(255, canvas.GetPixel(0, 0).R);
        Assert.Equal(0, canvas.GetPixel(2, 0).R);
    }

    [Fact]
    [DisplayName("DrawImage_区域越界_自动裁剪")]
    public void DrawImage_RegionOutOfBounds_Clamped()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0));
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 100, 100, 100);

        canvas.DrawImage(source, -2, -2, 8, 8, 0, 0);

        Assert.Equal(100, canvas.GetPixel(0, 0).R);
    }

    [Fact]
    [DisplayName("DrawImage_缩放参数非法_抛出异常")]
    public void DrawImage_InvalidSize_Throws()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 0));
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgb24, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => canvas.DrawImage(source, 0, 0, 0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => canvas.DrawImage(source, 0, 0, 4, -1));
    }
    #endregion

    #region 预乘与合成
    [Fact]
    [DisplayName("Premultiply_与Unpremultiply_互为逆运算")]
    public void Premultiply_RoundTrips()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 200, 100, 50, 128);

        var premultiplied = ImageProcessor.Premultiply(source);
        var restored = ImageProcessor.Unpremultiply(premultiplied);

        var pixel = restored.GetPixelSpan();
        Assert.InRange(Math.Abs(pixel[0] - 200), 0, 2);
        Assert.InRange(Math.Abs(pixel[1] - 100), 0, 2);
        Assert.InRange(Math.Abs(pixel[2] - 50), 0, 2);
        Assert.Equal(128, pixel[3]);
    }

    [Fact]
    [DisplayName("Premultiply_灰度格式_直接拷贝")]
    public void Premultiply_Gray_ReturnsCopy()
    {
        var source = TestImages.CreateGradient(4, 4, PixelFormat.Gray8);

        var result = ImageProcessor.Premultiply(source);

        Assert.Equal(source.ToArray(), result.ToArray());
    }

    [Fact]
    [DisplayName("Composite_源覆盖_半透明源与目标混合")]
    public void Composite_SourceOver_Blends()
    {
        var destination = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 0, 0, 0, 255);
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgba32, 255, 255, 255, 128);

        var result = ImageProcessor.Composite(destination, source, 0, 0);
        var pixel = result.GetPixelSpan();

        Assert.InRange(pixel[0], 120, 135);
        Assert.Equal(255, pixel[3]);
        // 未覆盖区域保持原样
        var offset = 3 * result.Stride + 3 * 4;
        Assert.Equal(0, pixel[offset]);
    }

    [Fact]
    [DisplayName("Composite_替换模式_直接覆盖目标")]
    public void Composite_Copy_Replaces()
    {
        var destination = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 0, 0, 0, 255);
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgba32, 10, 20, 30, 255);

        var result = ImageProcessor.Composite(destination, source, 1, 1, ImageBlendMode.Copy);
        var pixel = result.GetPixelSpan();
        var offset = result.Stride + 4;

        Assert.Equal(10, pixel[offset]);
        Assert.Equal(0, pixel[0]);
    }

    [Fact]
    [DisplayName("Composite_清除模式_目标区域变透明")]
    public void Composite_Clear_ZeroesTarget()
    {
        var destination = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 200, 200, 200, 255);
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgba32, 0, 0, 0, 255);

        var result = ImageProcessor.Composite(destination, source, 0, 0, ImageBlendMode.Clear);
        var pixel = result.GetPixelSpan();

        Assert.Equal(0, pixel[3]);
        var offset = 3 * result.Stride + 3 * 4;
        Assert.Equal(255, pixel[offset + 3]);
    }

    [Fact]
    [DisplayName("Composite_源在目标之外_不改动目标")]
    public void Composite_Outside_KeepsDestination()
    {
        var destination = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 10, 20, 30);
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgb24, 200, 200, 200);

        var result = ImageProcessor.Composite(destination, source, 10, 10);

        Assert.Equal(destination.ToArray(), result.ToArray());
    }

    [Theory]
    [DisplayName("Composite_全部混合模式_按参考公式输出")]
    [InlineData(ImageBlendMode.SourceOver, 120, 90, 85, 255)]
    [InlineData(ImageBlendMode.Copy, 200, 100, 50, 128)]
    [InlineData(ImageBlendMode.SourceIn, 200, 100, 50, 128)]
    [InlineData(ImageBlendMode.SourceOut, 0, 0, 0, 0)]
    [InlineData(ImageBlendMode.DestinationOver, 40, 80, 120, 255)]
    [InlineData(ImageBlendMode.DestinationIn, 40, 80, 120, 128)]
    [InlineData(ImageBlendMode.DestinationOut, 40, 80, 120, 127)]
    [InlineData(ImageBlendMode.Xor, 120, 90, 85, 127)]
    [InlineData(ImageBlendMode.Plus, 93, 87, 97, 255)]
    [InlineData(ImageBlendMode.Clear, 0, 0, 0, 0)]
    public void Composite_EachMode_MatchesReference(ImageBlendMode mode, Int32 r, Int32 g, Int32 b, Int32 a)
    {
        var destination = TestImages.CreateSolid(1, 1, PixelFormat.Rgba32, 40, 80, 120, 255);
        var source = TestImages.CreateSolid(1, 1, PixelFormat.Rgba32, 200, 100, 50, 128);

        var result = ImageProcessor.Composite(destination, source, 0, 0, mode);

        Assert.Equal(new Byte[] { (Byte)r, (Byte)g, (Byte)b, (Byte)a }, result.GetPixelSpan()[..4].ToArray());
    }
    #endregion

    #region 方向旋正
    [Theory]
    [DisplayName("AutoOrient_六号方向_宽高交换")]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void AutoOrient_SwapsDimensions(Int32 orientation)
    {
        var source = TestImages.CreateGradient(8, 4);

        var result = ImageProcessor.AutoOrient(source, orientation);

        Assert.Equal(4, result.Width);
        Assert.Equal(8, result.Height);
    }

    [Fact]
    [DisplayName("AutoOrient_方向1_内容不变且尺寸不变")]
    public void AutoOrient_Normal_Unchanged()
    {
        var source = TestImages.CreateGradient(6, 4);

        var result = ImageProcessor.AutoOrient(source, 1);

        Assert.Equal(6, result.Width);
        Assert.Equal(4, result.Height);
        Assert.Equal(source.ToArray(), result.ToArray());
    }

    [Fact]
    [DisplayName("AutoOrient_方向3_旋转180度后角点互换")]
    public void AutoOrient_180_Degrees_SwapsCorners()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        pixels[0] = 255;

        var result = ImageProcessor.AutoOrient(source, 3);
        var data = result.ToArray();
        var last = (result.Height - 1) * result.Stride + (result.Width - 1) * 3;

        Assert.Equal(0, data[0]);
        Assert.Equal(255, data[last]);
    }

    [Fact]
    [DisplayName("AutoOrient_按元数据_使用Orientation值")]
    public void AutoOrient_FromMetadata_UsesOrientation()
    {
        var source = TestImages.CreateGradient(8, 4);
        var metadata = new ImageMetadata { Orientation = 6 };

        var result = ImageProcessor.AutoOrient(source, metadata);

        Assert.Equal(4, result.Width);
        Assert.Equal(8, result.Height);
    }

    [Fact]
    [DisplayName("AutoOrient_元数据为空_返回拷贝")]
    public void AutoOrient_NullMetadata_ReturnsCopy()
    {
        var source = TestImages.CreateGradient(3, 2);

        var result = ImageProcessor.AutoOrient(source, (ImageMetadata)null);

        Assert.Equal(source.ToArray(), result.ToArray());
    }
    #endregion
}
