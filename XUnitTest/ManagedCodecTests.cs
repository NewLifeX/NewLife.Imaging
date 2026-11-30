#if NET10_0_OR_GREATER
using System.Buffers;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Heif.Container;
using Xunit;
using SdcbHeif = Sdcb.SimdCodecs.Heif.HeifImageDecoder;
using SdcbDecodeOptions = Sdcb.SimdCodecs.Abstractions.DecodeOptions;

namespace XUnitTest;

/// <summary>自研纯托管 HEIC 编码测试</summary>
/// <remarks>
/// 主包只含自研 HEVC 帧内编码器；解码用 Sdcb 与 PictureSharp 做独立对照（仅测试引用，不进入主包），
/// 容器结构直接读取 ISO/IEC 23008-12 盒体校验。
/// </remarks>
public class ManagedCodecTests
{
    [Fact]
    [DisplayName("自研 HEIC 编码可被独立实现解码")]
    public void EncodesHeic()
    {
        var source = new ImageFrame(32, 24, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 8);
                row[offset + 1] = (Byte)(y * 10);
                row[offset + 2] = (Byte)(x + y);
                row[offset + 3] = 255;
            }
        }

        var encoder = new HeicEncoder();
        var buffer = new ArrayBufferWriter<Byte>();
        encoder.Encode(source, buffer, new HeicEncodeOptions { Quality = 80 });

        var decoded = DecodeWithSdcbHeif(buffer.WrittenSpan.ToArray());
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertPixelsClose(source, decoded, 12);
    }

    [Fact]
    [DisplayName("自研 HEIC 网格编码可解码")]
    public void EncodesHeicGrid()
    {
        var source = new ImageFrame(96, 64, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 2);
                row[offset + 1] = (Byte)(y * 3);
                row[offset + 2] = (Byte)(x + y);
                row[offset + 3] = 255;
            }
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 95, TileSize = 32 });

        var decoded = DecodeWithSdcbHeif(buffer.WrittenSpan.ToArray());
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertPixelsClose(source, decoded, 20);

        var picture = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(source.Width, picture.Width);
        Assert.Equal(source.Height, picture.Height);

        Assert.True(HeifContainerReader.TryRead(buffer.WrittenSpan, out var document));
        var primary = document.Find(document.PrimaryId);
        Assert.NotNull(primary);
        Assert.Equal(0x67726964u, primary.Type); // grid
        Assert.Contains(primary.References, e => e.Type == 0x64696d67 && e.To.Count == 6); // dimg
        Assert.Equal(7, document.Items.Count); // 1 grid + 6 tiles
    }

    [Fact]
    [DisplayName("自研 HEIC 缩略图引用主图")]
    public void EncodesHeicThumbnail()
    {
        var source = new ImageFrame(64, 48, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 4);
                row[offset + 1] = (Byte)(y * 5);
                row[offset + 2] = 80;
                row[offset + 3] = 255;
            }
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 90, ThumbnailMaxDimension = 16 });

        Assert.True(HeifContainerReader.TryRead(buffer.WrittenSpan, out var document));
        var thumbnail = document.Items.FirstOrDefault(e => e.References.Any(r => r.Type == 0x74686d62 && r.To.Contains(document.PrimaryId)));
        Assert.NotNull(thumbnail);
        Assert.Equal(0x68766331u, thumbnail.Type);
        Assert.True(thumbnail.Data.Length > 0);
        var ispe = thumbnail.FindProperty(0x69737065);
        Assert.NotNull(ispe);
        Assert.InRange((Int32)((ispe[4] << 24) | (ispe[5] << 16) | (ispe[6] << 8) | ispe[7]), 1, 16);
    }

    [Fact]
    [DisplayName("自研 HEIC 写入 ICC/EXIF/XMP")]
    public void EncodesHeicMetadata()
    {
        var source = new ImageFrame(16, 16, PixelFormat.Rgba32);
        for (var i = 0; i < source.GetPixelSpan().Length; i += 4)
        {
            source.GetPixelSpan()[i] = 120;
            source.GetPixelSpan()[i + 1] = 80;
            source.GetPixelSpan()[i + 2] = 40;
            source.GetPixelSpan()[i + 3] = 255;
        }

        var exif = new Byte[] { 0x49, 0x49, 0x2a, 0x00, 0x08, 0x00, 0x00, 0x00 };
        var xmp = System.Text.Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>");
        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions
        {
            Quality = 90,
            Metadata = new ImageMetadata { IccProfile = [1, 2, 3, 4], Exif = exif, Xmp = xmp },
        });

        Assert.True(HeifContainerReader.TryRead(buffer.WrittenSpan, out var document));
        var primary = document.Find(document.PrimaryId);
        Assert.NotNull(primary);
        var colour = primary.FindProperty(0x636f6c72);
        Assert.NotNull(colour);
        Assert.Equal("prof"u8.ToArray(), colour.AsSpan(0, 4).ToArray());

        var exifItem = document.Items.FirstOrDefault(e => e.Type == 0x45786966);
        Assert.NotNull(exifItem);
        Assert.Equal([0, 0, 0, 0], exifItem.Data.AsSpan(0, 4).ToArray());
        Assert.Equal(exif, exifItem.Data.AsSpan(4).ToArray());

        var xmpItem = document.Items.FirstOrDefault(e => e.Type == 0x6d696d65);
        Assert.NotNull(xmpItem);
        Assert.Equal("application/rdf+xml", xmpItem.ContentType);
        Assert.Equal(xmp, xmpItem.Data);
        Assert.Contains(exifItem.References, e => e.Type == 0x63647363 && e.To.Contains(document.PrimaryId));
        Assert.Contains(xmpItem.References, e => e.Type == 0x63647363 && e.To.Contains(document.PrimaryId));
    }

    [Fact]
    [DisplayName("自研 HEIC 写入 ISO 增益图")]
    public void EncodesHeicGainMap()
    {
        var source = new ImageFrame(32, 24, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 8);
                row[offset + 1] = (Byte)(y * 10);
                row[offset + 2] = 128;
                row[offset + 3] = 255;
            }
        }

        var map = new ImageFrame(16, 12, PixelFormat.Gray8);
        for (var y = 0; y < map.Height; y++)
        {
            var row = map.GetRowSpan(y);
            for (var x = 0; x < map.Width; x++)
                row[x] = (Byte)(32 + x * 12);
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions
        {
            Quality = 90,
            GainMap = new HeicGainMap { Frame = map, MinLog2 = 0, MaxLog2 = 2, Gamma = 1 },
        });

        Assert.True(HeifContainerReader.TryRead(buffer.WrittenSpan, out var document));
        var toneMap = document.Items.FirstOrDefault(e => e.Type == 0x746d6170);
        Assert.NotNull(toneMap);
        Assert.Equal(0, toneMap.Data[0]);
        Assert.Equal(1, toneMap.References.Count(e => e.Type == 0x64696d67 && e.To.Count == 2));
        Assert.Contains(document.Items, e => e.Type == 0x68766331 && e.Hidden);

        Assert.True(PictureSharpOracle.HasGainMap(buffer.WrittenSpan.ToArray()));
    }

    [Fact]
    [DisplayName("自研 HEIC 网格编码保留 Alpha")]
    public void EncodesHeicAlphaGrid()
    {
        var source = new ImageFrame(64, 48, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = 220;
                row[offset + 1] = (Byte)(x * 3);
                row[offset + 2] = (Byte)(y * 4);
                row[offset + 3] = (Byte)(32 + x * 3);
            }
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 95, AlphaQuality = 100, TileSize = 32 });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var expected = source.GetPixelSpan();
        var actual = decoded.GetPixelSpan();
        for (var i = 3; i < expected.Length; i += 4)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 10);

        Assert.True(HeifContainerReader.TryRead(buffer.WrittenSpan, out var document));
        var alphaGrid = document.Items.FirstOrDefault(e =>
            e.Type == 0x67726964u && e.FindProperty(0x61757843) != null);
        Assert.NotNull(alphaGrid);
        Assert.Contains(alphaGrid.References, e => e.Type == 0x64696d67 && e.To.Count == 4);
    }

    [Fact]
    [DisplayName("自研 HEIC 编码支持奇数尺寸")]
    public void EncodesHeicOddSizes()
    {
        foreach (var (width, height) in new[] { (1, 1), (17, 19), (31, 33), (65, 63) })
        {
            var source = new ImageFrame(width, height, PixelFormat.Rgba32);
            for (var y = 0; y < height; y++)
            {
                var row = source.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var offset = x * 4;
                    row[offset] = (Byte)(x * 7);
                    row[offset + 1] = (Byte)(y * 9);
                    row[offset + 2] = 100;
                    row[offset + 3] = 255;
                }
            }

            var buffer = new ArrayBufferWriter<Byte>();
            new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 90 });
            var decoded = DecodeWithSdcbHeif(buffer.WrittenSpan.ToArray());
            Assert.Equal(width, decoded.Width);
            Assert.Equal(height, decoded.Height);
        }
    }

    [Fact]
    [DisplayName("自研 HEIC Main 10 网格编码保留 Alpha")]
    public void EncodesHeicMain10AlphaGrid()
    {
        var source = new ImageFrame(64, 48, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            span[i] = 40000;
            span[i + 1] = 20000;
            span[i + 2] = 10000;
            span[i + 3] = (UInt16)(20000 + (i % 40000));
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 95, BitDepth = 10, AlphaQuality = 100, TileSize = 32 });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var expected = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        var actual = MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan());
        for (var i = 3; i < expected.Length; i += 4)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 2048);
    }

    [Fact]
    [DisplayName("自研 HEIC 编码保留 Alpha")]
    public void EncodesHeicAlpha()
    {
        var source = new ImageFrame(24, 16, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = 200;
                row[offset + 1] = 100;
                row[offset + 2] = 50;
                row[offset + 3] = (Byte)(64 + x * 8);
            }
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 95, AlphaQuality = 100 });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var expected = source.GetPixelSpan();
        var actual = decoded.GetPixelSpan();
        for (var i = 3; i < expected.Length; i += 4)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 8);

        Assert.True(HeifContainerReader.TryReadAlpha(buffer.WrittenSpan, out var alpha));
        Assert.Equal(24, alpha.Width);
        Assert.Equal(16, alpha.Height);
        Assert.True(alpha.Payload.Length > 0);
    }

    [Fact]
    [DisplayName("自研 HEIC Main 10 编码保留 Alpha")]
    public void EncodesHeicMain10Alpha()
    {
        var source = new ImageFrame(16, 12, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            span[i] = 40000;
            span[i + 1] = 20000;
            span[i + 2] = 10000;
            span[i + 3] = (UInt16)(20000 + (i % 40000));
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 95, BitDepth = 10, AlphaQuality = 100 });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        var expected = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        var actual = MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan());
        for (var i = 3; i < expected.Length; i += 4)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 2048);
    }

    [Fact]
    [DisplayName("自研 HEIC 单色 Main 10 编码可解码")]
    public void EncodesHeicMonochrome10()
    {
        var source = new ImageFrame(16, 12, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            var value = (UInt16)((i / 4 % 16) * 4000);
            span[i] = value;
            span[i + 1] = value;
            span[i + 2] = value;
            span[i + 3] = 65535;
        }

        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(source, buffer, new HeicEncodeOptions { Quality = 100, BitDepth = 10, ChromaFormat = HeicChromaFormat.Monochrome });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(16, decoded.Width);
        Assert.Equal(12, decoded.Height);
        var actual = MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan());
        Assert.InRange(Math.Abs(actual[32] - 32000), 0, 1200);
    }

    [Fact]
    [DisplayName("自研 HEIC Main 10 编码保留高位深")]
    public void EncodesHeicMain10()
    {
        var source = new ImageFrame(16, 12, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            span[i] = (UInt16)((i / 4 % 16) * 4000);
            span[i + 1] = (UInt16)((i / 64 % 12) * 5000);
            span[i + 2] = 32768;
            span[i + 3] = 65535;
        }

        var codec = new HeicEncoder();
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(source, buffer, new HeicEncodeOptions { Quality = 95, BitDepth = 10 });

        var decoded = DecodeWithPictureSharp(buffer.WrittenSpan.ToArray());
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var actual = MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan());
        Assert.InRange(Math.Abs(actual[32] - 32000), 0, 5000);
    }

    [Fact]
    [DisplayName("默认注册表包含主包自研 HEIC 编码器")]
    public void RegistryContainsHeicEncoder()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        Assert.IsType<HeicEncoder>(registry.FindEncoderByFormat("heic"));
    }

    private static ImageFrame DecodeWithPictureSharp(Byte[] data) => PictureSharpOracle.Decode(data);

    private static ImageFrame DecodeWithSdcbHeif(Byte[] data)
    {
        Assert.True(SdcbHeif.TryDecode(data, out var image, SdcbDecodeOptions.Default, default));
        using (image)
        {
            var frame = new ImageFrame(image.Width, image.Height, PixelFormat.Rgba32);
            image.ToRgba8().AsSpan(0, frame.GetPixelSpan().Length).CopyTo(frame.GetPixelSpan());

            return frame;
        }
    }

    private static void AssertPixelsClose(ImageFrame expected, ImageFrame actual, Int32 tolerance)
    {
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);

        var left = expected.GetPixelSpan();
        var right = actual.GetPixelSpan();
        Assert.Equal(left.Length, right.Length);
        for (var i = 0; i < left.Length; i++)
        {
            if (Math.Abs(left[i] - right[i]) > tolerance)
                Assert.Fail($"像素差异超出容差：offset={i} expected={left[i]} actual={right[i]} tolerance={tolerance}");
        }
    }
}
#endif
