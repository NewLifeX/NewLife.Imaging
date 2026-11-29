using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>各编码器输出结构与像素结果单元测试</summary>
public class EncoderFormatTests
{
    #region PNG
    [Theory]
    [InlineData(PixelFormat.Gray8, 0)]
    [InlineData(PixelFormat.Rgb24, 2)]
    [InlineData(PixelFormat.Bgr24, 2)]
    [InlineData(PixelFormat.Rgba32, 6)]
    [InlineData(PixelFormat.Bgra32, 6)]
    [DisplayName("PNG 按像素格式选择颜色类型并保持像素")]
    public void PngEncodeMatchesPixelFormat(PixelFormat format, Int32 colorType)
    {
        var frame = TestImages.CreateGradient(9, 5, format);
        var data = new PngCodec().Encode(frame);

        Assert.Equal(8, data[24]);
        Assert.Equal(colorType, data[25]);

        var decoded = new PngCodec().Decode(data);
        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }
    #endregion

    #region BMP
    [Fact]
    [DisplayName("BMP 按 4 字节对齐补齐行尾且自底向上存放")]
    public void BmpEncodePadsRowsAndWritesBottomUp()
    {
        var frame = TestImages.CreateGradient(5, 3);
        var data = new BmpCodec().Encode(frame);
        var rowSize = (5 * 3 + 3) & ~3;

        Assert.Equal(54 + rowSize * 3, data.Length);
        for (var y = 0; y < 3; y++)
        {
            for (var i = 15; i < rowSize; i++) Assert.Equal(0, data[54 + y * rowSize + i]);
        }

        // 文件中第一行像素数据来自图像最后一行，且为 BGR 顺序
        var rgb = TestImages.ToRgb24(frame);
        var source = rgb.AsSpan((3 - 1) * 5 * 3, 5 * 3);
        for (var x = 0; x < 5; x++)
        {
            Assert.Equal(source[x * 3 + 2], data[54 + x * 3]);
            Assert.Equal(source[x * 3 + 1], data[54 + x * 3 + 1]);
            Assert.Equal(source[x * 3], data[54 + x * 3 + 2]);
        }
    }

    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [InlineData(PixelFormat.Bgr24)]
    [InlineData(PixelFormat.Rgba32)]
    [InlineData(PixelFormat.Bgra32)]
    [DisplayName("BMP 编码后解码还原为 RGB")]
    public void BmpRoundTripAllFormats(PixelFormat format)
    {
        var frame = TestImages.CreateGradient(7, 5, format);
        var decoded = new BmpCodec().Decode(new BmpCodec().Encode(frame));

        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(TestImages.ToRgb24(frame), decoded.ToArray());
    }

    [Theory]
    [InlineData(1, PixelFormat.Gray8)]
    [InlineData(2, PixelFormat.Rgb24)]
    [InlineData(4, PixelFormat.Rgb24)]
    [InlineData(8, PixelFormat.Rgb24)]
    [DisplayName("BMP 调色板位深编码可往返")]
    public void BmpPaletteBitsRoundTrip(Int32 bits, PixelFormat format)
    {
        var frame = TestImages.CreateSolid(5, 3, format, 255, 128, 64);
        var codec = new BmpCodec();
        var data = codec.Encode(frame, new BmpEncodeOptions { BitsPerPixel = bits });

        Assert.Equal(bits, BitConverter.ToInt16(data, 28));
        Assert.Equal(TestImages.ToRgb24(frame), codec.Decode(data).ToArray());
    }

    [Theory]
    [InlineData(8, BmpCompression.Rle8)]
    [InlineData(4, BmpCompression.Rle4)]
    [DisplayName("BMP RLE8/RLE4 编码可往返")]
    public void BmpRleRoundTrips(Int32 bits, BmpCompression compression)
    {
        var frame = TestImages.CreateSolid(5, 3, PixelFormat.Rgb24, 10, 20, 30);
        var codec = new BmpCodec();
        var data = codec.Encode(frame, new BmpEncodeOptions { BitsPerPixel = bits, Compression = compression });

        Assert.Equal((Int32)compression, BitConverter.ToInt32(data, 30));
        Assert.Equal(TestImages.ToRgb24(frame), codec.Decode(data).ToArray());
    }

