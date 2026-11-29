using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Psd;
using Xunit;

namespace XUnitTest;

/// <summary>PSD 编解码测试</summary>
public class PsdTests
{
    [Fact]
    [DisplayName("PSD RLE 往返保持 RGB 像素")]
    public void RoundTripsRgbRle()
    {
        var frame = CreateGradient(9, 7, PixelFormat.Rgb24);
        var codec = new PsdCodec();

        var data = codec.Encode(frame);

        Assert.Equal((Byte)'8', data[0]);
        Assert.Equal((Byte)'S', data[3]);
        Assert.Equal(1, data[5]);       // 版本 PSD
        Assert.Equal(3, data[12] << 8 | data[13]);
        Assert.Equal(1, data[38] << 8 | data[39]);  // RLE 压缩

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 未压缩编码可往返")]
    public void RoundTripsRgbRaw()
    {
        var frame = CreateGradient(5, 4, PixelFormat.Rgb24);
        var codec = new PsdCodec();

        var data = codec.Encode(frame, new PsdEncodeOptions { Rle = false });
        Assert.Equal(0, data[38] << 8 | data[39]);

        var decoded = codec.Decode(data);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 灰度往返")]
    public void RoundTripsGray8()
    {
        var frame = ImageFrame.Create(6, 3, PixelFormat.Gray8);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (Byte)(i * 13);

        var codec = new PsdCodec();
        var decoded = codec.Decode(codec.Encode(frame));

        Assert.Equal(PixelFormat.Gray8, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 编码把 RGBA 落为 RGB，丢弃 Alpha")]
    public void EncodesRgbaAsRgb()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        pixels[0] = 10; pixels[1] = 20; pixels[2] = 30; pixels[3] = 40;
        pixels[4] = 50; pixels[5] = 60; pixels[6] = 70; pixels[7] = 80;

        var codec = new PsdCodec();
        var decoded = codec.Decode(codec.Encode(frame));

        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(new Byte[] { 10, 20, 30, 50, 60, 70 }, decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 解码 CMYK 合并图像")]
    public void DecodesCmyk()
    {
        var data = BuildPsd(2, 1, 4, [new Byte[] { 0, 100 }, new Byte[] { 0, 50 }, [0, 0], [0, 10]]);

        var frame = new PsdCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 255, 255, 145, 195, 245 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 解码索引色合并图像")]
    public void DecodesIndexed()
    {
        var palette = new Byte[768];
        palette[0] = 10; palette[1] = 20; palette[2] = 30;
        palette[3] = 40; palette[4] = 50; palette[5] = 60;

        var data = BuildPsd(2, 1, 2, [[0, 1]], palette);

        var frame = new PsdCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 10, 20, 30, 40, 50, 60 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD RGB 四通道解码保留 Alpha")]
    public void DecodesRgbWithAlpha()
    {
        var data = BuildPsd(1, 1, 3, [[10], [20], [30], [40]]);

        var frame = new PsdCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 10, 20, 30, 40 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSB 使用 64 位段长与 32 位行计数")]
    public void DecodesPsbRle()
    {
        var data = BuildPsd(2, 1, 1, [[7, 200]], version: 2, compression: 1);

        var frame = new PsdCodec().Decode(data);

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(new Byte[] { 7, 200 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PSD 读取文件头信息")]
    public void ReadsInfo()
    {
        var codec = new PsdCodec();
        var data = codec.Encode(CreateGradient(11, 5, PixelFormat.Rgb24));

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(11, info.Width);
        Assert.Equal(5, info.Height);
        Assert.Equal("PSD", info.Format);
    }

    [Fact]
    [DisplayName("PSD 拒绝非 8 位深度")]
    public void RejectsUnsupportedDepth()
    {
        var data = BuildPsd(1, 1, 1, [[1]], depth: 16);

        var ex = Assert.Throws<NotSupportedException>(() => new PsdCodec().Decode(data));
        Assert.Contains("depth", ex.Message);
    }

    [Fact]
    [DisplayName("PSD 拒绝未知压缩方式")]
    public void RejectsUnsupportedCompression()
    {
        var data = BuildPsd(1, 1, 1, [[1]], compression: 2);

        Assert.Throws<NotSupportedException>(() => new PsdCodec().Decode(data));
    }

    [Fact]
    [DisplayName("PSD 拒绝截断数据")]
    public void RejectsTruncatedData()
    {
        Assert.Throws<InvalidDataException>(() => new PsdCodec().Decode(new Byte[] { (Byte)'8', (Byte)'B', (Byte)'P', (Byte)'S' }));
    }

    [Fact]
    [DisplayName("通过 ImageCodecs 门面识别并读写 PSD")]
    public void WorksThroughFacade()
    {
        var frame = CreateGradient(4, 3, PixelFormat.Rgb24);
        var data = ImageCodecs.Encode(frame, "psd");

        Assert.Equal("PSD", ImageCodecs.DetectFormat(data));

        var decoded = ImageCodecs.Decode(data, PixelFormat.Rgb24);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height, PixelFormat format)
    {
        var frame = ImageFrame.Create(width, height, format);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (Byte)(i * 7 % 256);

        return frame;
    }

    private static Byte[] BuildPsd(Int32 width, Int32 height, Int32 mode, Byte[][] planes, Byte[] palette = null, Int32 version = 1, Int32 depth = 8, Int32 compression = 0)
    {
        var ms = new MemoryStream();

        void WriteU16(Stream stream, Int32 value)
        {
            stream.WriteByte((Byte)(value >> 8));
            stream.WriteByte((Byte)value);
        }

        void WriteU32(Stream stream, UInt32 value)
        {
            stream.WriteByte((Byte)(value >> 24));
            stream.WriteByte((Byte)(value >> 16));
            stream.WriteByte((Byte)(value >> 8));
            stream.WriteByte((Byte)value);
        }

        void WriteLength(Int32 value)
        {
            if (version == 2)
            {
                WriteU32(ms, 0);
                WriteU32(ms, (UInt32)value);
            }
            else
            {
                WriteU32(ms, (UInt32)value);
            }
        }

        ms.WriteByte((Byte)'8');
        ms.WriteByte((Byte)'B');
        ms.WriteByte((Byte)'P');
        ms.WriteByte((Byte)'S');
        WriteU16(ms, version);
        for (var i = 0; i < 6; i++) ms.WriteByte(0);
        WriteU16(ms, planes.Length);
        WriteU32(ms, (UInt32)height);
        WriteU32(ms, (UInt32)width);
        WriteU16(ms, depth);
        WriteU16(ms, mode);

        var color = palette ?? [];
        WriteLength(color.Length);
        ms.Write(color, 0, color.Length);
        WriteLength(0);
        WriteLength(0);

        WriteU16(ms, compression);
        if (compression == 0)
        {
            foreach (var plane in planes) ms.Write(plane, 0, plane.Length);
        }
        else
        {
            var rows = new List<Byte[]>();
            for (var c = 0; c < planes.Length; c++)
            {
                for (var y = 0; y < height; y++)
                {
                    var row = new Byte[width + 1];
                    row[0] = (Byte)(width - 1);
                    Array.Copy(planes[c], y * width, row, 1, width);
                    rows.Add(row);
                }
            }

            foreach (var row in rows)
            {
                if (version == 2) WriteU32(ms, (UInt32)row.Length);
                else WriteU16(ms, row.Length);
            }

            foreach (var row in rows) ms.Write(row, 0, row.Length);
        }

        return ms.ToArray();
    }
}
