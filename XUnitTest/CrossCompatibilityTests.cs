using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using ImageFrame = NewLife.Imaging.ImageFrame;

namespace XUnitTest;

/// <summary>编解码交叉兼容测试，以 ImageSharp 为对照实现</summary>
/// <remarks>
/// C1 我编你解：我方编码结果交给 ImageSharp 解码；
/// C2 你编我解：ImageSharp 编码结果交给我方解码；
/// C4 基线：确认对照实现自身一致，用于区分问题归属。
/// 无损格式要求逐像素一致，有损格式按通道平均误差判定。
/// </remarks>
[Trait("Category", "CrossCompatibility")]
public class CrossCompatibilityTests
{
    #region C1 我编你解
    [Theory]
    [InlineData("png")]
    [InlineData("bmp")]
    [InlineData("tiff")]
    [InlineData("webp")]
    [DisplayName("C1-我编你解_ImageSharp 无损解码我方编码结果")]
    public void C1_ImageSharpDecodesOurLosslessOutput(String format)
    {
        var frame = TestImages.CreateGradient(17, 9, PixelFormat.Rgba32);
        var data = Encode(format, frame);

        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, image.Width);
        Assert.Equal(frame.Height, image.Height);
        AssertPixelsClose(TestImages.ToRgba32(frame), image, 0);
    }

    [Theory]
    [InlineData(TiffCompression.Deflate)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.PackBits)]
    [DisplayName("C1-我编你解_ImageSharp 解码我方压缩 TIFF")]
    public void C1_ImageSharpDecodesOurCompressedTiff(TiffCompression compression)
    {
        var frame = TestImages.CreateGradient(17, 11);
        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = compression });
        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, image.Width);
        Assert.Equal(frame.Height, image.Height);
        AssertPixelsClose(TestImages.ToRgba32(frame), image, 0);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方大图 LZW TIFF 跨越码宽边界")]
    public void C1_ImageSharpDecodesOurLargeLzwTiff()
    {
        var frame = TestImages.CreateNoise(128, 128);
        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = TiffCompression.Lzw });
        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, image.Width);
        Assert.Equal(frame.Height, image.Height);
        AssertPixelsClose(TestImages.ToRgba32(frame), image, 0);

        var decoded = new TiffCodec().Decode(data);
        Assert.Equal(TestImages.ToRgb24(frame), TestImages.ToRgb24(decoded));
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方 16 位 Deflate TIFF")]
    public void C1_ImageSharpDecodesOur16BitTiff()
    {
        var frame = new ImageFrame(11, 7, PixelFormat.Rgb48);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 2)
        {
            var value = (UInt16)((i / 2) * 977 + 1234);
            pixels[i] = (Byte)value;
            pixels[i + 1] = (Byte)(value >> 8);
        }

        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = TiffCompression.Deflate });
        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, image.Width);
        Assert.Equal(frame.Height, image.Height);
        AssertPixelsClose(TestImages.ToRgba32(ImageProcessor.Convert(frame, PixelFormat.Rgb24)), image, 0);
    }

    [Fact]
    [DisplayName("C3-我编我解_Deflate TIFF 往返一致")]
    public void C3_DeflateTiffRoundTrip()
    {
        var frame = TestImages.CreateGradient(13, 9);
        foreach (var compression in new[] { TiffCompression.Deflate, TiffCompression.Lzw, TiffCompression.PackBits })
        {
            var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = compression });

            var decoded = new TiffCodec().Decode(data);

            Assert.Equal(frame.Width, decoded.Width);
            Assert.Equal(frame.Height, decoded.Height);
            Assert.Equal(TestImages.ToRgb24(frame), TestImages.ToRgb24(decoded));
        }
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方 Adam7 隔行 PNG")]
    public void C1_ImageSharpDecodesOurInterlacedPng()
    {
        var frame = TestImages.CreateGradient(17, 11, PixelFormat.Rgba32);
        var data = new PngCodec().Encode(frame, new PngEncodeOptions { Interlaced = true });

        Assert.Equal(1, data[28]);
        using var image = Image.Load<Rgba32>(data);
        AssertPixelsClose(TestImages.ToRgba32(frame), image, 0);

        var decoded = new PngCodec().Decode(data);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("C3-我编我解_浮点灰度 TIFF 往返保留像素值")]
    public void C3_GrayFloatTiffRoundTrip()
    {
        var frame = new ImageFrame(9, 6, PixelFormat.GrayFloat32);
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var i = 0; i < values.Length; i++) values[i] = i * 0.03125f;

        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = TiffCompression.Deflate });
        var decoded = new TiffCodec().Decode(data);

        Assert.Equal(PixelFormat.GrayFloat32, decoded.Format);
        Assert.Equal(frame.ToArray(), decoded.ToArray());
    }

    [Fact]
    [DisplayName("C3-我编我解_CMYK TIFF 往返保留像素值")]
    public void C3_CmykTiffRoundTrip()
    {
        var frame = CreateCmykFrame(13, 9);
        foreach (var compression in new[] { TiffCompression.None, TiffCompression.Deflate, TiffCompression.Lzw, TiffCompression.PackBits })
        {
            var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = compression });
            var decoded = new TiffCodec().Decode(data);

            Assert.Equal(PixelFormat.Cmyk32, decoded.Format);
            Assert.Equal(frame.ToArray(), decoded.ToArray());
        }

        var encoded = new TiffCodec().Encode(frame);
        using var image = Image.Load<Rgba32>(encoded);
        var expected = ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(expected), image, 3), 0, 2);
    }

    [Fact]
    [DisplayName("C3-我编我解_浮点 TIFF 往返保留像素值")]
    public void C3_FloatTiffRoundTrip()
    {
        var frame = new ImageFrame(9, 6, PixelFormat.RgbFloat32);
        var floats = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var i = 0; i < floats.Length; i++) floats[i] = i * 0.125f - 1.5f;

        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Compression = TiffCompression.Deflate });
        var decoded = new TiffCodec().Decode(data);

        Assert.Equal(PixelFormat.RgbFloat32, decoded.Format);
        Assert.Equal(frame.ToArray(), decoded.ToArray());
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方 CMYK JPEG 色差在容差内")]
    public void C1_ImageSharpDecodesOurCmykJpeg()
    {
        var frame = CreateCmykFrame(16, 12);
        var expected = ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        var data = new JpegCodec().Encode(frame, 95);

        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(16, image.Width);
        Assert.Equal(12, image.Height);
        var expectedPixels = TestImages.ToRgba32(expected);
        Assert.InRange(MeanAbsError(expectedPixels, image, 3), 0, 12);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方渐进式 CMYK JPEG")]
    public void C1_ImageSharpDecodesOurProgressiveCmykJpeg()
    {
        var frame = CreateCmykFrame(19, 13);
        var expected = ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        var data = new JpegCodec().Encode(frame, new JpegEncodeOptions { Progressive = true, Quality = 95 });

        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(19, image.Width);
        Assert.Equal(13, image.Height);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(expected), image, 3), 0, 12);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方 JPEG 色差在容差内")]
    public void C1_ImageSharpDecodesOurJpeg()
    {
        var frame = TestImages.CreateGradient(32, 24);
        var data = new JpegCodec().Encode(frame, 90);

        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(32, image.Width);
        Assert.Equal(24, image.Height);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(frame), image, 3), 0, 12);
    }
    #endregion

    #region C2 你编我解
    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp PNG 逐像素一致")]
    public void C2_WeDecodeImageSharpPng()
    {
        var frame = TestImages.CreateGradient(15, 11, PixelFormat.Rgba32);
        var data = EncodeWithImageSharp(frame, "png");

        var decoded = new PngCodec().Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp BMP 逐像素一致")]
    public void C2_WeDecodeImageSharpBmp()
    {
        var frame = TestImages.CreateGradient(15, 11);
        var data = EncodeWithImageSharp(frame, "bmp");

        var decoded = new BmpCodec().Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgb24(frame), decoded.ToArray());
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp JPEG 与对照解码接近")]
    public void C2_WeDecodeImageSharpJpeg()
    {
        var frame = TestImages.CreateGradient(24, 16);
        var data = EncodeWithImageSharp(frame, "jpeg");

        var decoded = new JpegCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(baseline.Width, decoded.Width);
        Assert.Equal(baseline.Height, decoded.Height);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(decoded), baseline, 3), 0, 6);
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp 渐进式 JPEG")]
    public void C2_WeDecodeImageSharpProgressiveJpeg()
    {
        var data = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wgARCAAMABADASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAABwUG/8QAFQEBAQAAAAAAAAAAAAAAAAAAAwT/2gAMAwEAAhADEAAAAcMqn9Gpv//EABoQAQACAwEAAAAAAAAAAAAAAAQDBQABBhP/2gAIAQEAAQUCqudyGh8R76VUK2OUuv8A/8QAHREAAQQCAwAAAAAAAAAAAAAAAgEDBBEAUQUh8P/aAAgBAwEBPwHiknvQHZAmiUJb1fu8/8QAGhEAAgIDAAAAAAAAAAAAAAAAAQQAAgUREv/aAAgBAgEBPwHFJMN2qegBsT//xAAgEAACAQQBBQAAAAAAAAAAAAABAgMABCEiYRETMTJB/9oACAEBAAY/AhrUjeuuDzVzbRJDGEkKK4XbB5xU/dupiHADKG6KfHwYr//EAB0QAQACAgIDAAAAAAAAAAAAAAEAESExQVFhofH/2gAIAQEAAT8h+PCo1DA2LB7qKAXOgp5PDqP6IlJYrFp4n//aAAwDAQACAAMAAAAQs//EABoRAAICAwAAAAAAAAAAAAAAAAEhABExYbH/2gAIAQMBAT8QE0ThkbFSSe3Z/8QAGhEBAAIDAQAAAAAAAAAAAAAAARFBACExUf/aAAgBAgEBPxBfsha7ioDj7n//xAAaEAEBAAMBAQAAAAAAAAAAAAABEQAhMUGh/9oACAEBAAE/EPkYYxRNANKbGtvO4kweiYLUUhvtgMRgAk0t4B6Daq1XP//Z");
        var decoded = new JpegCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(baseline.Width, decoded.Width);
        Assert.Equal(baseline.Height, decoded.Height);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(decoded), baseline, 3), 0, 12);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方渐进式 JPEG")]
    public void C1_ImageSharpDecodesOurProgressiveJpeg()
    {
        var frame = TestImages.CreateNoise(17, 11);
        var data = new JpegCodec().Encode(frame, new JpegEncodeOptions { Progressive = true, Quality = 90 });

        using var baseline = Image.Load<Rgba32>(data);
        Assert.Equal(frame.Width, baseline.Width);
        Assert.Equal(frame.Height, baseline.Height);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(frame), baseline, 3), 0, 12);

        var decoded = new JpegCodec().Decode(data);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(decoded), baseline, 3), 0, 6);

        var gray = new ImageFrame(9, 7, PixelFormat.Gray8);
        for (var i = 0; i < gray.GetPixelSpan().Length; i++) gray.GetPixelSpan()[i] = (Byte)(i * 5);
        var grayData = new JpegCodec().Encode(gray, new JpegEncodeOptions { Progressive = true, Quality = 90 });
        using var grayBaseline = Image.Load<Rgba32>(grayData);
        var grayDecoded = new JpegCodec().Decode(grayData);
        Assert.InRange(MeanAbsError(TestImages.ToRgba32(grayDecoded), grayBaseline, 3), 0, 6);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码渐进式与基线逐像素一致")]
    public void C1_ImageSharpSeesProgressiveAsBaseline()
    {
        var frame = TestImages.CreateNoise(37, 29, PixelFormat.Rgb24);
        var codec = new JpegCodec();

        var baselineData = codec.Encode(frame, new JpegEncodeOptions { Quality = 88 });
        var progressiveData = codec.Encode(frame, new JpegEncodeOptions { Quality = 88, Progressive = true });

        using var baseline = Image.Load<Rgba32>(baselineData).Clone();
        using var progressive = Image.Load<Rgba32>(progressiveData).Clone();

        Assert.Equal(baseline.Width, progressive.Width);
        Assert.Equal(baseline.Height, progressive.Height);
        Assert.Equal(GetRgba(baseline), GetRgba(progressive));
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp GIF 与对照解码一致")]
    public void C2_WeDecodeImageSharpGif()
    {
        var frame = TestImages.CreateGradient(16, 12);
        var data = EncodeWithImageSharp(frame, "gif");

        var decoded = new GifCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(baseline.Width, decoded.Width);
        Assert.Equal(baseline.Height, decoded.Height);
        AssertPixelsClose(TestImages.ToRgba32(decoded), baseline, 0);
    }

    [Fact]
    [DisplayName("C1-我编你解_ImageSharp 解码我方 WebP 无损逐像素一致")]
    public void C1_ImageSharpDecodesOurLosslessWebp()
    {
        // 平滑渐变 + 噪声，覆盖预测变换的多种模式（含 11 号 Select 的四通道合计投票）
        var gradient = new ImageFrame(96, 64, PixelFormat.Rgba32);
        var span = gradient.GetPixelSpan();
        var random = new Random(17);
        for (var y = 0; y < 64; y++)
        {
            for (var x = 0; x < 96; x++)
            {
                var i = (y * 96 + x) * 4;
                var n = random.Next(-4, 5);
                span[i] = (Byte)Math.Clamp(140 + x + n, 0, 255);
                span[i + 1] = (Byte)Math.Clamp(120 + y * 2 + n, 0, 255);
                span[i + 2] = (Byte)Math.Clamp(130 + (x + y) / 2 + n, 0, 255);
                span[i + 3] = 255;
            }
        }

        var data = new WebPCodec().Encode(gradient, new WebpEncodeOptions { Effort = 9 });
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(gradient.Width, baseline.Width);
        Assert.Equal(gradient.Height, baseline.Height);
        AssertPixelsClose(TestImages.ToRgba32(gradient), baseline, 0);
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp 无损 WebP 逐像素一致")]
    public void C2_WeDecodeImageSharpWebpLossless()
    {
        var frame = TestImages.CreateGradient(17, 9, PixelFormat.Rgba32);
        using var image = CreateImage(frame);
        using var stream = new MemoryStream();
        image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
        var data = stream.ToArray();

        var decoded = new WebPCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        AssertPixelsClose(TestImages.ToRgba32(decoded), baseline, 0);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 23)]
    [InlineData(64, 33)]
    [InlineData(128, 65)]
    [InlineData(256, 128)]
    [DisplayName("C2-你编我解_我方解码多种尺寸的 ImageSharp 无损 WebP")]
    public void C2_WeDecodeImageSharpWebpSizes(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var i = 0; i < frame.Data.Length; i++) frame.Data.Span[i] = i % 4 == 3 ? (Byte)255 : (Byte)(i * 31 + 7);
        using var image = CreateImage(frame);
        using var stream = new MemoryStream();
        image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
        var data = stream.ToArray();

        var decoded = new WebPCodec().Decode(data);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 libwebp 有损 WebP 逐像素一致")]
    public void C2_WeDecodeLibwebpLossyWebp()
    {
        var data = Convert.FromBase64String(
            "UklGRroAAABXRUJQVlA4IK4AAABQBgCdASogABgAPpFCnEolo6KiKAgAsBIJbACdMoR15szqYPlPo//mgLj+Bw6dc2u7/oWgYUPJ" +
            "rsfLoAD+9dyH1whndWf6l8R6jn6635ymT7+tmDnLQNmpcAmxZyim/tzqZtf8eyIM9jr05im///2d1/r7IgXkZ1/md5a9d0XVCbiI" +
            "3zGjiomg3fuWpWtzTQJ+7kJduny24dRlIJy8A8NhALkkVvnEVIkF3M2BgAA=");
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAACAAAAAYCAIAAAAUMWhjAAAEvklEQVR4nC1VbaokxxGM/Kjqmff2eXcRFgikA/gOPrSv5B+2jA1C" +
            "u5Jmp7srI0z2EwNNU1NdmRlfZX/7yz/KfUW4PW74xeyhMT4wfnrERx42v8T8tm0MmL7hLrx5TR5Dx8R+s+OOmjin0cCJmjqn7ZPP" +
            "O9bESmfaNsyQ6TfTX/Hc7A+f417xfcVrnT6fst/0fLp7+H1iyEkTJRKe6aH0zbRCywGojBYZ4QgogNTr5qB5fazHj+e/PtfPIc6V" +
            "r8fLVgz+FvHcXjK2Gw2PdS4NkwGBitjCREQBAJ1Y7y+Z07BDJnnW3Q0cqu34/e8/3X7Y2b2U4lQWBuQZmvY0/roeX+v+haMwExZS" +
            "cT8lNxKLKRMIWyI3Uzm7D6VeEILJb3p+5s8/nP8cWs4svoVw4wNcz2WRt3N+2IelXsv6Y9JyzBTiKhaGUF3vFRucCsnhiXuJJsUs" +
            "v/PrW/0ySCCLewgv9YQxFYefBqu4KYtQyaK4mhEtk7rZWkZvpMiB1YcyxMybIJeGOIHlWLR0Af6MWgOHEYeNsLlStdkKUAiRYZoQ" +
            "BQhdwi7yITo36FoTLbXx2uA66OuMq3IzBTm6BaOHOeAyMIBJYbHXF0afIbSmgJ7CumJpQ3fRPyZHHyccvh86y1nBosEMjjRO54Rt" +
            "zmlCDOWLVjD7wRgK9UiDTGgAoxvANpHC6EE969bkDNO2/PmVR83NF9AqJ1BIWbIngIthp8aqdNciF4eoRdX1NKHU4FMD0urhtNLu" +
            "ZvLk6cOO/LDHR9PpWMsPASMBcfliG4fTV0zzYVCIgSFrM7FLN9GXPxhoFUW3x7g4IKF1Hvlle/vf/bu7dudO20P8PSLMDvc/pu+b" +
            "r2mcWAMmLrKGltD8kN0t4OASq1UEe+cAs65xzr3sv5++24Y27Mld2FPamoyW2zn8MXh8euHb9EwTXfRUPyEnvFWvMIuGaffLHw7L" +
            "2NoRgB4+/sPP6zWn7YOdLbOjyjwpL0SdseLD63nvNShNrSKjy7pK61QFR6tVLRHBG/zb1kFpYY+V/56fvtbd4hyoV/g0eIC2wnfY" +
            "EVavL62lbI1W0zBa4hdErYJrAF1aDlzZJ3hya7QU2mf+uumb0kdN1KNsQJFwHO4+FMPO3CKO3S/8qZMpks2ht4qIut5P4mxpoQwr" +
            "+WkY7Bp7J4M4s9sAWQWZrdCR2gf2zSQc2bK2AdwUjt2w3KpXpOxzNOGb/PKEtQ+OTd6u6shbbWC60cgDAsqx0BxrhA1r+1g7tlrs" +
            "WJkWdG8yr2ZAM2s2Lsm2saXUZoR4pQlbDleRxrZlpk5NxJjXVGcXvQCFmgOkva9cV4v6aasjBoG+G3o9a2tDC17AexmZ1XXGVa9K" +
            "0LycpQYtpCt8ukKlsu8Za0d1tl3TtcGuc2QFJe/dKgHzGHlLerR20BGvSrMUCntvsLC+sN5zLRqQ7Pyz/hrv+QlrY1urqLFoiDh7" +
            "SLh3+6m6WnN2U92jebKzkIbqWLg29B7vxT/3NyLVZin+Cex1fKOJtFtkwtsYo7SHqenhlSpCY9oa97ZR83BxfOVPY91J1VNduDcH" +
            "nXj972Xnaz39lt673uuZXWZpYfVhvaVNCnN/h+JCs5vu/1uYvHprNK7iF+v9gbzvUOj//ULXYcT5rtUAAAAASUVORK5CYII=");

        var codec = new WebPCodec();
        Assert.True(codec.CanDecode(data));
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(32, info.Width);
        Assert.Equal(24, info.Height);

        var decoded = codec.Decode(data);
        var reference = new PngCodec().Decode(png);

        Assert.Equal(reference.Width, decoded.Width);
        Assert.Equal(reference.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(reference), TestImages.ToRgba32(decoded));
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp 颜色变换 WebP")]
    public void C2_WeDecodeImageSharpWebpColorTransform()
    {
        var frame = new ImageFrame(64, 48, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = (y * frame.Width + x) * 4;
                pixels[offset] = (Byte)(x * 4);
                pixels[offset + 1] = (Byte)(y * 5);
                pixels[offset + 2] = (Byte)((x + y) * 2);
                pixels[offset + 3] = 255;
            }
        }

        using var image = CreateImage(frame);
        using var stream = new MemoryStream();
        image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
        var data = stream.ToArray();

        var decoded = new WebPCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        AssertPixelsClose(TestImages.ToRgba32(decoded), baseline, 0);
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp 调色板无损 WebP")]
    public void C2_WeDecodeImageSharpWebpPalette()
    {
        var frame = new ImageFrame(48, 32, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = (y * frame.Width + x) * 4;
                var second = (x / 8 + y / 8) % 2 != 0;
                pixels[offset] = second ? (Byte)240 : (Byte)20;
                pixels[offset + 1] = second ? (Byte)30 : (Byte)180;
                pixels[offset + 2] = second ? (Byte)10 : (Byte)90;
                pixels[offset + 3] = 255;
            }
        }

        using var image = CreateImage(frame);
        using var stream = new MemoryStream();
        image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
        var data = stream.ToArray();

        var decoded = new WebPCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        AssertPixelsClose(TestImages.ToRgba32(decoded), baseline, 0);
    }

    [Fact]
    [DisplayName("C2-你编我解_我方解码 ImageSharp 隔行 PNG")]
    public void C2_WeDecodeImageSharpInterlacedPng()
    {
        var frame = TestImages.CreateGradient(13, 9, PixelFormat.Rgba32);
        using var image = CreateImage(frame);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream, new PngEncoder { InterlaceMethod = PngInterlaceMode.Adam7 });

        var decoded = new PngCodec().Decode(stream.ToArray());

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }
    #endregion

    #region C4 基线
    [Fact]
    [DisplayName("C2-你编我解_双方对 RLE8 BMP 解码结果一致")]
    public void C2_Rle8BmpMatchesImageSharp()
    {
        var palette = new Byte[256 * 3];
        palette[3] = 255; // 索引 1 = 红
        palette[7] = 255; // 索引 2 = 绿
        var pixels = new Byte[]
        {
            0x03, 0x01, 0x00, 0x00,
            0x00, 0x03, 0x00, 0x02, 0x01, 0x00,
            0x00, 0x01,
        };
        var data = BmpDecoderTests.CreateBmp(3, 2, 8, 1, palette, pixels);

        var decoded = new BmpCodec().Decode(data);
        using var baseline = Image.Load<Rgba32>(data);

        Assert.Equal(baseline.Width, decoded.Width);
        Assert.Equal(baseline.Height, decoded.Height);
        AssertPixelsClose(TestImages.ToRgba32(decoded), baseline, 0);
    }

    [Fact]
    [DisplayName("C4-基线_ImageSharp PNG 往返逐像素一致")]
    public void C4_ImageSharpPngBaseline()
    {
        var frame = TestImages.CreateGradient(8, 6, PixelFormat.Rgba32);
        var data = EncodeWithImageSharp(frame, "png");

        using var decoded = Image.Load<Rgba32>(data);

        AssertPixelsClose(TestImages.ToRgba32(frame), decoded, 0);
    }
    #endregion

    #region 辅助
    private static Byte[] Encode(String format, ImageFrame frame) => format switch
    {
        "png" => new PngCodec().Encode(frame),
        "bmp" => new BmpCodec().Encode(frame),
        "tiff" => new TiffCodec().Encode(frame),
        "webp" => new WebPCodec().Encode(frame),
        "jpeg" => new JpegCodec().Encode(frame),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported format"),
    };

    private static Byte[] EncodeWithImageSharp(ImageFrame frame, String format)
    {
        using var image = CreateImage(frame);
        using var stream = new MemoryStream();

        switch (format)
        {
            case "png":
                image.SaveAsPng(stream);
                break;
            case "bmp":
                image.SaveAsBmp(stream);
                break;
            case "gif":
                image.SaveAsGif(stream);
                break;
            case "jpeg":
                image.SaveAsJpeg(stream, new JpegEncoder { Quality = 90 });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported format");
        }

        return stream.ToArray();
    }

    private static ImageFrame CreateCmykFrame(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Cmyk32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                pixels[offset] = (Byte)(x * 12 + 8);
                pixels[offset + 1] = (Byte)(y * 16 + 12);
                pixels[offset + 2] = (Byte)((x + y) * 7 + 20);
                pixels[offset + 3] = (Byte)((x * 3 + y * 5) & 0x7f);
            }
        }

        return frame;
    }

    private static Image<Rgba32> CreateImage(ImageFrame frame)
    {
        var rgba = TestImages.ToRgba32(frame);
        var image = new Image<Rgba32>(frame.Width, frame.Height);

        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var i = (y * image.Width + x) * 4;
                image[x, y] = new Rgba32(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]);
            }
        }

        return image;
    }

    private static void AssertPixelsClose(Byte[] expected, Image<Rgba32> actual, Int32 tolerance)
    {
        Assert.Equal(expected.Length, actual.Width * actual.Height * 4);

        for (var y = 0; y < actual.Height; y++)
        {
            for (var x = 0; x < actual.Width; x++)
            {
                var pixel = actual[x, y];
                var i = (y * actual.Width + x) * 4;

                Assert.InRange(Math.Abs(pixel.R - expected[i]), 0, tolerance);
                Assert.InRange(Math.Abs(pixel.G - expected[i + 1]), 0, tolerance);
                Assert.InRange(Math.Abs(pixel.B - expected[i + 2]), 0, tolerance);
                Assert.InRange(Math.Abs(pixel.A - expected[i + 3]), 0, tolerance);
            }
        }
    }

    private static Byte[] GetRgba(Image<Rgba32> image)
    {
        var result = new Byte[image.Width * image.Height * 4];
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = image[x, y];
                var i = (y * image.Width + x) * 4;
                result[i] = pixel.R;
                result[i + 1] = pixel.G;
                result[i + 2] = pixel.B;
                result[i + 3] = pixel.A;
            }
        }

        return result;
    }

    private static Double MeanAbsError(Byte[] expected, Image<Rgba32> actual, Int32 channels)
    {
        var total = 0L;
        for (var y = 0; y < actual.Height; y++)
        {
            for (var x = 0; x < actual.Width; x++)
            {
                var pixel = actual[x, y];
                var i = (y * actual.Width + x) * 4;

                total += Math.Abs(pixel.R - expected[i]);
                if (channels <= 1) continue;

                total += Math.Abs(pixel.G - expected[i + 1]);
                total += Math.Abs(pixel.B - expected[i + 2]);
            }
        }

        return total / (Double)(actual.Width * actual.Height * channels);
    }
    #endregion
}

