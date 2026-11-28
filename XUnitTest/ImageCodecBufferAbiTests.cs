using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>缓冲写入编码契约单元测试</summary>
public class ImageCodecBufferAbiTests
{
    private static readonly IImageEncoder[] _codecs =
    [
        new PngCodec(), new JpegCodec(), new GifCodec(), new BmpCodec(),
        new TiffCodec(), new WebPCodec(), new QoiCodec(), new PnmCodec(),
    ];

    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [InlineData(PixelFormat.Bgr24)]
    [InlineData(PixelFormat.Rgba32)]
    [InlineData(PixelFormat.Bgra32)]
    [DisplayName("所有编码器的缓冲输出与数组输出逐字节一致")]
    public void BufferOutputMatchesArrayOutput(PixelFormat format)
    {
        var frame = TestImages.CreateGradient(7, 5, format);

        foreach (var codec in _codecs)
        {
            var expected = codec.Encode(frame);
            var writer = new ArrayBufferWriter<Byte>();

            codec.Encode(frame, writer);

            Assert.Equal(expected, writer.WrittenSpan.ToArray());
        }
    }

    [Fact]
    [DisplayName("所有编码器的流输出与数组输出逐字节一致")]
    public void StreamOutputMatchesArrayOutput()
    {
        var frame = TestImages.CreateGradient(9, 6);

        foreach (var codec in _codecs)
        {
            var expected = codec.Encode(frame);
            using var stream = new MemoryStream();

            codec.Encode(frame, stream);

            Assert.Equal(expected, stream.ToArray());
        }
    }

    [Fact]
    [DisplayName("TryEncode 按目标缓冲容量返回成功或失败")]
    public void TryEncodeReportsBufferCapacity()
    {
        var frame = TestImages.CreateGradient(9, 7);

        foreach (var codec in _codecs)
        {
            var expected = codec.Encode(frame);

            var destination = new Byte[expected.Length];
            Assert.True(codec.TryEncode(frame, destination, out var written));
            Assert.Equal(expected.Length, written);
            Assert.Equal(expected, destination);

            Assert.False(codec.TryEncode(frame, new Byte[expected.Length - 1], out var small));
            Assert.Equal(0, small);
        }
    }

    [Fact]
    [DisplayName("自定义编码器可直接写入缓冲、流与定长缓冲区")]
    public void CustomEncoderWritesToAllTargets()
    {
        IImageEncoder codec = new ArrayOnlyCodec();
        var frame = TestImages.CreateGradient(2, 2);

        var writer = new ArrayBufferWriter<Byte>();
        codec.Encode(frame, writer);
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, writer.WrittenSpan.ToArray());

        using var stream = new MemoryStream();
        codec.Encode(frame, stream);
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, stream.ToArray());

        var destination = new Byte[4];
        Assert.True(codec.TryEncode(frame, destination, out var written));
        Assert.Equal(4, written);
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, destination);
        Assert.False(codec.TryEncode(frame, new Byte[3], out _));
    }

    [Fact]
    [DisplayName("缓冲扩展方法校验空参数")]
    public void ExtensionMethodsValidateArguments()
    {
        IImageEncoder codec = new PngCodec();
        var frame = TestImages.CreateGradient(4, 4);
        var writer = new ArrayBufferWriter<Byte>();

        Assert.Throws<ArgumentNullException>(() => ImageCodecExtensions.Encode(null, frame, writer));
        Assert.Throws<ArgumentNullException>(() => codec.Encode(null, writer));
        Assert.Throws<ArgumentNullException>(() => codec.Encode(frame, (IBufferWriter<Byte>)null));
        Assert.Throws<ArgumentNullException>(() => codec.Encode(frame, (Stream)null));
        Assert.Throws<ArgumentNullException>(() => ImageCodecExtensions.TryEncode(null, frame, new Byte[8], out _));
    }

    [Fact]
    [DisplayName("内置编码器都实现缓冲写入契约")]
    public void BuiltInCodecsImplementBufferEncoder()
    {
        foreach (var codec in _codecs) Assert.IsAssignableFrom<IImageEncoder>(codec);
    }

    [Fact]
    [DisplayName("并行编码结果与串行一致")]
    public void ParallelEncodingMatchesSequential()
    {
        IImageEncoder[] codecs = [new PngCodec(), new JpegCodec(), new GifCodec(), new BmpCodec()];
        var frames = Enumerable.Range(0, 4).Select(i => TestImages.CreateGradient(16 + i, 12 + i, PixelFormat.Rgba32, i)).ToArray();

        foreach (var codec in codecs)
        {
            var expected = frames.Select(f => codec.Encode(f)).ToArray();
            var actual = new Byte[frames.Length][];

            Parallel.For(0, frames.Length, i => actual[i] = codec.Encode(frames[i]));

            for (var i = 0; i < frames.Length; i++) Assert.Equal(expected[i], actual[i]);
        }
    }

    /// <summary>自定义编码器，用于验证扩展方法的缓冲、流与定长输出</summary>
    private sealed class ArrayOnlyCodec : ImageEncoder
    {
        public override String Name => "ArrayOnly";

        public override IReadOnlyList<String> Extensions { get; } = ["aonly"];

        public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
        {
            var span = writer.GetSpan(4);
            span[0] = 1;
            span[1] = 2;
            span[2] = 3;
            span[3] = 4;
            writer.Advance(4);
        }
    }
}
