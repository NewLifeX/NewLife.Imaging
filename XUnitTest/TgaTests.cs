using System;
using System.ComponentModel;
using System.IO;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>TGA 编解码测试</summary>
public class TgaTests
{
    [Fact]
    [DisplayName("TGA RLE 往返保持 24 位像素")]
    public void RoundTripsRle()
    {
        var frame = CreateGradient(9, 7, PixelFormat.Rgb24);
        var codec = new TgaCodec();

        var data = codec.Encode(frame);

        Assert.Equal(10, data[2]);      // RLE 真彩色
        Assert.Equal(24, data[16]);
        Assert.Equal(0x20, data[17] & 0x20);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 未压缩编码可往返")]
    public void RoundTripsUncompressed()
    {
        var frame = CreateGradient(5, 4, PixelFormat.Rgb24);
        var codec = new TgaCodec();

        var data = codec.Encode(frame, new TgaEncodeOptions { Rle = false });
        Assert.Equal(2, data[2]);

        var decoded = codec.Decode(data);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 32 位往返保留 Alpha")]
    public void RoundTripsAlpha()
    {
        var frame = ImageFrame.Create(4, 4, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 10;
            pixels[i + 1] = 20;
            pixels[i + 2] = 30;
            pixels[i + 3] = (Byte)(i == 0 ? 128 : 255);
        }

        var codec = new TgaCodec();
        var data = codec.Encode(frame);

        Assert.Equal(32, data[16]);
        Assert.Equal(8, data[17] & 0x0F);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 左下原点编码后解码方向正确")]
    public void BottomOriginIsRestored()
    {
        var frame = CreateGradient(3, 2, PixelFormat.Rgb24);
        var codec = new TgaCodec();

        var top = codec.Encode(frame);
        var bottom = codec.Encode(frame, new TgaEncodeOptions { TopOrigin = false });

        Assert.Equal(0x20, top[17] & 0x20);
        Assert.Equal(0, bottom[17] & 0x20);
        Assert.Equal(frame.Data.ToArray(), codec.Decode(bottom).Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 灰度往返保持像素")]
    public void RoundTripsGray()
    {
        var frame = ImageFrame.Create(4, 3, PixelFormat.Gray8);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (Byte)(i * 17);

        var codec = new TgaCodec();
        var data = codec.Encode(frame);

        Assert.Equal(11, data[2]);      // RLE 灰度
        Assert.Equal(8, data[16]);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Gray8, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 16 位 A1R5G5B5 编码可往返")]
    public void Encodes16BitTrueColor()
    {
        var frame = TestImages.CreateSolid(2, 1, PixelFormat.Rgba32, 255, 0, 0, 255);

        var codec = new TgaCodec();
        var data = codec.Encode(frame, new TgaEncodeOptions { BitsPerPixel = 16 });
        Assert.Equal(10, data[2]);
        Assert.Equal(16, data[16]);
        Assert.Equal(1, data[17] & 0x0F);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(new Byte[] { 248, 0, 0, 255, 248, 0, 0, 255 }, decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 解码 16 位真彩色并扩展 5-5-5")]
    public void Decodes16BitTrueColor()
    {
        var data = new Byte[18 + 4];
        data[2] = 2;
        WriteU16(data, 12, 2);
        WriteU16(data, 14, 1);
        data[16] = 16;
        data[17] = 0x20;
        WriteU16(data, 18, 0x7C00);
        WriteU16(data, 20, 0x03E0);

        var frame = new TgaCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 248, 0, 0, 0, 248, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 解码 8 位调色板")]
    public void DecodesPalette()
    {
        var data = new Byte[18 + 6 + 2];
        data[1] = 1;
        data[2] = 1;
        WriteU16(data, 5, 2);
        data[7] = 24;
        WriteU16(data, 12, 2);
        WriteU16(data, 14, 1);
        data[16] = 8;
        data[17] = 0x20;
        // 调色板 B,G,R：先红后绿
        data[20] = 255;
        data[22] = 255;
        data[24] = 0;
        data[25] = 1;

        var frame = new TgaCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 解码左右扫描方向时镜像像素")]
    public void DecodesRightToLeft()
    {
        var data = new Byte[18 + 6];
        data[2] = 2;
        WriteU16(data, 12, 2);
        WriteU16(data, 14, 1);
        data[16] = 24;
        data[17] = 0x30;
        data[20] = 255;
        data[22] = 255;

        var frame = new TgaCodec().Decode(data);

        Assert.Equal(new Byte[] { 0, 255, 0, 255, 0, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("TGA 识别、注册与截断校验")]
    public void DetectsAndValidates()
    {
        var frame = CreateGradient(4, 4, PixelFormat.Rgb24);
        var codec = new TgaCodec();
        var data = codec.Encode(frame);

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("TGA", format);
        Assert.IsType<TgaCodec>(ImageCodecs.FindByExtension("tga"));
        Assert.IsType<TgaCodec>(ImageCodecs.FindByData(data));
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal((4, 4), (info.Width, info.Height));

        Assert.False(codec.CanDecode(new Byte[8]));
        Assert.Throws<InvalidDataException>(() => codec.Decode(new Byte[18]));
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height, PixelFormat format)
    {
        var frame = new ImageFrame(width, height, format);
        var pixels = frame.GetPixelSpan();
        var bytes = format.GetBytesPerPixel();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * bytes;
                if (bytes == 1)
                {
                    pixels[i] = (Byte)(x * 20 + y);
                    continue;
                }

                pixels[i] = (Byte)(x * 20);
                pixels[i + 1] = (Byte)(y * 30);
                pixels[i + 2] = (Byte)(x + y);
                if (bytes == 4) pixels[i + 3] = 255;
            }
        }

        return frame;
    }

    private static void WriteU16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }
}
