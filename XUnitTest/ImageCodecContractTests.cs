using System.Buffers;
using System.ComponentModel;
using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>解码器/编码器角色契约与流式、多帧能力测试</summary>
public class ImageCodecContractTests
{
    #region 角色分离
    [Fact]
    [DisplayName("解码器与编码器按角色分开，编码专用格式不实现解码器")]
    public void DecoderAndEncoderAreSeparateRoles()
    {
        Assert.IsAssignableFrom<IImageDecoder>(new PngCodec());
        Assert.IsAssignableFrom<IImageEncoder>(new PngCodec());

        Assert.IsAssignableFrom<IImageDecoder>(new TiffCodec());
        Assert.IsAssignableFrom<IImageEncoder>(new TiffCodec());
        Assert.IsAssignableFrom<IImageDecoder>(new WebPCodec());
        Assert.IsAssignableFrom<IImageEncoder>(new WebPCodec());
    }

    [Fact]
    [DisplayName("格式识别返回实际格式而不是编解码器名称")]
    public void DetectFormatReturnsActualFormat()
    {
        Assert.True(new IcoCodec().TryDetectFormat(new Byte[] { 0, 0, 1, 0 }, out var ico));
        Assert.Equal("ICO", ico);
        Assert.True(new IcoCodec().TryDetectFormat(new Byte[] { 0, 0, 2, 0 }, out var cur));
        Assert.Equal("CUR", cur);
        Assert.True(new PnmCodec().TryDetectFormat(Encoding.ASCII.GetBytes("P6\n1 1\n255\n"), out var ppm));
        Assert.Equal("PPM", ppm);
        Assert.True(new PnmCodec().TryDetectFormat(Encoding.ASCII.GetBytes("P1\n1 1\n0\n"), out var pbm));
        Assert.Equal("PBM", pbm);
        Assert.True(new PnmCodec().TryDetectFormat(Encoding.ASCII.GetBytes("P2\n1 1\n255\n"), out var pgm));
        Assert.Equal("PGM", pgm);
        Assert.True(new PnmCodec().TryDetectFormat(Encoding.ASCII.GetBytes("P5\n1 1\n255\n"), out var pgmRaw));
        Assert.Equal("PGM", pgmRaw);
        Assert.True(new PnmCodec().TryDetectFormat(Encoding.ASCII.GetBytes("P7\nENDHDR\n"), out var pam));
        Assert.Equal("PAM", pam);
    }
    #endregion

