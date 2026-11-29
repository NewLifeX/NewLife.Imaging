using System;
using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>WebP 有损编码测试</summary>
public class WebPLossyTests
{
    [Fact]
    [DisplayName("WebP 有损编码可被本库解码")]
    public void LossyRoundTripsWithOurDecoder()
    {
        var frame = CreateGradient(32, 32);
        var codec = new WebPCodec();

        var data = codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 80 });

        Assert.Equal((Byte)'R', data[0]);
        Assert.Equal((Byte)'I', data[1]);
        Assert.Equal((Byte)'F', data[2]);
        Assert.Equal((Byte)'F', data[3]);

        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        Assert.Equal(32, decoded.Width);
        Assert.Equal(32, decoded.Height);
        Assert.True(MeanError(frame, decoded) < 12, $"mean={MeanError(frame, decoded):F2}");
    }

    [Fact]
    [DisplayName("WebP 有损编码写入 ALPH 并保留 Alpha")]
    public void LossyKeepsAlpha()
    {
        var frame = new ImageFrame(16, 16, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var i = (y * frame.Width + x) * 4;
                pixels[i] = (Byte)(x * 16);
                pixels[i + 1] = (Byte)(y * 16);
                pixels[i + 2] = 80;
                pixels[i + 3] = (Byte)(x * 16);
            }
        }

        var codec = new WebPCodec();
        var data = codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 90 });
        Assert.True(data.AsSpan().IndexOf("ALPH"u8) >= 0);

        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var actual = decoded.GetPixelSpan();
        for (var i = 3; i < actual.Length; i += 4) Assert.Equal(pixels[i], actual[i]);
    }

    [Fact]
    [DisplayName("WebP 有损编码可被 ImageSharp 解码")]
    public void LossyIsReadableByImageSharp()
    {
        var frame = CreateGradient(32, 32);
        var data = new WebPCodec().Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 85 });

        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(data);
        Assert.Equal(32, image.Width);
        Assert.Equal(32, image.Height);
    }

    [Fact]
    [DisplayName("质量越高误差越小")]
    public void HigherQualityReducesError()
    {
        var frame = CreateGradient(48, 48);
        var codec = new WebPCodec();

        var low = codec.Decode(codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 20 }), new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var high = codec.Decode(codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 95 }), new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.True(MeanError(frame, high) < MeanError(frame, low), $"high={MeanError(frame, high):F2} low={MeanError(frame, low):F2}");
    }

    [Fact]
    [DisplayName("WebP 有损编码支持非 16 倍数尺寸")]
    public void LossyHandlesOddDimensions()
    {
        var frame = CreateGradient(37, 21);
        var codec = new WebPCodec();

        var decoded = codec.Decode(codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 85 }), new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(37, decoded.Width);
        Assert.Equal(21, decoded.Height);
        Assert.True(MeanError(frame, decoded) < 12, $"mean={MeanError(frame, decoded):F2}");
    }

    [Fact]
    [DisplayName("WebP 有损编码保持纯色")]
    public void LossyKeepsSolidColor()
    {
        var frame = new ImageFrame(24, 24, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            pixels[i] = 200;
            pixels[i + 1] = 100;
            pixels[i + 2] = 50;
            pixels[i + 3] = 255;
        }

        var codec = new WebPCodec();
        var decoded = codec.Decode(codec.Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 95 }), new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var output = decoded.GetPixelSpan();

        Assert.InRange(output[0], 194, 206);
        Assert.InRange(output[1], 94, 106);
        Assert.InRange(output[2], 44, 56);
    }

    [Fact]
    [DisplayName("WebP 有损文件在本库与 ImageSharp 之间像素一致")]
    public void LossyDecodersAgree()
    {
        var frame = CreateGradient(32, 32);
        var data = new WebPCodec().Encode(frame, new WebpEncodeOptions { Lossless = false, Quality = 80 });
        var ours = new WebPCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var pixels = ours.GetPixelSpan();

        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(data);
        for (var y = 0; y < ours.Height; y++)
        {
            for (var x = 0; x < ours.Width; x++)
            {
                var index = (y * ours.Width + x) * 4;
                var expected = image[x, y];
                Assert.InRange(Math.Abs(expected.R - pixels[index]), 0, 6);
                Assert.InRange(Math.Abs(expected.G - pixels[index + 1]), 0, 6);
                Assert.InRange(Math.Abs(expected.B - pixels[index + 2]), 0, 6);
            }
        }
    }

    private static Double MeanError(ImageFrame expected, ImageFrame actual)
    {
        var left = expected.GetPixelSpan();
        var right = actual.GetPixelSpan();
        var bytes = expected.Format.GetBytesPerPixel();
        var rightBytes = actual.Format.GetBytesPerPixel();
        var total = 0.0;
        for (var i = 0; i < expected.Width * expected.Height; i++)
        {
            for (var c = 0; c < 3; c++) total += Math.Abs(left[i * bytes + c] - right[i * rightBytes + c]);
        }

        return total / (expected.Width * expected.Height * 3);
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = (Byte)(x * 255 / Math.Max(1, width - 1));
                pixels[i + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                pixels[i + 2] = (Byte)((x + y) * 128 / Math.Max(1, width + height - 2));
                pixels[i + 3] = 255;
            }
        }

        return frame;
    }
}
