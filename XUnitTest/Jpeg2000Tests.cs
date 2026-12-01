using System.Buffers;
using System.ComponentModel;
using System.IO;

using ImageMagick;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Jpeg2000;
using NewLife.Imaging.Processing;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>JPEG 2000 纯托管编解码测试</summary>
/// <remarks>
/// 分三层：算术编码与 tier-1 内部单元、编解码往返、以及与 OpenJPEG（Magick.NET）的双向交叉对拍。
/// 交叉样本 <c>openjpeg-*</c> 由 <c>opj_compress</c> 生成，位于 <c>Tools/TestMatrix/Assets</c>。
/// </remarks>
public class Jpeg2000Tests
{
    #region 内部单元
    [Fact]
    [DisplayName("MQ 算术编解码器往返一致")]
    public void MqCoderRoundtrip()
    {
        var random = new Random(42);
        var bits = new Int32[2000];
        var contexts = new Int32[bits.Length];
        for (var i = 0; i < bits.Length; i++)
        {
            bits[i] = random.Next(2);
            contexts[i] = random.Next(19);
        }

        var encoder = new J2kMqEncoder();
        for (var i = 0; i < bits.Length; i++) encoder.Encode(contexts[i], bits[i]);
        var data = encoder.Flush();

        var decoder = new J2kMqDecoder(data, 0, data.Length);
        for (var i = 0; i < bits.Length; i++) Assert.Equal(bits[i], decoder.Decode(contexts[i]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [DisplayName("tier-1 码块编解码往返一致")]
    public void Tier1Roundtrip(Int32 bandNo)
    {
        const Int32 width = 37;
        const Int32 height = 23;
        var random = new Random(100 + bandNo);
        var coefficients = new Int32[width * height];
        for (var i = 0; i < coefficients.Length; i++)
        {
            // 稀疏且带小值，覆盖聚合、符号与细化路径
            var value = random.Next(100) < 60 ? 0 : random.Next(-3000, 3000);
            coefficients[i] = value;
        }

        var data = J2kTier1.Encode(coefficients, width, height, bandNo, 0, out var numBps, out var passes);
        Assert.True(passes > 0);

        var cblk = new J2kCodeBlock { X0 = 0, Y0 = 0, X1 = width, Y1 = height, NumBps = numBps };
        var segment = new J2kSegment { MaxPasses = 109 };
        segment.Pieces.Add((0, data.Length));
        segment.Length = data.Length;
        segment.Passes = passes;
        cblk.Segments.Add(segment);

        var decoded = J2kTier1.Decode(cblk, data, bandNo, 0);
        for (var i = 0; i < coefficients.Length; i++)
        {
            if (coefficients[i] != decoded[i] / 2)
                Assert.Fail($"mismatch at {i} ({i % width},{i / width}): expected {coefficients[i]} actual {decoded[i] / 2} raw {decoded[i]} numBps={numBps} passes={passes}");
        }
    }

    [Fact]
    [DisplayName("一维 5/3 小波正反变换可往返")]
    public void Wavelet53Roundtrip()
    {
        var random = new Random(54321);
        foreach (var cas in new[] { 0, 1 })
        {
            for (var n = 1; n <= 24; n++)
            {
                var sn = (n + 1 - cas) / 2;
                var dn = n - sn;
                var source = new Int32[n];
                for (var i = 0; i < n; i++) source[i] = random.Next(-1000, 1000);

                var data = new Int32[n];
                Array.Copy(source, data, n);
                J2kWavelet.Forward53(data, sn, dn, cas);
                J2kWavelet.Inverse53(data, sn, dn, cas);

                for (var i = 0; i < n; i++) Assert.Equal(source[i], data[i]);
            }
        }
    }

    [Fact]
    [DisplayName("一维 9/7 小波正反变换可往返")]
    public void Wavelet97Roundtrip()
    {
        var random = new Random(12345);
        foreach (var cas in new[] { 0, 1 })
        {
            for (var n = 1; n <= 24; n++)
            {
                var sn = (n + 1 - cas) / 2;
                var dn = n - sn;
                var source = new Double[n];
                for (var i = 0; i < n; i++) source[i] = random.Next(-40, 40);

                var data = new Double[n];
                Array.Copy(source, data, n);
                J2kWavelet.Forward97(data, sn, dn, cas);
                J2kWavelet.Inverse97(data, sn, dn, cas);

                for (var i = 0; i < n; i++)
                {
                    var diff = Math.Abs(data[i] - source[i]);
                    Assert.True(diff < 1e-2 * Math.Max(1, Math.Abs(source[i])), $"cas={cas} n={n} i={i} {data[i]} != {source[i]}");
                }
            }
        }
    }
    #endregion

    #region 无损往返
    [Theory]
    [InlineData(17, 9)]
    [InlineData(64, 48)]
    [InlineData(67, 45)]
    [InlineData(129, 3)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [DisplayName("灰度无损编解码逐像素一致")]
    public void Gray8LosslessRoundtrip(Int32 width, Int32 height)
    {
        var frame = CreateGray8(width, height);
        var codec = new Jpeg2000Codec();

        foreach (var nres in new[] { 1, 3, 0 })
        {
            var options = nres == 0 ? new Jpeg2000EncodeOptions() : new Jpeg2000EncodeOptions { NumResolution = nres };
            var data = Encode(codec, frame, options);
            var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray8 });

            Assert.Equal(width, decoded.Width);
            Assert.Equal(height, decoded.Height);
            AssertSameFrame(frame, decoded, $"nres={nres}");
        }
    }

    [Fact]
    [DisplayName("RGB 与 RGBA 无损编解码逐像素一致")]
    public void ColorLosslessRoundtrip()
    {
        var codec = new Jpeg2000Codec();
        foreach (var format in new[] { PixelFormat.Rgb24, PixelFormat.Bgra32, PixelFormat.Rgba32 })
        {
            var frame = CreateColor(67, 45, format);
            foreach (var nres in new[] { 1, 5 })
            {
                var data = Encode(codec, frame, new Jpeg2000EncodeOptions { NumResolution = nres });
                var decoded = codec.Decode(data, new ImageDecodeOptions { Format = format });

                AssertSameFrame(frame, decoded, $"{format} nres={nres}");
            }
        }
    }

    [Fact]
    [DisplayName("16 位深无损编解码逐像素一致")]
    public void SixteenBitLosslessRoundtrip()
    {
        var codec = new Jpeg2000Codec();

        var gray = CreateGray16(37, 21);
        var data = Encode(codec, gray, new Jpeg2000EncodeOptions { NumResolution = 3 });
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray16 });
        AssertSameFrame(gray, decoded, "Gray16");

        var rgb = new ImageFrame(35, 19, PixelFormat.Rgb48);
        for (var y = 0; y < rgb.Height; y++)
        {
            var row = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, UInt16>(rgb.GetRowSpan(y));
            for (var x = 0; x < rgb.Width; x++)
            {
                row[x * 3] = (UInt16)(x * 1800);
                row[x * 3 + 1] = (UInt16)(y * 3300);
                row[x * 3 + 2] = (UInt16)((x * 977 + y * 613) & 0xFFFF);
            }
        }

        data = Encode(codec, rgb, new Jpeg2000EncodeOptions { NumResolution = 2 });
        decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgb48 });
        AssertSameFrame(rgb, decoded, "Rgb48");
    }

    [Fact]
    [DisplayName("JP2 容器与裸 J2K 码流都可解码与识别")]
    public void ContainerAndRawCodestream()
    {
        var codec = new Jpeg2000Codec();
        var frame = CreateGray8(33, 17);

        var jp2 = Encode(codec, frame, new Jpeg2000EncodeOptions { UseContainer = true });
        var j2k = Encode(codec, frame, new Jpeg2000EncodeOptions { UseContainer = false });

        Assert.True(codec.TryDetectFormat(jp2, out var containerFormat));
        Assert.Equal("JP2", containerFormat);
        Assert.True(codec.TryDetectFormat(j2k, out var rawFormat));
        Assert.Equal("J2K", rawFormat);
        Assert.False(codec.TryDetectFormat([0, 1, 2, 3], out _));

        AssertSameFrame(frame, codec.Decode(jp2, new ImageDecodeOptions { Format = PixelFormat.Gray8 }), "JP2");
        AssertSameFrame(frame, codec.Decode(j2k, new ImageDecodeOptions { Format = PixelFormat.Gray8 }), "J2K");
    }

    [Fact]
    [DisplayName("读取 JP2 文件头信息")]
    public void ReadInfo()
    {
        var codec = new Jpeg2000Codec();
        var frame = CreateColor(45, 23, PixelFormat.Rgb24);
        var data = Encode(codec, frame, new Jpeg2000EncodeOptions());

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(45, info.Width);
        Assert.Equal(23, info.Height);
        Assert.False(String.IsNullOrEmpty(info.Format));
    }
    #endregion

    #region 有损
    [Fact]
    [DisplayName("有损编码往返误差在量化步长范围内")]
    public void LossyRoundtrip()
    {
        var codec = new Jpeg2000Codec();
        var frame = CreateSmoothGray8(64, 48);

        var data = Encode(codec, frame, new Jpeg2000EncodeOptions { Lossless = false, CompressionRatio = 10, NumResolution = 3 });
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray8 });

        var max = MaxDiff(frame, decoded);
        Assert.True(max <= 8, $"有损往返误差过大：{max}");
    }

    [Fact]
    [DisplayName("压缩比越大体积越小误差越大")]
    public void LossyRatioMonotonic()
    {
        var codec = new Jpeg2000Codec();
        var frame = CreateSmoothGray8(64, 48);

        var lastSize = Int32.MaxValue;
        var lastError = -1;
        foreach (var ratio in new[] { 2, 10, 40 })
        {
            var data = Encode(codec, frame, new Jpeg2000EncodeOptions { Lossless = false, CompressionRatio = ratio, NumResolution = 3 });
            var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray8 });
            var error = MaxDiff(frame, decoded);

            Assert.True(data.Length < lastSize, $"ratio={ratio} 体积未下降：{data.Length} >= {lastSize}");
            Assert.True(error >= lastError, $"ratio={ratio} 误差未上升：{error} < {lastError}");

            lastSize = data.Length;
            lastError = error;
        }
    }
    #endregion

    #region 交叉对拍
    [Theory]
    [InlineData("openjpeg-odd.jp2")]
    [InlineData("openjpeg-odd.j2k")]
    [InlineData("openjpeg-16bit.jp2")]
    [DisplayName("OpenJPEG 样本解码与 Magick 逐像素一致")]
    public void DecodeOpenJpegSample(String name)
    {
        var data = ReadAsset(name);
        var codec = new Jpeg2000Codec();

        using var magick = new MagickImage(data);
        var reference = ToFrame(magick);
        var ours = codec.Decode(data, new ImageDecodeOptions { Format = reference.Format });

        AssertSameFrame(reference, ours, name);
    }

    [Theory]
    [InlineData(PixelFormat.Gray8, 1)]
    [InlineData(PixelFormat.Gray8, 5)]
    [InlineData(PixelFormat.Rgb24, 1)]
    [InlineData(PixelFormat.Rgb24, 3)]
    [InlineData(PixelFormat.Gray16, 2)]
    [DisplayName("我方无损编码可被 Magick 逐像素还原")]
    public void MagickDecodesOurLossless(PixelFormat format, Int32 numResolution)
    {
        var codec = new Jpeg2000Codec();
        var frame = format == PixelFormat.Gray16 ? CreateGray16(67, 45) : CreateColor(67, 45, format);
        var data = Encode(codec, frame, new Jpeg2000EncodeOptions { NumResolution = numResolution });

        using var magick = new MagickImage(data);
        var reference = ToFrame(magick);
        var ours = codec.Decode(data, new ImageDecodeOptions { Format = reference.Format });

        AssertSameFrame(reference, ours, $"{format} nres={numResolution}");
    }

    [Fact]
    [DisplayName("Magick 无损编码可被我方逐像素还原")]
    public void DecodeMagickLossless()
    {
        var codec = new Jpeg2000Codec();
        foreach (var (width, height) in new[] { (17, 9), (64, 45), (67, 45) })
        {
            using var magick = new MagickImage(MagickColors.Gray, (UInt32)width, (UInt32)height);
            using (var pixels = magick.GetPixels())
            {
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var v = (Byte)((x * 255 / Math.Max(1, width - 1) + y * 13) & 0xFF);
                        pixels.SetPixel(x, y, new[] { v, (Byte)(255 - v), (Byte)((x * 5) & 0xFF) });
                    }
                }
            }

            var data = magick.ToByteArray(MagickFormat.Jp2);
            using var reference = new MagickImage(data);
            var ours = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

            AssertSameFrame(ToFrame(reference), ours, $"{width}x{height}");
        }
    }

    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [DisplayName("我方有损编码与 Magick 解码结果一致")]
    public void MagickDecodesOurLossy(PixelFormat format)
    {
        var codec = new Jpeg2000Codec();
        var frame = format == PixelFormat.Gray8 ? CreateGray8(64, 45) : CreateColor(67, 45, PixelFormat.Rgb24);
        var data = Encode(codec, frame, new Jpeg2000EncodeOptions { Lossless = false, CompressionRatio = 10, NumResolution = 3 });

        using var magick = new MagickImage(data);
        var reference = ToFrame(magick);
        var ours = codec.Decode(data, new ImageDecodeOptions { Format = reference.Format });

        var diff = MaxDiff(reference, ours);
        Assert.True(diff <= 3, $"9/7 解码与 OpenJPEG 相差 {diff}");
    }
    #endregion

    #region 辅助
    private static Byte[] Encode(Jpeg2000Codec codec, ImageFrame frame, ImageEncodeOptions options)
    {
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(frame, buffer, options);

        return buffer.WrittenSpan.ToArray();
    }

    private static ImageFrame CreateGray8(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Gray8);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x] = (Byte)((x * 7 + y * 13) & 0xFF);
        }

        return frame;
    }

    private static ImageFrame CreateSmoothGray8(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Gray8);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x] = (Byte)(x * 2 + y * 2);
        }

        return frame;
    }

    private static ImageFrame CreateGray16(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Gray16);
        for (var y = 0; y < height; y++)
        {
            var row = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, UInt16>(frame.GetRowSpan(y));
            for (var x = 0; x < width; x++) row[x] = (UInt16)((x * 521 + y * 1013) & 0xFFFF);
        }

        return frame;
    }

    private static ImageFrame CreateColor(Int32 width, Int32 height, PixelFormat format)
    {
        var frame = new ImageFrame(width, height, format);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var value = (Byte)((x * 11 + y * 3) & 0xFF);
                switch (format)
                {
                    case PixelFormat.Rgb24:
                    case PixelFormat.Bgr24:
                        row[x * 3] = value;
                        row[x * 3 + 1] = (Byte)(255 - value);
                        row[x * 3 + 2] = (Byte)((x * 3 + y * 5) & 0xFF);
                        break;
                    case PixelFormat.Rgba32:
                    case PixelFormat.Bgra32:
                        row[x * 4] = value;
                        row[x * 4 + 1] = (Byte)(255 - value);
                        row[x * 4 + 2] = (Byte)((x * 3 + y * 5) & 0xFF);
                        row[x * 4 + 3] = (Byte)(128 + ((x + y) & 0x7F));
                        break;
                }
            }
        }

        return frame;
    }

    private static ImageFrame ToFrame(MagickImage image)
    {
        var frame = new ImageFrame((Int32)image.Width, (Int32)image.Height, PixelFormat.Rgba32);
        using var pixels = image.GetPixels();
        var values = pixels.ToByteArray(PixelMapping.RGBA);
        values.CopyTo(frame.GetPixelSpan());

        return frame;
    }

    private static void AssertSameFrame(ImageFrame expected, ImageFrame actual, String tag)
    {
        var exp = ImageProcessor.Convert(expected, PixelFormat.Rgba32);
        var act = ImageProcessor.Convert(actual, PixelFormat.Rgba32);
        Assert.Equal(exp.Width, act.Width);
        Assert.Equal(exp.Height, act.Height);

        for (var y = 0; y < exp.Height; y++)
        {
            var a = exp.GetRowSpan(y);
            var b = act.GetRowSpan(y);
            for (var x = 0; x < a.Length; x++)
            {
                if (a[x] != b[x])
                    Assert.Fail($"{tag} 第 {y} 行第 {x} 字节不一致：{a[x]} != {b[x]}");
            }
        }
    }

    private static Int32 MaxDiff(ImageFrame a, ImageFrame b)
    {
        var x = ImageProcessor.Convert(a, PixelFormat.Rgba32);
        var y = ImageProcessor.Convert(b, PixelFormat.Rgba32);
        Assert.Equal(x.Width, y.Width);
        Assert.Equal(x.Height, y.Height);

        var max = 0;
        for (var r = 0; r < x.Height; r++)
        {
            var ra = x.GetRowSpan(r);
            var rb = y.GetRowSpan(r);
            for (var i = 0; i < ra.Length; i++)
            {
                var diff = Math.Abs(ra[i] - rb[i]);
                if (diff > max) max = diff;
            }
        }

        return max;
    }

    private static Byte[] ReadAsset(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
    #endregion
}
