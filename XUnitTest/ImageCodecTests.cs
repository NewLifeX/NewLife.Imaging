using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Gif;
using NewLife.Imaging.Codecs.Png;
using Xunit;

namespace XUnitTest;

/// <summary>纯托管编解码器单元测试</summary>
public class ImageCodecTests
{
    #region 编码
    [Fact]
    [DisplayName("PNG 编码输出标准签名与 IHDR 块")]
    public void PngEncodeHasSignature()
    {
        var data = new PngCodec().Encode(CreateGradient(8, 8));

        Assert.True(data.Length > 8);
        Assert.Equal(new Byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, data[..8]);
        Assert.Equal("IHDR", Encoding.ASCII.GetString(data, 12, 4));
        Assert.Equal("IEND", Encoding.ASCII.GetString(data, data.Length - 8, 4));
    }

    [Fact]
    [DisplayName("静态 JPEG 可通过帧读取器逐行读取")]
    public void StaticJpegCanReadRows()
    {
        var data = new JpegCodec().Encode(CreateGradient(8, 4));
        using var reader = ImageCodecs.OpenFrames(data);

        Assert.Equal(1, reader.FrameCount);
        Assert.Equal(4, reader.Info.Height);
        var rows = new Byte[2 * 8 * 3];
        Assert.Equal(2, reader.ReadRows(rows, 2));
        Assert.Equal(2, reader.ReadRows(rows, 2));
        Assert.Equal(0, reader.ReadRows(rows, 1));
    }

    [Fact]
    [DisplayName("JPEG DCT 域缩放按分母输出目标尺寸")]
    public void JpegDctScaleOutputsReducedSize()
    {
        var codec = new JpegCodec();
        var data = codec.Encode(CreateGradient(32, 32), 90);

        foreach (var scale in new[] { 2, 4, 8 })
        {
            var frame = codec.Decode(data, new ImageDecodeOptions { ScaleDenominator = scale });
            Assert.Equal(32 / scale, frame.Width);
            Assert.Equal(32 / scale, frame.Height);
        }
    }

    [Fact]
    [DisplayName("PNG 索引调色板支持抖动")]
    public void PngIndexedDitherRoundTrips()
    {
        var frame = CreateGradient(16, 16);
        var codec = new PngCodec();
        var data = codec.Encode(frame, new PngEncodeOptions { Indexed = true, Colors = 8, Dither = true });
        var decoded = codec.Decode(data);

        Assert.Equal(16, decoded.Width);
        Assert.Equal(16, decoded.Height);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
    }

    [Fact]
    [DisplayName("JPEG 编码输出 SOI 与 EOI 标记")]
    public void JpegEncodeHasMarkers()
    {
        var data = new JpegCodec().Encode(CreateGradient(8, 8));

        Assert.True(data.Length > 4);
        Assert.Equal(0xFF, data[0]);
        Assert.Equal(0xD8, data[1]);
        Assert.Equal(0xFF, data[^2]);
        Assert.Equal(0xD9, data[^1]);
    }

    [Fact]
    [DisplayName("GIF 编码输出 GIF87a 头与结束符")]
    public void GifEncodeHasHeader()
    {
        var data = new GifCodec().Encode(CreateGradient(8, 8));

        Assert.True(data.Length > 13);
        Assert.Equal("GIF87a", Encoding.ASCII.GetString(data, 0, 6));
        Assert.Equal(8, data[6] | (data[7] << 8));
        Assert.Equal(8, data[8] | (data[9] << 8));
        Assert.Equal(0x3B, data[^1]);
    }

    [Fact]
    [DisplayName("BMP 编码输出 BM 头与 24 位像素数据")]
    public void BmpEncodeHasHeader()
    {
        var data = new BmpCodec().Encode(CreateGradient(8, 8));

        Assert.Equal((Byte)'B', data[0]);
        Assert.Equal((Byte)'M', data[1]);
        Assert.Equal(data.Length, BitConverter.ToInt32(data, 2));
        Assert.Equal(54, BitConverter.ToInt32(data, 10));
        Assert.Equal(24, BitConverter.ToInt16(data, 28));
    }

