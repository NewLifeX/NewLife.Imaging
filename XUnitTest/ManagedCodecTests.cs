#if NET10_0_OR_GREATER
using System.Buffers;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using SdcbHeif = Sdcb.SimdCodecs.Heif.HeifImageDecoder;
using SdcbDecodeOptions = Sdcb.SimdCodecs.Abstractions.DecodeOptions;
using Xunit;

namespace XUnitTest;

/// <summary>纯托管 JBIG2 / JPEG 2000 / HEIC 解码测试</summary>
/// <remarks>
/// JBIG2 样本为 Sdcb.SimdCodecs 公开的 CC0 文本页（<c>text-page.jb2</c>），
/// JPEG 2000 与 HEIC 复用仓库既有样本；系统存在原生实现时逐像素对照。
/// </remarks>
public class ManagedCodecTests
{
    [Fact]
    [DisplayName("JBIG2 识别、头信息与解码")]
    public void DecodesJbig2()
    {
        var data = ReadFile("text-page.jb2");
        var decoder = new Jbig2Decoder();

        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("JBIG2", format);
        Assert.True(decoder.TryReadInfo(data, out var info));
        Assert.Equal("JBIG2", info.Format);
        Assert.True(info.Width > 1000);
        Assert.True(info.Height > 1000);

        var frame = decoder.Decode(data);
        Assert.Equal(info.Width, frame.Width);
        Assert.Equal(info.Height, frame.Height);
        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.True(HasDarkPixels(frame));
    }

