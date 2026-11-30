using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>PNG 逐行流式编码测试</summary>
public class PngStreamingTests
{
    [Fact]
    [DisplayName("PNG 流式写入器逐行输出并可被本库解码")]
    public void StreamsRows()
    {
        var codec = new PngCodec();
        var streaming = Assert.IsAssignableFrom<IImageStreamingEncoder>(codec);
        var registry = new ImageCodecRegistry(registerDefaults: true);
        Assert.IsAssignableFrom<IImageStreamingEncoder>(registry.FindEncoderByFormat("png"));
        var source = CreateGradient(37, 19);

        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = streaming.CreateStreamingWriter(buffer, new PngEncodeOptions { CompressionLevel = 6 }))
        {
            Assert.True(writer.IsStreaming);
            Assert.Equal(1, writer.MaxFrames);

            writer.BeginFrame(source.Width, source.Height, source.Format);
            var stride = source.Width * 4;
            var writtenBefore = buffer.WrittenCount;

            for (var y = 0; y < source.Height; y += 5)
            {
                var count = Math.Min(5, source.Height - y);
                writer.WriteRows(source.GetPixelSpan().Slice(y * stride, count * stride), count);
                if (y == 0) Assert.True(buffer.WrittenCount > writtenBefore, "WriteRows 应立即输出压缩数据");
            }

            writer.Commit();
        }

        var decoded = codec.Decode(buffer.WrittenMemory);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("PNG 流式写入器支持灰度 16 位")]
    public void StreamsGray16()
    {
        var codec = new PngCodec();
        var streaming = Assert.IsAssignableFrom<IImageStreamingEncoder>(codec);
        var source = new ImageFrame(9, 7, PixelFormat.Gray16);
        var span = source.GetPixelSpan();
        for (var i = 0; i < span.Length; i += 2)
        {
            var value = (UInt16)(i * 1234);
            span[i] = (Byte)value;
            span[i + 1] = (Byte)(value >> 8);
        }

        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = streaming.CreateStreamingWriter(buffer))
        {
            writer.BeginFrame(source.Width, source.Height, source.Format);
            writer.WriteRows(source.GetPixelSpan(), source.Height);
            writer.Commit();
        }

        var decoded = codec.Decode(buffer.WrittenMemory, new ImageDecodeOptions { Format = PixelFormat.Gray16 });
        Assert.Equal(PixelFormat.Gray16, decoded.Format);
        Assert.Equal(source.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("PNG 流式写入器拒绝不完整帧")]
    public void RejectsIncompleteFrame()
    {
        var codec = new PngCodec();
        var streaming = Assert.IsAssignableFrom<IImageStreamingEncoder>(codec);
        using var writer = streaming.CreateStreamingWriter(new ArrayBufferWriter<Byte>());
        writer.BeginFrame(2, 2, PixelFormat.Rgba32);
        writer.WriteRows(new Byte[8], 1);

        Assert.Throws<InvalidOperationException>(() => writer.CommitFrame());
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 7);
                row[offset + 1] = (Byte)(y * 11);
                row[offset + 2] = (Byte)(x + y);
                row[offset + 3] = (Byte)(255 - x);
            }
        }

        return frame;
    }
}
