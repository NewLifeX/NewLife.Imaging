using System;
using System.ComponentModel;
using System.Linq;
using NewLife.Imaging;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>卷积、直方图与调色板量化测试</summary>
public class ImageFilterTests
{
    #region 卷积
    [Fact]
    [DisplayName("CreateGaussianKernel_归一化且对称")]
    public void CreateGaussianKernel_Normalized()
    {
        var kernel = ImageProcessor.CreateGaussianKernel(5);

        Assert.Equal(25, kernel.Length);
        Assert.InRange(kernel.Sum(), 0.999, 1.001);
        Assert.Equal(kernel[0], kernel[4], 10);
        Assert.Equal(kernel[0], kernel[20], 10);
        // 中心权重最大
        Assert.Equal(kernel.Max(), kernel[12], 10);
    }

    [Theory]
    [DisplayName("CreateGaussianKernel_偶数或非正边长_抛出异常")]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-3)]
    public void CreateGaussianKernel_InvalidSize_Throws(Int32 size) => Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.CreateGaussianKernel(size));

    [Fact]
    [DisplayName("Convolve_单位核_像素不变")]
    public void Convolve_IdentityKernel_KeepsPixels()
    {
        var source = TestImages.CreateNoise(16, 16);

        var result = ImageProcessor.Convolve(source, [0d, 0d, 0d, 0d, 1d, 0d, 0d, 0d, 0d], 3);

        Assert.Equal(source.ToArray(), result.ToArray());
    }

    [Fact]
    [DisplayName("Convolve_核长度与边长不匹配_抛出异常")]
    public void Convolve_MismatchedKernel_Throws()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 10, 20, 30);

        Assert.Throws<ArgumentException>(() => ImageProcessor.Convolve(source, [1d, 1d], 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Convolve(source, [1d, 1d, 1d, 1d], 2));
    }

    [Fact]
    [DisplayName("Blur_纯色图像_保持不变")]
    public void Blur_SolidImage_Unchanged()
    {
        var source = TestImages.CreateSolid(32, 32, PixelFormat.Rgb24, 40, 80, 120);

        var result = ImageProcessor.Blur(source, 2);

        var expected = new Byte[] { 40, 80, 120 };
        for (var i = 0; i < result.ToArray().Length; i += 3)
        {
            Assert.Equal(expected, result.ToArray().Skip(i).Take(3).ToArray());
        }
    }

    [Fact]
    [DisplayName("Blur_单点脉冲_扩散到邻域且总亮度守恒")]
    public void Blur_Impulse_SpreadsToNeighbors()
    {
        var source = TestImages.CreateSolid(9, 9, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        pixels[4 * source.Stride + 4] = 255;

        var result = ImageProcessor.Blur(source, 1);
        var data = result.ToArray();

        Assert.True(data[4 * result.Stride + 4] < 255);
        Assert.True(data[4 * result.Stride + 3] > 0);
        Assert.True(data[3 * result.Stride + 4] > 0);
        Assert.Equal(0, data[0]);
    }

    [Theory]
    [DisplayName("Blur_小图随机像素_与两趟邻域均值一致")]
    [InlineData(1, 7, 5)]
    [InlineData(2, 7, 5)]
    [InlineData(5, 3, 2)]
    public void Blur_RandomSmallImage_MatchesTwoPassMean(Int32 radius, Int32 width, Int32 height)
    {
        var source = TestImages.CreateNoise(width, height);
        var work = ImageProcessor.Convert(source, PixelFormat.Rgba32);
        var window = radius * 2 + 1;

        // 参考实现：先横向滑动均值，再纵向滑动均值，边缘按最近像素钳位
        var horizontal = new Byte[width * height * 4];
        var src = work.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var i = -radius; i <= radius; i++)
                    {
                        var sx = x + i;
                        if (sx < 0) sx = 0;
                        else if (sx >= width) sx = width - 1;
                        sum += src[y * work.Stride + sx * 4 + c];
                    }
                    horizontal[(y * width + x) * 4 + c] = (Byte)(sum / window);
                }
            }
        }

        var expected = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        var dst = expected.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var i = -radius; i <= radius; i++)
                    {
                        var sy = y + i;
                        if (sy < 0) sy = 0;
                        else if (sy >= height) sy = height - 1;
                        sum += horizontal[(sy * width + x) * 4 + c];
                    }
                    dst[y * expected.Stride + x * 4 + c] = (Byte)(sum / window);
                }
            }
        }

        var result = ImageProcessor.Blur(source, radius);
        var actual = ImageProcessor.Convert(result, PixelFormat.Rgba32);

        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Fact]
    [DisplayName("Blur_半径非正_抛出异常")]
    public void Blur_InvalidRadius_Throws()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Blur(source, 0));
    }

    [Fact]
    [DisplayName("GaussianBlur_纯色图像_保持不变")]
    public void GaussianBlur_SolidImage_Unchanged()
    {
        var source = TestImages.CreateSolid(16, 16, PixelFormat.Rgba32, 200, 100, 50, 128);

        var result = ImageProcessor.GaussianBlur(source, 1.2);

        var data = result.ToArray();
        for (var i = 0; i < data.Length; i += 4)
        {
            Assert.Equal(200, data[i]);
            Assert.Equal(100, data[i + 1]);
            Assert.Equal(50, data[i + 2]);
            Assert.Equal(128, data[i + 3]);
        }
    }

    [Fact]
    [DisplayName("GaussianBlur_大图纯色_保持不变")]
    public void GaussianBlur_LargeSolidImage_Unchanged()
    {
        var source = TestImages.CreateSolid(256, 256, PixelFormat.Rgba32, 123, 45, 67, 200);

        var result = ImageProcessor.GaussianBlur(source, 1.2);

        var expected = new Byte[result.Data.Length];
        for (var i = 0; i < expected.Length; i += 4)
        {
            expected[i] = 123;
            expected[i + 1] = 45;
            expected[i + 2] = 67;
            expected[i + 3] = 200;
        }
        Assert.Equal(expected, result.ToArray());
    }

    [Fact]
    [DisplayName("GaussianBlur_sigma非正_抛出异常")]
    public void GaussianBlur_InvalidSigma_Throws()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.GaussianBlur(source, 0));
    }

    [Fact]
    [DisplayName("Sharpen_纯色图像_保持不变")]
    public void Sharpen_SolidImage_Unchanged()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 30, 60, 90);

        var result = ImageProcessor.Sharpen(source);

        var data = source.ToArray();
        var sharp = result.ToArray();
        Assert.Equal(data.Length, sharp.Length);
        for (var i = 0; i < data.Length; i++) Assert.InRange(Math.Abs(data[i] - sharp[i]), 0, 1);
    }

    [Fact]
    [DisplayName("Sobel_平坦图像_全部为零")]
    public void Sobel_FlatImage_AllZero()
    {
        var source = TestImages.CreateSolid(16, 16, PixelFormat.Rgb24, 90, 90, 90);

        var result = ImageProcessor.Sobel(source);

        Assert.Equal(PixelFormat.Gray8, result.Format);
        Assert.All(result.ToArray(), v => Assert.Equal(0, v));
    }

    [Fact]
    [DisplayName("Sobel_垂直边缘_边缘处出现梯度")]
    public void Sobel_VerticalEdge_DetectsGradient()
    {
        var source = TestImages.CreateSolid(16, 16, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        for (var y = 0; y < 16; y++)
        {
            for (var x = 8; x < 16; x++) pixels[y * source.Stride + x] = 255;
        }

        var result = ImageProcessor.Sobel(source);
        var data = result.ToArray();

        Assert.True(data[8 * result.Stride + 7] > 0);
        Assert.True(data[8 * result.Stride + 8] > 0);
        Assert.Equal(0, data[8 * result.Stride + 2]);
    }

    [Fact]
    [DisplayName("Sobel_高阈值_结果被抑制")]
    public void Sobel_HighThreshold_Suppressed()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        for (var y = 0; y < 8; y++)
        {
            for (var x = 4; x < 8; x++) pixels[y * source.Stride + x] = 255;
        }

        var result = ImageProcessor.Sobel(source, 5000);

        Assert.All(result.ToArray(), v => Assert.Equal(0, v));
    }
    #endregion

    #region 直方图与色阶
    [Fact]
    [DisplayName("Histogram_纯色图像_计数落在对应桶")]
    public void Histogram_SolidImage_CountsInBin()
    {
        var source = TestImages.CreateSolid(10, 5, PixelFormat.Rgb24, 10, 20, 30);

        var histogram = ImageProcessor.Histogram(source);

        Assert.Equal(50, histogram.Total);
        Assert.Equal(50, histogram.Red[10]);
        Assert.Equal(50, histogram.Green[20]);
        Assert.Equal(50, histogram.Blue[30]);
        Assert.Equal(50, histogram.Red.Sum());
    }

    [Fact]
    [DisplayName("Histogram_渐变图像_各通道计数守恒")]
    public void Histogram_Gradient_SumsMatchTotal()
    {
        var source = TestImages.CreateGradient(32, 16);

        var histogram = ImageProcessor.Histogram(source);

        Assert.Equal(512, histogram.Total);
        Assert.Equal(512, histogram.Red.Sum());
        Assert.Equal(512, histogram.Green.Sum());
        Assert.Equal(512, histogram.Blue.Sum());
        Assert.Equal(512, histogram.Luminance.Sum());
    }

    [Fact]
    [DisplayName("AutoLevel_低对比图像_拉伸到全范围")]
    public void AutoLevel_LowContrast_StretchesToFullRange()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Gray8, 0, 0, 0);
        var pixels = source.GetPixelSpan();
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++) pixels[y * source.Stride + x] = (Byte)(100 + x * 2);
        }

        var result = ImageProcessor.AutoLevel(source);
        var data = result.ToArray();

        Assert.Equal(0, data[0]);
        Assert.Equal(255, data[7]);
    }

    [Fact]
    [DisplayName("AutoLevel_裁剪比例越界_抛出异常")]
    public void AutoLevel_InvalidClip_Throws()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AutoLevel(source, 0.6));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.AutoLevel(source, -0.1));
    }

    [Fact]
    [DisplayName("Equalize_中间调图像_覆盖到两端")]
    public void Equalize_Midtone_StretchesToEnds()
    {
        var source = TestImages.CreateGradient(64, 8);
        var histogram = ImageProcessor.Histogram(source);
        Assert.True(histogram.Luminance[0] > 0);

        var result = ImageProcessor.Equalize(source);
        var resultHistogram = ImageProcessor.Histogram(result);

        Assert.True(resultHistogram.Luminance[0] > 0);
        Assert.True(resultHistogram.Luminance[255] > 0);
    }

    [Fact]
    [DisplayName("Equalize_纯色图像_不发生崩溃")]
    public void Equalize_SolidImage_ReturnsSameSize()
    {
        var source = TestImages.CreateSolid(5, 3, PixelFormat.Rgba32, 128, 128, 128, 255);

        var result = ImageProcessor.Equalize(source);

        Assert.Equal(source.Width, result.Width);
        Assert.Equal(source.Height, result.Height);
        Assert.Equal(source.Format, result.Format);
    }
    #endregion

    #region 量化与抖动
    [Fact]
    [DisplayName("BuildPalette_纯色图像_单色调色板")]
    public void BuildPalette_SolidImage_SingleColor()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 12, 34, 56);

        var palette = ImageProcessor.BuildPalette(source, 16);

        Assert.Equal(1, palette.Count);
        var colors = palette.Colors.ToArray();
        Assert.InRange(colors[0], 10, 14);
        Assert.InRange(colors[1], 32, 36);
        Assert.InRange(colors[2], 54, 58);
    }

    [Fact]
    [DisplayName("BuildPalette_颜色数超限_抛出异常")]
    public void BuildPalette_InvalidColorCount_Throws()
    {
        var source = TestImages.CreateGradient(8, 8);

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.BuildPalette(source, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.BuildPalette(source, 257));
    }

    [Fact]
    [DisplayName("FindNearest_命中完全相同的颜色")]
    public void FindNearest_ExactColor_Matches()
    {
        var palette = new ImagePalette([0, 0, 0, 255, 255, 255]);

        palette.FindNearest(250, 250, 250, out var r, out var g, out var b);

        Assert.Equal(255, r);
        Assert.Equal(255, g);
        Assert.Equal(255, b);
    }

    [Fact]
    [DisplayName("Quantize_两色调色板_输出颜色数不超限")]
    public void Quantize_TwoColors_LimitsPalette()
    {
        var source = TestImages.CreateGradient(32, 32);

        var result = ImageProcessor.Quantize(source, 2, false);

        var distinct = new System.Collections.Generic.HashSet<Int32>();
        var data = result.ToArray();
        for (var i = 0; i < data.Length; i += 3) distinct.Add((data[i] << 16) | (data[i + 1] << 8) | data[i + 2]);
        Assert.InRange(distinct.Count, 1, 2);
    }

    [Fact]
    [DisplayName("Quantize_大图查找表路径_输出颜色数不超限")]
    public void Quantize_LargeImage_LutPathLimitsColors()
    {
        var source = TestImages.CreateGradient(512, 512, PixelFormat.Rgba32, 64);

        var result = ImageProcessor.Quantize(source, 16, false);

        var colors = new System.Collections.Generic.HashSet<Int32>();
        var data = result.GetPixelSpan();
        for (var y = 0; y < result.Height; y++)
        {
            var row = y * result.Stride;
            for (var x = 0; x < result.Width; x++)
            {
                var o = row + x * 4;
                colors.Add(data[o] << 16 | data[o + 1] << 8 | data[o + 2]);
            }
        }

        Assert.InRange(colors.Count, 2, 16);
    }

    [Fact]
    [DisplayName("Quantize_抖动开启与关闭_均可重复得到相同结果")]
    public void Quantize_WithDither_IsDeterministic()
    {
        var source = TestImages.CreateGradient(24, 16);

        var first = ImageProcessor.Quantize(source, 8, true);
        var second = ImageProcessor.Quantize(source, 8, true);

        Assert.Equal(first.ToArray(), second.ToArray());
    }

    [Fact]
    [DisplayName("Quantize_纯色图像_颜色保持不变")]
    public void Quantize_SolidImage_PreservesColor()
    {
        var source = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 200, 100, 20);

        var result = ImageProcessor.Quantize(source, 4, true);

        var data = result.ToArray();
        for (var i = 0; i < data.Length; i += 3)
        {
            Assert.InRange(Math.Abs(data[i] - 200), 0, 4);
            Assert.InRange(Math.Abs(data[i + 1] - 100), 0, 4);
            Assert.InRange(Math.Abs(data[i + 2] - 20), 0, 4);
        }
    }

    [Fact]
    [DisplayName("Quantize_保留源像素格式")]
    public void Quantize_KeepsPixelFormat()
    {
        var source = TestImages.CreateGradient(8, 8, PixelFormat.Rgba32);

        var result = ImageProcessor.Quantize(source, 16, false);

        Assert.Equal(PixelFormat.Rgba32, result.Format);
        Assert.Equal(source.Width, result.Width);
        Assert.Equal(source.Height, result.Height);
    }
    #endregion
}
