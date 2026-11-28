using System;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>画布扩展、任意角旋转、缩放模式与色彩调整测试</summary>
public class ImageGeometryTests
{
    #region 缩放模式
    [Fact]
    [DisplayName("Resize_双三次_纯色图像保持不变")]
    public void Resize_Bicubic_SolidUnchanged()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 30, 60, 90);

        var result = ImageProcessor.Resize(source, 20, 20, ImageResizeMode.Bicubic);

        var data = result.ToArray();
        Assert.Equal(20, result.Width);
        for (var i = 0; i < data.Length; i += 3)
        {
            Assert.InRange(Math.Abs(data[i] - 30), 0, 1);
            Assert.InRange(Math.Abs(data[i + 1] - 60), 0, 1);
            Assert.InRange(Math.Abs(data[i + 2] - 90), 0, 1);
        }
    }

    [Fact]
    [DisplayName("Resize_面积平均_缩小结果为覆盖区域平均")]
    public void Resize_Area_AveragesCoveredPixels()
    {
        // 4×4 左半 0、右半 255，缩小到 2×1：左格应接近 0，右格接近 255
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        for (var y = 0; y < 4; y++)
        {
            for (var x = 2; x < 4; x++) pixels[y * source.Stride + x] = 255;
        }

        var result = ImageProcessor.Resize(source, 2, 1, ImageResizeMode.Area);
        var data = result.ToArray();

        Assert.Equal(0, data[0]);
        Assert.Equal(255, data[1]);
    }

    [Fact]
    [DisplayName("Resize_面积平均_放大时退化为双线性")]
    public void Resize_Area_UpscaleFallsBack()
    {
        var source = TestImages.CreateGradient(4, 4);

        var result = ImageProcessor.Resize(source, 16, 16, ImageResizeMode.Area);

        Assert.Equal(16, result.Width);
        Assert.Equal(16, result.Height);
    }

    [Fact]
    [DisplayName("Resize_非法模式_抛出异常")]
    public void Resize_InvalidMode_Throws()
    {
        var source = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Resize(source, 2, 2, (ImageResizeMode)99));
    }
    #endregion

    #region 画布扩展
    [Fact]
    [DisplayName("ExpandCanvas_常量填充_尺寸与填充色正确")]
    public void ExpandCanvas_Constant_FillsColor()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 10, 20, 30);

        var result = ImageProcessor.ExpandCanvas(source, 2, 3, 1, 0, ImageColor.FromRgb(200, 100, 50));

        Assert.Equal(7, result.Width);
        Assert.Equal(7, result.Height);
        var data = result.ToArray();
        // 左上角是填充色
        Assert.Equal(200, data[0]);
        Assert.Equal(100, data[1]);
        Assert.Equal(50, data[2]);
        // 源图左上角 (x=2,y=3)
        var offset = (3 * result.Stride) + 2 * 3;
        Assert.Equal(10, data[offset]);
        Assert.Equal(20, data[offset + 1]);
        Assert.Equal(30, data[offset + 2]);
    }

    [Fact]
    [DisplayName("ExpandCanvas_边缘复制_角落延续边缘像素")]
    public void ExpandCanvas_Edge_ReplicatesBorder()
    {
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        pixels[0] = 10;
        pixels[1] = 20;
        pixels[source.Stride] = 30;
        pixels[source.Stride + 1] = 40;

        var result = ImageProcessor.ExpandCanvas(source, 1, 1, 1, 1, ImagePaddingMode.Edge);
        var data = result.ToArray();

        Assert.Equal(4, result.Width);
        Assert.Equal(10, data[0]);
        Assert.Equal(10, data[1]);
        Assert.Equal(20, data[3]);
        Assert.Equal(30, data[result.Stride * 3]);
        Assert.Equal(40, data[result.Stride * 3 + 3]);
    }

    [Fact]
    [DisplayName("ExpandCanvas_负边距_抛出异常")]
    public void ExpandCanvas_NegativePadding_Throws()
    {
        var source = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.ExpandCanvas(source, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.ExpandCanvas(source, 0, -2, 0, 0));
    }
    #endregion

    #region 任意角旋转
    [Fact]
    [DisplayName("Rotate_零度_尺寸与内容不变")]
    public void Rotate_ZeroDegrees_Unchanged()
    {
        var source = TestImages.CreateGradient(8, 6);

        var result = ImageProcessor.Rotate(source, 0d);

        Assert.Equal(8, result.Width);
        Assert.Equal(6, result.Height);
        var expected = source.ToArray();
        var actual = result.ToArray();
        for (var i = 0; i < expected.Length; i++) Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 2);
    }

    [Fact]
    [DisplayName("Rotate_九十度_方形画布尺寸保持")]
    public void Rotate_NinetyDegrees_KeepsSquareSize()
    {
        var source = TestImages.CreateGradient(16, 16);

        var result = ImageProcessor.Rotate(source, 90d);

        Assert.Equal(16, result.Width);
        Assert.Equal(16, result.Height);
    }

    [Fact]
    [DisplayName("Rotate_四十五度_画布放大并用背景色填充角落")]
    public void Rotate_FortyFiveDegrees_ExpandsCanvas()
    {
        var source = TestImages.CreateSolid(10, 10, PixelFormat.Rgb24, 255, 0, 0);

        var result = ImageProcessor.Rotate(source, 45d, ImageColor.FromRgb(0, 255, 0));

        Assert.True(result.Width > 10);
        Assert.True(result.Height > 10);
        var data = result.ToArray();
        // 左上角落在原图之外，应为背景色
        Assert.Equal(0, data[0]);
        Assert.Equal(255, data[1]);
    }

    [Fact]
    [DisplayName("Rotate_角度为NaN_抛出异常")]
    public void Rotate_NaN_Throws()
    {
        var source = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Rotate(source, Double.NaN));
    }
    #endregion

    #region 色彩调整
    [Fact]
    [DisplayName("AdjustGamma_伽马为1_像素不变")]
    public void AdjustGamma_One_Unchanged()
    {
        var source = TestImages.CreateGradient(16, 4);

        var result = ImageProcessor.AdjustGamma(source, 1d);

        Assert.Equal(source.ToArray(), result.ToArray());
    }

    [Fact]
    [DisplayName("AdjustGamma_伽马大于1_整体变暗")]
    public void AdjustGamma_GreaterThanOne_Darkens()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 128, 128, 128);

        var result = ImageProcessor.AdjustGamma(source, 2d);

        Assert.True(result.ToArray()[0] < 128);
    }

    [Fact]
    [DisplayName("AdjustGamma_非正值_抛出异常")]
    public void AdjustGamma_Invalid_Throws()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 10, 10, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustGamma(source, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustGamma(source, Double.NaN));
    }

    [Fact]
    [DisplayName("AdjustSaturation_系数为零_输出灰度")]
    public void AdjustSaturation_Zero_ProducesGray()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 200, 100, 50);

        var result = ImageProcessor.AdjustSaturation(source, 0d);
        var data = result.ToArray();

        Assert.Equal(data[0], data[1]);
        Assert.Equal(data[1], data[2]);
    }

    [Fact]
    [DisplayName("AdjustSaturation_系数为一_像素不变")]
    public void AdjustSaturation_One_Unchanged()
    {
        var source = TestImages.CreateGradient(8, 8);

        var result = ImageProcessor.AdjustSaturation(source, 1d);

        var expected = source.ToArray();
        var actual = result.ToArray();
        for (var i = 0; i < expected.Length; i++) Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 1);
    }

    [Fact]
    [DisplayName("AdjustSaturation_系数越界_抛出异常")]
    public void AdjustSaturation_Invalid_Throws()
    {
        var source = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustSaturation(source, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustSaturation(source, 11));
    }

    [Fact]
    [DisplayName("AdjustChannels_增益为1_像素不变")]
    public void AdjustChannels_One_Unchanged()
    {
        var source = TestImages.CreateGradient(8, 8);

        var result = ImageProcessor.AdjustChannels(source, 1d, 1d, 1d);

        Assert.Equal(source.ToArray(), result.ToArray());
    }

    [Fact]
    [DisplayName("AdjustChannels_仅红色增益_只影响红色通道")]
    public void AdjustChannels_RedOnly_ChangesRed()
    {
        var source = TestImages.CreateSolid(2, 2, PixelFormat.Rgb24, 100, 100, 100);

        var result = ImageProcessor.AdjustChannels(source, 0.5, 1d, 1d);
        var data = result.ToArray();

        Assert.InRange(data[0], 49, 51);
        Assert.Equal(100, data[1]);
        Assert.Equal(100, data[2]);
    }

    [Fact]
    [DisplayName("AdjustChannels_增益越界_抛出异常")]
    public void AdjustChannels_Invalid_Throws()
    {
        var source = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustChannels(source, -1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AdjustChannels(source, 1, 11, 1));
    }
    #endregion
}
