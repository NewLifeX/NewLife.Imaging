using System.ComponentModel;
using NewLife.Imaging;
using Xunit;

namespace XUnitTest;

/// <summary>图像帧摘要单元测试</summary>
public class ImageInfoTests
{
    [Fact]
    [DisplayName("图像摘要读取尺寸、格式与缓冲区信息")]
    public void FromFrameCopiesMetadata()
    {
        var frame = ImageFrame.Create(2, 3, PixelFormat.Bgra32);
        var info = ImageInfo.From(frame);

        Assert.Equal(2, info.Width);
        Assert.Equal(3, info.Height);
        Assert.Equal(PixelFormat.Bgra32, info.Format);
        Assert.Equal(8, info.Stride);
        Assert.Equal(24, info.DataLength);
        Assert.Contains("2x3", info.ToString());
    }

    [Fact]
    [DisplayName("图像摘要拒绝空图像帧")]
    public void FromNullFrameThrows() => Assert.Throws<ArgumentNullException>(() => ImageInfo.From(null));
}
