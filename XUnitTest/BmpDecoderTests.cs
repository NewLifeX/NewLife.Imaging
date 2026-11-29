using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>BMP 解码器单元测试</summary>
public class BmpDecoderTests
{
    [Fact]
    [DisplayName("1 位调色板 BMP 按位展开索引")]
    public void DecodesOneBitPalette()
    {
        var palette = new Byte[] { 0, 0, 0, 255, 255, 255 };
        var pixels = new Byte[] { 0b1010_1010, 0, 0, 0 };
        var frame = new BmpCodec().Decode(CreateBmp(8, 1, 1, 0, palette, pixels));

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        for (var x = 0; x < 8; x++)
        {
            var expected = x % 2 == 0 ? 255 : 0;
            Assert.Equal(expected, frame.Data.Span[x * 3]);
            Assert.Equal(expected, frame.Data.Span[x * 3 + 1]);
            Assert.Equal(expected, frame.Data.Span[x * 3 + 2]);
        }
    }

    [Fact]
    [DisplayName("4 位调色板 BMP 每字节展开两个索引")]
    public void DecodesFourBitPalette()
    {
        var palette = new Byte[16 * 3];
        palette[3] = 255; // 索引 1 = 红
        palette[7] = 255; // 索引 2 = 绿

        var pixels = new Byte[] { 0x12, 0, 0, 0 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 4, 0, palette, pixels));

        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.Span[..6].ToArray());
    }

    [Fact]
    [DisplayName("2 位调色板 BMP 每字节展开四个索引")]
    public void DecodesTwoBitPalette()
    {
        var palette = new Byte[] { 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255 };
        var pixels = new Byte[] { 0b00_01_10_11, 0, 0, 0 };
        var frame = new BmpCodec().Decode(CreateBmp(4, 1, 2, 0, palette, pixels));

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255 }, frame.Data.Span[..12].ToArray());
    }

    [Fact]
    [DisplayName("8 位调色板 BMP 按索引取色")]
    public void DecodesEightBitPalette()
    {
        var palette = new Byte[256 * 3];
        palette[3] = 10; palette[4] = 20; palette[5] = 30;
        palette[6] = 40; palette[7] = 50; palette[8] = 60;

        var pixels = new Byte[] { 1, 2, 0, 0 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 8, 0, palette, pixels));

        Assert.Equal(new Byte[] { 10, 20, 30, 40, 50, 60 }, frame.Data.Span[..6].ToArray());
    }

    [Fact]
    [DisplayName("16 位 BI_RGB 按 5-5-5 掩码扩展为 8 位通道")]
    public void DecodesSixteenBitFiveFiveFive()
    {
        var pixels = new Byte[] { 0x00, 0x7C, 0x1F, 0x00 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 16, 0, null, pixels));

        Assert.Equal(new Byte[] { 255, 0, 0, 0, 0, 255 }, frame.Data.Span[..6].ToArray());
    }

    [Fact]
    [DisplayName("16 位 BI_BITFIELDS 按自定义 5-6-5 掩码解码")]
    public void DecodesSixteenBitBitFields()
    {
        var pixels = new Byte[] { 0x00, 0xF8, 0xE0, 0x07 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 16, 3, null, pixels, 0xF800, 0x07E0, 0x001F));

        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.Span[..6].ToArray());
    }

    [Fact]
    [DisplayName("32 位 BMP 检测 Alpha 并保留透明通道")]
    public void DecodesThirtyTwoBitAlpha()
    {
        var pixels = new Byte[] { 10, 20, 30, 128, 40, 50, 60, 255 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 32, 0, null, pixels));

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 30, 20, 10, 128, 60, 50, 40, 255 }, frame.Data.Span[..8].ToArray());
    }

    [Fact]
    [DisplayName("32 位 BI_ALPHABITFIELDS 按掩码解码并保留 Alpha")]
    public void DecodesAlphaBitFields()
    {
        var pixels = new Byte[] { 10, 20, 30, 128 };
        var frame = new BmpCodec().Decode(CreateBmp(1, 1, 32, 6, null, pixels, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000));

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 10, 20, 30, 128 }, frame.Data.Span[..4].ToArray());
    }

    [Fact]
    [DisplayName("24 位 BMP 默认自底向上，负高度时改为自顶向下")]
    public void DecodesTopDownRows()
    {
        var pixels = new Byte[] { 3, 2, 1, 0, 6, 5, 4, 0 };

        var bottomUp = new BmpCodec().Decode(CreateBmp(1, 2, 24, 0, null, pixels));
        Assert.Equal(new Byte[]{ 4, 5, 6 }, bottomUp.Data.Span[..3].ToArray());
        Assert.Equal(new Byte[]{ 1, 2, 3 }, bottomUp.Data.Span[3..6].ToArray());

        var topDown = new BmpCodec().Decode(CreateBmp(1, -2, 24, 0, null, pixels));
        Assert.Equal(new Byte[]{ 1, 2, 3 }, topDown.Data.Span[..3].ToArray());
        Assert.Equal(new Byte[]{ 4, 5, 6 }, topDown.Data.Span[3..6].ToArray());
    }

    [Fact]
    [DisplayName("RLE8 编码按行解码并处理绝对模式")]
    public void DecodesRle8()
    {
        var palette = new Byte[256 * 3];
        palette[3] = 255; // 索引 1 = 红
        palette[7] = 255; // 索引 2 = 绿

        // 自底向上：底行 3 个索引 1；顶行绝对模式 0,2,1；结束
        var pixels = new Byte[]
        {
            0x03, 0x01, 0x00, 0x00,
            0x00, 0x03, 0x00, 0x02, 0x01, 0x00,
            0x00, 0x01,
        };
        var frame = new BmpCodec().Decode(CreateBmp(3, 2, 8, 1, palette, pixels));

        Assert.Equal(new Byte[] { 0, 0, 0, 0, 255, 0, 255, 0, 0 }, frame.Data.Span[..9].ToArray());
        Assert.Equal(new Byte[] { 255, 0, 0, 255, 0, 0, 255, 0, 0 }, frame.Data.Span[9..18].ToArray());
    }

    [Fact]
    [DisplayName("RLE4 编码按高低位拆出两个索引")]
    public void DecodesRle4()
    {
        var palette = new Byte[16 * 3];
        palette[3] = 255; // 索引 1 = 红
        palette[7] = 255; // 索引 2 = 绿

        var pixels = new Byte[] { 0x02, 0x12, 0x00, 0x01 };
        var frame = new BmpCodec().Decode(CreateBmp(2, 1, 4, 2, palette, pixels));

        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.Span[..6].ToArray());
    }

    /// <summary>构造最小 BMP 文件，paletteRgb 为 RGB 三元组，pixels 为紧密排列的像素数据</summary>
    internal static Byte[] CreateBmp(Int32 width, Int32 height, Int32 bitCount, Int32 compression, Byte[] paletteRgb, Byte[] pixels, UInt32 redMask = 0, UInt32 greenMask = 0, UInt32 blueMask = 0, UInt32 alphaMask = 0)
    {
        const Int32 headerSize = 40;

        var entries = paletteRgb == null ? 0 : paletteRgb.Length / 3;
        var paletteBytes = entries * 4;
        var maskBytes = compression == 3 ? 12 : compression == 6 ? 16 : 0;
        var pixelOffset = 14 + headerSize + maskBytes + paletteBytes;

        var data = new Byte[pixelOffset + pixels.Length];
        data[0] = (Byte)'B';
        data[1] = (Byte)'M';
        WriteLE32(data, 2, data.Length);
        WriteLE32(data, 10, pixelOffset);
        WriteLE32(data, 14, headerSize);
        WriteLE32(data, 18, width);
        WriteLE32(data, 22, height);
        WriteLE16(data, 26, 1);
        WriteLE16(data, 28, bitCount);
        WriteLE32(data, 30, compression);
        WriteLE32(data, 34, pixels.Length);

        var offset = 14 + headerSize;
        if (maskBytes > 0)
        {
            WriteLE32(data, offset, (Int32)redMask);
            WriteLE32(data, offset + 4, (Int32)greenMask);
            WriteLE32(data, offset + 8, (Int32)blueMask);
            if (compression == 6) WriteLE32(data, offset + 12, (Int32)alphaMask);
            offset += maskBytes;
        }

        for (var i = 0; i < entries; i++)
        {
            data[offset + i * 4] = paletteRgb[i * 3 + 2];
            data[offset + i * 4 + 1] = paletteRgb[i * 3 + 1];
            data[offset + i * 4 + 2] = paletteRgb[i * 3];
        }

        pixels.CopyTo(data, pixelOffset);

        return data;
    }

    private static void WriteLE16(Byte[] buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
    }

    private static void WriteLE32(Byte[] buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (Byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (Byte)((value >> 24) & 0xFF);
    }
}
