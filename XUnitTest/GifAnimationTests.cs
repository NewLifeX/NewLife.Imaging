using System;
using System.ComponentModel;
using System.Collections.Generic;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Gif;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>GIF 动画编码与文字背景色测试</summary>
public class GifAnimationTests
{
    #region GIF 动画编码
    [Fact]
    [DisplayName("EncodeAnimation_两帧_可被解码为两帧")]
    public void EncodeAnimation_TwoFrames_DecodesBoth()
    {
        var first = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 255, 0, 0);
        var second = TestImages.CreateSolid(8, 8, PixelFormat.Rgb24, 0, 0, 255);

        var codec = new GifCodec();
        var data = codec.EncodeAnimation([first, second], 120, 0);

        var frames = GifDecoder.DecodeFrames(data);
        Assert.Equal(2, frames.Count);
        Assert.Equal(8, frames[0].Width);
        // 第一帧应为红色，第二帧为蓝色
        var firstPixel = frames[0].GetPixelSpan();
        Assert.True(firstPixel[0] > 200 && firstPixel[2] < 40);
        var secondPixel = frames[1].GetPixelSpan();
        Assert.True(secondPixel[2] > 200 && secondPixel[0] < 40);
    }

    [Fact]
    [DisplayName("EncodeAnimation_元数据含帧延时与循环次数")]
    public void EncodeAnimation_MetadataCarriesDelayAndLoop()
    {
        var frames = new List<ImageFrame>
        {
            TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 10, 10, 10),
            TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 20, 20, 20),
            TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 30, 30, 30),
        };

        var data = new GifCodec().EncodeAnimation(frames, 250, 3);
        var ok = new GifCodec().TryReadMetadata(data, out var metadata);

        Assert.True(ok);
        Assert.Equal(3, metadata.FrameCount);
        Assert.Equal(3, metadata.FrameDelays.Length);
        Assert.All(metadata.FrameDelays, delay => Assert.Equal(250, delay));
        Assert.Equal(3, metadata.LoopCount);
    }

    [Fact]
    [DisplayName("EncodeAnimation_尺寸不一致_抛出异常")]
    public void EncodeAnimation_MismatchedSizes_Throws()
    {
        var codec = new GifCodec();
        var a = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 0, 0, 0);
        var b = TestImages.CreateSolid(5, 4, PixelFormat.Rgb24, 0, 0, 0);

        Assert.Throws<ArgumentException>(() => codec.EncodeAnimation([a, b]));
    }

    [Fact]
    [DisplayName("EncodeAnimation_空帧序列_抛出异常")]
    public void EncodeAnimation_EmptyFrames_Throws()
    {
        var codec = new GifCodec();

        Assert.Throws<ArgumentException>(() => codec.EncodeAnimation([]));
    }

    [Fact]
    [DisplayName("EncodeAnimation_延时为负_抛出异常")]
    public void EncodeAnimation_NegativeDelay_Throws()
    {
        var codec = new GifCodec();
        var frame = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => codec.EncodeAnimation([frame], -1, 0));
    }

    [Fact]
    [DisplayName("GIF 逐帧处置方式写入控制扩展")]
    public void FrameWriterWritesDisposal()
    {
        var codec = new GifCodec();
        var buffer = new System.Buffers.ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer, new GifEncodeOptions { LoopCount = 0 }))
        {
            writer.BeginFrame(4, 4, PixelFormat.Rgb24, new ImageFrameEncodeOptions { Disposal = GifDisposalMethod.Background });
            writer.WriteRows(TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 1, 2, 3).GetPixelSpan(), 4);
            writer.CommitFrame();
            writer.BeginFrame(4, 4, PixelFormat.Rgb24, new ImageFrameEncodeOptions { Disposal = GifDisposalMethod.Keep });
            writer.WriteRows(TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 4, 5, 6).GetPixelSpan(), 4);
            writer.CommitFrame();
            writer.Commit();
        }

        var data = buffer.WrittenSpan.ToArray();
        var index = data.AsSpan().IndexOf(new Byte[] { 0x21, 0xF9, 0x04 });
        Assert.True(index >= 0);
        Assert.Equal(0x08, data[index + 3]);
        var next = data.AsSpan(index + 8).IndexOf(new Byte[] { 0x21, 0xF9, 0x04 });
        Assert.True(next >= 0);
        index += 8 + next;
        Assert.Equal(0x04, data[index + 3]);
    }

    [Fact]
    [DisplayName("GIF 写入透明色与局部帧偏移")]
    public void FrameWriterWritesTransparencyAndOffset()
    {
        var codec = new GifCodec();
        var buffer = new System.Buffers.ArrayBufferWriter<Byte>();
        var source = ImageFrame.Create(4, 4, PixelFormat.Rgba32);
        for (var y = 0; y < 4; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < 4; x++)
            {
                var offset = x * 4;
                row[offset] = 255;
                row[offset + 1] = 0;
                row[offset + 2] = 0;
                row[offset + 3] = (Byte)(x < 2 ? 0 : 255);
            }
        }

        using (var writer = codec.CreateWriter(buffer, new GifEncodeOptions { LoopCount = 0 }))
        {
            writer.BeginFrame(4, 4, PixelFormat.Rgba32, new ImageFrameEncodeOptions { X = 1, Y = 0 });
            writer.WriteRows(source.GetPixelSpan(), 4);
            writer.CommitFrame();
            writer.Commit();
        }

        var frames = GifDecoder.DecodeFrames(buffer.WrittenSpan.ToArray());
        var frame = Assert.Single(frames);
        var pixels = frame.GetPixelSpan();
        Assert.Equal(0, pixels[(0 * frame.Width + 1) * 4 + 3]);
        Assert.Equal(255, pixels[(0 * frame.Width + 3) * 4 + 3]);
        Assert.True(pixels[(0 * frame.Width + 3) * 4] > 200);
        Assert.Equal(0, pixels[3]);
    }

    [Fact]
    [DisplayName("EncodeAnimation_以NETSCAPE标识开头")]
    public void EncodeAnimation_ContainsNetscapeLoop()
    {
        var frame = TestImages.CreateSolid(4, 4, PixelFormat.Rgb24, 0, 0, 0);

        var data = new GifCodec().EncodeAnimation([frame], 100, 0);

        Assert.Equal((Byte)'G', data[0]);
        var text = System.Text.Encoding.ASCII.GetString(data, 0, Math.Min(40, data.Length));
        Assert.Contains("NETSCAPE2.0", text);
    }
    #endregion

    #region 文字背景色
    [Fact]
    [DisplayName("DrawText_带背景色_字符格被填充")]
    public void DrawText_WithBackground_FillsCells()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(64, 16, PixelFormat.Rgb24, 0, 0, 0));

        canvas.DrawText("AB", 0, 0, ImageColor.FromRgb(255, 255, 255), 1, ImageColor.FromRgb(0, 0, 255));

        // 字符格内的空白处应为背景色
        Assert.Equal(255, canvas.GetPixel(1, 7).B);
        Assert.Equal(0, canvas.GetPixel(1, 7).R);
        // 字符格之外保持原样
        Assert.Equal(0, canvas.GetPixel(40, 8).B);
    }

    [Fact]
    [DisplayName("DrawText_不带背景色_空白处保持透明")]
    public void DrawText_WithoutBackground_KeepsPixels()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 16, PixelFormat.Rgb24, 0, 0, 0));

        canvas.DrawText("A", 0, 0, ImageColor.White);

        Assert.Equal(0, canvas.GetPixel(7, 7).R);
    }

    [Fact]
    [DisplayName("DrawText_带背景色_返回占用尺寸")]
    public void DrawText_WithBackground_ReturnsSize()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(64, 32, PixelFormat.Rgb24, 0, 0, 0));

        var size = canvas.DrawText("AB\nC", 0, 0, ImageColor.White, 2, ImageColor.Black);

        Assert.Equal(32, size.Width);
        Assert.Equal(32, size.Height);
    }

    [Fact]
    [DisplayName("DrawText_非等比缩放_输出8x16字形")]
    public void DrawText_NonUniformScale_ReturnsTallSize()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 20, PixelFormat.Rgb24, 0, 0, 0));

        var size = canvas.DrawText("AB", 0, 0, ImageColor.White, 1, 2);

        Assert.Equal(16, size.Width);
        Assert.Equal(16, size.Height);
        // 8x16 字符格内应有字形像素，且纵向像素覆盖到下半格
        var lit = 0;
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++) if (canvas.GetPixel(x, y).R == 255) lit++;
        }
        Assert.True(lit > 0);
    }

    [Fact]
    [DisplayName("DrawText_受裁剪区约束")]
    public void DrawText_RespectsClip()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(64, 16, PixelFormat.Rgb24, 0, 0, 0));

        canvas.SetClip(0, 0, 8, 16);
        canvas.DrawText("AB", 0, 0, ImageColor.White, 1, ImageColor.FromRgb(0, 255, 0));

        Assert.Equal(0, canvas.GetPixel(12, 4).G);
    }
    [Fact]
    [DisplayName("透明 GIF 解码保留透明像素")]
    public void GifDecodeTransparent()
    {
        // 2x1：索引 1（红）不透明，索引 0（黑）为透明色
        var data = new Byte[]
        {
            0x47, 0x49, 0x46, 0x38, 0x39, 0x61,
            0x02, 0x00, 0x01, 0x00, 0xF0, 0x00, 0x00,
            0x00, 0x00, 0x00, 0xFF, 0x00, 0x00,
            0x21, 0xF9, 0x04, 0x01, 0x00, 0x00, 0x00, 0x00,
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x01, 0x00, 0x00,
            0x02, 0x02, 0x0C, 0x05, 0x00,
            0x3B,
        };

        var frame = new GifCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var pixels = frame.GetPixelSpan();

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.True(pixels[0] > 200 && pixels[1] < 40 && pixels[2] < 40);
        Assert.Equal(255, pixels[3]);
        Assert.Equal(0, pixels[7]);
    }

    [Fact]
    [DisplayName("隔行 GIF 解码还原行序")]
    public void GifDecodeInterlaced()
    {
        var source = ImageFrame.Create(4, 4, PixelFormat.Rgb24);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var offset = y * source.Stride + x * 3;
                var red = x < 2;
                source.Data.Span[offset] = red ? (Byte)255 : (Byte)0;
                source.Data.Span[offset + 1] = 0;
                source.Data.Span[offset + 2] = red ? (Byte)0 : (Byte)255;
            }
        }

        var data = new GifCodec().Encode(source, new GifEncodeOptions { Interlaced = true, Colors = 2 });
        var frame = new GifCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgb24 });

        Assert.Equal(4, frame.Width);
        Assert.Equal(4, frame.Height);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var offset = y * frame.Stride + x * 3;
                var red = x < 2;
                Assert.Equal(red ? 255 : 0, frame.Data.Span[offset]);
                Assert.Equal(red ? 0 : 255, frame.Data.Span[offset + 2]);
            }
        }
    }

    #endregion
}
