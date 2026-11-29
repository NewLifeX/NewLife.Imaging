using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace XUnitTest;

/// <summary>APNG 多帧读写单元测试</summary>
public class ApngTests
{
    [Fact]
    [DisplayName("APNG 自编码自解码保留帧数、延时、循环与像素")]
    public void EncodeAndDecodeApng()
    {
        var codec = new PngCodec();
        var frames = new[]
        {
            CreateFrame(4, 3, 255, 0, 0),
            CreateFrame(4, 3, 0, 255, 0),
            CreateFrame(4, 3, 0, 0, 255),
        };
        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer, new PngEncodeOptions { LoopCount = 3 }))
        {
            for (var i = 0; i < frames.Length; i++)
            {
                writer.BeginFrame(frames[i].Width, frames[i].Height, frames[i].Format, new ImageFrameEncodeOptions { Duration = TimeSpan.FromMilliseconds(40 + i * 10) });
                writer.WriteRows(frames[i].GetPixelSpan(), frames[i].Height, frames[i].Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        var data = buffer.WrittenSpan.ToArray();
        using (var external = SixLabors.ImageSharp.Image.Load<Rgba32>(data))
        {
            Assert.Equal(3, external.Frames.Count);
        }
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(3, info.FrameCount);
        Assert.True(codec.TryReadMetadata(data, out var metadata));
        Assert.Equal(3, metadata.FrameCount);
        Assert.Equal(3, metadata.LoopCount);
        Assert.Equal([40, 50, 60], metadata.FrameDelays);

        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(3, reader.LoopCount);
        AssertPixel(reader.DecodeFrame(0), 2, 2, 255, 0, 0, 255);
        AssertPixel(reader.DecodeFrame(2), 2, 2, 0, 0, 255, 255);
    }

    [Fact]
    [DisplayName("多帧读取选项 MaxFrames 截断多余帧")]
    public void DecodeOptionsEnforceMaxFrames()
    {
        var codec = new PngCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer))
        {
            WriteFrame(writer, CreateFrame(4, 3, 255, 0, 0), null);
            WriteFrame(writer, CreateFrame(4, 3, 0, 255, 0), null);
            WriteFrame(writer, CreateFrame(4, 3, 0, 0, 255), null);
            writer.Commit();
        }

        using var reader = ImageCodecs.OpenFrames(buffer.WrittenSpan.ToArray(), new ImageDecodeOptions { MaxFrames = 2 });

        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(3, reader.Info.FrameCount);
        AssertPixel(reader.DecodeFrame(0), 2, 2, 255, 0, 0, 255);
        AssertPixel(reader.DecodeFrame(1), 2, 2, 0, 255, 0, 255);
    }

    [Fact]
    [DisplayName("APNG 写入支持帧偏移、混合与处置方式")]
    public void EncodeFrameOffsets()
    {
        var codec = new PngCodec();
        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer, new PngEncodeOptions { LoopCount = 2 }))
        {
            WriteFrame(writer, CreateFrame(8, 6, 10, 20, 30), null);
            WriteFrame(writer, CreateFrame(4, 2, 200, 40, 50), new ImageFrameEncodeOptions { X = 2, Y = 1, Blend = false, Disposal = GifDisposalMethod.Keep });
            WriteFrame(writer, CreateFrame(2, 2, 60, 70, 80), new ImageFrameEncodeOptions { X = 3, Y = 3 });
            writer.Commit();
        }

        using var reader = codec.OpenFrames(buffer.WrittenSpan.ToArray());
        Assert.Equal(3, reader.FrameCount);

        var first = reader.DecodeFrame(0);
        AssertPixel(first, 0, 0, 10, 20, 30, 255);

        var second = reader.DecodeFrame(1);
        AssertPixel(second, 2, 1, 200, 40, 50, 255);
        AssertPixel(second, 1, 1, 10, 20, 30, 255);
        AssertPixel(second, 6, 3, 10, 20, 30, 255);

        var third = reader.DecodeFrame(2);
        AssertPixel(third, 3, 3, 60, 70, 80, 255);
        AssertPixel(third, 2, 1, 200, 40, 50, 255);
    }

    private static void WriteFrame(NewLife.Imaging.Codecs.IImageFrameWriter writer, ImageFrame frame, ImageFrameEncodeOptions options)
    {
        writer.BeginFrame(frame.Width, frame.Height, frame.Format, options);
        writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
        writer.CommitFrame();
    }

    [Fact]
    [DisplayName("APNG 能读取外部编码器的动画")]
    public void DecodeExternalApng()
    {
        var data = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAACGFjVEwAAAADAAAAAiDj2+wAAAAaZmNUTAAAAAAAAAAEAAAABAAAAAAAAAAAAAEAFAEAWNG82gAAABVJREFUeJxj/M/A8J8BCTAhc4gTAACD0QIGBLwkRwAAABpmY1RMAAAAAQAAAAQAAAAEAAAAAAAAAAAABwBkAQAYE8v+AAAAGWZkQVQAAAACeJxjZPjP8J8BCTAhc4gTAACC0gIGSlxWuQAAABpmY1RMAAAAAwAAAAQAAAAEAAAAAAAAAAAACQBkAQBKtaZ2AAAAGWZkQVQAAAAEeJxjZGD4/58BCTAhc4gTAACB0wIGOH6q4AAAAABJRU5ErkJggg==");
        var codec = new PngCodec();

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(3, info.FrameCount);
        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);
        Assert.Equal(TimeSpan.FromMilliseconds(50), reader.GetFrameInfo(0).Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(90), reader.GetFrameInfo(2).Duration);
        AssertPixel(reader.DecodeFrame(0), 2, 2, 255, 0, 0, 255);
        AssertPixel(reader.DecodeFrame(1), 2, 2, 0, 255, 0, 255);
        AssertPixel(reader.DecodeFrame(2), 2, 2, 0, 0, 255, 255);
        AssertPixel(codec.Decode(data), 1, 1, 255, 0, 0, 255);
    }

    private static ImageFrame CreateFrame(Int32 width, Int32 height, Byte r, Byte g, Byte b)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = r;
                row[offset + 1] = g;
                row[offset + 2] = b;
                row[offset + 3] = 255;
            }
        }

        return frame;
    }

    private static void AssertPixel(ImageFrame frame, Int32 x, Int32 y, Byte r, Byte g, Byte b, Byte a)
    {
        var row = frame.GetRowSpan(y);
        var offset = x * 4;
        Assert.Equal(r, row[offset]);
        Assert.Equal(g, row[offset + 1]);
        Assert.Equal(b, row[offset + 2]);
        Assert.Equal(a, row[offset + 3]);
    }
}
