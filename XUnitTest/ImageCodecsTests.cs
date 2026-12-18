using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>图像编解码器注册表单元测试</summary>
public class ImageCodecsTests
{
    [Fact]
    [DisplayName("注册后可按扩展名与数据特征查找编解码器")]
    public void RegisterAndFindCodec()
    {
        var codec = new FakeCodec();
        ImageCodecs.Register(codec);

        Assert.Contains(codec, ImageCodecs.Codecs);
        Assert.Same(codec, ImageCodecs.FindByExtension(".tst"));
        Assert.Same(codec, ImageCodecs.FindByExtension("tst"));
        Assert.Same(codec, ImageCodecs.FindByExtension("photo.tst"));
        Assert.Same(codec, ImageCodecs.FindByData(new Byte[] { 0x7F, 0x01 }));
        Assert.Null(ImageCodecs.FindByData(new Byte[] { 0x00 }));
        Assert.Null(ImageCodecs.FindByExtension("unknown"));
    }

    [Fact]
    [DisplayName("注册空编解码器或使用空查找参数时抛出异常")]
    public void RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ImageCodecs.Register(null));
        Assert.Throws<ArgumentNullException>(() => ImageCodecs.FindByExtension(null));
        Assert.False(ImageCodecs.TryDetectFormat(ReadOnlySpan<Byte>.Empty, out var format));
        Assert.Null(format);
        Assert.Null(ImageCodecs.FindByData(ReadOnlySpan<Byte>.Empty));
    }

    [Fact]
    [DisplayName("TryDecode 成功返回帧，无法识别时返回 false")]
    public void TryDecodeHandlesValidAndInvalidData()
    {
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryDecode(png, out var frame));
        Assert.Equal(4, frame.Width);
        Assert.False(ImageCodecs.TryDecode(new Byte[] { 1, 2, 3 }, out var bad));
        Assert.Null(bad);
    }

    [Fact]
    [DisplayName("TryReadInfo、DetectFormat 与 CanDecode 识别内置格式")]
    public void HelpersIdentifyBuiltInFormats()
    {
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryReadInfo(png, out var info));
        Assert.Equal(4, info.Width);
        Assert.Equal(4, info.Height);
        Assert.Equal("PNG", info.Format);
        Assert.Equal("PNG", ImageCodecs.DetectFormat(png));
        Assert.True(ImageCodecs.CanDecode(png));
        Assert.Equal("Unknown", ImageCodecs.DetectFormat(new Byte[] { 0 }));
        Assert.False(ImageCodecs.CanDecode(ReadOnlySpan<Byte>.Empty));
    }

    [Fact]
    [DisplayName("TryDetectFormat 一次识别实际格式，不把声明的 MIME 或扩展名当依据")]
    public void TryDetectFormatUsesDataOnly()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);
        var encoderOnly = new FakeCodec { CapabilitiesOverride = ImageCodecCapabilities.Encode };
        registry.Register(encoderOnly, 100, true);
        var image = TestImages.CreateGradient(4, 4);
        var jpeg = new JpegCodec().Encode(image);
        var png = new PngCodec().Encode(image);

        Assert.True(registry.TryDetectFormat(jpeg, out var format));
        Assert.Equal("JPEG", format);
        var isolated = new ImageCodecRegistry();
        isolated.Register(encoderOnly);
        Assert.Null(isolated.FindDecoder(jpeg));
        Assert.Null(isolated.FindDecoder("jpeg"));
        Assert.Throws<ArgumentNullException>(() => isolated.Register(null));
        Assert.True(registry.TryDetectFormat(png, out format));
        Assert.Equal("PNG", format);
        Assert.False(registry.TryDetectFormat(ReadOnlySpan<Byte>.Empty, out format));
        Assert.Null(format);
        Assert.False(registry.TryDetectFormat(jpeg.AsSpan(1, 3), out format));
        Assert.Null(format);
        Assert.Equal("Unknown", ImageCodecs.DetectFormat([0x00]));
        Assert.False(ImageCodecs.TryDetectFormat([0x00], out format));

        Assert.True(ImageCodecs.TryDetectFormat([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], out format));
        Assert.Equal("PNG", format);
        Assert.False(ImageCodecs.TryDetectFormat([0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10], out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("RIFF/WEBP 头可直接识别，普通 RIFF 文件及其它格式不误报")]
    public void WebPSignatureDoesNotNeedPayload()
    {
        var codec = new WebPCodec();
        var registry = new ImageCodecRegistry(true);
        var header = Encoding.ASCII.GetBytes("RIFF\x04\0\0\0WEBPVP8L");
        var riff = Encoding.ASCII.GetBytes("RIFF\x04\0\0\0WAVEfmt ");
        var actual = TestImages.CreateGradient(4, 4);
        Byte[][] webp = [codec.Encode(actual), codec.Encode(actual, new WebpEncodeOptions { Lossless = false })];

        Assert.True(codec.TryDetectFormat(header, out var format));
        Assert.Equal("WEBP", format);
        Assert.True(registry.TryDetectFormat(header, out format));
        Assert.Equal("WEBP", format);
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(header));
        Assert.False(codec.CanDecode(header));
        Assert.False(codec.TryReadInfo(header, out _));
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(header));
        var unregistered = new ImageCodecRegistry();
        unregistered.RegisterDecoder(codec);
        Assert.False(unregistered.TryDetectFormat(riff, out format));
        Assert.Null(format);

        foreach (var data in webp)
        {
            Assert.True(registry.TryDetectFormat(data, out format));
            Assert.Equal("WEBP", format);
            Assert.True(codec.CanDecode(data));
            Assert.NotNull(codec.Decode(data));
        }

        var other = new ImageCodecRegistry();
        other.RegisterDecoder(codec);
        var png = new PngCodec().Encode(actual);
        Assert.False(other.TryDetectFormat(png, out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("编码的 WebP 可同时按图像格式和字节签名识别")]
    public void EncodedWebPIsRecognizedByBothEntryPoints()
    {
        var codec = new WebPCodec();
        var full = codec.Encode(TestImages.CreateGradient(4, 4));
        var registry = new ImageCodecRegistry();
        registry.Register(codec);

        Assert.True(codec.CanDecode(full));
        Assert.True(registry.TryDetectFormat(full, out var format));
        Assert.Equal("WEBP", format);
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(full));
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));
        Assert.False(registry.TryDetectFormat(png, out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("JPEG XL 容器探测不读图像载荷，裸码流仍需两字节签名")]
    public void JpegXlSignatureDoesNotNeedPayload()
    {
        var codec = new JxlDecoder();
        var full = new Byte[12];
        full[3] = 0x0C;
        Encoding.ASCII.GetBytes("JXL ").CopyTo(full, 4);
        full[8] = 0x0D;
        full[9] = 0x0A;
        full[10] = 0x87;
        full[11] = 0x0A;
        var shortSignature = full.AsSpan(0, 10).ToArray();

        Assert.True(codec.TryDetectFormat(full, out var format));
        Assert.Equal("JXL", format);
        Assert.False(codec.TryDetectFormat(shortSignature, out format));
        Assert.Null(format);
        var registry = new ImageCodecRegistry();
        registry.RegisterDecoder(codec);
        Assert.True(registry.TryDetectFormat(full, out _));
        if (LibJxlDecoder.IsAvailable) Assert.True(new LibJxlDecoder().TryDetectFormat(full, out _));
        Assert.False(codec.TryDetectFormat(full.AsSpan(0, 8), out _));
    }

    [Fact]
    [DisplayName("异常超大 WebP 块长不触发整数溢出，格式识别只承诺文件头")]
    public void WebPOverflowingChunkLengthDoesNotThrow()
    {
        var data = new Byte[64];
        Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8L").CopyTo(data, 0);
        Encoding.ASCII.GetBytes("EXIF").CopyTo(data, 12);
        data[16] = 255;
        data[17] = 255;
        data[18] = 255;
        data[19] = 127;
        var registry = new ImageCodecRegistry();
        registry.RegisterDecoder(new WebPCodec());
        var format = "sentinel";
        Assert.True(registry.TryDetectFormat(data, out format));
        Assert.Equal("WEBP", format);
    }

    [Fact]
    [DisplayName("TryReadMetadata 解析 JPEG 元数据，非法数据返回 false")]
    public void TryReadMetadataHandlesJpeg()
    {
        var jpeg = new JpegCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryReadMetadata(jpeg, out var metadata));
        Assert.NotNull(metadata);
        Assert.False(ImageCodecs.TryReadMetadata(new Byte[] { 0 }, out var none));
        Assert.Null(none);
    }

    [Fact]
    [DisplayName("Codecs 返回快照，注册新编解码器不影响已获取的列表")]
    public void CodecsReturnsSnapshot()
    {
        var before = ImageCodecs.Codecs.Count;
        var snapshot = ImageCodecs.Codecs;

        ImageCodecs.Register(new FakeCodec());

        Assert.Equal(before + 1, ImageCodecs.Codecs.Count);
        Assert.Equal(before, snapshot.Count);
    }

    [Fact]
    [DisplayName("Decode 对无法识别的数据抛出 NotSupportedException")]
    public void DecodeRejectsUnknownData()
    {
        Assert.Throws<NotSupportedException>(() => ImageCodecs.Decode(new Byte[] { 1, 2, 3 }));
    }

    [Fact]
    [DisplayName("内置编解码器暴露正确的能力标志")]
    public void BuiltInCodecsExposeCapabilities()
    {
        var png = new PngCodec();
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Decode));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Encode));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Info));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var jpeg = new JpegCodec();
        Assert.True(jpeg.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.False(jpeg.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var webp = new WebPCodec();
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var bmp = new BmpCodec();
        Assert.True(bmp.Capabilities.HasFlag(ImageCodecCapabilities.Encode));
        Assert.False(bmp.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var pnm = new PnmCodec();
        Assert.False(pnm.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(pnm.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
    }

    [Fact]
    [DisplayName("优先级高的编码器优先返回")]
    public void RegisterPriority_ShouldOrder()
    {
        var registry = new ImageCodecRegistry();
        var low = new FakeCodec();
        var high = new FakeCodec();
        registry.RegisterEncoder(low, 1);
        registry.RegisterEncoder(high, 10);

        Assert.Same(high, registry.FindEncoder("tst"));
        Assert.Same(high, registry.Encoders[0]);
        Assert.Same(low, registry.Encoders[1]);
    }

    [Fact]
    [DisplayName("replace 注册替换同类型旧实例并采用新优先级")]
    public void RegisterReplace_ShouldSwap()
    {
        var registry = new ImageCodecRegistry();
        var first = new FakeCodec();
        var second = new FakeCodec();
        registry.Register(first, 1);
        registry.Register(second, 5, true);

        Assert.Single(registry.Codecs);
        Assert.Same(second, registry.Codecs[0]);
        Assert.DoesNotContain(first, registry.Codecs);
    }

    [Fact]
    [DisplayName("按 MIME 类型找到对应编码器并识别常用别名")]
    public void FindEncoderByMimeType_ShouldMatch()
    {
        var registry = new ImageCodecRegistry(true);

        Assert.IsType<JpegCodec>(registry.FindEncoderByMimeType("image/jpeg"));
        Assert.IsType<JpegCodec>(registry.FindEncoderByMimeType("image/pjpeg"));
        Assert.IsType<PngCodec>(registry.FindEncoderByMimeType("image/png"));
        Assert.IsType<IcoCodec>(registry.FindEncoderByMimeType("image/x-icon"));
        Assert.Null(registry.FindEncoderByMimeType("image/unknown"));
        Assert.Throws<ArgumentNullException>(() => registry.FindEncoderByMimeType(null));
    }

    private sealed class FakeCodec : ImageCodec
    {
        public override String Name => "Fake";

        public override IReadOnlyList<String> Extensions { get; } = ["tst", "fake"];

        public ImageCodecCapabilities? CapabilitiesOverride { get; set; }

        public override ImageCodecCapabilities Capabilities => CapabilitiesOverride ?? base.Capabilities;

        public Boolean CanDecode(ReadOnlySpan<Byte> data) => data.Length > 0 && data[0] == 0x7F;

        public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
        {
            if (CanDecode(data))
            {
                format = "FAKE";
                return true;
            }

            format = null;
            return false;
        }

        public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ImageFrame.Create(1, 1, PixelFormat.Gray8);

        public override void Encode(ImageFrame frame, System.Buffers.IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
        {
            var span = writer.GetSpan(1);
            span[0] = 0x7F;
            writer.Advance(1);
        }
    }
}
