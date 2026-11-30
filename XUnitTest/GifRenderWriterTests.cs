using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>GIF 动画写出器单元测试</summary>
public class GifRenderWriterTests
{
    private static ImageFrame CreateFrame(ImageColor color)
    {
        var frame = ImageFrame.Create(6, 4, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return frame;
    }

    [Fact]
    [DisplayName("写出两帧动画并回读帧数与延时")]
    public void WriterProducesAnimatedGif()
    {
        var stream = new MemoryStream();
        using (var writer = new GifRenderWriter(stream, 6, 4, loopCount: 2))
        {
            writer.AddFrame(CreateFrame(ImageColor.Red), 100);
            writer.AddFrame(CreateFrame(ImageColor.Blue), 200);

            Assert.Equal(2, writer.FrameCount);
        }

        var data = stream.ToArray();
        Assert.True(data.Length > 0);

        using var reader = new GifCodec().OpenFrames(data);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);
        Assert.Equal(100, reader.GetFrameInfo(0).Duration!.Value.TotalMilliseconds);
        Assert.Equal(200, reader.GetFrameInfo(1).Duration!.Value.TotalMilliseconds);

        var first = reader.DecodeFrame(0);
        Assert.Equal(6, first.Width);
        Assert.Equal(4, first.Height);
    }

    [Fact]
    [DisplayName("帧尺寸与写出器不一致时抛异常")]
    public void FrameSizeMismatchThrows()
    {
        var stream = new MemoryStream();
        using var writer = new GifRenderWriter(stream, 6, 4);
        var frame = ImageFrame.Create(5, 4, PixelFormat.Rgba32);

        Assert.Throws<ArgumentException>(() => writer.AddFrame(frame, 100));
    }

    [Fact]
    [DisplayName("完成后再追加帧抛异常")]
    public void AddAfterCompleteThrows()
    {
        var stream = new MemoryStream();
        using var writer = new GifRenderWriter(stream, 6, 4);
        writer.AddFrame(CreateFrame(ImageColor.Red), 100);
        writer.Complete();

        Assert.Throws<InvalidOperationException>(() => writer.AddFrame(CreateFrame(ImageColor.Blue), 100));
    }
}
