using System;
using System.ComponentModel;

using ImageMagick;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>TIFF 低字节、Planar 与 BigTIFF 解码测试</summary>
public class TiffAdvancedTests
{
    [Fact]
    [DisplayName("TIFF 4 位调色板解码")]
    public void DecodesLowBitPalette()
    {
        var frame = new TiffCodec().Decode(BuildPaletteTiff());

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF Planar 三平面解码为 RGB")]
    public void DecodesPlanar()
    {
        var frame = new TiffCodec().Decode(BuildPlanarTiff());

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 0, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("BigTIFF RGB 解码")]
    public void DecodesBigTiff()
    {
        var frame = new TiffCodec().Decode(BuildBigTiff());

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 1, 2, 3, 4, 5, 6 }, frame.Data.ToArray());
    }

    [Theory]
    [InlineData("group4")]
    [InlineData("group3")]
    [DisplayName("TIFF CCITT G3/G4 解码")]
    public void DecodesCcitt(String compression)
    {
        using var image = new MagickImage(MagickColors.White, 16u, 8u);
        using (var pixels = image.GetPixels())
        {
            for (var y = 2; y < 6; y++)
            {
                for (var x = 2; x < 10; x++) pixels.SetPixel(x, y, new Byte[] { 0, 0, 0 });
            }
        }
        image.Settings.SetDefine("tiff:compression", compression);
        var data = image.ToByteArray(MagickFormat.Tiff);

        var frame = new TiffCodec().Decode(data);

        Assert.Equal(16, frame.Width);
        Assert.Equal(8, frame.Height);
        Assert.Equal(255, frame.GetRowSpan(0)[0]);
        Assert.Equal(0, frame.GetRowSpan(2)[2]);
        Assert.Equal(255, frame.GetRowSpan(2)[10]);
        Assert.Equal(0, frame.GetRowSpan(5)[9]);
    }

    [Fact]
    [DisplayName("TIFF JPEG 条带解码")]
    public void DecodesJpegStrip()
    {
        var frame = TestImages.CreateGradient(4, 2);
        var jpeg = new JpegCodec().Encode(frame, 95);
        var tiff = BuildJpegTiff(jpeg, 4, 2);
        var decoded = new TiffCodec().Decode(tiff);

        var expected = new JpegCodec().Decode(jpeg);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(expected.ToArray(), decoded.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 瓦片编码可往返")]
    public void EncodesTiles()
    {
        var source = TestImages.CreateGradient(5, 3);
        var codec = new TiffCodec();
        var data = codec.Encode(source, new TiffEncodeOptions { Tiled = true, TileWidth = 2, TileHeight = 2 });

        Assert.Equal(source.ToArray(), codec.Decode(data).ToArray());
    }

    [Fact]
    [DisplayName("TIFF 瓦片解码并拼接边缘")]
    public void DecodesTiles()
    {
        var frame = new TiffCodec().Decode(BuildTileTiff());

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("BigTIFF 编码可往返")]
    public void EncodesBigTiff()
    {
        var source = TestImages.CreateGradient(5, 3);
        var codec = new TiffCodec();
        var data = codec.Encode(source, new TiffEncodeOptions { BigTiff = true });

        Assert.Equal(43, BitConverter.ToInt16(data, 2));
        Assert.Equal(source.ToArray(), codec.Decode(data).ToArray());
    }

    private static Byte[] BuildPaletteTiff()
    {
        const Int32 count = 10;
        const Int32 ifdOffset = 8;
        const Int32 ifdSize = 2 + count * 12 + 4;
        const Int32 dataOffset = ifdOffset + ifdSize;
        const Int32 colorMapOffset = dataOffset + 1;
        var data = new Byte[colorMapOffset + 48 * 2];

        Write16(data, 0, 0x4949);
        Write16(data, 2, 42);
        Write32(data, 4, ifdOffset);
        Write16(data, ifdOffset, count);

        var entry = ifdOffset + 2;
        WriteEntry(data, ref entry, 256, 3, 1, 2);
        WriteEntry(data, ref entry, 257, 3, 1, 1);
        WriteEntry(data, ref entry, 258, 3, 1, 4);
        WriteEntry(data, ref entry, 259, 3, 1, 1);
        WriteEntry(data, ref entry, 262, 3, 1, 3);
        WriteEntry(data, ref entry, 273, 4, 1, dataOffset);
        WriteEntry(data, ref entry, 277, 3, 1, 1);
        WriteEntry(data, ref entry, 278, 4, 1, 1);
        WriteEntry(data, ref entry, 279, 4, 1, 1);
        WriteEntry(data, ref entry, 320, 3, 48, colorMapOffset);

        data[dataOffset] = 0x01;
        Write16(data, colorMapOffset, 0xFFFF);
        Write16(data, colorMapOffset + 16 * 2 + 2, 0xFFFF);

        return data;
    }

    private static Byte[] BuildPlanarTiff()
    {
        const Int32 count = 10;
        const Int32 ifdOffset = 8;
        const Int32 ifdSize = 2 + count * 12 + 4;
        const Int32 arrayOffset = ifdOffset + ifdSize;
        const Int32 countsOffset = arrayOffset + 12;
        const Int32 planesOffset = countsOffset + 12;
        var data = new Byte[planesOffset + 12];

        Write16(data, 0, 0x4949);
        Write16(data, 2, 42);
        Write32(data, 4, ifdOffset);
        Write16(data, ifdOffset, count);

        var entry = ifdOffset + 2;
        WriteEntry(data, ref entry, 256, 3, 1, 2);
        WriteEntry(data, ref entry, 257, 3, 1, 2);
        WriteEntry(data, ref entry, 258, 3, 1, 8);
        WriteEntry(data, ref entry, 259, 3, 1, 1);
        WriteEntry(data, ref entry, 262, 3, 1, 2);
        WriteEntry(data, ref entry, 273, 4, 3, arrayOffset);
        WriteEntry(data, ref entry, 277, 3, 1, 3);
        WriteEntry(data, ref entry, 278, 4, 1, 2);
        WriteEntry(data, ref entry, 279, 4, 3, countsOffset);
        WriteEntry(data, ref entry, 284, 3, 1, 2);

        Write32(data, arrayOffset, planesOffset);
        Write32(data, arrayOffset + 4, planesOffset + 4);
        Write32(data, arrayOffset + 8, planesOffset + 8);
        Write32(data, countsOffset, 4);
        Write32(data, countsOffset + 4, 4);
        Write32(data, countsOffset + 8, 4);

        data[planesOffset] = 255;
        data[planesOffset + 3] = 255;
        data[planesOffset + 4 + 1] = 255;
        data[planesOffset + 8 + 2] = 255;

        return data;
    }

    private static Byte[] BuildJpegTiff(Byte[] jpeg, Int32 width, Int32 height)
    {
        const Int32 count = 9;
        const Int32 ifdOffset = 8;
        const Int32 ifdSize = 2 + count * 12 + 4;
        const Int32 dataOffset = ifdOffset + ifdSize;
        var data = new Byte[dataOffset + jpeg.Length];

        Write16(data, 0, 0x4949);
        Write16(data, 2, 42);
        Write32(data, 4, ifdOffset);
        Write16(data, ifdOffset, count);

        var entry = ifdOffset + 2;
        WriteEntry(data, ref entry, 256, 4, 1, width);
        WriteEntry(data, ref entry, 257, 4, 1, height);
        WriteEntry(data, ref entry, 258, 3, 1, 8);
        WriteEntry(data, ref entry, 259, 3, 1, 7);
        WriteEntry(data, ref entry, 262, 3, 1, 2);
        WriteEntry(data, ref entry, 273, 4, 1, dataOffset);
        WriteEntry(data, ref entry, 277, 3, 1, 3);
        WriteEntry(data, ref entry, 278, 4, 1, height);
        WriteEntry(data, ref entry, 279, 4, 1, jpeg.Length);

        jpeg.CopyTo(data, dataOffset);

        return data;
    }

    private static Byte[] BuildTileTiff()
    {
        const Int32 count = 11;
        const Int32 ifdOffset = 8;
        const Int32 ifdSize = 2 + count * 12 + 4;
        const Int32 offsetsOffset = ifdOffset + ifdSize;
        const Int32 countsOffset = offsetsOffset + 8;
        const Int32 tilesOffset = countsOffset + 8;
        var data = new Byte[tilesOffset + 12];

        Write16(data, 0, 0x4949);
        Write16(data, 2, 42);
        Write32(data, 4, ifdOffset);
        Write16(data, ifdOffset, count);

        var entry = ifdOffset + 2;
        WriteEntry(data, ref entry, 256, 3, 1, 3);
        WriteEntry(data, ref entry, 257, 3, 1, 1);
        WriteEntry(data, ref entry, 258, 3, 1, 8);
        WriteEntry(data, ref entry, 259, 3, 1, 1);
        WriteEntry(data, ref entry, 262, 3, 1, 2);
        WriteEntry(data, ref entry, 277, 3, 1, 3);
        WriteEntry(data, ref entry, 322, 3, 1, 2);
        WriteEntry(data, ref entry, 323, 3, 1, 1);
        WriteEntry(data, ref entry, 324, 4, 2, offsetsOffset);
        WriteEntry(data, ref entry, 325, 4, 2, countsOffset);
        WriteEntry(data, ref entry, 284, 3, 1, 1);

        Write32(data, offsetsOffset, tilesOffset);
        Write32(data, offsetsOffset + 4, tilesOffset + 6);
        Write32(data, countsOffset, 6);
        Write32(data, countsOffset + 4, 6);

        for (var i = 0; i < 6; i++) data[tilesOffset + i] = (Byte)(i + 1);
        data[tilesOffset + 6] = 7;
        data[tilesOffset + 7] = 8;
        data[tilesOffset + 8] = 9;

        return data;
    }

    private static Byte[] BuildBigTiff()
    {
        const Int32 count = 9;
        const Int32 ifdOffset = 16;
        const Int32 ifdSize = 8 + count * 20 + 8;
        const Int32 dataOffset = ifdOffset + ifdSize;
        var data = new Byte[dataOffset + 6];

        Write16(data, 0, 0x4949);
        Write16(data, 2, 43);
        Write16(data, 4, 8);
        Write16(data, 6, 0);
        Write64(data, 8, ifdOffset);
        Write64(data, ifdOffset, count);

        var entry = ifdOffset + 8;
        WriteBigEntry(data, ref entry, 256, 4, 2);
        WriteBigEntry(data, ref entry, 257, 4, 1);
        WriteBigEntry(data, ref entry, 258, 3, 8);
        WriteBigEntry(data, ref entry, 259, 3, 1);
        WriteBigEntry(data, ref entry, 262, 3, 2);
        WriteBigEntry(data, ref entry, 273, 4, dataOffset);
        WriteBigEntry(data, ref entry, 277, 3, 3);
        WriteBigEntry(data, ref entry, 278, 4, 1);
        WriteBigEntry(data, ref entry, 279, 4, 6);

        data[dataOffset] = 1;
        data[dataOffset + 1] = 2;
        data[dataOffset + 2] = 3;
        data[dataOffset + 3] = 4;
        data[dataOffset + 4] = 5;
        data[dataOffset + 5] = 6;

        return data;
    }

    private static void WriteEntry(Byte[] data, ref Int32 offset, Int32 tag, Int32 type, Int32 count, Int32 value)
    {
        Write16(data, offset, tag);
        Write16(data, offset + 2, type);
        Write32(data, offset + 4, count);
        Write32(data, offset + 8, value);
        offset += 12;
    }

    private static void WriteBigEntry(Byte[] data, ref Int32 offset, Int32 tag, Int32 type, Int64 value)
    {
        Write16(data, offset, tag);
        Write16(data, offset + 2, type);
        Write64(data, offset + 4, 1);
        Write64(data, offset + 12, value);
        offset += 20;
    }

    private static void Write16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void Write32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private static void Write64(Byte[] data, Int32 offset, Int64 value)
    {
        for (var i = 0; i < 8; i++) data[offset + i] = (Byte)(value >> (i * 8));
    }
}
