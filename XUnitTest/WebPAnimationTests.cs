using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace XUnitTest;

/// <summary>WebP 动画容器单元测试</summary>
public class WebPAnimationTests
{
    [Fact]
    [DisplayName("WebP 动画自编码自解码保留帧数、延时与循环次数")]
    public async Task EncodeAndDecodeAnimation()
    {
        var codec = new WebPCodec();
        var frames = new[]
        {
            CreateFrame(2, 2, 255, 0, 0),
            CreateFrame(2, 2, 0, 255, 0),
            CreateFrame(2, 2, 0, 0, 255),
        };

        var buffer = new ArrayBufferWriter<Byte>();
        var xmp = "<xmp-animation/>"u8.ToArray();
        using (var writer = codec.CreateWriter(buffer, new WebpEncodeOptions { LoopCount = 3, Metadata = new ImageMetadata { Xmp = xmp } }))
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

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("WEBP", format);
        Assert.True(codec.TryReadInfo(data, out var fileInfo));
        Assert.Equal(3, fileInfo.FrameCount);
        Assert.True(codec.TryReadMetadata(data, out var metadata));
        Assert.Equal(3, metadata.FrameCount);
        Assert.Equal(3, metadata.LoopCount);
        Assert.Equal([40, 50, 60], metadata.FrameDelays);
        Assert.Equal(xmp, metadata.Xmp);
        AssertPixel(codec.Decode(data), 0, 0, 255, 0, 0, 255);

        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(3, reader.LoopCount);
        Assert.Equal(2, reader.Info.Width);
        Assert.Equal(2, reader.Info.Height);
        Assert.Equal(TimeSpan.FromMilliseconds(40), reader.GetFrameInfo(0).Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(60), reader.GetFrameInfo(2).Duration);

        var first = reader.DecodeFrame(0);
        AssertPixel(first, 0, 0, 255, 0, 0, 255);
        var last = reader.DecodeFrame(2);
        AssertPixel(last, 1, 1, 0, 0, 255, 255);
    }

