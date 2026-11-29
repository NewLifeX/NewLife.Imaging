using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>图像压缩助手测试</summary>
[DisplayName("图像压缩助手")]
public class ImageCompressorTests
{
    [Theory]
    [InlineData("jpg", 50 * 1024)]
    [InlineData("png", 20 * 1024)]
    [InlineData("gif", 30 * 1024)]
    [InlineData("webp", 40 * 1024)]
    [DisplayName("按目标体积压缩并保持可解码")]
    public void CompressToTarget(String format, Int64 maxBytes)
    {
        var frame = CreateSmoothPhoto(800, 600);

        var data = ImageCompressor.Compress(frame, format, maxBytes);

        Assert.NotNull(data);
        Assert.True(data.Length > 0);
        Assert.True(data.Length <= maxBytes, $"{format} 输出 {data.Length} 字节，超过目标 {maxBytes}");
        var decoded = ImageCodecs.Decode(data);
        Assert.True(decoded.Width <= frame.Width);
        Assert.True(decoded.Height <= frame.Height);
    }

    [Fact]
    [DisplayName("压缩时按选项限制最大尺寸")]
    public void CompressRespectsMaxDimensions()
    {
        var frame = CreateSmoothPhoto(800, 600);

        var data = ImageCompressor.Compress(frame, "jpg", 10 * 1024 * 1024, new ImageCompressOptions
        {
            MaxWidth = 200,
            MaxHeight = 150,
        });

        var decoded = ImageCodecs.Decode(data);
        Assert.True(decoded.Width <= 200);
        Assert.True(decoded.Height <= 150);
    }

    [Fact]
    [DisplayName("目标不可达时返回可解码的最小结果")]
    public void CompressReturnsBestEffort()
    {
        var frame = CreateSmoothPhoto(320, 240);

        var data = ImageCompressor.Compress(frame, "jpg", 10, new ImageCompressOptions { AllowResize = false });

        Assert.NotNull(data);
        Assert.True(data.Length > 0);
        var decoded = ImageCodecs.Decode(data);
        Assert.Equal(320, decoded.Width);
    }

    [Fact]
    [DisplayName("压缩拒绝非法参数")]
    public void CompressRejectsInvalidArguments()
    {
        var frame = CreateSmoothPhoto(16, 16);

        Assert.Throws<ArgumentNullException>(() => ImageCompressor.Compress(null, "jpg", 1024));
        Assert.Throws<ArgumentNullException>(() => ImageCompressor.Compress(frame, null, 1024));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageCompressor.Compress(frame, "jpg", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageCompressor.Compress(frame, "jpg", 1024, new ImageCompressOptions { MinQuality = 0 }));
    }

    private static ImageFrame CreateSmoothPhoto(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * frame.Stride + x * 3;
                var wave = (Int32)(128 + 80 * Math.Sin(x * 0.05) * Math.Cos(y * 0.07));
                pixels[i] = (Byte)wave;
                pixels[i + 1] = (Byte)(x * 255 / width);
                pixels[i + 2] = (Byte)(y * 255 / height);
            }
        }

        return frame;
    }
}