    [Fact]
    [DisplayName("TIFF 编码输出小端头与 IFD")]
    public void TiffEncodeHasHeader()
    {
        var data = new TiffCodec().Encode(CreateGradient(8, 8));

        Assert.True(data.Length > 8);
        Assert.Equal(0x49, data[0]);
        Assert.Equal(0x49, data[1]);
        Assert.Equal(42, data[2]);
        Assert.Equal(0, data[3]);
        Assert.Equal(8, BitConverter.ToInt32(data, 4));
        Assert.Equal(9, BitConverter.ToInt16(data, 8));
    }

    [Fact]
    [DisplayName("WebP 编码输出 RIFF 容器与 VP8L 块")]
    public void WebPEncodeHasHeader()
    {
        var data = new WebPCodec().Encode(CreateGradient(8, 8));

        Assert.True(data.Length > 20);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(data, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(data, 8, 4));
        Assert.Equal("VP8L", Encoding.ASCII.GetString(data, 12, 4));
        Assert.Equal(data.Length - 8, BitConverter.ToInt32(data, 4));
    }

    [Fact]
    [DisplayName("同一输入重复编码结果完全一致")]
    public void EncodeIsDeterministic()
    {
        var frame = CreateGradient(8, 8);
        IImageEncoder[] codecs = [new PngCodec(), new JpegCodec(), new GifCodec(), new BmpCodec(), new TiffCodec(), new WebPCodec()];

        foreach (var codec in codecs)
        {
            Assert.Equal(codec.Encode(frame), codec.Encode(frame));
        }
    }

    [Fact]
    [DisplayName("缓冲写入与数组返回的编码结果完全一致")]
    public void EncodeToBufferMatchesArray()
    {
        var frame = CreateGradient(16, 12);
        IImageEncoder[] codecs = [new PngCodec(), new JpegCodec(), new GifCodec(), new BmpCodec(), new TiffCodec(), new WebPCodec(), new QoiCodec(), new PnmCodec()];

        foreach (var codec in codecs)
        {
            var expected = codec.Encode(frame);
            var writer = new ArrayBufferWriter<Byte>();
            codec.Encode(frame, writer);

            Assert.Equal(expected, writer.WrittenSpan.ToArray());
        }
    }

    [Fact]
    [DisplayName("编码可直接写入流与定长缓冲区")]
    public void EncodeToStreamAndSpan()
    {
        var frame = CreateGradient(16, 12);
        IImageEncoder codec = new PngCodec();
        var expected = codec.Encode(frame);

        using var stream = new MemoryStream();
        codec.Encode(frame, stream);
        Assert.Equal(expected, stream.ToArray());

        var destination = new Byte[expected.Length + 8];
        Assert.True(codec.TryEncode(frame, destination, out var written));
        Assert.Equal(expected.Length, written);
        Assert.Equal(expected, destination.AsSpan(0, written).ToArray());

        Assert.False(codec.TryEncode(frame, destination.AsSpan(0, 8), out var small));
        Assert.Equal(0, small);
    }

    [Fact]
    [DisplayName("JPEG 质量越高输出越大")]
    public void JpegQualityAffectsSize()
    {
        var frame = CreateGradient(16, 16);
        var codec = new JpegCodec();

        var low = codec.Encode(frame, 50);
        var high = codec.Encode(frame, 95);

        Assert.True(high.Length > low.Length);
        Assert.Equal(0xFF, high[0]);
        Assert.Equal(0xD8, high[1]);
        Assert.Equal(0xD9, high[^1]);
    }