    [Theory]
    [InlineData(BmpCompression.Rgb)]
    [InlineData(BmpCompression.Bitfields)]
    [DisplayName("BMP 16 位 5-5-5 与 5-6-5 编码可解码")]
    public void Bmp16BitRoundTrips(BmpCompression compression)
    {
        var frame = TestImages.CreateSolid(5, 3, PixelFormat.Rgb24, 255, 128, 64);
        var codec = new BmpCodec();
        var data = codec.Encode(frame, new BmpEncodeOptions { BitsPerPixel = 16, Compression = compression });

        Assert.Equal(16, BitConverter.ToInt16(data, 28));
        Assert.Equal((Int32)compression, BitConverter.ToInt32(data, 30));

        var decoded = codec.Decode(data);
        var pixels = decoded.GetPixelSpan();
        Assert.InRange(pixels[0], 248, 255);
        Assert.InRange(pixels[1], 120, 136);
        Assert.InRange(pixels[2], 56, 72);
    }

    [Fact]
    [DisplayName("BMP OS/2 12 字节头与嵌入 PNG 可往返")]
    public void BmpOs2AndEmbeddedPngRoundTrip()
    {
        var frame = TestImages.CreateGradient(5, 3);
        var codec = new BmpCodec();

        var os2 = codec.Encode(frame, new BmpEncodeOptions { BitsPerPixel = 24, Os2Header = true });
        Assert.Equal(12, BitConverter.ToInt32(os2, 14));
        Assert.Equal(frame.ToArray(), codec.Decode(os2).ToArray());

        var png = codec.Encode(frame, new BmpEncodeOptions { EmbeddedPng = true });
        Assert.Equal(5, BitConverter.ToInt32(png, 30));
        Assert.Equal(frame.ToArray(), codec.Decode(png).ToArray());
    }
    #endregion

    #region TIFF
    [Fact]
    [DisplayName("TIFF 写入条带偏移、字节数与 RGB 载荷")]
    public void TiffWritesStripTagsAndPayload()
    {
        var frame = TestImages.CreateGradient(5, 3);
        var data = new TiffCodec().Encode(frame);

        Assert.Equal(122 + 45 + 6, data.Length);
        Assert.Equal(9, BitConverter.ToInt16(data, 8));

        var stripOffset = FindTiffTag(data, 273);
        var stripLength = FindTiffTag(data, 279);

        Assert.Equal(122, stripOffset);
        Assert.Equal(45, stripLength);
        Assert.Equal(TestImages.ToRgb24(frame), data[stripOffset..(stripOffset + stripLength)]);
        Assert.Equal(8, BitConverter.ToInt16(data, stripOffset + stripLength));
        Assert.Equal(8, BitConverter.ToInt16(data, stripOffset + stripLength + 2));
        Assert.Equal(8, BitConverter.ToInt16(data, stripOffset + stripLength + 4));
    }

