using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Native;
using NewLife.Imaging.Processing;
using Xunit;
using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>NewLife.Imaging.Native 原生包装测试</summary>
/// <remarks>
/// 覆盖 libjpeg-turbo/libpng/libwebp/libtiff 的状态、注册与往返。原生库缺失时提前返回。
/// </remarks>
[Collection("NativeCodec")]
public class NativeCodecTests
{
    [Fact]
    [DisplayName("原生包装状态覆盖四个格式的编解码方向")]
    public void GetStatus_ReturnsAllDirections()
    {
        var status = NativeCodecs.GetStatus();

        Assert.Equal(8, status.Count);
        Assert.Contains(status, s => s.Format == "JPEG" && s.Direction == NativeCodecDirection.Decode);
        Assert.Contains(status, s => s.Format == "JPEG" && s.Direction == NativeCodecDirection.Encode);
        Assert.Contains(status, s => s.Format == "PNG" && s.Direction == NativeCodecDirection.Decode);
        Assert.Contains(status, s => s.Format == "PNG" && s.Direction == NativeCodecDirection.Encode);
        Assert.Contains(status, s => s.Format == "WebP" && s.Direction == NativeCodecDirection.Decode);
        Assert.Contains(status, s => s.Format == "WebP" && s.Direction == NativeCodecDirection.Encode);
        Assert.Contains(status, s => s.Format == "TIFF" && s.Direction == NativeCodecDirection.Decode);
        Assert.Contains(status, s => s.Format == "TIFF" && s.Direction == NativeCodecDirection.Encode);
    }

