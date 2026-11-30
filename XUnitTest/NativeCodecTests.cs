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
        if (LibWebPDecoder.IsAvailable) Assert.IsType<LibWebPDecoder>(registry.FindDecoder("webp"));
        if (LibTiffDecoder.IsAvailable) Assert.IsType<LibTiffDecoder>(registry.FindDecoder("tif"));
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
        var detected = new LibWebPDecoder().TryDetectFormat(anim, out var format);
        Assert.Equal(LibWebPDecoder.IsAnimationAvailable, detected);
        if (detected) Assert.Equal("WEBP", format);
    }

    [Fact]
    [DisplayName("libwebpdemux 解码动画 WebP 多帧")]
    public void LibWebP_AnimationFrames()
    {
        if (!LibWebPDecoder.IsAnimationAvailable) return;

        var frames = new[]
        {
            CreateSolid(16, 12, 255, 0, 0),
            CreateSolid(16, 12, 0, 255, 0),
            CreateSolid(16, 12, 0, 0, 255),
        };
        using var buffer = new CodecBufferWriter();
        using (var writer = new WebPCodec().CreateWriter(buffer))
        {
            foreach (var frame in frames)
            {
                writer.BeginFrame(frame.Width, frame.Height, frame.Format, new ImageFrameEncodeOptions { Duration = TimeSpan.FromMilliseconds(40) });
                writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        var animated = buffer.ToArray();
        Assert.True(new LibWebPDecoder().TryDetectFormat(animated, out var format));
        Assert.Equal("WEBP", format);
        Assert.True(new LibWebPDecoder().TryReadInfo(animated, out var info));
        Assert.Equal(3, info.FrameCount);

        using var reader = new LibWebPDecoder().OpenFrames(animated);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(3, reader.Info.FrameCount);
        for (var i = 0; i < reader.FrameCount; i++) Assert.True(reader.GetFrameInfo(i).Duration >= TimeSpan.FromMilliseconds(1));

        var first = reader.DecodeFrame(0);
        var second = reader.DecodeFrame(1);
        Assert.Equal(16, first.Width);
        Assert.Equal(PixelFormat.Rgba32, first.Format);
        Assert.True(first.GetPixelSpan()[0] > 200 && first.GetPixelSpan()[1] < 60);
        Assert.True(second.GetPixelSpan()[1] > 200 && second.GetPixelSpan()[0] < 60);

        var row = new Byte[16 * 4];
        Assert.Equal(1, reader.ReadRows(row, 1));

        using var limited = new LibWebPDecoder().OpenFrames(animated, new ImageDecodeOptions { MaxFrames = 2 });
        Assert.Equal(2, limited.FrameCount);
    }

    [Fact]
    [DisplayName("原生与托管线双向交叉解码")]
    public void CrossDecode_BetweenNativeAndManaged()
    {
        if (!TurboJpegEncoder.IsAvailable || !LibPngEncoder.IsAvailable || !LibWebPEncoder.IsAvailable || !LibTiffEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgba32);
        var rgb = CreateGradient(32, 24, PixelFormat.Rgb24);

        var nativeJpeg = new TurboJpegEncoder().Encode(source, new JpegEncodeOptions { Quality = 90 });
        AssertClose(source, new JpegCodec().Decode(nativeJpeg), 40);
        var managedJpeg = new JpegCodec().Encode(source, 90);
        AssertClose(source, new TurboJpegDecoder().Decode(managedJpeg), 40);

        var nativePng = new LibPngEncoder().Encode(source);
        AssertClose(source, new PngCodec().Decode(nativePng), 0);
        var managedPng = new PngCodec().Encode(source);
        AssertClose(source, new LibPngDecoder().Decode(managedPng), 0);

        var nativeWebP = new LibWebPEncoder().Encode(source, new WebpEncodeOptions { Lossless = true });
        AssertClose(source, new WebPCodec().Decode(nativeWebP), 0);
        var managedWebP = new WebPCodec().Encode(source);
        AssertClose(source, new LibWebPDecoder().Decode(managedWebP), 0);

        var nativeTiff = new LibTiffEncoder().Encode(rgb);
        AssertClose(rgb, new TiffCodec().Decode(nativeTiff), 0);
        var managedTiff = new TiffCodec().Encode(rgb);
        AssertClose(rgb, new LibTiffDecoder().Decode(managedTiff), 0);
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
    [DisplayName("libjpeg-turbo 编码透传 EXIF 与 XMP")]
    public void TurboJpeg_MetadataPassthrough()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Rgb24);
        var metadata = new ImageMetadata
        {
            Exif = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00],
            Xmp = System.Text.Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"),
            Comment = "native",
        };
        using var buffer = new CodecBufferWriter();
        new TurboJpegEncoder().Encode(source, buffer, new JpegEncodeOptions { Quality = 90, Metadata = metadata });

        var data = buffer.ToArray();
        Assert.True(new TurboJpegDecoder().TryReadMetadata(data, out var read));
        Assert.Equal(metadata.Exif, read.Exif);
        Assert.Equal(metadata.Xmp, read.Xmp);
        Assert.Equal("native", read.Comment);
        AssertClose(source, new JpegCodec().Decode(data), 40);
        AssertClose(source, new TurboJpegDecoder().Decode(data), 40);

        using var stripped = new CodecBufferWriter();
        new TurboJpegEncoder().Encode(source, stripped, new JpegEncodeOptions { Quality = 90, Metadata = metadata, PreserveMetadata = false });
        Assert.True(new TurboJpegDecoder().TryReadMetadata(stripped.ToArray(), out var clean));
        Assert.Null(clean.Exif);
        Assert.Null(clean.Xmp);
        Assert.Equal("native", clean.Comment);
    }

    [Fact]
    [DisplayName("libjpeg-turbo CMYK 往返")]
    public void TurboJpeg_CmykRoundTrip()
    {
        if (!TurboJpegEncoder.IsAvailable) return;

        var source = CreateGradient(32, 24, PixelFormat.Cmyk32);
        using var buffer = new CodecBufferWriter();
        new TurboJpegEncoder().Encode(source, buffer, new JpegEncodeOptions { Quality = 95, Subsampling = JpegSubsampling.Yuv444 });

        var decoded = new TurboJpegDecoder().Decode(buffer.ToArray(), new ImageDecodeOptions { Format = PixelFormat.Cmyk32 });
        Assert.Equal(PixelFormat.Cmyk32, decoded.Format);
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
    [DisplayName("libpng 高级选项回退托管生成索引 PNG")]
    public void LibPng_IndexedFallback()
    {
        if (!LibPngEncoder.IsAvailable) return;

        var source = CreateGradient(8, 8, PixelFormat.Rgba32);
        using var buffer = new CodecBufferWriter();
        new LibPngEncoder().Encode(source, buffer, new PngEncodeOptions { Indexed = true });

        var data = buffer.ToArray();
        Assert.Equal(3, data[25]);
        AssertClose(source, new PngCodec().Decode(data), 0);
    }

    [Fact]
    [DisplayName("libpng 多帧写入回退托管生成 APNG")]
    public void LibPng_ApngFallback()
    {
        if (!LibPngEncoder.IsAvailable) return;

        using var buffer = new CodecBufferWriter();
        using (var writer = new LibPngEncoder().CreateWriter(buffer))
        {
            foreach (var color in new[] { (255, 0, 0), (0, 255, 0) })
            {
                var frame = CreateSolid(8, 8, (Byte)color.Item1, (Byte)color.Item2, (Byte)color.Item3);
                writer.BeginFrame(frame.Width, frame.Height, frame.Format);
                writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        using var reader = new PngCodec().OpenFrames(buffer.ToArray());
        Assert.Equal(2, reader.FrameCount);
    }

    [Fact]
    [DisplayName("libtiff 16 位与多页回退托管")]
    public void LibTiff_AdvancedFallback()
    {
        if (!LibTiffEncoder.IsAvailable) return;

        var wide = CreateGradient(8, 8, PixelFormat.Rgb48);
        using var wideBuffer = new CodecBufferWriter();
        new LibTiffEncoder().Encode(wide, wideBuffer);

        var wideData = wideBuffer.ToArray();
        var managedWide = new TiffCodec().Decode(wideData, new ImageDecodeOptions { Format = PixelFormat.Rgb48 });
        Assert.Equal(wide.GetPixelSpan().ToArray(), managedWide.GetPixelSpan().ToArray());
        var nativeWide = new LibTiffDecoder().Decode(wideData, new ImageDecodeOptions { Format = PixelFormat.Rgb48 });
        Assert.Equal(wide.GetPixelSpan().ToArray(), nativeWide.GetPixelSpan().ToArray());

        using var pages = new CodecBufferWriter();
        using (var writer = new LibTiffEncoder().CreateWriter(pages))
        {
            foreach (var color in new[] { (255, 0, 0), (0, 255, 0) })
            {
                var frame = CreateSolidRgb(8, 8, (Byte)color.Item1, (Byte)color.Item2, (Byte)color.Item3);
                writer.BeginFrame(frame.Width, frame.Height, frame.Format);
                writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        using var reader = new LibTiffDecoder().OpenFrames(pages.ToArray());
        Assert.Equal(2, reader.FrameCount);
    }

    [Fact]
    [DisplayName("libwebp 非默认 effort 与动画回退托管")]
    public void LibWebP_AdvancedFallback()
    {
        if (!LibWebPEncoder.IsAvailable) return;

        var source = CreateGradient(16, 12, PixelFormat.Rgba32);
        using var effort = new CodecBufferWriter();
        new LibWebPEncoder().Encode(source, effort, new WebpEncodeOptions { Lossless = true, Effort = 8 });
        AssertClose(source, new WebPCodec().Decode(effort.ToArray()), 0);

        using var animation = new CodecBufferWriter();
        using (var writer = new LibWebPEncoder().CreateWriter(animation))
        {
            foreach (var color in new[] { (255, 0, 0), (0, 255, 0) })
            {
                var frame = CreateSolid(8, 8, (Byte)color.Item1, (Byte)color.Item2, (Byte)color.Item3);
                writer.BeginFrame(frame.Width, frame.Height, frame.Format);
                writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        using var reader = new WebPCodec().OpenFrames(animation.ToArray());
        Assert.Equal(2, reader.FrameCount);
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

    private static ImageFrame CreateSolid(Int32 width, Int32 height, Byte r, Byte g, Byte b)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        var span = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * frame.Stride + x * 4;
                span[offset] = r;
                span[offset + 1] = g;
                span[offset + 2] = b;
                span[offset + 3] = 255;
            }
        }

        return frame;
    }

    private static ImageFrame CreateSolidRgb(Int32 width, Int32 height, Byte r, Byte g, Byte b)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgb24);
        var span = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * frame.Stride + x * 3;
                span[offset] = r;
                span[offset + 1] = g;
                span[offset + 2] = b;
            }
        }

        return frame;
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