    [Fact]
    [DisplayName("TIFF RGBA 编码保留 Alpha 并写入 ExtraSamples")]
    public void TiffEncodesRgba()
    {
        var frame = TestImages.CreateGradient(4, 3, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = (Byte)(i * 13);

        var codec = new TiffCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
        Assert.Equal(1, FindTiffTag(data, 338));
    }

    private static Int32 FindTiffTag(Byte[] data, Int32 tag)
    {
        var count = BitConverter.ToInt16(data, 8);
        for (var i = 0; i < count; i++)
        {
            var offset = 10 + i * 12;
            if (BitConverter.ToInt16(data, offset) == tag) return BitConverter.ToInt32(data, offset + 8);
        }

        throw new InvalidOperationException($"TIFF tag {tag} not found.");
    }
    #endregion

    #region QOI
    [Fact]
    [DisplayName("QOI 不透明图使用三通道，带 Alpha 图使用四通道并保持像素")]
    public void QoiChannelCountFollowsAlpha()
    {
        var opaque = new QoiCodec().Encode(TestImages.CreateGradient(4, 4));
        Assert.Equal(3, opaque[12]);

        var alpha = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 10, 20, 30, 128);
        var data = new QoiCodec().Encode(alpha);
        Assert.Equal(4, data[12]);

        var decoded = new QoiCodec().Decode(data);
        Assert.Equal(TestImages.ToRgba32(alpha), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("QOI 纯色图用 RUN 操作压缩")]
    public void QoiRunLengthCompressesSolidColor()
    {
        var frame = TestImages.CreateSolid(100, 1, PixelFormat.Rgba32, 1, 2, 3, 255);
        var data = new QoiCodec().Encode(frame);

        Assert.True(data.Length < 40);

        var decoded = new QoiCodec().Decode(data);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("QOI 渐变图用 DIFF/LUMA 操作，体积小于原始 RGB")]
    public void QoiDeltaCompressesGradient()
    {
        var frame = TestImages.CreateGradient(64, 64);
        var data = new QoiCodec().Encode(frame);

        Assert.True(data.Length < frame.Width * frame.Height * 3);

        var decoded = new QoiCodec().Decode(data);
        Assert.Equal(TestImages.ToRgb24(frame), TestImages.ToRgb24(decoded));
    }
    #endregion

    #region PNM
    [Fact]
    [DisplayName("PNM P6 非 255 最大值按比例缩放解码")]
    public void PnmScalesNon255MaxValue()
    {
        var header = Encoding.ASCII.GetBytes("P6\n2 1\n15\n");
        var data = header.Concat(new Byte[] { 15, 0, 7, 1, 8, 14 }).ToArray();

        var decoded = new PnmCodec().Decode(data);

        Assert.Equal(new Byte[] { 255, 0, 119, 17, 136, 238 }, decoded.ToArray());
    }
    [Fact]
    [DisplayName("PNM 彩色输出 P6 头与 RGB 载荷")]
    public void PnmWritesP6HeaderAndPayload()
    {
        var frame = TestImages.CreateGradient(3, 2);
        var data = new PnmCodec().Encode(frame);
        var header = Encoding.ASCII.GetBytes("P6\n3 2\n255\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(TestImages.ToRgb24(frame), data[header.Length..]);
    }

    [Fact]
    [DisplayName("PNM 灰度输出 P5 头与灰度载荷")]
    public void PnmWritesP5HeaderAndPayload()
    {
        var frame = TestImages.CreateGradient(3, 2, PixelFormat.Gray8);
        var data = new PnmCodec().Encode(frame);
        var header = Encoding.ASCII.GetBytes("P5\n3 2\n255\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(frame.ToArray(), data[header.Length..]);
    }

    [Fact]
    [DisplayName("PFM 浮点灰度往返并翻转到自上而下行序")]
    public void PfmRoundTripsFloatGray()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.GrayFloat32);
        var values = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var i = 0; i < values.Length; i++) values[i] = i * 0.25f;

        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Pfm });
        var header = Encoding.ASCII.GetBytes("Pf\n2 2\n-1.0\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal("PFM", codec.TryDetectFormat(data, out var format) ? format : null);
        Assert.Equal(frame.Data.ToArray(), codec.Decode(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("PFM 浮点彩色往返并翻转到自上而下行序")]
    public void PfmRoundTripsFloatRgb()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.RgbFloat32);
        var values = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var i = 0; i < values.Length; i++) values[i] = i * 0.125f;

        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Pfm });
        var header = Encoding.ASCII.GetBytes("PF\n2 2\n-1.0\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(frame.Data.ToArray(), codec.Decode(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("PBM 二进制编码可往返")]
    public void PnmEncodesBinaryPbm()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Gray8);
        var pixels = frame.GetPixelSpan();
        pixels[0] = 0;
        pixels[1] = 255;

        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Pbm });
        var header = Encoding.ASCII.GetBytes("P4\n2 1\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(0x80, data[header.Length]);
        Assert.Equal(new Byte[] { 0, 255 }, codec.Decode(data).ToArray());
    }

    [Fact]
    [DisplayName("PNM ASCII PPM 编码可往返")]
    public void PnmEncodesAsciiPpm()
    {
        var frame = TestImages.CreateGradient(3, 2);
        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Ppm, Ascii = true });
        var header = Encoding.ASCII.GetBytes("P3\n3 2\n255\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(frame.ToArray(), codec.Decode(data).ToArray());
    }

    [Fact]
    [DisplayName("PAM 编码保留 RGBA 通道")]
    public void PnmEncodesPamAlpha()
    {
        var frame = TestImages.CreateGradient(2, 2, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        pixels[3] = 64;

        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Pam });
        var header = Encoding.ASCII.GetBytes("P7\nWIDTH 2\nHEIGHT 2\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(frame.Data.ToArray(), codec.Decode(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("PNM 16 位灰度编码与解码保持采样")]
    public void PnmRoundTripsGray16()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Gray16);
        var values = MemoryMarshal.Cast<Byte, UInt16>(frame.GetPixelSpan());
        values[0] = 0x1234;
        values[1] = 0xFFFF;

        var codec = new PnmCodec();
        var data = codec.Encode(frame, new PnmEncodeOptions { Format = PnmFormat.Pgm });
        var header = Encoding.ASCII.GetBytes("P5\n2 1\n65535\n");

        Assert.Equal(header, data[..header.Length]);
        Assert.Equal(new Byte[] { 0x12, 0x34, 0xFF, 0xFF }, data[header.Length..]);

        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray16 });
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }
    #endregion

    #region GIF
    [Fact]
    [DisplayName("GIF 对超过 256 色的图像量化后色差在可接受范围")]
    public void GifQuantizesManyColors()
    {
        var frame = TestImages.CreateNoise(64, 64);
        var codec = new GifCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);

        var expected = TestImages.ToRgba32(frame);
        var actual = TestImages.ToRgba32(decoded);
        var total = 0L;
        var max = 0;
        for (var i = 0; i < expected.Length; i += 4)
        {
            for (var c = 0; c < 3; c++)
            {
                var diff = Math.Abs(expected[i + c] - actual[i + c]);
                total += diff;
                if (diff > max) max = diff;
            }
        }

        var count = expected.Length / 4 * 3;
        Assert.InRange(total / (Double)count, 0, 24);
        Assert.InRange(max, 0, 128);
    }

    [Fact]
    [DisplayName("GIF 量化结果确定且大图可正常解码")]
    public void GifQuantizationIsDeterministicAndHandlesLargeImage()
    {
        var frame = TestImages.CreateNoise(200, 200);
        var codec = new GifCodec();

        var first = codec.Encode(frame);
        var second = codec.Encode(frame);

        Assert.Equal(first, second);
        Assert.True(first.Length < 200 * 200 * 2);

        var decoded = codec.Decode(first);
        Assert.Equal(200, decoded.Width);
        Assert.Equal(200, decoded.Height);
    }
    #endregion

    #region JPEG 与 WebP
    [Theory]
    [InlineData(90, 0x22)]
    [InlineData(95, 0x11)]
    [DisplayName("JPEG 质量决定色度采样因子")]
    public void JpegQualitySelectsChromaSubsampling(Int32 quality, Byte ySampling)
    {
        var data = new JpegCodec().Encode(TestImages.CreateGradient(16, 16), quality);
        var sampling = ReadSofSampling(data);

        Assert.Equal(3, sampling.Length);
        Assert.Equal(ySampling, sampling[0]);
        Assert.Equal(0x11, sampling[1]);
        Assert.Equal(0x11, sampling[2]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [DisplayName("JPEG 编码选项可选择 4:2:2 色度采样")]
    public void JpegOptionsSelect422(Boolean progressive)
    {
        var data = new JpegCodec().Encode(TestImages.CreateGradient(17, 11), new JpegEncodeOptions
        {
            Subsampling = JpegSubsampling.Yuv422,
            Quality = 90,
            Progressive = progressive,
        });
        var sampling = ReadSofSampling(data);

        Assert.Equal(0x21, sampling[0]);
        Assert.Equal(0x11, sampling[1]);
        Assert.Equal(0x11, sampling[2]);
        Assert.Equal(17, new JpegCodec().Decode(data).Width);
    }

    [Fact]
    [DisplayName("JPEG 渐进式使用逐次逼近的 AC 首扫与细化扫")]
    public void JpegProgressiveUsesSuccessiveApproximation()
    {
        var frame = TestImages.CreateNoise(19, 13);
        var data = new JpegCodec().Encode(frame, new JpegEncodeOptions { Progressive = true, Quality = 90 });

        var scans = ReadJpegScans(data);
        // 一次 DC 扫描 + 每个分量各一次 AC 首扫（Ah=0/Al=1）与一次 AC 细化扫（Ah=1/Al=0）
        Assert.Equal(7, scans.Count);
        Assert.Single(scans.FindAll(e => e.Ss == 0 && e.Se == 0 && e.Ah == 0 && e.Al == 0));
        Assert.Equal(3, scans.FindAll(e => e.Ss == 1 && e.Se == 63 && e.Ah == 0 && e.Al == 1).Count);
        Assert.Equal(3, scans.FindAll(e => e.Ss == 1 && e.Se == 63 && e.Ah == 1 && e.Al == 0).Count);
    }

    [Fact]
    [DisplayName("JPEG 渐进式与基线编码解码结果逐像素一致")]
    public void JpegProgressiveMatchesBaseline()
    {
        foreach (var format in new[] { PixelFormat.Rgb24, PixelFormat.Gray8, PixelFormat.Cmyk32 })
        {
            var frame = TestImages.CreateNoise(23, 17, format);
            var codec = new JpegCodec();

            var baseline = codec.Decode(codec.Encode(frame, new JpegEncodeOptions { Quality = 90 }));
            var progressive = codec.Decode(codec.Encode(frame, new JpegEncodeOptions { Quality = 90, Progressive = true }));

            Assert.Equal(baseline.Width, progressive.Width);
            Assert.Equal(baseline.Height, progressive.Height);
            Assert.Equal(baseline.ToArray(), progressive.ToArray());
        }
    }

    [Fact]
    [DisplayName("PNG 编码选项的压缩级别影响体积且仍可解码")]
    public void PngCompressionLevelAffectsSize()
    {
        var frame = TestImages.CreateGradient(64, 48);
        var codec = new PngCodec();

        var none = codec.Encode(frame, new PngEncodeOptions { CompressionLevel = 0 });
        var best = codec.Encode(frame, new PngEncodeOptions { CompressionLevel = 9 });

        Assert.True(none.Length > best.Length);
        Assert.Equal(TestImages.ToRgba32(new PngCodec().Decode(none)), TestImages.ToRgba32(new PngCodec().Decode(best)));
    }

    [Fact]
    [DisplayName("APNG 编码同样遵守压缩级别")]
    public void ApngHonoursCompressionLevel()
    {
        var frames = new[]
        {
            TestImages.CreateGradient(32, 24, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(32, 24, PixelFormat.Rgba32, 2),
        };

        var none = ImageCodecs.Encode(frames, "PNG", new PngEncodeOptions { CompressionLevel = 0 });
        var best = ImageCodecs.Encode(frames, "PNG", new PngEncodeOptions { CompressionLevel = 9 });

        Assert.True(none.Length > best.Length);
        using var reader = ImageCodecs.OpenFrames(best);
        Assert.Equal(2, reader.FrameCount);
    }

    [Fact]
    [DisplayName("GIF 编码选项可限制调色板颜色数")]
    public void GifOptionsLimitColorCount()
    {
        var frame = TestImages.CreateGradient(32, 24);
        var codec = new GifCodec();

        var limited = codec.Encode(frame, new GifEncodeOptions { Colors = 8, Quality = 90 });
        var full = codec.Encode(frame, new GifEncodeOptions { Quality = 90 });

        Assert.InRange(1 << ((limited[10] & 7) + 1), 2, 8);
        Assert.Equal(256, 1 << ((full[10] & 7) + 1));
        Assert.Equal(32, codec.Decode(limited).Width);
    }

    [Fact]
    [DisplayName("GIF 编码选项可启用抖动")]
    public void GifOptionsEnableDither()
    {
        var frame = TestImages.CreateGradient(32, 24);
        var codec = new GifCodec();

        var plain = codec.Encode(frame, new GifEncodeOptions { Colors = 4 });
        var dithered = codec.Encode(frame, new GifEncodeOptions { Colors = 4, Dither = true });

        Assert.NotEqual(plain, dithered);
        Assert.Equal(32, codec.Decode(dithered).Width);
        Assert.Equal(24, codec.Decode(dithered).Height);
    }

    [Fact]
    [DisplayName("GIF 动画编码同样遵守颜色数与抖动选项")]
    public void GifAnimationHonoursColorOptions()
    {
        var frames = new[]
        {
            TestImages.CreateGradient(16, 12, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(16, 12, PixelFormat.Rgba32, 2),
        };
        var plain = ImageCodecs.Encode(frames, "GIF");
        var options = new GifEncodeOptions { Colors = 6, Dither = true };
        var customized = ImageCodecs.Encode(frames, "GIF", options);

        Assert.NotEqual(plain, customized);
        Assert.InRange(1 << ((customized[10] & 7) + 1), 2, 8);

        using var reader = ImageCodecs.OpenFrames(customized);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(16, reader.DecodeFrame(1).Width);
    }

    [Fact]
    [DisplayName("WebP 无损编码用 LZ77 压缩重复内容")]
    public void WebPUsesLz77ForRepetitiveContent()
    {
        var codec = new WebPCodec();

        // 纯色 64×64：字面量写法约 12 KB，LZ77 后应只剩几百字节
        var solid = TestImages.CreateSolid(64, 64, PixelFormat.Rgba32, 40, 90, 160);
        var solidData = codec.Encode(solid);
        Assert.True(solidData.Length < 1024, $"solid WebP is {solidData.Length} bytes");
        Assert.Equal(TestImages.ToRgba32(solid), TestImages.ToRgba32(codec.Decode(solidData)));

        // 16×16 色块图：提高压缩投入程度应更小
        var blocks = new ImageFrame(128, 128, PixelFormat.Rgba32);
        var span = blocks.GetPixelSpan();
        for (var y = 0; y < 128; y++)
        {
            for (var x = 0; x < 128; x++)
            {
                var i = (y * 128 + x) * 4;
                span[i] = (Byte)((x / 16) % 2 == 0 ? 20 : 200);
                span[i + 1] = (Byte)((y / 16) % 2 == 0 ? 30 : 210);
                span[i + 2] = (Byte)((x + y) % 256);
                span[i + 3] = 255;
            }
        }

        var fast = codec.Encode(blocks, new WebpEncodeOptions { Effort = 0 });
        var slow = codec.Encode(blocks, new WebpEncodeOptions { Effort = 9 });
        Assert.True(slow.Length < fast.Length, $"effort 9 = {slow.Length}, effort 0 = {fast.Length}");
        Assert.Equal(TestImages.ToRgba32(blocks), TestImages.ToRgba32(codec.Decode(slow)));
    }

    [Fact]
    [DisplayName("WebP 无损编码对平滑图像启用预测变换")]
    public void WebPUsesPredictorForSmoothContent()
    {
        var codec = new WebPCodec();

        // 纯双线性渐变 256×256：字面量写法约 200 KB，预测变换后应只剩几百字节
        var gradient = new ImageFrame(256, 256, PixelFormat.Rgba32);
        var span = gradient.GetPixelSpan();
        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                var i = (y * 256 + x) * 4;
                span[i] = (Byte)x;
                span[i + 1] = (Byte)y;
                span[i + 2] = (Byte)((x + y) & 0xFF);
                span[i + 3] = 255;
            }
        }

        var gradientData = codec.Encode(gradient);
        Assert.True(gradientData.Length < 4096, $"gradient WebP is {gradientData.Length} bytes");
        Assert.Equal(TestImages.ToRgba32(gradient), TestImages.ToRgba32(codec.Decode(gradientData)));

        // 纯随机噪声不可预测，预测变换应被放弃而不是白白变大
        var noise = new ImageFrame(96, 96, PixelFormat.Rgba32);
        var random = new Random(5);
        var noiseSpan = noise.GetPixelSpan();
        for (var i = 0; i < noiseSpan.Length; i++) noiseSpan[i] = (Byte)random.Next(256);

        var noiseData = codec.Encode(noise, new WebpEncodeOptions { Effort = 0 });
        var noisePredictive = codec.Encode(noise, new WebpEncodeOptions { Effort = 9 });
        Assert.True(noisePredictive.Length <= noiseData.Length * 1.02, $"effort 9 = {noisePredictive.Length}, effort 0 = {noiseData.Length}");
        Assert.Equal(TestImages.ToRgba32(noise), TestImages.ToRgba32(codec.Decode(noisePredictive)));
    }

    [Fact]
    [DisplayName("WebP 无损编码对相邻行重复使用二维距离码")]
    public void WebPUsesPlaneDistanceCodes()
    {
        var codec = new WebPCodec();

        // 每行内容相同：最佳匹配距离等于行宽，恰好命中最便宜的 1 号二维距离码
        var frame = new ImageFrame(64, 48, PixelFormat.Rgba32);
        var span = frame.GetPixelSpan();
        var random = new Random(9);
        var first = new Byte[64 * 4];
        for (var i = 0; i < first.Length; i++) first[i] = i % 4 == 3 ? (Byte)255 : (Byte)random.Next(256);
        for (var y = 0; y < 48; y++) first.CopyTo(span.Slice(y * 64 * 4, first.Length));

        var data = codec.Encode(frame, new WebpEncodeOptions { Effort = 5 });
        Assert.True(data.Length < 2048, $"repeated-row WebP is {data.Length} bytes");
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(codec.Decode(data)));
    }

    [Fact]
    [DisplayName("WebP 显式有损输出 VP8 文件，默认仍为 VP8L 无损")]
    public void WebPLossyRequestProducesVp8()
    {
        var frame = TestImages.CreateGradient(32, 32);

        var lossy = new WebPCodec().Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 80 });
        Assert.Equal((Byte)'V', lossy[12]);
        Assert.Equal((Byte)'P', lossy[13]);
        Assert.Equal((Byte)'8', lossy[14]);
        Assert.Equal((Byte)' ', lossy[15]);

        var buffer = new ArrayBufferWriter<Byte>();
        new WebPCodec().Encode(frame, buffer, new WebpEncodeOptions { Lossless = false, Quality = 80 });
        Assert.Equal((Byte)'8', buffer.WrittenSpan[14]);

        var lossless = new WebPCodec().Encode(frame, new WebpEncodeOptions());
        Assert.Equal((Byte)'V', lossless[12]);
        Assert.Equal((Byte)'P', lossless[13]);
        Assert.Equal((Byte)'8', lossless[14]);
        Assert.Equal((Byte)'L', lossless[15]);
    }

    [Fact]
    [DisplayName("GIF 编码选项可输出隔行帧")]
    public void GifOptionsSelectInterlaced()
    {
        var frame = TestImages.CreateSolid(17, 13, PixelFormat.Rgba32, 20, 40, 60);
        var data = new GifCodec().Encode(frame, new GifEncodeOptions { Interlaced = true });

        var globalPacked = data[10];
        var paletteSize = 3 * (1 << ((globalPacked & 7) + 1));
        var descriptor = 13 + paletteSize;
        Assert.Equal(0x2C, data[descriptor]);
        Assert.NotEqual(0, data[descriptor + 9] & 0x40);

        var decoded = new GifCodec().Decode(data);
        Assert.Equal(TestImages.ToRgb24(frame), TestImages.ToRgb24(decoded));
    }

    [Fact]
    [DisplayName("JPEG 灰度图只写亮度分量")]
    public void JpegGrayUsesSingleComponent()
    {
        var data = new JpegCodec().Encode(TestImages.CreateGradient(16, 16, PixelFormat.Gray8), 90);
        var sampling = ReadSofSampling(data);

        Assert.Single(sampling);
        Assert.Equal(0x11, sampling[0]);
    }

    [Fact]
    [DisplayName("JPEG 非 8 倍数尺寸可正常往返")]
    public void JpegHandlesOddDimensions()
    {
        var frame = TestImages.CreateGradient(17, 9);
        var decoded = new JpegCodec().Decode(new JpegCodec().Encode(frame, 95));

        Assert.Equal(17, decoded.Width);
        Assert.Equal(9, decoded.Height);
    }

    private static List<(Byte Ss, Byte Se, Byte Ah, Byte Al)> ReadJpegScans(Byte[] data)
    {
        var scans = new List<(Byte Ss, Byte Se, Byte Ah, Byte Al)>();
        var index = 2;
        while (index + 4 <= data.Length)
        {
            if (data[index] != 0xFF)
            {
                index++;
                continue;
            }

            var marker = data[index + 1];
            if (marker == 0xDA)
            {
                var length = data[index + 2] << 8 | data[index + 3];
                var count = data[index + 4];
                var tail = index + 5 + count * 2;
                scans.Add((data[tail], data[tail + 1], (Byte)(data[tail + 2] >> 4), (Byte)(data[tail + 2] & 15)));

                // 跳过熵编码数据，定位到下一个标记
                index = tail + 3;
                while (index + 1 < data.Length && !(data[index] == 0xFF && data[index + 1] != 0x00 && (data[index + 1] < 0xD0 || data[index + 1] > 0xD7))) index++;
                continue;
            }

            if (marker == 0xD8 || marker is >= 0xD0 and <= 0xD7 || marker == 0xD9)
            {
                index += 2;
                continue;
            }

            var size = data[index + 2] << 8 | data[index + 3];
            index += 2 + size;
        }

        return scans;
    }

    private static Byte[] ReadSofSampling(Byte[] data)
    {
        var index = 2;
        while (index + 4 <= data.Length)
        {
            if (data[index] != 0xFF)
            {
                index++;
                continue;
            }

            var marker = data[index + 1];
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                var count = data[index + 9];
                var sampling = new Byte[count];
                for (var c = 0; c < count; c++) sampling[c] = data[index + 10 + c * 3 + 1];

                return sampling;
            }

            var length = data[index + 2] << 8 | data[index + 3];
            index += 2 + length;
        }

        return [];
    }

    [Fact]
    [DisplayName("WebP 输出合法的 RIFF 容器与 VP8L 块")]
    public void WebPWritesRiffContainer()
    {
        var data = new WebPCodec().Encode(TestImages.CreateGradient(6, 4));

        Assert.Equal("RIFF", Encoding.ASCII.GetString(data, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(data, 8, 4));
        Assert.Equal("VP8L", Encoding.ASCII.GetString(data, 12, 4));
        Assert.Equal(data.Length - 8, BitConverter.ToInt32(data, 4));

        var chunkSize = BitConverter.ToInt32(data, 16);
        Assert.Equal(data.Length - 20 - (chunkSize & 1), chunkSize);
        Assert.Equal(0x2F, data[20]);
    }
    #endregion

    #region 参数校验
    [Fact]
    [DisplayName("所有内置编码器都拒绝空图像帧与空写入器")]
    public void EncodersRejectNullArguments()
    {
        IImageEncoder[] codecs = [new PngCodec(), new JpegCodec(), new GifCodec(), new BmpCodec(), new TiffCodec(), new WebPCodec(), new QoiCodec(), new PnmCodec()];
        var frame = TestImages.CreateGradient(2, 2);

        foreach (var codec in codecs)
        {
            Assert.Throws<ArgumentNullException>(() => codec.Encode(null));

            using var writer = new CodecBufferWriter();
            Assert.Throws<ArgumentNullException>(() => codec.Encode(null, writer));
            Assert.Throws<ArgumentNullException>(() => codec.Encode(frame, (IBufferWriter<Byte>)null));
        }

        Assert.Throws<ArgumentNullException>(() => new IcoCodec().Encode(null));
    }
    #endregion
}