    [Fact]
    [DisplayName("WebP 有损动画可自编码自解码并保留 Alpha")]
    public void EncodeLossyAnimation()
    {
        var codec = new WebPCodec();
        var frames = new[]
        {
            CreateFrame(8, 8, 255, 0, 0),
            CreateFrame(8, 8, 0, 0, 255),
        };
        frames[0].GetPixelSpan()[3] = 96;

        var buffer = new ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer, new WebpEncodeOptions { Lossless = false, Quality = 90, LoopCount = 2 }))
        {
            foreach (var frame in frames) WriteFrame(writer, frame, new ImageFrameEncodeOptions { Duration = TimeSpan.FromMilliseconds(50) });
            writer.Commit();
        }

        var data = buffer.WrittenSpan.ToArray();
        using var reader = codec.OpenFrames(data);
        Assert.Equal(2, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);
        Assert.Equal(96, reader.DecodeFrame(0).GetPixelSpan()[3]);
        Assert.Equal(255, reader.DecodeFrame(1).GetPixelSpan()[3]);
    }

    [Fact]
    [DisplayName("WebP 编码写入 ICC/EXIF/XMP 元数据并可回读")]
    public void EncodeMetadata()
    {
        var codec = new WebPCodec();
        var frame = CreateFrame(3, 2, 1, 2, 3);
        var metadata = new ImageMetadata
        {
            IccProfile = [1, 2, 3],
            Exif = [0x49, 0x49, 0x2A, 0, 8, 0, 0, 0, 0, 0],
            Xmp = "<xmp/>"u8.ToArray(),
        };
        var buffer = new ArrayBufferWriter<Byte>();
        codec.Encode(frame, buffer, new WebpEncodeOptions { Metadata = metadata });

        var data = buffer.WrittenSpan.ToArray();
        Assert.True(codec.TryReadMetadata(data, out var actual));
        Assert.Equal([1, 2, 3], actual.IccProfile);
        Assert.Equal(metadata.Exif, actual.Exif);
        Assert.Equal("<xmp/>"u8.ToArray(), actual.Xmp);
        AssertPixel(codec.Decode(data), 2, 1, 1, 2, 3, 255);
    }

    [Fact]
    [DisplayName("WebP VP8X 扩展容器中的静态 VP8L 帧可解码")]
    public void DecodeExtendedStill()
    {
        var codec = new WebPCodec();
        var frame = CreateFrame(4, 3, 10, 20, 30);
        var extended = WrapExtended(codec.Encode(frame));

        Assert.True(codec.CanDecode(extended));
        Assert.True(codec.TryReadInfo(extended, out var info));
        Assert.Equal(4, info.Width);
        Assert.Equal(3, info.Height);
        AssertPixel(codec.Decode(extended), 1, 1, 10, 20, 30, 255);
    }

    [Fact]
    [DisplayName("WebP 动画能读取外部编码器的无损动画")]
    public void DecodeExternalAnimation()
    {
        var data = Convert.FromBase64String("UklGRrQAAABXRUJQVlA4WAoAAAACAAAAAwAAAwAAQU5JTQYAAAAAAAAAAgBBTk1GKAAAAAAAAAAAAAMAAAMAADIAAAJWUDhMDwAAAC8DwAAABxD9j/4HIqL/AQBBTk1GKAAAAAAAAAAAAAMAAAMAAEYAAABWUDhMDwAAAC8DwAAAB9D/iP4HIqL/AQBBTk1GKAAAAAAAAAAAAAMAAAMAAFoAAAJWUDhMDwAAAC8DwAAQBxDR//4HIqL/AQA=");
        var codec = new WebPCodec();

        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);
        Assert.Equal(TimeSpan.FromMilliseconds(50), reader.GetFrameInfo(0).Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(90), reader.GetFrameInfo(2).Duration);

        AssertPixel(reader.DecodeFrame(0), 2, 2, 255, 0, 0, 255);
        AssertPixel(reader.DecodeFrame(1), 2, 2, 0, 255, 0, 255);
        AssertPixel(reader.DecodeFrame(2), 2, 2, 0, 0, 255, 255);
    }

    [Fact]
    [DisplayName("WebP 动画能读取外部编码器的有损动画")]
    public void DecodeExternalLossyAnimation()
    {
        var data = Convert.FromBase64String(
            "UklGRkgBAABXRUJQVlA4WAoAAAACAAAACwAABwAAQU5JTQYAAAAAAAAAAwBBTk1GXAAAAAAAAAAAAAsAAAcAACgAAAJWUDggRAAA" +
            "ALABAJ0BKgwACAACQDglmALsAQ76QqAA/vwNr0hXsTD6OJKJRVVHAtYiDYRd45025Sy+py1nN/6rh/8539/7Ezv2XgAAQU5NRlYA" +
            "AAABAAABAAAFAAADAAA8AAAAVlA4ID4AAADUAQCdASoGAAQAAAA4JagCdLoAAiRIAAD+wrXhe9uMWZ/6FF0TmH041o9c1/9Hj4K2" +
            "J/ycf+9UwZ5+OEAAAEFOTUZaAAAAAQAAAQAABgAAAwAAUAAAAFZQOCBCAAAA9AEAnQEqBwAEAAAAOCWoAnS6AAMJBvuAAP76otil" +
            "gHn/57/oMff/5N//YO/8BvYvv/8m/8yvyDlo7wleIUOVAAAA");
        var codec = new WebPCodec();

        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(3, reader.LoopCount);
        Assert.Equal(TimeSpan.FromMilliseconds(40), reader.GetFrameInfo(0).Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(80), reader.GetFrameInfo(2).Duration);

        var png0 = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAwAAAAICAIAAABChommAAAA0ElEQVR4nE2NQUoDQRBFq37XdBMdQYJhshAVJHfzXl4lt9CVuBBE" +
            "CDgTe7q7qiQaiW/7H+/zclgBKKUQEZyYodpCEPqHIFjM862iy2XWOqp638+wEtAYR6nV3Y3yw7C5U2ShcrV8WZw9brcfi7iXP4mh" +
            "qdCmtfupjWLvoDyk3m1npzu4kzsFEQmBiHLOrSkR+Q/HkhtKwnPX1Yvo5+nN2qvWCaHySeLV+jLmeo2Ir1JVi/Cc4miUQQZh8KFE" +
            "LiXJEzHHLkpnquP0mVJyO8y/fAOlO20o9DcSPwAAAABJRU5ErkJggg==");

        var png1 = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAwAAAAICAIAAABChommAAAAs0lEQVR4nG2NQUpDQRBEu2v6z0TIQoRgFmIW3iYX8CheUk/g2qUg" +
            "+KMzPdPd8jUSCb5VQT2q+Op6A0BViQhBzDAbKQn9QZA817YzTFWb9dks1usG14TBOEqjv90aP92N/cP9y/a1XrRh4iSr/eOH/EoM" +
            "K8vVOclPGREU8Y8U3xyXwqEFRONM6nySeLO9zLXfIONTu5kKt5JnpwpyCIOXJQrRIs/EnKcsk5vNh/dSSvhS//AFjnxWX5nzogAA" +
            "AAAASUVORK5CYII=");

        var png2 = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAwAAAAICAIAAABChommAAAArUlEQVR4nHWNQUoDQRBFq/7UdCeQhQrBLEJmlU3IETyZR9WFe1eC" +
            "E+yu6aoKQxIIqG/7Hv/z0/MagKoSEYKYYda6TugOQeep1MHQF602jWaxWlW4dmiMa9Smr53xx+KxpsNwfEXbi2EZ5PDPt5dLBIZl" +
            "bffjv0EERfzt4iYkHJqv3/9FvN48pDJtkfCjk5kK15xGpwJyCIPnJQrRLO/EnPokvZuNp++cc/isL5wBeshOdf7SW1oAAAAASUVO" +
            "RK5CYII=");

        Byte[][] expected = [png0, png1, png2];
        for (var i = 0; i < expected.Length; i++)
        {
            var reference = new PngCodec().Decode(expected[i]);
            Assert.Equal(TestImages.ToRgba32(reference), TestImages.ToRgba32(reader.DecodeFrame(i)));
        }
    }

    [Fact]
    [DisplayName("WebP 写入支持帧偏移、混合与处置方式")]
    public void EncodeFrameOffsets()
    {
        var codec = new WebPCodec();
        var buffer = new System.Buffers.ArrayBufferWriter<Byte>();
        using (var writer = codec.CreateWriter(buffer, new WebpEncodeOptions { LoopCount = 2 }))
        {
            WriteFrame(writer, CreateFrame(8, 6, 10, 20, 30), null);
            WriteFrame(writer, CreateFrame(4, 2, 200, 40, 50), new ImageFrameEncodeOptions { X = 2, Y = 2, Blend = false, Disposal = GifDisposalMethod.Keep });
            WriteFrame(writer, CreateFrame(2, 2, 60, 70, 80), new ImageFrameEncodeOptions { X = 4, Y = 4 });
            writer.Commit();
        }

        var data = buffer.WrittenSpan.ToArray();
        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);

        var first = reader.DecodeFrame(0);
        AssertPixel(first, 0, 0, 10, 20, 30, 255);

        var second = reader.DecodeFrame(1);
        AssertPixel(second, 2, 2, 200, 40, 50, 255);
        AssertPixel(second, 1, 2, 10, 20, 30, 255);

        var third = reader.DecodeFrame(2);
        AssertPixel(third, 4, 4, 60, 70, 80, 255);
        AssertPixel(third, 2, 2, 200, 40, 50, 255);

        using var odd = codec.CreateWriter(new System.Buffers.ArrayBufferWriter<Byte>());
        odd.BeginFrame(8, 6, PixelFormat.Rgba32, null);
        odd.WriteRows(CreateFrame(8, 6, 0, 0, 0).GetPixelSpan(), 6, 8 * 4);
        odd.CommitFrame();
        odd.BeginFrame(2, 2, PixelFormat.Rgba32, new ImageFrameEncodeOptions { X = 3, Y = 2 });
        odd.WriteRows(CreateFrame(2, 2, 1, 2, 3).GetPixelSpan(), 2, 2 * 4);
        odd.CommitFrame();
        Assert.Throws<ArgumentException>(() => odd.Commit());

        using var previous = codec.CreateWriter(new System.Buffers.ArrayBufferWriter<Byte>());
        previous.BeginFrame(8, 6, PixelFormat.Rgba32, null);
        previous.WriteRows(CreateFrame(8, 6, 0, 0, 0).GetPixelSpan(), 6, 8 * 4);
        previous.CommitFrame();
        previous.BeginFrame(2, 2, PixelFormat.Rgba32, new ImageFrameEncodeOptions { X = 2, Y = 2, Disposal = GifDisposalMethod.Previous });
        previous.WriteRows(CreateFrame(2, 2, 1, 2, 3).GetPixelSpan(), 2, 2 * 4);
        previous.CommitFrame();
        Assert.Throws<NotSupportedException>(() => previous.Commit());
    }

    private static void WriteFrame(NewLife.Imaging.Codecs.IImageFrameWriter writer, ImageFrame frame, ImageFrameEncodeOptions options)
    {
        writer.BeginFrame(frame.Width, frame.Height, frame.Format, options);
        writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
        writer.CommitFrame();
    }

    private static Byte[] WrapExtended(Byte[] still)
    {
        using var body = new MemoryStream();
        body.Write("VP8X"u8);
        WriteLE32(body, 10);
        body.WriteByte(0x10);
        body.WriteByte(0);
        body.WriteByte(0);
        body.WriteByte(0);
        WriteU24(body, 3);
        WriteU24(body, 2);
        body.Write(still, 12, still.Length - 12);

        using var output = new MemoryStream();
        output.Write("RIFF"u8);
        WriteLE32(output, (Int32)body.Length + 4);
        output.Write("WEBP"u8);
        body.Position = 0;
        body.CopyTo(output);

        return output.ToArray();
    }

    private static void WriteU24(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
        stream.WriteByte((Byte)(value >> 16));
    }

    private static void WriteLE32(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
        stream.WriteByte((Byte)(value >> 16));
        stream.WriteByte((Byte)(value >> 24));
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
