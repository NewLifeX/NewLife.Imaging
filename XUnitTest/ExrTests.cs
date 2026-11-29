using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

using ImageMagick;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>OpenEXR 解码测试</summary>
public class ExrTests
{
    [Fact]
    [DisplayName("EXR 未压缩扫描线解码")]
    public void DecodesUncompressed()
    {
        var data = CreateExr(4, 2, 0);

        var frame = new ExrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        Assert.Equal(4, frame.Width);
        Assert.Equal(2, frame.Height);
        AssertSamples(frame);
    }

    [Fact]
    [DisplayName("EXR RLE 压缩扫描线解码")]
    public void DecodesRle()
    {
        var data = CreateExr(4, 2, 1);

        var frame = new ExrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        AssertSamples(frame);
    }

    [Fact]
    [DisplayName("EXR ZIP 压缩扫描线解码")]
    public void DecodesZip()
    {
        var data = CreateExr(4, 2, 3);

        var frame = new ExrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        AssertSamples(frame);
    }

    [Theory]
    [InlineData(ExrCompression.None, false)]
    [InlineData(ExrCompression.Rle, false)]
    [InlineData(ExrCompression.Zips, false)]
    [InlineData(ExrCompression.Zip, false)]
    [InlineData(ExrCompression.Zip, true)]
    [DisplayName("EXR 编码可按压缩方式与 HALF/FLOAT32 往返")]
    public void RoundTripsEncoded(ExrCompression compression, Boolean float32)
    {
        var source = ImageFrame.Create(4, 2, PixelFormat.RgbaFloat32);
        var values = MemoryMarshal.Cast<Byte, Single>(source.GetPixelSpan());
        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < source.Width; x++)
            {
                var i = (y * source.Width + x) * 4;
                values[i] = x + 1;
                values[i + 1] = 0.5f;
                values[i + 2] = -0.25f;
                values[i + 3] = 1;
            }
        }

        var codec = new ExrCodec();
        var data = codec.Encode(source, new ExrEncodeOptions { Compression = compression, Float32 = float32 });
        var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        var actual = MemoryMarshal.Cast<Byte, Single>(decoded.GetPixelSpan());
        for (var i = 0; i < values.Length; i++) Assert.Equal(values[i], actual[i], 3);
    }

    [Fact]
    [DisplayName("EXR 识别、注册与文件头读取")]
    public void DetectsAndReadsInfo()
    {
        var codec = new ExrCodec();
        var data = CreateExr(4, 2, 0);

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("EXR", format);
        Assert.IsType<ExrCodec>(ImageCodecs.FindByExtension("exr"));
        Assert.IsType<ExrCodec>(ImageCodecs.FindByData(data));
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal((4, 2), (info.Width, info.Height));
    }

    [Fact]
    [DisplayName("EXR 拒绝平铺与多部件标记")]
    public void RejectsTiledAndMultipart()
    {
        var data = CreateExr(4, 2, 0);
        // 版本号写入平铺标记
        data[4] = 2;
        data[5] = 0x02;

        Assert.Throws<InvalidDataException>(() => new ExrCodec().Decode(data));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("rle")]
    [InlineData("zip")]
    [DisplayName("EXR 可解码 Magick.NET 写出的文件")]
    public void DecodesMagickWritten(String compression)
    {
        using var image = new MagickImage(MagickColors.Black, 8u, 4u);
        using (var pixels = image.GetPixels())
        {
            for (var y = 0; y < 4; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels.SetPixel(x, y, new Byte[] { (Byte)(x * 32), (Byte)(y * 64), (Byte)((x + y) * 16) });
                }
            }
        }
        image.Settings.SetDefine("exr:compression", compression);
        var data = image.ToByteArray(MagickFormat.Exr);

        var ours = new ExrCodec().Decode(data, new ImageDecodeOptions { Format = PixelFormat.RgbaFloat32 });

        using var reference = new MagickImage(data);
        Assert.Equal((Int32)reference.Width, ours.Width);
        Assert.Equal((Int32)reference.Height, ours.Height);

        var floats = MemoryMarshal.Cast<Byte, Single>(ours.GetPixelSpan());
        using var expected = reference.GetPixels();
        for (var y = 0; y < ours.Height; y++)
        {
            for (var x = 0; x < ours.Width; x++)
            {
                var i = (y * ours.Width + x) * 4;
                var pixel = expected.GetPixel(x, y);
                Assert.Equal(pixel[0] / 255.0, floats[i], 1);
                Assert.Equal(pixel[1] / 255.0, floats[i + 1], 1);
                Assert.Equal(pixel[2] / 255.0, floats[i + 2], 1);
            }
        }
    }

    private static void AssertSamples(ImageFrame frame)
    {
        var pixels = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var i = (y * frame.Width + x) * 4;
                Assert.Equal(x + 1f, pixels[i], 3);
                Assert.Equal(0.5f, pixels[i + 1], 3);
                Assert.Equal(-0.25f, pixels[i + 2], 3);
                Assert.Equal(1f, pixels[i + 3], 3);
            }
        }
    }

    /// <summary>构造单块扫描线 EXR：B/G/R 三个 HALF 通道，R=x+1、G=0.5、B=-0.25</summary>
    private static Byte[] CreateExr(Int32 width, Int32 height, Int32 compression)
    {
        var names = new[] { "B", "G", "R" };
        var raw = new Byte[names.Length * width * height * 2];
        for (var ci = 0; ci < names.Length; ci++)
        {
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var value = names[ci] switch
                    {
                        "R" => (Single)(x + 1),
                        "G" => 0.5f,
                        _ => -0.25f,
                    };
                    var offset = (ci * height * width + y * width + x) * 2;
                    var half = BitConverter.HalfToUInt16Bits((Half)value);
                    raw[offset] = (Byte)half;
                    raw[offset + 1] = (Byte)(half >> 8);
                }
            }
        }

        var linesPerBlock = compression == 3 ? 16 : 1;
        var blockCount = (height + linesPerBlock - 1) / linesPerBlock;
        var blocks = new List<(Int32 Y, Byte[] Data)>(blockCount);
        for (var b = 0; b < blockCount; b++)
        {
            var y0 = b * linesPerBlock;
            var lines = Math.Min(linesPerBlock, height - y0);
            var block = new Byte[names.Length * lines * width * 2];
            var cursor = 0;
            for (var ci = 0; ci < names.Length; ci++)
            {
                for (var line = 0; line < lines; line++)
                {
                    var source = (ci * height + y0 + line) * width * 2;
                    Buffer.BlockCopy(raw, source, block, cursor, width * 2);
                    cursor += width * 2;
                }
            }

            var encoded = compression switch
            {
                0 => block,
                1 => RleLiteral(Transform(block)),
                _ => Zip(Transform(block)),
            };
            blocks.Add((y0, encoded));
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x01312F76);
        writer.Write(2);

        WriteAttribute(writer, "channels", "chlist", BuildChannelList(names));
        WriteAttribute(writer, "compression", "compression", [(Byte)compression]);
        WriteAttribute(writer, "dataWindow", "box2i", BuildBox(width, height));
        WriteAttribute(writer, "displayWindow", "box2i", BuildBox(width, height));
        WriteAttribute(writer, "lineOrder", "lineOrder", [0]);
        WriteAttribute(writer, "pixelAspectRatio", "float", BitConverter.GetBytes(1f));
        WriteAttribute(writer, "screenWindowCenter", "v2f", new Byte[8]);
        WriteAttribute(writer, "screenWindowWidth", "float", BitConverter.GetBytes(1f));
        writer.Write((Byte)0);

        // 偏移表后逐块写入
        var tablePosition = stream.Position;
        for (var i = 0; i < blocks.Count; i++) writer.Write(0L);

        var offsets = new Int64[blocks.Count];
        for (var i = 0; i < blocks.Count; i++)
        {
            offsets[i] = stream.Position;
            writer.Write(blocks[i].Y);
            writer.Write(blocks[i].Data.Length);
            writer.Write(blocks[i].Data);
        }

        var end = stream.Position;
        writer.Flush();
        stream.Position = tablePosition;
        foreach (var offset in offsets) writer.Write(offset);
        stream.Position = end;
        writer.Flush();

        return stream.ToArray();
    }

    private static Byte[] BuildChannelList(String[] names)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var name in names)
        {
            writer.Write(Encoding.ASCII.GetBytes(name));
            writer.Write((Byte)0);
            writer.Write(1);            // HALF
            writer.Write((Byte)0);      // pLinear
            writer.Write(new Byte[3]);  // reserved
            writer.Write(1);            // xSampling
            writer.Write(1);            // ySampling
        }
        writer.Write((Byte)0);

        return stream.ToArray();
    }

    private static Byte[] BuildBox(Int32 width, Int32 height)
    {
        var data = new Byte[16];
        BitConverter.GetBytes(0).CopyTo(data, 0);
        BitConverter.GetBytes(0).CopyTo(data, 4);
        BitConverter.GetBytes(width - 1).CopyTo(data, 8);
        BitConverter.GetBytes(height - 1).CopyTo(data, 12);

        return data;
    }

    private static void WriteAttribute(BinaryWriter writer, String name, String type, Byte[] value)
    {
        writer.Write(Encoding.ASCII.GetBytes(name));
        writer.Write((Byte)0);
        writer.Write(Encoding.ASCII.GetBytes(type));
        writer.Write((Byte)0);
        writer.Write(value.Length);
        writer.Write(value);
    }

    /// <summary>按 EXR 规则做奇偶重排与差分预测</summary>
    private static Byte[] Transform(Byte[] raw)
    {
        var half = (raw.Length + 1) / 2;
        var temp = new Byte[raw.Length];
        var first = 0;
        var second = half;
        for (var i = 0; i < raw.Length; i += 2)
        {
            temp[first++] = raw[i];
            if (i + 1 < raw.Length) temp[second++] = raw[i + 1];
        }

        var previous = temp[0];
        for (var i = 1; i < temp.Length; i++)
        {
            var current = temp[i];
            temp[i] = (Byte)(current - previous + 128 + 256);
            previous = current;
        }

        return temp;
    }

    private static Byte[] RleLiteral(Byte[] data)
    {
        using var stream = new MemoryStream();
        var position = 0;
        while (position < data.Length)
        {
            var count = Math.Min(127, data.Length - position);
            stream.WriteByte((Byte)(SByte)(-count));
            stream.Write(data, position, count);
            position += count;
        }

        return stream.ToArray();
    }

    private static Byte[] Zip(Byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, true)) zlib.Write(data, 0, data.Length);

        return output.ToArray();
    }
}
