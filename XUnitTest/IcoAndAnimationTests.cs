using System;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>ICO 编码与 GIF 动画元数据测试</summary>
public class IcoAndAnimationTests
{
    #region ICO 编码
    [Fact]
    [DisplayName("Encode_ICO_PNG条目可被自身解码")]
    public void Encode_Ico_RoundTrips()
    {
        var source = TestImages.CreateSolid(32, 32, PixelFormat.Rgba32, 10, 20, 30, 128);

        var codec = new IcoCodec();
        var data = codec.Encode(source);

        Assert.Equal(0, data[0]);
        Assert.Equal(0, data[1]);
        Assert.Equal(1, data[2]);
        Assert.Equal(0, data[3]);
        Assert.Equal(1, data[4]);
        Assert.Equal(0, data[5]);
        Assert.Equal(32, data[6]);
        Assert.Equal(32, data[7]);
        Assert.Equal(22, data[18]);

        var decoded = codec.Decode(data);
        Assert.Equal(32, decoded.Width);
        Assert.Equal(32, decoded.Height);
        var pixels = decoded.GetPixelSpan();
        Assert.Equal(10, pixels[0]);
        Assert.Equal(20, pixels[1]);
        Assert.Equal(30, pixels[2]);
        Assert.Equal(128, pixels[3]);
    }

    [Fact]
    [DisplayName("Encode_ICO_256尺寸_宽高字段写0")]
    public void Encode_Ico_256_WritesZeroSize()
    {
        var source = TestImages.CreateSolid(256, 256, PixelFormat.Rgb24, 1, 2, 3);

        var data = new IcoCodec().Encode(source);

        Assert.Equal(0, data[6]);
        Assert.Equal(0, data[7]);
    }

    [Fact]
    [DisplayName("Encode_ICO_超过256_抛出异常")]
    public void Encode_Ico_TooLarge_Throws()
    {
        var source = TestImages.CreateSolid(300, 16, PixelFormat.Rgb24, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoCodec().Encode(source));
    }

    [Fact]
    [DisplayName("Encode_ICO_文件长度与条目声明一致")]
    public void Encode_Ico_SizesMatch()
    {
        var source = TestImages.CreateSolid(16, 16, PixelFormat.Rgb24, 5, 5, 5);

        var data = new IcoCodec().Encode(source);
        var declared = data[14] | data[15] << 8 | data[16] << 16 | data[17] << 24;

        Assert.Equal(data.Length - 22, declared);
    }
    #endregion

    #region 动画元数据
    [Fact]
    [DisplayName("TryReadMetadata_单帧GIF_帧数为一")]
    public void TryReadMetadata_SingleFrame()
    {
        var frame = TestImages.CreateGradient(8, 8);
        var data = new GifCodec().Encode(frame);

        var ok = new GifCodec().TryReadMetadata(data, out var metadata);

        Assert.True(ok);
        Assert.Equal(1, metadata.FrameCount);
        Assert.Single(metadata.FrameDelays);
    }

    [Fact]
    [DisplayName("TryReadMetadata_非GIF数据_返回false")]
    public void TryReadMetadata_NotGif_ReturnsFalse()
    {
        var data = new Byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 };

        Assert.False(new GifCodec().TryReadMetadata(data, out var metadata));
        Assert.Null(metadata);
    }

    [Fact]
    [DisplayName("ImageMetadata_默认包含单帧与空延时")]
    public void ImageMetadata_Defaults()
    {
        var metadata = new ImageMetadata();

        Assert.Equal(1, metadata.FrameCount);
        Assert.Empty(metadata.FrameDelays);
        Assert.Equal(0, metadata.LoopCount);
    }
    #endregion
}
