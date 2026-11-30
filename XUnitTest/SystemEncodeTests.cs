using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Xunit;
using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>系统原生编码线测试</summary>
/// <remarks>
/// 覆盖 libheif（HEIC/AVIF）、OpenJPEG（JPEG 2000）与 libjxl（JPEG XL）的主包系统编码路径。
/// 原生库缺失时提前返回，不影响 Windows 本地与不装库的 CI。
/// </remarks>
[Collection("NativeCodec")]
public class SystemEncodeTests
{
    [Fact]
    [DisplayName("系统 HEIC 编码往返得到正确尺寸")]
    public void LibHeifEncodesHeic()
    {
        if (!LibHeifEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        var data = Encode(new LibHeifEncoder(), source, new HeicEncodeOptions { Quality = 90 });

        var decoder = new LibHeifCodec();
        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("HEIC", format);

        var decoded = decoder.Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 30);
    }

    [Fact]
    [DisplayName("系统 AVIF 编码往返得到正确尺寸")]
    public void LibHeifEncodesAvif()
    {
        if (!LibHeifEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        var data = Encode(new LibHeifEncoder(true), source, new HeicEncodeOptions { Quality = 85 });

        var decoder = new LibHeifCodec();
        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("AVIF", format);

        var decoded = decoder.Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 40);
    }