    [Fact]
    [DisplayName("原生优先注册后按格式找到原生实现")]
    public void RegisterNative_PrefersNative()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);
        var registered = NativeCodecs.RegisterNative(registry, new NativeRegisterOptions { PreferNative = true });
        if (!registered) return;

        if (TurboJpegEncoder.IsAvailable) Assert.IsType<TurboJpegEncoder>(registry.FindEncoder("jpg"));
        if (LibPngEncoder.IsAvailable) Assert.IsType<LibPngEncoder>(registry.FindEncoder("png"));
        if (LibWebPEncoder.IsAvailable) Assert.IsType<LibWebPEncoder>(registry.FindEncoder("webp"));
        if (LibTiffEncoder.IsAvailable) Assert.IsType<LibTiffEncoder>(registry.FindEncoder("tif"));
    }

    [Fact]
    [DisplayName("默认注册不抢托管优先")]
    public void RegisterNative_DefaultKeepsManagedFirst()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var registry = new ImageCodecRegistry(registerDefaults: true);
        NativeCodecs.RegisterNative(registry);

        Assert.Contains(registry.Encoders, e => e is TurboJpegEncoder);
        Assert.IsNotType<TurboJpegEncoder>(registry.FindEncoder("jpg"));
    }

    [Fact]
    [DisplayName("重复注册保持幂等")]
    public void RegisterNative_IsIdempotent()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var registry = new ImageCodecRegistry(registerDefaults: true);
        NativeCodecs.RegisterNative(registry, new NativeRegisterOptions { PreferNative = true });
        NativeCodecs.RegisterNative(registry, new NativeRegisterOptions { PreferNative = true });

        Assert.Single(registry.Encoders.OfType<TurboJpegEncoder>());
        Assert.Single(registry.Decoders.OfType<TurboJpegDecoder>());
    }

    [Fact]
    [DisplayName("排除项不注册")]
    public void RegisterNative_HonorsExclude()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var registry = new ImageCodecRegistry(registerDefaults: true);
        NativeCodecs.RegisterNative(registry, new NativeRegisterOptions { PreferNative = true, Exclude = ["jpeg"] });

        Assert.IsNotType<TurboJpegEncoder>(registry.FindEncoder("jpg"));
    }

    [Fact]
    [DisplayName("原生探测器不抢 APNG 与动画 WebP")]
    public void Detectors_SkipAnimatedFormats()
    {
        var apng = new Byte[8 + 12 + 8 + 4];
        apng[0] = 0x89; apng[1] = (Byte)'P'; apng[2] = (Byte)'N'; apng[3] = (Byte)'G';
        apng[4] = 0x0D; apng[5] = 0x0A; apng[6] = 0x1A; apng[7] = 0x0A;
        apng[11] = 8;
        apng[12] = (Byte)'a'; apng[13] = (Byte)'c'; apng[14] = (Byte)'T'; apng[15] = (Byte)'L';
        Assert.False(new LibPngDecoder().TryDetectFormat(apng, out _));

        var anim = new Byte[26];
        anim[0] = (Byte)'R'; anim[1] = (Byte)'I'; anim[2] = (Byte)'F'; anim[3] = (Byte)'F';
        anim[8] = (Byte)'W'; anim[9] = (Byte)'E'; anim[10] = (Byte)'B'; anim[11] = (Byte)'P';
        anim[12] = (Byte)'A'; anim[13] = (Byte)'N'; anim[14] = (Byte)'I'; anim[15] = (Byte)'M';
        anim[16] = 6;
        Assert.False(new LibWebPDecoder().TryDetectFormat(anim, out _));
    }

    [Fact]
    [DisplayName("libjpeg-turbo 编码解码往返")]
    public void TurboJpeg_RoundTrip()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        using var buffer = new CodecBufferWriter();
        new TurboJpegEncoder().Encode(source, buffer, new JpegEncodeOptions { Quality = 90, Progressive = true });

        var decoded = new TurboJpegDecoder().Decode(buffer.ToArray());
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 40);
    }

    [Fact]
    [DisplayName("libpng 8 位与 16 位往返逐像素一致")]
    public void LibPng_RoundTrip()
    {
        if (!LibPngEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        using var buffer = new CodecBufferWriter();
        new LibPngEncoder().Encode(source, buffer);

        var decoded = new LibPngDecoder().Decode(buffer.ToArray());
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());

        var wide = CreateGradient(32, 24, PixelFormat.Rgb48);
        using var wideBuffer = new CodecBufferWriter();
        new LibPngEncoder().Encode(wide, wideBuffer);

        var wideDecoded = new LibPngDecoder().Decode(wideBuffer.ToArray(), new ImageDecodeOptions { Format = PixelFormat.Rgb48 });
        Assert.Equal(wide.GetPixelSpan().ToArray(), wideDecoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("libwebp 无损与有损往返")]
    public void LibWebP_RoundTrip()
    {
        if (!LibWebPEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        using var buffer = new CodecBufferWriter();
        new LibWebPEncoder().Encode(source, buffer, new WebpEncodeOptions { Lossless = true });

        var decoded = new LibWebPDecoder().Decode(buffer.ToArray());
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());

        using var lossy = new CodecBufferWriter();
        new LibWebPEncoder().Encode(source, lossy, new WebpEncodeOptions { Lossless = false, Quality = 80 });
        var lossyDecoded = new LibWebPDecoder().Decode(lossy.ToArray());
        AssertClose(source, lossyDecoded, 40);
    }

    [Fact]
    [DisplayName("libtiff LZW 编码解码往返")]
    public void LibTiff_RoundTrip()
    {
        if (!LibTiffEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        using var buffer = new CodecBufferWriter();
        new LibTiffEncoder().Encode(source, buffer, new TiffEncodeOptions { Compression = TiffCompression.Lzw });

        var decoded = new LibTiffDecoder().Decode(buffer.ToArray());
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        AssertClose(source, decoded, 0);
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
                    Assert.True(delta <= tolerance, $"Pixel ({x},{y}) channel {c} differs by {delta} (tolerance {tolerance}); expected=({sa[offset]},{sa[offset + 1]},{sa[offset + 2]},{sa[offset + 3]}) actual=({sb[offset]},{sb[offset + 1]},{sb[offset + 2]},{sb[offset + 3]})");
                }
            }
        }
    }
}