    [Fact]
    [DisplayName("纯托管 JPEG 2000 与原生 OpenJPEG 像素一致")]
    public void DecodesJpeg2000()
    {
        var data = ReadFile("openjpeg-odd.jp2");
        var decoder = new Jpeg2000Decoder();

        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("JP2", format);
        Assert.True(decoder.TryReadInfo(data, out var info));
        Assert.Equal("JP2", info.Format);

        var managed = decoder.Decode(data);
        Assert.Equal(info.Width, managed.Width);
        Assert.Equal(info.Height, managed.Height);

        var raw = ReadFile("openjpeg-odd.j2k");
        Assert.True(decoder.TryDetectFormat(raw, out var rawFormat));
        Assert.Equal("J2K", rawFormat);
        var rawFrame = decoder.Decode(raw);
        Assert.Equal(managed.Width, rawFrame.Width);
        Assert.Equal(managed.Height, rawFrame.Height);
        Assert.Equal(managed.GetPixelSpan().ToArray(), rawFrame.GetPixelSpan().ToArray());

        if (!OpenJpegDecoder.IsAvailable) return;

        var native = ImageProcessor.Convert(new OpenJpegDecoder().Decode(data), PixelFormat.Rgba32);
        Assert.Equal(managed.GetPixelSpan().ToArray(), native.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("纯托管 HEIC 与原生 libheif 像素接近且拒绝 AVIF")]
    public void DecodesHeic()
    {
        var data = ReadFile("libheif-photo.heic");
        var decoder = new HeifDecoder();

        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("HEIC", format);
        Assert.True(decoder.TryReadInfo(data, out var info));
        Assert.Equal("HEIC", info.Format);
        Assert.Equal(256, info.Width);
        Assert.Equal(256, info.Height);

        var managed = decoder.Decode(data);
        Assert.Equal(256, managed.Width);
        Assert.Equal(256, managed.Height);

        var sdcb = DecodeWithSdcbHeif(data);
        AssertPixelsClose(managed, sdcb, 2);

        var avif = ReadFile("libheif-photo.avif");
        Assert.False(decoder.TryDetectFormat(avif, out _));

        if (!LibHeifCodec.IsAvailable) return;

        ImageFrame native;
        try
        {
            native = ImageProcessor.Convert(new LibHeifCodec().Decode(data), PixelFormat.Rgba32);
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("No decoding plugin", StringComparison.OrdinalIgnoreCase) ||
                                             ex.Message.Contains("Bitstream not supported", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Assert.Equal(managed.Width, native.Width);
        Assert.Equal(managed.Height, native.Height);
        AssertPixelsClose(managed, native, 2);
    }

    [Fact]
    [DisplayName("HEIC Main10 保留 16 位精度")]
    public void DecodesHeicMain10ToRgba64()
    {
        var data = ReadFile("sdcb-heif-main10-grid.heic");
        var frame = new HeifDecoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba64 });

        Assert.Equal(PixelFormat.Rgba64, frame.Format);
        Assert.Equal(3072, frame.Width);
        Assert.Equal(4096, frame.Height);

        var pixels = MemoryMarshal.Cast<Byte, UInt16>(frame.GetPixelSpan());
        var hasHighPrecision = false;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] > 255 && pixels[i] != 65535)
            {
                hasHighPrecision = true;
                break;
            }
        }

        Assert.True(hasHighPrecision);
    }

    [Fact]
    [DisplayName("HEIC PQ 可解为浮点且不拒绝")]
    public void DecodesHeicPqToFloat()
    {
        var data = ReadFile("sdcb-heif-pq.heic");
        var frame = new HeifDecoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        Assert.Equal(PixelFormat.RgbaFloat32, frame.Format);
        Assert.Equal(640, frame.Width);
        Assert.Equal(360, frame.Height);
        Assert.Contains(MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan()).ToArray(), v => v > 0);
    }

    [Fact]
    [DisplayName("JPEG 2000 16 位样本不降精度")]
    public void DecodesJpeg2000ToGray16()
    {
        var data = ReadFile("openjpeg-16bit.jp2");
        var frame = new Jpeg2000Decoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray16 });

        Assert.Equal(PixelFormat.Gray16, frame.Format);
        Assert.Equal(2, frame.Width);
        Assert.Equal(1, frame.Height);

        var pixels = MemoryMarshal.Cast<Byte, UInt16>(frame.GetPixelSpan()).ToArray();
        Assert.Contains(pixels, v => v > 255);
    }

    [Fact]
    [DisplayName("纯托管 JPEG XL 解码并接近原生 libjxl")]
    public void DecodesJpegXl()
    {
        var data = ReadFile("libjxl-odd.jxl");
        var codec = new JpegXlCodec();

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("JXL", format);
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal("JXL", info.Format);
        Assert.Equal(17, info.Width);
        Assert.Equal(9, info.Height);

        var managed = codec.Decode(data);
        Assert.Equal(17, managed.Width);
        Assert.Equal(9, managed.Height);

        if (!LibJxlDecoder.IsAvailable) return;

        var native = ImageProcessor.Convert(new LibJxlDecoder().Decode(data), PixelFormat.Rgba32);
        AssertPixelsClose(managed, native, 2);
    }

    [Fact]
    [DisplayName("纯托管 JPEG XL 无损编码往返一致")]
    public void EncodesJpegXlLossless()
    {
        var source = new ImageFrame(16, 12, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 16);
                row[offset + 1] = (Byte)(y * 20);
                row[offset + 2] = (Byte)(x * y);
                row[offset + 3] = (Byte)(255 - x);
            }
        }

        var codec = new JpegXlCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(source, buffer, new JxlEncodeOptions { Lossless = true, Effort = 1 });

        var decoded = codec.Decode(buffer.WrittenMemory);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("纯托管 AVIF 解码并接近原生 libheif")]
    public void DecodesAvif()
    {
        var data = ReadFile("libheif-photo.avif");
        var codec = new AvifCodec();

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("AVIF", format);
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal("AVIF", info.Format);
        Assert.Equal(256, info.Width);
        Assert.Equal(256, info.Height);

        var managed = codec.Decode(data);
        Assert.Equal(256, managed.Width);
        Assert.Equal(256, managed.Height);

        if (!LibHeifCodec.IsAvailable) return;

        var native = ImageProcessor.Convert(new LibHeifCodec().Decode(data), PixelFormat.Rgba32);
        AssertPixelsClose(managed, native, 3);
    }

    [Fact]
    [DisplayName("纯托管 AVIF 无损编码往返一致")]
    public void EncodesAvifLossless()
    {
        var source = new ImageFrame(16, 12, PixelFormat.Rgba32);
        for (var y = 0; y < source.Height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 16);
                row[offset + 1] = (Byte)(y * 20);
                row[offset + 2] = (Byte)(x * y);
                row[offset + 3] = (Byte)(255 - x);
            }
        }

        var codec = new AvifCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(source, buffer, new AvifEncodeOptions { Lossless = true, Effort = 1 });

        var decoded = codec.Decode(buffer.WrittenMemory);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("纯托管 AVIF 10 位编码保留高位深")]
    public void EncodesAvif10Bit()
    {
        var source = new ImageFrame(12, 8, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            span[i] = (UInt16)((i / 4 % 12) * 64 * 80);
            span[i + 1] = (UInt16)((i / 48 % 8) * 64 * 120);
            span[i + 2] = 32768;
            span[i + 3] = 65535;
        }

        var codec = new AvifCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(source, buffer, new AvifEncodeOptions { Lossless = true, BitDepth = 10, Effort = 1 });

        var decoded = codec.Decode(buffer.WrittenMemory, new ImageDecodeOptions { Format = PixelFormat.Rgba64 });
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Contains(MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan()).ToArray(), v => v > 255 && v != 65535);
    }

    [Fact]
    [DisplayName("纯托管 JPEG XL 16 位无损往返一致")]
    public void EncodesJpegXl16Bit()
    {
        var source = new ImageFrame(12, 8, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(source.GetPixelSpan());
        for (var i = 0; i < span.Length; i += 4)
        {
            span[i] = (UInt16)((i / 4 % 12) * 4000);
            span[i + 1] = (UInt16)((i / 48 % 8) * 7000);
            span[i + 2] = (UInt16)(i % 65536);
            span[i + 3] = 65535;
        }

        var codec = new JpegXlCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(source, buffer, new JxlEncodeOptions { Lossless = true, Effort = 1 });

        var decoded = codec.Decode(buffer.WrittenMemory, new ImageDecodeOptions { Format = PixelFormat.Rgba64 });
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("纯托管 JPEG XL 动画多帧读取")]
    public void DecodesJpegXlAnimation()
    {
        var data = ReadFile("libjxl-cropped-traffic-light.jxl");
        var codec = new JpegXlCodec();

        using var reader = codec.OpenFrames(data);

        Assert.Equal(4, reader.FrameCount);
        Assert.Equal(4, reader.Info.FrameCount);
        Assert.Equal(50, reader.Info.Width);
        Assert.Equal(80, reader.Info.Height);
        Assert.Equal(0, reader.LoopCount);

        for (var i = 0; i < reader.FrameCount; i++)
        {
            var info = reader.GetFrameInfo(i);
            Assert.Equal(50, info.Width);
            Assert.Equal(80, info.Height);
            Assert.Equal(PixelFormat.Rgba32, info.Format);
            Assert.Equal(TimeSpan.FromSeconds(i % 2 == 0 ? 3 : 1), info.Duration);
            Assert.Equal(GifDisposalMethod.Unspecified, info.Disposal);

            var frame = reader.DecodeFrame(i);
            Assert.Equal(50, frame.Width);
            Assert.Equal(80, frame.Height);
            Assert.Equal(PixelFormat.Rgba32, frame.Format);
        }
    }

    [Fact]
    [DisplayName("纯托管 JPEG XL 静态图按单帧读取")]
    public void OpensStaticJpegXlAsSingleFrame()
    {
        var data = ReadFile("libjxl-odd.jxl");
        var codec = new JpegXlCodec();

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(1, info.FrameCount);

        using var reader = codec.OpenFrames(data);
        Assert.Equal(1, reader.FrameCount);
        Assert.Null(reader.LoopCount);
        Assert.Equal(info.Width, reader.DecodeFrame(0).Width);
        Assert.Equal(info.Height, reader.DecodeFrame(0).Height);
    }

    [Fact]
    [DisplayName("纯托管 HEIC 编码可被本库解码")]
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

        var decoded = new HeifDecoder().Decode(buffer.WrittenMemory);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertPixelsClose(source, decoded, 12);

        // 编码结果再交给 Sdcb 解码，确认两个独立实现互通
        var sdcb = DecodeWithSdcbHeif(buffer.WrittenSpan.ToArray());
        AssertPixelsClose(decoded, sdcb, 2);
    }

    [Fact]
    [DisplayName("纯托管 HEIC 编码保留 Alpha")]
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

        var decoded = new HeifDecoder().Decode(buffer.WrittenMemory);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var expected = source.GetPixelSpan();
        var actual = decoded.GetPixelSpan();
        for (var i = 3; i < expected.Length; i += 4)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 8);
    }

    [Fact]
    [DisplayName("纯托管 HEIC Main 10 编码保留高位深")]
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

        var decoded = new HeifDecoder().Decode(buffer.WrittenMemory, new ImageDecodeOptions { Format = PixelFormat.Rgba64 });
        Assert.Equal(PixelFormat.Rgba64, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Contains(MemoryMarshal.Cast<Byte, UInt16>(decoded.GetPixelSpan()).ToArray(), v => v > 255 && v != 65535);
    }

    [Fact]
    [DisplayName("默认注册表优先使用纯托管解码器")]
    public void RegistryPrefersManagedDecoders()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        Assert.IsType<Jbig2Decoder>(registry.FindDecoder("jb2"));
        Assert.IsType<Jpeg2000Decoder>(registry.FindDecoder("jp2"));
        Assert.IsType<HeifDecoder>(registry.FindDecoder("heic"));
        Assert.IsType<JpegXlCodec>(registry.FindDecoder("jxl"));
        Assert.IsType<AvifCodec>(registry.FindDecoder("avif"));
        Assert.IsType<Jpeg2000Decoder>(registry.FindDecoder(ReadFile("openjpeg-odd.jp2")));
        Assert.IsType<HeifDecoder>(registry.FindDecoder(ReadFile("libheif-photo.heic")));
        Assert.IsType<JpegXlCodec>(registry.FindDecoder(ReadFile("libjxl-odd.jxl")));
        Assert.IsType<AvifCodec>(registry.FindDecoder(ReadFile("libheif-photo.avif")));
        Assert.IsType<HeicEncoder>(registry.FindEncoderByFormat("heic"));
    }

    [Fact]
    [DisplayName("空数据与损坏数据给出明确错误")]
    public void RejectsInvalidData()
    {
        Assert.Throws<ArgumentException>(() => new Jbig2Decoder().Decode(ReadOnlyMemory<Byte>.Empty));
        Assert.Throws<ArgumentException>(() => new Jpeg2000Decoder().Decode(ReadOnlyMemory<Byte>.Empty));
        Assert.Throws<ArgumentException>(() => new HeifDecoder().Decode(ReadOnlyMemory<Byte>.Empty));

        var jp2 = ReadFile("openjpeg-odd.jp2");
        Array.Resize(ref jp2, 64);
        Assert.ThrowsAny<Exception>(() => new Jpeg2000Decoder().Decode(jp2));

        var heic = ReadFile("libheif-photo.heic");
        Array.Resize(ref heic, 64);
        Assert.ThrowsAny<Exception>(() => new HeifDecoder().Decode(heic));
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }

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

    private static Boolean HasDarkPixels(ImageFrame frame)
    {
        var dark = 0;
        for (var y = 0; y < frame.Height; y += 8)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x += 8)
            {
                var offset = x * 4;
                if ((row[offset] + row[offset + 1] + row[offset + 2]) / 3 < 128) dark++;
            }
        }

        return dark > 0;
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
