using System.ComponentModel;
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

    private sealed class FakeCodec : ImageCodec
    {
        public override String Name => "Fake";

        public override IReadOnlyList<String> Extensions { get; } = ["tst", "fake"];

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
