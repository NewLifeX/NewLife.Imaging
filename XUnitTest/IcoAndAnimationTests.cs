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

    #region CUR 与 DIB
    [Fact]
    [DisplayName("CUR 光标文件解码")]
    public void DecodeCurWithPngEntry()
    {
        var png = new PngCodec().Encode(TestImages.CreateSolid(2, 2, PixelFormat.Rgba32, 1, 2, 3, 255));
        var cur = new Byte[22 + png.Length];
        cur[2] = 2;
        cur[4] = 1;
        cur[6] = 2;
        cur[7] = 2;
        WriteU16(cur, 10, 3);
        WriteU16(cur, 12, 4);
        WriteU32(cur, 14, png.Length);
        WriteU32(cur, 18, 22);
        png.CopyTo(cur, 22);

        var frame = new IcoCodec().Decode(cur);

        Assert.Equal(2, frame.Width);
        Assert.Equal(2, frame.Height);
        Assert.Equal(new Byte[] { 1, 2, 3, 255 }, frame.GetPixelSpan()[..4].ToArray());
    }

    [Fact]
    [DisplayName("ANI 多帧编码解码保持帧数与延时")]
    public void AniRoundTripsFramesAndRate()
    {
        var frames = new[]
        {
            TestImages.CreateSolid(16, 16, PixelFormat.Rgba32, 255, 0, 0, 255),
            TestImages.CreateSolid(16, 16, PixelFormat.Rgba32, 0, 0, 255, 255),
        };
        var codec = new AniCodec();
        var data = codec.EncodeFrames(frames, new AniEncodeOptions { RateMilliseconds = 100 });

        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(data, 0, 4));
        Assert.Equal("ACON", System.Text.Encoding.ASCII.GetString(data, 8, 4));

        using var reader = codec.OpenFrames(data);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(TimeSpan.FromMilliseconds(100), reader.GetFrameInfo(0).Duration);
        Assert.Equal(new Byte[] { 255, 0, 0, 255 }, reader.DecodeFrame(0).GetPixelSpan()[..4].ToArray());
        Assert.Equal(new Byte[] { 0, 0, 255, 255 }, reader.DecodeFrame(1).GetPixelSpan()[..4].ToArray());
    }

    [Fact]
    [DisplayName("CUR 光标编码写入热点并通过 DIB 解码")]
    public void EncodesCurWithHotspot()
    {
        var source = TestImages.CreateSolid(4, 3, PixelFormat.Rgba32, 10, 20, 30, 255);
        source.GetPixelSpan()[3] = 0;

        var codec = new IcoCodec();
        var data = codec.EncodeCursor(source, 1, 2);

        Assert.Equal(2, data[2]);
        Assert.Equal(1, data[10] | data[11] << 8);
        Assert.Equal(2, data[12] | data[13] << 8);
        Assert.Equal(40, data[22] | data[23] << 8 | data[24] << 16 | data[25] << 24);
        Assert.Equal(32, data[36] | data[37] << 8);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(0, decoded.GetPixelSpan()[3]);
        Assert.Equal(new Byte[] { 10, 20, 30, 255 }, decoded.GetPixelSpan()[4..8].ToArray());
    }

    [Fact]
    [DisplayName("ICO DIB 条目应用 AND 透明掩码")]
    public void DecodeIcoDibWithAndMask()
    {
        const Int32 width = 2;
        const Int32 height = 1;
        var dib = new Byte[40 + width * height * 4 + 4];
        WriteU32(dib, 0, 40);
        WriteU32(dib, 4, width);
        WriteU32(dib, 8, height * 2);
        WriteU16(dib, 12, 1);
        WriteU16(dib, 14, 32);

        const Int32 xorOffset = 40;
        dib[xorOffset] = 255;
        dib[xorOffset + 1] = 0;
        dib[xorOffset + 2] = 0;
        dib[xorOffset + 3] = 255;
        dib[xorOffset + 4] = 0;
        dib[xorOffset + 5] = 0;
        dib[xorOffset + 6] = 255;
        dib[xorOffset + 7] = 255;
        dib[xorOffset + 8] = 0x40;

        var ico = new Byte[22 + dib.Length];
        ico[2] = 1;
        ico[4] = 1;
        ico[6] = width;
        ico[7] = height;
        WriteU32(ico, 14, dib.Length);
        WriteU32(ico, 18, 22);
        dib.CopyTo(ico, 22);

        var frame = new IcoCodec().Decode(ico);
        var pixels = frame.GetPixelSpan();

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 0, 0, 255, 255 }, pixels[..4].ToArray());
        Assert.Equal(0, pixels[7]);
    }

    private static void WriteU16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteU32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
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