    #region 调色板与 YCCK
    [Fact]
    [DisplayName("TIFF 调色板解码")]
    public void TiffDecodesPalette()
    {
        var colorMap = new UInt16[768];
        colorMap[0] = 65535;
        colorMap[256 + 1] = 65535;
        var data = TestTiff.CreatePalette([0, 1], colorMap);

        var frame = new TiffCodec().Decode(data);

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 16 位 RGB 指定 RGBA 直出与转换结果一致")]
    public void TiffDecodesRgb16ToRgba()
    {
        var data = TestTiff.Create(2, 1, 16, 3, 2, Samples16([65535, 0, 0, 0, 32768, 0], true));

        Assert.Equal(new Byte[] { 255, 0, 0, 255, 0, 128, 0, 255 }, DecodeRgba(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 大端 16 位 RGB 直出 RGBA 与小端结果一致")]
    public void TiffDecodesBigEndianRgb16ToRgba()
    {
        var little = TestTiff.Create(2, 1, 16, 3, 2, Samples16([12345, 54321, 1, 65535, 256, 32767], true));
        var big = TestTiff.Create(2, 1, 16, 3, 2, Samples16([12345, 54321, 1, 65535, 256, 32767], false), false);

        Assert.Equal(DecodeRgba(little).Data.ToArray(), DecodeRgba(big).Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 16 位 RGBA 直出 RGBA 保留 Alpha")]
    public void TiffDecodesRgba16ToRgba()
    {
        var data = TestTiff.Create(2, 1, 16, 4, 2, Samples16([65535, 0, 0, 0, 0, 65535, 0, 65535], true));

        Assert.Equal(new Byte[] { 255, 0, 0, 0, 0, 255, 0, 255 }, DecodeRgba(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 16 位灰度直出 RGBA 与转换结果一致")]
    public void TiffDecodesGray16ToRgba()
    {
        var data = TestTiff.Create(2, 1, 16, 1, 1, Samples16([0, 65535], true));

        Assert.Equal(new Byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }, DecodeRgba(data).Data.ToArray());
    }

    [Fact]
    [DisplayName("TIFF CMYK 直出 RGBA 与转换结果一致")]
    public void TiffDecodesCmykToRgba()
    {
        var data = TestTiff.Create(3, 1, 8, 4, 5, [0, 0, 0, 0, 255, 0, 0, 0, 10, 20, 30, 128]);

        Assert.Equal(new Byte[] { 255, 255, 255, 255, 0, 255, 255, 255, 122, 117, 112, 255 }, DecodeRgba(data).Data.ToArray());
    }

    /// <summary>按目标 RGBA32 解码，并校验与默认解码后再转换的结果逐字节一致</summary>
    /// <param name="data">TIFF 数据</param>
    /// <returns>RGBA32 帧</returns>
    private static ImageFrame DecodeRgba(Byte[] data)
    {
        var codec = new TiffCodec();
        var expected = ImageProcessor.Convert(codec.Decode(data), PixelFormat.Rgba32);
        var actual = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(PixelFormat.Rgba32, actual.Format);
        Assert.Equal(expected.Data.ToArray(), actual.Data.ToArray());

        return actual;
    }

    /// <summary>把 16 位样本按指定字节序打包成字节</summary>
    /// <param name="values">样本值</param>
    /// <param name="little">是否小端</param>
    /// <returns>样本字节</returns>
    private static Byte[] Samples16(UInt16[] values, Boolean little)
    {
        var data = new Byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
        {
            data[i * 2] = little ? (Byte)values[i] : (Byte)(values[i] >> 8);
            data[i * 2 + 1] = little ? (Byte)(values[i] >> 8) : (Byte)values[i];
        }

        return data;
    }

    [Fact]
    [DisplayName("JPEG Adobe YCCK 解码")]
    public void JpegDecodesAdobeYcck()
    {
        var frame = new ImageFrame(16, 16, PixelFormat.Cmyk32);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255 - 124;
            pixels[i + 1] = 255 - 86;
            pixels[i + 2] = 255 - 182;
            pixels[i + 3] = 0;
        }

        var jpeg = new JpegCodec().Encode(frame, 95);
        var adobe = IndexOf(jpeg, Encoding.ASCII.GetBytes("Adobe"));
        Assert.True(adobe > 0);
        jpeg[adobe + 11] = 2;

        var decoded = new JpegCodec().Decode(jpeg);
        var data = decoded.GetPixelSpan();

        Assert.InRange(data[0], 192, 208);
        Assert.InRange(data[1], 92, 108);
        Assert.InRange(data[2], 42, 58);
    }

    private static Int32 IndexOf(Byte[] data, Byte[] pattern)
    {
        for (var i = 0; i + pattern.Length <= data.Length; i++)
        {
            var match = true;
            for (var j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j]) { match = false; break; }
            }
            if (match) return i;
        }

        return -1;
    }
    #endregion

    #region 流式与缓冲
    [Fact]
    [DisplayName("非可寻址流可异步解码 PNG")]
    public async Task DecodeAsyncWorksOnNonSeekableStream()
    {
        var data = new PngCodec().Encode(TestImages.CreateGradient(7, 5));
        using var stream = new NonSeekableStream(new MemoryStream(data));

        var frame = await ImageCodecs.DecodeAsync(stream);

        Assert.Equal(7, frame.Width);
        Assert.Equal(5, frame.Height);
    }

    [Fact]
    [DisplayName("编码可异步写入流并再次解码")]
    public async Task EncodeAsyncRoundTripsThroughStream()
    {
        var frame = TestImages.CreateGradient(6, 4);
        using var stream = new MemoryStream();

        await ImageCodecs.EncodeAsync(frame, stream, "PNG");
        stream.Position = 0;

        var decoded = await ImageCodecs.DecodeAsync(stream);
        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
    }

    [Fact]
    [DisplayName("解码可直接写入调用方缓冲")]
    public void DecodeIntoUsesCallerBuffer()
    {
        var frame = TestImages.CreateGradient(5, 3, PixelFormat.Rgba32);
        var data = new PngCodec().Encode(frame);
        var destination = new Byte[5 * 3 * 4];

        Assert.True(ImageCodecs.DecodeInto(data, destination, 5 * 4, PixelFormat.Rgba32));

        var decoded = new ImageFrame(5, 3, PixelFormat.Rgba32, 5 * 4, destination);
        Assert.Equal(frame.GetRowSpan(0).ToArray(), decoded.GetRowSpan(0).ToArray());
        Assert.False(ImageCodecs.DecodeInto(data, new Byte[8], 20, PixelFormat.Rgba32));
    }

    [Fact]
    [DisplayName("VP8L WebP 可编码后解码")]
    public void WebPEncodesAndDecodesLossless()
    {
        var frame = TestImages.CreateGradient(5, 4, PixelFormat.Rgba32);
        var codec = new WebPCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(frame.ToArray(), decoded.ToArray());
    }

    [Fact]
    [DisplayName("TIFF 可解码 16 位灰度")]
    public void TiffDecodes16BitGray()
    {
        const String base64 = "SUkqAAgAAAAJAAABBAABAAAABAAAAAEBBAABAAAABAAAAAIBAwABAAAAEAAAAAMBAwABAAAAAQAAAAYBAwABAAAAAQAAABEBBAABAAAAegAAABYBBAABAAAABAAAABcBBAABAAAAIAAAABwBAwABAAAAAQAAAAAAAAAAAOgD0Ae4C2QATAQ0CBwMyACwBJgIgAwsARQF/AjkDA==";
        var frame = new TiffCodec().Decode(Convert.FromBase64String(base64));

        Assert.Equal(4, frame.Width);
        Assert.Equal(PixelFormat.Gray16, frame.Format);
        Assert.Equal(1000, frame.Data.Span[2] | frame.Data.Span[3] << 8);
    }

    [Theory]
    [InlineData("deflate", "SUkqAC4AAAB4nBXGMQ0AAAyEQDS9JjShtynLAQ7FkLnpbPJ+Kbn+ygNC5w+hAAoAAAEDAAEAAAAEAAAAAQEDAAEAAAAEAAAAAgEDAAMAAACsAAAAAwEDAAEAAAAIAAAABgEDAAEAAAACAAAAEQEEAAEAAAAIAAAAFQEDAAEAAAADAAAAFgEDAAEAAAAEAAAAFwEEAAEAAAAlAAAAHAEDAAEAAAABAAAAAAAAAAgACAAIAA==")]
    [InlineData("lzw", "SUkqACwAAACAAAAGQZQMyQNLQMADKCQyCGRLQyDQ4yRVLRUARcZReIRCLwEKAAABAwABAAAABAAAAAEBAwABAAAABAAAAAIBAwADAAAAqgAAAAMBAwABAAAABQAAAAYBAwABAAAAAgAAABEBBAABAAAACAAAABUBAwABAAAAAwAAABYBAwABAAAABAAAABcBBAABAAAAJAAAABwBAwABAAAAAQAAAAAAAAAIAAgACAA=")]
    [InlineData("packbits", "SUkqADwAAAD/AAlkMgBkZABklgBkAgAyZP8y/2QEMmSWMmQDAGRkMvxkAJb/ZAsAlmQylmRklmSWlmQACgAAAQMAAQAAAAQAAAABAQMAAQAAAAQAAAACAQMAAwAAALoAAAADAQMAAQAAAAWAAAAGAQMAAQAAAAIAAAARAQQAAQAAAAgAAAAVAQMAAQAAAAMAAAAWAQMAAQAAAAQAAAAXAQQAAQAAADMAAAAcAQMAAQAAAAEAAAAAAAAACAAIAAgA")]
    [DisplayName("TIFF 可解码 Deflate/LZW/PackBits 压缩")]
    public void TiffDecodesCompressed(String compression, String base64)
    {
        var frame = new TiffCodec().Decode(Convert.FromBase64String(base64));

        Assert.Equal(4, frame.Width);
        Assert.Equal(4, frame.Height);
        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.True(frame.Data.Length > 0, compression);
    }

    [Fact]
    [DisplayName("JPEG 可解码 Adobe CMYK 四分量")]
    public void JpegDecodesAdobeCmyk()
    {
        const String base64 = "/9j/7gAOQWRvYmUAZAAAAAAA/9sAQwADAgIDAgIDAwMDBAMDBAUIBQUEBAUKBwcGCAwKDAwLCgsLDQ4SEA0OEQ4LCxAWEBETFBUVFQwPFxgWFBgSFBUU/8AAFAgABAAEBEMRAE0RAFkRAEsRAP/EAB8AAAEFAQEBAQEBAAAAAAAAAAABAgMEBQYHCAkKC//EALUQAAIBAwMCBAMFBQQEAAABfQECAwAEEQUSITFBBhNRYQcicRQygZGhCCNCscEVUtHwJDNicoIJChYXGBkaJSYnKCkqNDU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6g4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2drh4uPk5ebn6Onq8fLz9PX29/j5+v/aAA4EQwBNAFkASwAAPwD2P9pL/krOq/h/M17H/wANJeO/+gr+h/xplfftf//Z";
        var frame = new JpegCodec().Decode(Convert.FromBase64String(base64));

        Assert.Equal(4, frame.Width);
        Assert.Equal(4, frame.Height);
        Assert.Equal(PixelFormat.Rgb24, frame.Format);
    }

    [Fact]
    [DisplayName("PNG 可编码 16 位像素格式")]
    public void PngEncodes16BitFormats()
    {
        var frame = new ImageFrame(2, 2, PixelFormat.Rgba64);
        for (var i = 0; i < frame.Data.Length; i++) frame.Data.Span[i] = (Byte)(i * 7 + 1);
        var data = new PngCodec().Encode(frame);

        Assert.Equal(16, data[24]);
        Assert.Equal(6, data[25]);
        var decoded = new PngCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba64 });
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(frame.ToArray(), decoded.ToArray());
    }

    [Fact]
    [DisplayName("编解码选项可报告进度")]
    public void OptionsReportProgress()
    {
        var data = new PngCodec().Encode(TestImages.CreateGradient(4, 4));
        var decodeProgress = new CaptureProgress();
        ImageCodecs.Decode(data, new ImageDecodeOptions { Progress = decodeProgress });
        Assert.True(decodeProgress.Values.Count >= 2);
        Assert.Equal("decode", decodeProgress.Values[^1].Stage);

        var encodeProgress = new CaptureProgress();
        ImageCodecs.Encode(TestImages.CreateGradient(4, 4), "PNG", new ImageEncodeOptions { Progress = encodeProgress });
        Assert.Equal(2, encodeProgress.Values.Count);
        Assert.Equal("encode", encodeProgress.Values[^1].Stage);
    }

    [Fact]
    [DisplayName("PNG 与 JPEG 解码报告逐行进度")]
    public void DecodeReportsRowProgress()
    {
        var frame = TestImages.CreateGradient(16, 12);
        var png = new PngCodec().Encode(frame);
        var pngProgress = new CaptureProgress();
        new PngCodec().Decode(png, new ImageDecodeOptions { Progress = pngProgress });
        Assert.True(pngProgress.Values.Count >= 12);
        Assert.Contains(pngProgress.Values, p => p.Processed == 12 && p.Total == 12 && p.Stage == "decode");

        var jpeg = new JpegCodec().Encode(TestImages.CreateGradient(32, 24));
        var jpegProgress = new CaptureProgress();
        new JpegCodec().Decode(jpeg, new ImageDecodeOptions { Progress = jpegProgress });
        Assert.True(jpegProgress.Values.Count >= 2);
        Assert.Contains(jpegProgress.Values, p => p.Percentage > 0 && p.Stage == "decode");
    }

    [Fact]
    [DisplayName("16 位、浮点与 CMYK 像素格式可相互转换")]
    public void WidePixelFormatsConvert()
    {
        var rgba = TestImages.CreateGradient(4, 3, PixelFormat.Rgba32);

        var rgba64 = ImageProcessor.Convert(rgba, PixelFormat.Rgba64);
        Assert.Equal(PixelFormat.Rgba64, rgba64.Format);
        Assert.Equal(8, rgba64.Format.GetBytesPerPixel());
        Assert.Equal(rgba.ToArray(), ImageProcessor.Convert(rgba64, PixelFormat.Rgba32).ToArray());

        var floats = ImageProcessor.Convert(rgba, PixelFormat.RgbaFloat32);
        Assert.Equal(PixelFormat.RgbaFloat32, floats.Format);
        Assert.Equal(16, floats.Format.GetBytesPerPixel());
        Assert.Equal(rgba.ToArray(), ImageProcessor.Convert(floats, PixelFormat.Rgba32).ToArray());

        var cmyk = ImageProcessor.Convert(rgba, PixelFormat.Cmyk32);
        Assert.Equal(PixelFormat.Cmyk32, cmyk.Format);
        Assert.Equal(rgba.Width, ImageProcessor.Convert(cmyk, PixelFormat.Rgba32).Width);
    }

    [Fact]
    [DisplayName("解码选项可限制最大像素数")]
    public void DecodeOptionsEnforceMaxPixels()
    {
        var data = new PngCodec().Encode(TestImages.CreateGradient(8, 8));

        Assert.Throws<InvalidDataException>(() => ImageCodecs.Decode(data, new ImageDecodeOptions { MaxPixels = 16 }));
        Assert.True(ImageCodecs.TryDecode(data, out _, PixelFormat.Rgba32));
    }

    [Fact]
    [DisplayName("解码选项支持区域裁剪与整数分母缩放")]
    public void DecodeOptionsCropAndScale()
    {
        var frame = TestImages.CreateGradient(8, 6, PixelFormat.Rgba32);
        var data = new PngCodec().Encode(frame);

        var cropped = new PngCodec().Decode(data, new ImageDecodeOptions { Region = new ImageRect(2, 1, 4, 3), Format = PixelFormat.Rgba32 });
        Assert.Equal(4, cropped.Width);
        Assert.Equal(3, cropped.Height);
        Assert.Equal(TestImages.ToRgba32(ImageProcessor.Crop(frame, 2, 1, 4, 3)), TestImages.ToRgba32(cropped));

        var scaled = ImageCodecs.Decode(data, new ImageDecodeOptions { ScaleDenominator = 2, Format = PixelFormat.Rgba32 });
        Assert.Equal(4, scaled.Width);
        Assert.Equal(3, scaled.Height);
        Assert.Equal(TestImages.ToRgba32(ImageProcessor.Resize(frame, 4, 3, ImageResizeMode.Area)), TestImages.ToRgba32(scaled));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PngCodec().Decode(data, new ImageDecodeOptions { Region = new ImageRect(5, 0, 4, 3) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PngCodec().Decode(data, new ImageDecodeOptions { ScaleDenominator = 0 }));
    }

    [Fact]
    [DisplayName("解码选项可按 EXIF 方向自动旋正")]
    public void DecodeOptionsApplyOrientation()
    {
        var frame = TestImages.CreateGradient(4, 2, PixelFormat.Rgba32);
        var exif = new ExifProfile();
        exif.SetTag(0x0112, 6);
        var metadata = new ImageMetadata { Exif = exif.ToByteArray() };
        var data = new JpegCodec().Encode(frame, new JpegEncodeOptions { Quality = 95, Metadata = metadata });

        var plain = ImageCodecs.Decode(data);
        Assert.Equal(4, plain.Width);
        Assert.Equal(2, plain.Height);

        var oriented = ImageCodecs.Decode(data, new ImageDecodeOptions { ApplyOrientation = true });
        Assert.Equal(2, oriented.Width);
        Assert.Equal(4, oriented.Height);
    }

    [Fact]
    [DisplayName("PNG/JPEG 可写入并读回 EXIF/XMP/IPTC/ICC 原始块")]
    public void MetadataRoundTripsRawBlocks()
    {
        var frame = TestImages.CreateGradient(4, 3);
        var metadata = new ImageMetadata
        {
            DpiX = 96,
            DpiY = 96,
            Comment = "metadata-comment",
            Exif = [1, 2, 3, 4],
            Xmp = Encoding.UTF8.GetBytes("<xmp/>"),
            Iptc = [5, 6, 7],
            IccProfile = [8, 9, 10, 11],
        };

        var png = ImageCodecs.Encode(frame, "PNG", new PngEncodeOptions { Metadata = metadata });
        Assert.True(new PngCodec().TryReadMetadata(png, out var pngMeta));
        Assert.Equal(metadata.Exif, pngMeta.Exif);
        Assert.Equal(metadata.Xmp, pngMeta.Xmp);
        Assert.Equal(metadata.IccProfile, pngMeta.IccProfile);
        Assert.Equal(metadata.Comment, pngMeta.Text["Comment"]);

        var jpeg = ImageCodecs.Encode(frame, "JPEG", new JpegEncodeOptions { Metadata = metadata });
        Assert.True(new JpegCodec().TryReadMetadata(jpeg, out var jpegMeta));
        Assert.Equal(metadata.Exif, jpegMeta.Exif);
        Assert.Equal(metadata.Xmp, jpegMeta.Xmp);
        Assert.Equal(metadata.Iptc, jpegMeta.Iptc);
        Assert.Equal(metadata.IccProfile, jpegMeta.IccProfile);
        Assert.Equal(metadata.Comment, jpegMeta.Comment);
    }

    [Fact]
    [DisplayName("异步读取文件头与元数据")]
    public async Task ReadInfoAndMetadataAsync()
    {
        var png = new PngCodec().Encode(TestImages.CreateGradient(3, 2));
        using var pngStream = new NonSeekableStream(new MemoryStream(png));
        var info = await ImageCodecs.ReadInfoAsync(pngStream);
        Assert.NotNull(info);
        Assert.Equal(3, info.Width);

        var jpeg = new JpegCodec().Encode(TestImages.CreateGradient(3, 2));
        using var jpegStream = new NonSeekableStream(new MemoryStream(jpeg));
        var metadata = await ImageCodecs.ReadMetadataAsync(jpegStream);
        Assert.NotNull(metadata);
    }
    #endregion

    #region 多帧与注册表
    [Fact]
    [DisplayName("GIF 多帧读取器可枚举帧信息、解码帧与读取行")]
    public void GifFrameReaderExposesFrames()
    {
        var codec = new GifCodec();
        var frames = new[]
        {
            TestImages.CreateGradient(4, 4, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(4, 4, PixelFormat.Rgba32, 2),
            TestImages.CreateGradient(4, 4, PixelFormat.Rgba32, 3),
        };
        var data = codec.EncodeAnimation(frames, 80, 2);

        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);
        Assert.Equal(4, reader.GetFrameInfo(1).Width);
        Assert.Equal(80, reader.GetFrameInfo(1).Duration!.Value.TotalMilliseconds);
        Assert.Equal(4, reader.DecodeFrame(2).Height);

        var rows = new Byte[4 * 4 * 4];
        Assert.Equal(4, reader.ReadRows(rows, 4));
        Assert.Equal(0, reader.ReadRows(rows, 4));
    }

    [Fact]
    [DisplayName("GIF 多帧写入器支持逐帧延时与循环次数")]
    public void GifFrameWriterAcceptsPerFrameOptions()
    {
        var codec = new GifCodec();
        var frame = TestImages.CreateGradient(4, 4, PixelFormat.Rgba32);
        var buffer = new ArrayBufferWriter<Byte>();

        using (var writer = codec.CreateWriter(buffer, new GifEncodeOptions { LoopCount = 3 }))
        {
            writer.BeginFrame(4, 4, PixelFormat.Rgba32, new ImageFrameEncodeOptions { Duration = TimeSpan.FromMilliseconds(50) });
            writer.WriteRows(frame.GetPixelSpan(), 4, frame.Stride);
            writer.CommitFrame();
            writer.Commit();
        }

        using var reader = codec.OpenFrames(buffer.WrittenMemory);
        Assert.Equal(1, reader.FrameCount);
        Assert.Equal(3, reader.LoopCount);
        Assert.Equal(50, reader.GetFrameInfo(0).Duration!.Value.TotalMilliseconds);
    }

    [Fact]
    [DisplayName("GIF 多帧可异步写入流并从非可寻址流打开")]
    public async Task GifFramesAsyncRoundTrip()
    {
        var codec = new GifCodec();
        var frames = new[]
        {
            TestImages.CreateGradient(4, 4, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(4, 4, PixelFormat.Rgba32, 2),
        };
        using var stream = new MemoryStream();

        await codec.EncodeFramesAsync(frames, stream);
        stream.Position = 0;

        using var reader = await codec.OpenFramesAsync(new NonSeekableStream(stream));
        Assert.Equal(2, reader.FrameCount);
    }

    [Fact]
    [DisplayName("静态入口可编码多帧并通过多帧读取器打开")]
    public void ImageCodecsFacadeSupportsFrames()
    {
        var frames = new[]
        {
            TestImages.CreateGradient(3, 3, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(3, 3, PixelFormat.Rgba32, 2),
        };

        var data = ImageCodecs.Encode(frames, "GIF");
        using var reader = ImageCodecs.OpenFrames(data);
        Assert.Equal(2, reader.FrameCount);
    }

    [Fact]
    [DisplayName("TIFF 可解码自身输出并读写多页")]
    public void TiffSupportsRoundTripAndPages()
    {
        var codec = new TiffCodec();
        var frame = TestImages.CreateGradient(7, 5);
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);
        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);

        var frames = new[]
        {
            TestImages.CreateGradient(8, 6, PixelFormat.Rgb24, 1),
            TestImages.CreateGradient(12, 9, PixelFormat.Rgb24, 2),
        };
        var pages = ImageCodecs.Encode(frames, "TIFF");
        using var reader = ImageCodecs.OpenFrames(pages);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(8, reader.DecodeFrame(0).Width);
        Assert.Equal(12, reader.DecodeFrame(1).Width);
    }

    [Fact]
    [DisplayName("ICO 多尺寸条目可读写并按最大尺寸解码")]
    public void IcoSupportsMultipleEntries()
    {
        var frames = new[]
        {
            TestImages.CreateGradient(16, 16, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(32, 32, PixelFormat.Rgba32, 2),
        };

        var data = ImageCodecs.Encode(frames, "ICO");
        using var reader = ImageCodecs.OpenFrames(data);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(16, reader.DecodeFrame(0).Width);
        Assert.Equal(32, reader.DecodeFrame(1).Width);
        Assert.Equal(32, ImageCodecs.Decode(data).Width);
    }

    [Fact]
    [DisplayName("注册表按角色查找解码器与编码器")]
    public void RegistrySeparatesDecodersAndEncoders()
    {
        var registry = new ImageCodecRegistry();
        var encoder = new EncoderOnlyCodec();
        registry.RegisterEncoder(encoder);

        Assert.Same(encoder, registry.FindEncoder("enc"));
        Assert.Null(registry.FindDecoder("enc"));
        Assert.Null(registry.FindDecoder(new Byte[] { 1, 2, 3 }));
        Assert.Contains(encoder, registry.Encoders);
        Assert.Empty(registry.Decoders);
    }
    #endregion

    #region 内部缓冲池
    [Fact]
    [DisplayName("解码 PNG 复用调用方数组池并归还")]
    public void PngDecodeUsesCallerPool()
    {
        var data = new PngCodec().Encode(TestImages.CreateGradient(17, 11));
        var pool = new CountingPool();

        var frame = new PngCodec().Decode(data, new ImageDecodeOptions { Pool = pool });

        Assert.Equal(17, frame.Width);
        Assert.True(pool.RentCount > 0);
        Assert.Equal(pool.RentCount, pool.ReturnCount);
    }

    [Fact]
    [DisplayName("解码 APNG 与 PNG 多帧读取器同样使用调用方数组池")]
    public void ApngAndFrameReaderUseCallerPool()
    {
        var frames = new[]
        {
            TestImages.CreateGradient(8, 6, PixelFormat.Rgba32, 1),
            TestImages.CreateGradient(8, 6, PixelFormat.Rgba32, 2),
        };
        var data = ImageCodecs.Encode(frames, "PNG");

        var pool = new CountingPool();
        ImageCodecs.Decode(data, new ImageDecodeOptions { Pool = pool });
        Assert.True(pool.RentCount > 0);
        Assert.Equal(pool.RentCount, pool.ReturnCount);

        var readerPool = new CountingPool();
        using var reader = ImageCodecs.OpenFrames(data, new ImageDecodeOptions { Pool = readerPool });
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(8, reader.DecodeFrame(1).Width);
        Assert.True(readerPool.RentCount > 0);
        Assert.Equal(readerPool.RentCount, readerPool.ReturnCount);
    }
    #endregion

    private sealed class CountingPool : ArrayPool<Byte>
    {
        public Int32 RentCount;
        public Int32 ReturnCount;

        public override Byte[] Rent(Int32 minimumLength)
        {
            RentCount++;
            return new Byte[minimumLength];
        }

        public override void Return(Byte[] array, Boolean clearArray = false) => ReturnCount++;
    }

    private sealed class CaptureProgress : IProgress<ImageProgress>
    {
        public List<ImageProgress> Values { get; } = [];

        public void Report(ImageProgress value) => Values.Add(value);
    }

    private sealed class EncoderOnlyCodec : ImageEncoder
    {
        public override String Name => "ENC";

        public override IReadOnlyList<String> Extensions { get; } = ["enc"];

        public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
        {
        }
    }

    private sealed class NonSeekableStream : Stream
    {
        private readonly Stream _inner;

        public NonSeekableStream(Stream inner) => _inner = inner;

        public override Boolean CanRead => _inner.CanRead;

        public override Boolean CanSeek => false;

        public override Boolean CanWrite => false;

        public override Int64 Length => throw new NotSupportedException();

        public override Int64 Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override Int32 Read(Byte[] buffer, Int32 offset, Int32 count) => _inner.Read(buffer, offset, count);

        public override Task<Int32> ReadAsync(Byte[] buffer, Int32 offset, Int32 count, CancellationToken cancellationToken) => _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override Int64 Seek(Int64 offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(Int64 value) => throw new NotSupportedException();

        public override void Write(Byte[] buffer, Int32 offset, Int32 count) => throw new NotSupportedException();
    }
}