    [Fact]
    [DisplayName("编码器支持灰度与带透明通道的输入")]
    public void EncodeSupportsOtherPixelFormats()
    {
        var gray = ImageFrame.Create(4, 4, PixelFormat.Gray8);
        for (var i = 0; i < gray.Data.Length; i++) gray.Data.Span[i] = (Byte)(i * 4);

        var rgba = ImageFrame.Create(4, 4, PixelFormat.Rgba32);
        for (var i = 0; i < rgba.Data.Length; i += 4)
        {
            rgba.Data.Span[i] = 10;
            rgba.Data.Span[i + 1] = 20;
            rgba.Data.Span[i + 2] = 30;
            rgba.Data.Span[i + 3] = 255;
        }

        var codec = new PngCodec();
        Assert.Equal(new Byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, codec.Encode(gray)[..8]);
        Assert.Equal(new Byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, codec.Encode(rgba)[..8]);
    }
    #endregion

    #region 注册与识别
    [Fact]
    [DisplayName("内置编解码器按扩展名与数据特征自动识别")]
    public void FindsDefaultCodecs()
    {
        Assert.IsType<PngCodec>(ImageCodecs.FindByExtension("png"));
        Assert.IsType<JpegCodec>(ImageCodecs.FindByExtension(".jpg"));
        Assert.IsType<JpegCodec>(ImageCodecs.FindByExtension("photo.jpeg"));
        Assert.IsType<GifCodec>(ImageCodecs.FindByExtension("gif"));
        Assert.IsType<BmpCodec>(ImageCodecs.FindByExtension("bmp"));
        Assert.IsType<TiffCodec>(ImageCodecs.FindByExtension("tif"));
        Assert.IsType<TiffCodec>(ImageCodecs.FindByExtension("tiff"));
        Assert.IsType<WebPCodec>(ImageCodecs.FindByExtension("webp"));
    }

    [Fact]
    [DisplayName("按签名识别内置格式")]
    public void FindsCodecBySignature()
    {
        Assert.IsType<PngCodec>(ImageCodecs.FindByData(new PngCodec().Encode(CreateGradient(4, 4))));
        Assert.IsType<JpegCodec>(ImageCodecs.FindByData(new JpegCodec().Encode(CreateGradient(4, 4))));
        Assert.IsType<GifCodec>(ImageCodecs.FindByData(new GifCodec().Encode(CreateGradient(4, 4))));
        Assert.IsType<BmpCodec>(ImageCodecs.FindByData(new BmpCodec().Encode(CreateGradient(4, 4))));
        Assert.IsType<TiffCodec>(ImageCodecs.FindByData(new TiffCodec().Encode(CreateGradient(4, 4))));
        Assert.IsType<WebPCodec>(ImageCodecs.FindByData(new WebPCodec().Encode(CreateGradient(4, 4))));
    }

    [Fact]
    [DisplayName("默认注册可重复调用且不会重复添加")]
    public void RegisterDefaultsIsIdempotent()
    {
        var count = 0;
        foreach (var codec in ImageCodecs.Codecs)
        {
            if (codec is PngCodec) count++;
        }

        ImageCodecs.RegisterDefaults();
        ImageCodecs.RegisterDefaults();

        var after = 0;
        foreach (var codec in ImageCodecs.Codecs)
        {
            if (codec is PngCodec) after++;
        }

        Assert.Equal(1, count);
        Assert.Equal(count, after);
    }

#if !NET10_0_OR_GREATER
    [Fact]
    [DisplayName("net8 默认注册表包含自研 HEIC 编码器")]
    public void Net8DefaultsContainHeicEncoder()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        Assert.IsType<HeicEncoder>(registry.FindEncoderByFormat("heic"));
    }