    [Fact]
    [DisplayName("系统 HEIC 编码支持 10 位源")]
    public void LibHeifEncodesTenBit()
    {
        if (!LibHeifEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba64);
        var data = Encode(new LibHeifEncoder(), source, new HeicEncodeOptions { Quality = 95, BitDepth = 10 });

        var decoded = new LibHeifCodec().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 40);
    }

    [Fact]
    [DisplayName("系统 AVIF 编码支持 10 位源")]
    public void LibHeifEncodesAvifTenBit()
    {
        if (!LibHeifEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba64);
        var data = Encode(new LibHeifEncoder(true), source, new HeicEncodeOptions { Quality = 90, BitDepth = 10 });

        var decoded = new LibHeifCodec().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 40);
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 无损编码 JP2 往返逐像素一致")]
    public void OpenJpegEncodesLosslessJp2()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = true });

        var decoder = new OpenJpegDecoder();
        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("JP2", format);

        var decoded = decoder.Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 0);
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 无损编码裸 J2K 往返逐像素一致")]
    public void OpenJpegEncodesLosslessJ2k()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = true, UseContainer = false });

        var decoder = new OpenJpegDecoder();
        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("J2K", format);

        var decoded = decoder.Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 0);
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 有损编码保持尺寸与大致颜色")]
    public void OpenJpegEncodesLossy()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = false, CompressionRatio = 20 });

        var decoded = new OpenJpegDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 60);
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 编码灰度 16 位往返一致")]
    public void OpenJpegEncodesGray16()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Gray16);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = true });

        var decoded = new OpenJpegDecoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray16 });
        Assert.Equal(PixelFormat.Gray16, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);

        var expected = source.GetPixelSpan();
        var actual = decoded.GetPixelSpan();
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 编码 RGB48 往返逐像素一致")]
    public void OpenJpegEncodesRgb48()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb48);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = true });

        var decoded = new OpenJpegDecoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgb48 });
        Assert.Equal(PixelFormat.Rgb48, decoded.Format);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("系统 OpenJPEG 编码 RGBA 保留 Alpha")]
    public void OpenJpegEncodesRgba()
    {
        if (!OpenJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        var data = Encode(new OpenJpegEncoder(), source, new Jpeg2000EncodeOptions { Lossless = true });

        var decoded = new OpenJpegDecoder().Decode(data);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("系统 libjxl 无损编码往返逐像素一致")]
    public void LibJxlEncodesLossless()
    {
        if (!LibJxlEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        var data = Encode(new LibJxlEncoder(), source, new JxlEncodeOptions { Lossless = true });

        var decoder = new LibJxlDecoder();
        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("JXL", format);

        var decoded = decoder.Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 0);
    }

    [Fact]
    [DisplayName("系统 libjxl 有损编码保持尺寸与大致颜色")]
    public void LibJxlEncodesLossy()
    {
        if (!LibJxlEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        var data = Encode(new LibJxlEncoder(), source, new JxlEncodeOptions { Quality = 80, Distance = 2 });

        var decoded = new LibJxlDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 40);
    }

    [Fact]
    [DisplayName("系统 libjxl 支持浮点源")]
    public void LibJxlEncodesFloat()
    {
        if (!LibJxlEncoder.IsAvailable) return;

        var source = CreateGradient(16, 16, PixelFormat.RgbFloat32);
        var data = Encode(new LibJxlEncoder(), source, new JxlEncodeOptions { Lossless = true });

        var decoded = new LibJxlDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
    }

    [Fact]
    [DisplayName("默认注册包含可用的系统编码器")]
    public void RegistryContainsSystemEncoders()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        if (OpenJpegEncoder.IsAvailable) Assert.Contains(registry.Encoders, e => e is OpenJpegEncoder);
        if (LibJxlEncoder.IsAvailable) Assert.Contains(registry.Encoders, e => e is LibJxlEncoder);
        if (LibHeifEncoder.IsAvailable)
        {
            Assert.Contains(registry.Encoders, e => e is LibHeifEncoder);
            Assert.IsType<LibHeifEncoder>(registry.FindEncoder("avif"));
        }
    }

    private static Byte[] Encode(IImageEncoder encoder, ImageFrame frame, ImageEncodeOptions options)
    {
        using var writer = new CodecBufferWriter();
        encoder.Encode(frame, writer, options);

        return writer.ToArray();
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height, PixelFormat format)
    {
        var frame = new ImageFrame(width, height, format);
        var span = frame.GetPixelSpan();
        var bytes = format.GetBytesPerPixel();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * frame.Stride + x * bytes;
                switch (format)
                {
                    case PixelFormat.Gray8:
                        span[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                        break;
                    case PixelFormat.Gray16:
                        WriteUInt16(span, offset, (UInt16)(x * 65535 / Math.Max(1, width - 1)));
                        break;
                    case PixelFormat.Rgb24:
                        span[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                        span[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                        span[offset + 2] = 128;
                        break;
                    case PixelFormat.Rgba32:
                        span[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                        span[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                        span[offset + 2] = 128;
                        span[offset + 3] = 255;
                        break;
                    case PixelFormat.Rgb48:
                        WriteUInt16(span, offset, (UInt16)(x * 65535 / Math.Max(1, width - 1)));
                        WriteUInt16(span, offset + 2, (UInt16)(y * 65535 / Math.Max(1, height - 1)));
                        WriteUInt16(span, offset + 4, 32768);
                        break;
                    case PixelFormat.Rgba64:
                        WriteUInt16(span, offset, (UInt16)(x * 65535 / Math.Max(1, width - 1)));
                        WriteUInt16(span, offset + 2, (UInt16)(y * 65535 / Math.Max(1, height - 1)));
                        WriteUInt16(span, offset + 4, 32768);
                        WriteUInt16(span, offset + 6, 65535);
                        break;
                    case PixelFormat.RgbFloat32:
                        WriteSingle(span, offset, x / (Single)Math.Max(1, width - 1));
                        WriteSingle(span, offset + 4, y / (Single)Math.Max(1, height - 1));
                        WriteSingle(span, offset + 8, 0.5f);
                        break;
                    case PixelFormat.RgbaFloat32:
                        WriteSingle(span, offset, x / (Single)Math.Max(1, width - 1));
                        WriteSingle(span, offset + 4, y / (Single)Math.Max(1, height - 1));
                        WriteSingle(span, offset + 8, 0.5f);
                        WriteSingle(span, offset + 12, 1f);
                        break;
                    case PixelFormat.Cmyk32:
                        span[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                        span[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                        span[offset + 2] = 64;
                        span[offset + 3] = 32;
                        break;
                    default:
                        throw new NotSupportedException(format.ToString());
                }
            }
        }

        return frame;
    }

    private static void WriteUInt16(Span<Byte> span, Int32 offset, UInt16 value)
    {
        span[offset] = (Byte)value;
        span[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteSingle(Span<Byte> span, Int32 offset, Single value)
    {
        var bits = BitConverter.SingleToInt32Bits(value);
        span[offset] = (Byte)bits;
        span[offset + 1] = (Byte)(bits >> 8);
        span[offset + 2] = (Byte)(bits >> 16);
        span[offset + 3] = (Byte)(bits >> 24);
    }

    private static void AssertClose(ImageFrame expected, ImageFrame actual, Int32 tolerance)
    {
        var a = ImageProcessor.Convert(expected, PixelFormat.Rgba32);
        var b = ImageProcessor.Convert(actual, PixelFormat.Rgba32);
        var sa = a.GetPixelSpan();
        var sb = b.GetPixelSpan();

        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var offset = y * a.Stride + x * 4;
                for (var c = 0; c < 4; c++)
                {
                    var delta = Math.Abs(sa[offset + c] - sb[offset + c]);
                    Assert.True(delta <= tolerance, $"Pixel ({x},{y}) channel {c} differs by {delta} (tolerance {tolerance})");
                }
            }
        }
    }
}
