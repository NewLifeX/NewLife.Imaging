using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>Radiance HDR 编解码测试</summary>
public class HdrTests
{
    [Fact]
    [DisplayName("HDR RLE 往返保持浮点像素")]
    public void RoundTripsRle()
    {
        var frame = CreateFloatFrame(16, 8);
        var codec = new HdrCodec();

        var data = codec.Encode(frame);
        var header = Encoding.ASCII.GetString(data, 0, 64);
        Assert.Contains("FORMAT=32-bit_rle_rgbe", header);
        Assert.Contains("-Y 8 +X 16", header);

        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });
        AssertSameFloat(frame, decoded, 0.01f);
    }

    [Fact]
    [DisplayName("HDR 平坦写入可往返")]
    public void RoundTripsFlat()
    {
        var frame = CreateFloatFrame(16, 8);
        var codec = new HdrCodec();

        var data = codec.Encode(frame, new HdrEncodeOptions { Rle = false });
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        AssertSameFloat(frame, decoded, 0.01f);
    }

    [Fact]
    [DisplayName("宽度小于 8 时退化为平坦写入")]
    public void NarrowImageUsesFlat()
    {
        var frame = CreateFloatFrame(4, 2);
        var codec = new HdrCodec();

        var data = codec.Encode(frame);
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        Assert.Equal(4, decoded.Width);
        AssertSameFloat(frame, decoded, 0.01f);
    }

    [Fact]
    [DisplayName("HDR 新式逐通道 RLE 解码")]
    public void DecodesNewStyleRle()
    {
        var header = Encoding.ASCII.GetBytes("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 1 +X 8\n");
        var data = new Byte[header.Length + 4 + 8];
        header.CopyTo(data, 0);
        var position = header.Length;
        data[position++] = 2;
        data[position++] = 2;
        data[position++] = 0;
        data[position++] = 8;
        // 四个通道各一个 136 的重复包（128+8），值依次 128/64/32/129
        foreach (var value in new Byte[] { 128, 64, 32, 129 })
        {
            data[position++] = 136;
            data[position++] = value;
        }

        var frame = new HdrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });
        var floats = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());

        for (var x = 0; x < 8; x++)
        {
            Assert.Equal(1.0f, floats[x * 4], 3);
            Assert.Equal(0.5f, floats[x * 4 + 1], 3);
            Assert.Equal(0.25f, floats[x * 4 + 2], 3);
            Assert.Equal(1f, floats[x * 4 + 3], 3);
        }
    }

    [Fact]
    [DisplayName("HDR 旧式 RLE 重复包解码")]
    public void DecodesOldStyleRle()
    {
        var header = Encoding.ASCII.GetBytes("#?RGBE\nFORMAT=32-bit_rle_rgbe\n\n-Y 1 +X 4\n");
        var data = new Byte[header.Length + 8 + 4];
        header.CopyTo(data, 0);
        var position = header.Length;
        foreach (var value in new Byte[] { 128, 64, 32, 129, 128, 64, 32, 129 })
        {
            data[position++] = value;
        }
        data[position++] = 1;
        data[position++] = 1;
        data[position++] = 1;
        data[position] = 2;

        var frame = new HdrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });
        var floats = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());

        Assert.Equal(4, frame.Width);
        for (var x = 0; x < 4; x++)
        {
            Assert.Equal(1.0f, floats[x * 4], 3);
            Assert.Equal(1f, floats[x * 4 + 3], 3);
        }
    }

    [Fact]
    [DisplayName("HDR 识别、注册与文件头读取")]
    public void DetectsAndReadsInfo()
    {
        var codec = new HdrCodec();
        var data = codec.Encode(CreateFloatFrame(9, 3));

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("HDR", format);
        Assert.IsType<HdrCodec>(ImageCodecs.FindByExtension("hdr"));
        Assert.IsType<HdrCodec>(ImageCodecs.FindByData(data));
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal((9, 3), (info.Width, info.Height));
        Assert.False(codec.CanDecode(Encoding.ASCII.GetBytes("not an hdr")));
    }

    private static ImageFrame CreateFloatFrame(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.RgbaFloat32);
        var floats = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                floats[i] = x * 0.25f;
                floats[i + 1] = y * 0.5f;
                floats[i + 2] = (x + y) * 0.125f;
                floats[i + 3] = 1f;
            }
        }

        return frame;
    }

    private static void AssertSameFloat(ImageFrame expected, ImageFrame actual, Single tolerance)
    {
        Assert.Equal(PixelFormat.RgbaFloat32, actual.Format);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);

        var left = MemoryMarshal.Cast<Byte, Single>(expected.GetPixelSpan());
        var right = MemoryMarshal.Cast<Byte, Single>(actual.GetPixelSpan());
        for (var i = 0; i < left.Length; i++)
        {
            var allowed = Math.Max(1e-3f, Math.Abs(left[i]) * tolerance);
            Assert.True(Math.Abs(left[i] - right[i]) <= allowed, $"index={i} expected={left[i]} actual={right[i]}");
        }
    }
}