#endif
    #endregion

    #region 校验
    [Fact]
    [DisplayName("CanDecode 只识别自身格式且校验长度")]
    public void CanDecodeMatchesSignature()
    {
        var png = new PngCodec();
        var jpeg = new JpegCodec();
        var gif = new GifCodec();
        var bmp = new BmpCodec();
        var tiff = new TiffCodec();
        var webp = new WebPCodec();

        var pngData = png.Encode(CreateGradient(4, 4));
        Assert.True(png.CanDecode(pngData));
        Assert.False(jpeg.CanDecode(pngData));
        Assert.False(png.CanDecode(new Byte[] { 137, 80 }));

        Assert.True(jpeg.CanDecode(new Byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
        Assert.False(jpeg.CanDecode(new Byte[] { 0xFF }));

        Assert.True(gif.CanDecode(Encoding.ASCII.GetBytes("GIF89a")));
        Assert.False(gif.CanDecode(Encoding.ASCII.GetBytes("GIF88a")));

        Assert.True(bmp.CanDecode(Encoding.ASCII.GetBytes("BM6")));
        Assert.False(bmp.CanDecode(Encoding.ASCII.GetBytes("B")));

        Assert.True(tiff.CanDecode(new Byte[] { 0x4D, 0x4D, 0x00, 0x2A }));
        Assert.True(tiff.CanDecode(new Byte[] { 0x49, 0x49, 0x2A, 0x00 }));
        Assert.True(tiff.CanDecode(new Byte[] { 0x49, 0x49, 0x2B, 0x00 }));
        Assert.True(tiff.CanDecode(new Byte[] { 0x4D, 0x4D, 0x00, 0x2B }));

        Assert.True(webp.CanDecode(new WebPCodec().Encode(CreateGradient(4, 4))));
        Assert.False(webp.CanDecode(new Byte[] { 82, 73, 70, 70, 0, 0, 0, 0, 87, 69, 66, 80 }));
    }

    [Fact]
    [DisplayName("解码未实现的格式时抛出 NotSupportedException")]
    public void DecodeThrowsNotSupported()
    {
        var data = new Byte[] { 0 };

        var png = new PngCodec();
        Assert.Throws<InvalidDataException>(() => png.Decode(data));
        Assert.Throws<InvalidDataException>(() => png.Decode(ReadOnlyMemory<Byte>.Empty));

        var jpeg = new JpegCodec();
        Assert.Throws<InvalidDataException>(() => jpeg.Decode(data));
        Assert.Throws<InvalidDataException>(() => jpeg.Decode(ReadOnlyMemory<Byte>.Empty));

        var gif = new GifCodec();
        Assert.Throws<InvalidDataException>(() => gif.Decode(data));
        Assert.Throws<InvalidDataException>(() => gif.Decode(ReadOnlyMemory<Byte>.Empty));

        var bmp = new BmpCodec();
        Assert.Throws<InvalidDataException>(() => bmp.Decode(data));
        Assert.Throws<InvalidDataException>(() => bmp.Decode(ReadOnlyMemory<Byte>.Empty));

        var ico = new IcoCodec();
        Assert.Throws<InvalidDataException>(() => ico.Decode(data));
        Assert.Throws<InvalidDataException>(() => ico.Decode(ReadOnlyMemory<Byte>.Empty));
        var icon = ico.Encode(CreateGradient(4, 4));
        Assert.Equal(4, ico.Decode(icon).Width);
    }

    [Fact]
    [DisplayName("BMP 编码后可解码且像素一致")]
    public void BmpDecodeRoundTrip()
    {
        var frame = CreateGradient(8, 8);
        var codec = new BmpCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(8, info.Width);
        Assert.Equal(8, info.Height);
        Assert.Equal("BMP", info.Format);
    }

    [Fact]
    [DisplayName("QOI 编码后可解码且像素一致")]
    public void QoiDecodeRoundTrip()
    {
        var frame = CreateGradient(8, 8);
        var codec = new QoiCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);

        for (var i = 0; i < frame.Data.Length / 3; i++)
        {
            var source = i * 3;
            var target = i * 4;
            Assert.Equal(frame.Data.Span[source], decoded.Data.Span[target]);
            Assert.Equal(frame.Data.Span[source + 1], decoded.Data.Span[target + 1]);
            Assert.Equal(frame.Data.Span[source + 2], decoded.Data.Span[target + 2]);
            Assert.Equal(255, decoded.Data.Span[target + 3]);
        }

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal("QOI", info.Format);
    }

    [Fact]
    [DisplayName("PNM 编码后可解码且像素一致")]
    public void PnmDecodeRoundTrip()
    {
        var frame = CreateGradient(8, 8);
        var codec = new PnmCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());

        var gray = ImageFrame.Create(4, 4, PixelFormat.Gray8);
        for (var i = 0; i < gray.Data.Length; i++) gray.Data.Span[i] = (Byte)(i * 16);

        var grayData = codec.Encode(gray);
        var grayDecoded = codec.Decode(grayData);
        Assert.Equal(PixelFormat.Gray8, grayDecoded.Format);
        Assert.Equal(gray.Data.ToArray(), grayDecoded.Data.ToArray());

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal("PNM", info.Format);
    }

    [Fact]
    [DisplayName("ICO 容器内的 PNG 条目可解码")]
    public void IcoDecodePngEntry()
    {
        var frame = CreateGradient(16, 12);
        var png = new PngCodec().Encode(frame);
        var ico = new Byte[22 + png.Length];
        ico[2] = 1;
        ico[4] = 1;
        ico[6] = 16;
        ico[7] = 12;
        ico[10] = 1;
        BitConverter.GetBytes(32).CopyTo(ico, 12);
        BitConverter.GetBytes(png.Length).CopyTo(ico, 14);
        BitConverter.GetBytes(22).CopyTo(ico, 18);
        Buffer.BlockCopy(png, 0, ico, 22, png.Length);

        var codec = new IcoCodec();
        var decoded = codec.Decode(ico);

        Assert.Equal(16, decoded.Width);
        Assert.Equal(12, decoded.Height);
        Assert.True(codec.TryReadInfo(ico, out var info));
        Assert.Equal(1, info.FrameCount);
        Assert.Equal("ICO", info.Format);
    }

    [Fact]
    [DisplayName("GIF 编码后可解码且颜色一致")]
    public void GifDecodeRoundTrip()
    {
        var frame = CreateGradient(8, 8);
        var codec = new GifCodec();
        var data = codec.Encode(frame);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);

        for (var i = 0; i < frame.Data.Length / 3; i++)
        {
            var source = i * 3;
            var target = i * 4;
            Assert.Equal(frame.Data.Span[source], decoded.Data.Span[target]);
            Assert.Equal(frame.Data.Span[source + 1], decoded.Data.Span[target + 1]);
            Assert.Equal(frame.Data.Span[source + 2], decoded.Data.Span[target + 2]);
            Assert.Equal(255, decoded.Data.Span[target + 3]);
        }

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(1, info.FrameCount);
        Assert.Equal("GIF", info.Format);
    }

    [Fact]
    [DisplayName("JPEG 灰度编码后可解码且像素接近")]
    public void JpegDecodeGrayRoundTrip()
    {
        var frame = ImageFrame.Create(16, 16, PixelFormat.Gray8);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++) row[x] = (Byte)(x * 12 + 20);
        }

        var codec = new JpegCodec();
        var data = codec.Encode(frame, 95);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Gray8, decoded.Format);

        for (var i = 0; i < frame.Data.Length; i++)
        {
            Assert.InRange(Math.Abs(frame.Data.Span[i] - decoded.Data.Span[i]), 0, 8);
        }
    }

    [Fact]
    [DisplayName("JPEG 纯色编码解码后颜色接近原值")]
    public void JpegSolidColorRoundTrip()
    {
        var frame = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = x * 4;
                row[offset] = 128;
                row[offset + 1] = 64;
                row[offset + 2] = 192;
                row[offset + 3] = 255;
            }
        }

        var codec = new JpegCodec();
        var decoded = codec.Decode(codec.Encode(frame, 95));

        Assert.Equal(PixelFormat.Rgb24, decoded.Format);
        Assert.InRange(Math.Abs(decoded.Data.Span[0] - 128), 0, 3);
        Assert.InRange(Math.Abs(decoded.Data.Span[1] - 64), 0, 3);
        Assert.InRange(Math.Abs(decoded.Data.Span[2] - 192), 0, 3);
    }

    [Fact]
    [DisplayName("JPEG 彩色编码后可解码且尺寸与颜色接近")]
    public void JpegDecodeColorRoundTrip()
    {
        var frame = CreateGradient(16, 16);
        var codec = new JpegCodec();
        var data = codec.Encode(frame, 95);
        var decoded = codec.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);

        for (var i = 0; i < frame.Data.Length / 3; i++)
        {
            var offset = i * 3;
            Assert.InRange(Math.Abs(frame.Data.Span[offset] - decoded.Data.Span[offset]), 0, 20);
            Assert.InRange(Math.Abs(frame.Data.Span[offset + 1] - decoded.Data.Span[offset + 1]), 0, 20);
            Assert.InRange(Math.Abs(frame.Data.Span[offset + 2] - decoded.Data.Span[offset + 2]), 0, 20);
        }
    }

    [Fact]
    [DisplayName("非法编码参数抛出异常")]
    public void EncodeValidatesArguments()
    {
        var frame = CreateGradient(4, 4);

        Assert.Throws<ArgumentNullException>(() => new PngCodec().Encode(null));
        Assert.Throws<ArgumentNullException>(() => new WebPCodec().Encode(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegCodec().Encode(frame, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegCodec().Encode(frame, 101));
    }

    [Fact]
    [DisplayName("从带偏移的内存片段解码时不受前缀数据影响")]
    public void DecodeFromOffsetMemory()
    {
        var frame = CreateGradient(8, 8);
        var png = new PngCodec().Encode(frame);

        var buffer = new Byte[png.Length + 7];
        Buffer.BlockCopy(png, 0, buffer, 7, png.Length);
        var memory = new ReadOnlyMemory<Byte>(buffer, 7, png.Length);

        var decoded = new PngCodec().Decode(memory);
        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());

        Assert.Equal("PNG", ImageCodecs.DetectFormat(memory.Span));
        Assert.Equal(frame.Data.ToArray(), ImageCodecs.Decode(memory, PixelFormat.Rgb24).Data.ToArray());
    }
    #endregion

    #region 辅助
    [Fact]
    [DisplayName("GIF 动画解码返回两帧并应用调色板")]
    public void GifDecodeAnimation()
    {
        var gif = CreateAnimatedGif();
        var frames = GifDecoder.DecodeFrames(gif);

        Assert.Equal(2, frames.Count);
        Assert.Equal(new Byte[] { 255, 0, 0, 255, 0, 255, 0, 255 }, frames[0].Data.ToArray());
        Assert.Equal(new Byte[] { 0, 255, 0, 255, 255, 0, 0, 255 }, frames[1].Data.ToArray());
    }

    private static Byte[] CreateAnimatedGif()
    {
        using var output = new MemoryStream();
        output.Write(Encoding.ASCII.GetBytes("GIF89a"));
        output.Write(new Byte[] { 2, 0, 1, 0, 0x80, 0, 0 });
        output.Write(new Byte[] { 255, 0, 0, 0, 255, 0 });

        // 第一帧：红、绿
        output.Write(new Byte[] { 0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00 });
        output.Write(new Byte[] { 0x2C, 0, 0, 0, 0, 2, 0, 1, 0, 0 });
        output.Write(new Byte[] { 0x02, 0x02, 0x44, 0x0A, 0x00 });

        // 第二帧：绿、红
        output.Write(new Byte[] { 0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00 });
        output.Write(new Byte[] { 0x2C, 0, 0, 0, 0, 2, 0, 1, 0, 0 });
        output.Write(new Byte[] { 0x02, 0x02, 0x0C, 0x0A, 0x00 });

        output.WriteByte(0x3B);
        return output.ToArray();
    }

    [Fact]
    [DisplayName("PNG 16 位灰度解码取高字节")]
    public void PngDecode16BitGray()
    {
        var raw = new Byte[] { 0, 0x12, 0x34, 0xAB, 0xCD };
        var png = CreatePng(0, 16, 2, 1, raw);
        var frame = new PngCodec().Decode(png);

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(0x12, frame.Data.Span[0]);
        Assert.Equal(0xAB, frame.Data.Span[1]);
    }

    [Fact]
    [DisplayName("PNG 调色板与 tRNS 透明色解码")]
    public void PngDecodePaletteWithTransparency()
    {
        var palette = new Byte[] { 255, 0, 0, 0, 255, 0 };
        var trns = new Byte[] { 0, 255 };
        var raw = new Byte[] { 0, 0, 1 };
        var png = CreatePng(3, 8, 2, 1, raw, palette, trns);
        var frame = new PngCodec().Decode(png);

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 0, 255, 0, 255 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PNG 1 位灰度解码并缩放到 0-255")]
    public void PngDecode1BitGray()
    {
        var raw = new Byte[] { 0, 0b10000000 };
        var png = CreatePng(0, 1, 2, 1, raw);
        var frame = new PngCodec().Decode(png);

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(255, frame.Data.Span[0]);
        Assert.Equal(0, frame.Data.Span[1]);
    }

    [Fact]
    [DisplayName("PNG 2 位灰度解码并按位深缩放到 0-255")]
    public void PngDecode2BitGray()
    {
        var raw = new Byte[] { 0, 0b00011011 };
        var png = CreatePng(0, 2, 4, 1, raw);
        var frame = new PngCodec().Decode(png);

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(new Byte[] { 0, 85, 170, 255 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PNG 4 位调色板解码")]
    public void PngDecode4BitPalette()
    {
        var palette = new Byte[] { 255, 0, 0, 0, 255, 0 };
        var raw = new Byte[] { 0, 0x01 };
        var png = CreatePng(3, 4, 2, 1, raw, palette);
        var frame = new PngCodec().Decode(png, new ImageDecodeOptions { Format = PixelFormat.Rgb24 });

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PNM P1 ASCII 位图解码")]
    public void PnmDecodesAsciiPbm()
    {
        var data = Encoding.ASCII.GetBytes("P1\n3 1\n0 1 0\n");
        var frame = new PnmCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray8 });

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 255 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PNM P3 ASCII 真彩色解码")]
    public void PnmDecodesAsciiPpm()
    {
        var data = Encoding.ASCII.GetBytes("P3\n2 1\n255\n255 0 0 0 255 0\n");
        var frame = new PnmCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgb24 });

        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 0, 255, 0 }, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("PNM P7 PAM RGBA 解码")]
    public void PamDecodesRgba()
    {
        var header = Encoding.ASCII.GetBytes("P7\nWIDTH 2\nHEIGHT 1\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n");
        var data = new Byte[header.Length + 8];
        header.CopyTo(data, 0);
        new Byte[] { 255, 0, 0, 255, 0, 255, 0, 128 }.CopyTo(data, header.Length);

        var frame = new PnmCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(new Byte[] { 255, 0, 0, 255, 0, 255, 0, 128 }, frame.Data.ToArray());
    }

    private static Byte[] CreatePng(Byte colorType, Byte bitDepth, Int32 width, Int32 height, Byte[] filtered, Byte[] palette = null, Byte[] trns = null)
    {
        using var output = new CodecBufferWriter();
        output.WriteBytes(PngShared.Signature);

        var ihdr = new Byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        PngShared.WriteChunk(output, PngShared.IhdrType, ihdr);
        if (palette != null) PngShared.WriteChunk(output, Encoding.ASCII.GetBytes("PLTE"), palette);
        if (trns != null) PngShared.WriteChunk(output, Encoding.ASCII.GetBytes("tRNS"), trns);
        PngShared.WriteChunk(output, PngShared.IdatType, PngShared.CompressZlib(filtered));
        PngShared.WriteChunk(output, PngShared.IendType, ReadOnlySpan<Byte>.Empty);

        return output.ToArray();
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 3;
                frame.Data.Span[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                frame.Data.Span[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                frame.Data.Span[offset + 2] = (Byte)((x + y) * 255 / Math.Max(1, width + height - 2));
            }
        }

        return frame;
    }
    #endregion
}


