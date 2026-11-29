using System;
using System.ComponentModel;
using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>PNG 索引调色板编码测试</summary>
public class PngIndexedTests
{
    [Fact]
    [DisplayName("索引 PNG 按颜色数选择位深并逐像素往返")]
    public void IndexedRoundTripsAndPicksBitDepth()
    {
        var frame = CreatePaletteImage(2);
        var data = new PngCodec().Encode(frame, new PngEncodeOptions { Indexed = true, Colors = 2 });

        var (bitDepth, colorType) = ReadIhdr(data);
        Assert.Equal(1, bitDepth);
        Assert.Equal(3, colorType);
        Assert.True(HasChunk(data, "PLTE"));
        AssertSameRgba(frame, data);

        var four = CreatePaletteImage(4);
        Assert.Equal(2, ReadIhdr(new PngCodec().Encode(four, new PngEncodeOptions { Indexed = true, Colors = 4 })).BitDepth);

        var sixteen = CreatePaletteImage(16);
        Assert.Equal(4, ReadIhdr(new PngCodec().Encode(sixteen, new PngEncodeOptions { Indexed = true, Colors = 16 })).BitDepth);

        var full = CreatePaletteImage(64);
        Assert.Equal(8, ReadIhdr(new PngCodec().Encode(full, new PngEncodeOptions { Indexed = true })).BitDepth);
    }

    [Fact]
    [DisplayName("索引 PNG 写入 tRNS 保留二值透明")]
    public void IndexedWritesTransparency()
    {
        var frame = new ImageFrame(2, 2, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        SetPixel(pixels, 0, 255, 0, 0, 255);
        SetPixel(pixels, 1, 0, 255, 0, 255);
        SetPixel(pixels, 2, 0, 0, 255, 0);
        SetPixel(pixels, 3, 9, 9, 9, 255);

        var codec = new PngCodec();
        var data = codec.Encode(frame, new PngEncodeOptions { Indexed = true, Colors = 16 });

        Assert.True(HasChunk(data, "tRNS"));
        Assert.Equal(3, ReadIhdr(data).ColorType);

        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        Assert.Equal(255, decoded.GetPixelSpan()[3]);
        Assert.Equal(0, decoded.GetPixelSpan()[11]);
    }

    [Fact]
    [DisplayName("索引 PNG 拒绝隔行组合")]
    public void IndexedRejectsInterlaced()
    {
        var frame = CreatePaletteImage(2);

        Assert.Throws<NotSupportedException>(() => new PngCodec().Encode(frame, new PngEncodeOptions { Indexed = true, Interlaced = true }));
    }

    [Fact]
    [DisplayName("索引 PNG 保留元数据文本块")]
    public void IndexedKeepsMetadata()
    {
        var frame = CreatePaletteImage(2);
        var metadata = new ImageMetadata { Comment = "indexed" };

        var data = new PngCodec().Encode(frame, new PngEncodeOptions { Indexed = true, Metadata = metadata });

        Assert.True(HasChunk(data, "tEXt"));
        Assert.True(new PngCodec().TryReadMetadata(data, out var read));
        Assert.Equal("indexed", read.Text["Comment"]);
    }

    [Fact]
    [DisplayName("索引 PNG 可被 ImageSharp 解码且像素一致")]
    public void IndexedIsReadableByImageSharp()
    {
        var frame = CreatePaletteImage(16);
        var data = new PngCodec().Encode(frame, new PngEncodeOptions { Indexed = true, Colors = 16 });
        var ours = new PngCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var pixels = ours.GetPixelSpan();

        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(data);

        for (var x = 0; x < frame.Width; x++)
        {
            var expected = image[x, 0];
            Assert.Equal(expected.R, pixels[x * 4]);
            Assert.Equal(expected.G, pixels[x * 4 + 1]);
            Assert.Equal(expected.B, pixels[x * 4 + 2]);
            Assert.Equal(expected.A, pixels[x * 4 + 3]);
        }
    }

    private static void AssertSameRgba(ImageFrame source, Byte[] data)
    {
        var expected = ImageProcessor.Convert(source, PixelFormat.Rgba32);
        var actual = new PngCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(expected.Data.ToArray(), actual.Data.ToArray());
    }

    /// <summary>生成每通道按 8 步进的纯色块图，保证 5-5-5 调色板能精确还原</summary>
    private static ImageFrame CreatePaletteImage(Int32 colors)
    {
        var frame = new ImageFrame(colors, 1, PixelFormat.Rgb24);
        var pixels = frame.GetPixelSpan();
        for (var x = 0; x < colors; x++)
        {
            pixels[x * 3] = (Byte)((x & 7) * 32);
            pixels[x * 3 + 1] = (Byte)(((x >> 3) & 7) * 32);
            pixels[x * 3 + 2] = (Byte)(((x >> 6) & 3) * 64);
        }

        return frame;
    }

    private static void SetPixel(Span<Byte> pixels, Int32 index, Byte r, Byte g, Byte b, Byte a)
    {
        pixels[index * 4] = r;
        pixels[index * 4 + 1] = g;
        pixels[index * 4 + 2] = b;
        pixels[index * 4 + 3] = a;
    }

    private static (Int32 BitDepth, Int32 ColorType) ReadIhdr(Byte[] data) => (data[24], data[25]);

    private static Boolean HasChunk(Byte[] data, String type)
    {
        var position = 8;
        while (position + 8 <= data.Length)
        {
            var length = ((UInt32)data[position] << 24) | ((UInt32)data[position + 1] << 16) | ((UInt32)data[position + 2] << 8) | data[position + 3];
            if (length > Int32.MaxValue) return false;

            var name = Encoding.ASCII.GetString(data, position + 4, 4);
            if (name == type) return true;

            position += 12 + (Int32)length;
        }

        return false;
    }
}
