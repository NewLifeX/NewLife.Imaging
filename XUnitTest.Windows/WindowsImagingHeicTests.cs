using System;
using System.ComponentModel;
using System.IO;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;

using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>Windows 系统图像管线 HEIC 解码测试</summary>
/// <remarks>
/// 依赖系统已安装 HEIF/HEVC 图像扩展；缺失时相关用例以「提前返回」跳过，
/// 与仓库其它 Windows 专属用例的处理方式一致。
/// </remarks>
public class WindowsImagingHeicTests
{
    [Fact]
    [DisplayName("非法数据被拒绝，缺失编解码器时给出明确错误")]
    public void DecodeGarbageThrows()
    {
        var codec = WindowsImagingCodec.Create("heic");
        var data = new Byte[64];
        Brand("heic").CopyTo(data, 0);

        var ex = Record.Exception(() => codec.Decode(data));
        Assert.NotNull(ex);
        Assert.True(ex is InvalidDataException or NotSupportedException, ex.GetType().Name);
        if (ex is NotSupportedException) Assert.Contains("codec", ex.Message);
    }

    [Fact]
    [DisplayName("HEIC 编解码往返像素接近")]
    public void HeicRoundTrip()
    {
        var source = CreateFrame(16, 16);
        var encoded = TryEncodeHeic(source);
        // 系统未安装 HEIF 编码器时跳过
        if (encoded == null) return;

        var decoded = WindowsImagingCodec.Create("heic").Decode(encoded, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.True(MeanDifference(source, decoded) <= 20, "HEIC 有损压缩偏差过大");
    }

    [Fact]
    [DisplayName("读取 HEIC 文件头尺寸")]
    public void ReadsHeicInfo()
    {
        var encoded = TryEncodeHeic(CreateFrame(24, 12));
        if (encoded == null) return;

        var codec = WindowsImagingCodec.Create("heic");
        Assert.True(codec.TryReadInfo(encoded, out var info));
        Assert.Equal(24, info.Width);
        Assert.Equal(12, info.Height);
        Assert.Equal("HEIC", info.Format);
    }

    private static Byte[] Brand(String brand)
    {
        var data = new Byte[12];
        data[4] = (Byte)'f';
        data[5] = (Byte)'t';
        data[6] = (Byte)'y';
        data[7] = (Byte)'p';
        for (var i = 0; i < 4; i++) data[8 + i] = (Byte)brand[i];

        return data;
    }

    private static ImageFrame CreateFrame(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 255 / width);
                row[offset + 1] = (Byte)(y * 255 / height);
                row[offset + 2] = 128;
                row[offset + 3] = 255;
            }
        }

        return frame;
    }

    private static Byte[] TryEncodeHeic(ImageFrame frame)
    {
        try
        {
            return Task.Run(async () =>
            {
                var pixels = new Byte[frame.Width * frame.Height * 4];
                var stride = frame.Width * 4;
                for (var y = 0; y < frame.Height; y++)
                {
                    var row = frame.GetRowSpan(y);
                    for (var x = 0; x < frame.Width; x++)
                    {
                        var source = x * 4;
                        var target = y * stride + x * 4;
                        // RGBA → BGRA
                        pixels[target] = row[source + 2];
                        pixels[target + 1] = row[source + 1];
                        pixels[target + 2] = row[source];
                        pixels[target + 3] = row[source + 3];
                    }
                }

                using var stream = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.HeifEncoderId, stream).AsTask().ConfigureAwait(false);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (UInt32)frame.Width, (UInt32)frame.Height, 96, 96, pixels);
                await encoder.FlushAsync().AsTask().ConfigureAwait(false);

                stream.Seek(0);
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                var size = (Int32)stream.Size;
                await reader.LoadAsync((UInt32)size).AsTask().ConfigureAwait(false);
                var bytes = new Byte[size];
                reader.ReadBytes(bytes);

                return bytes;
            }).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Double MeanDifference(ImageFrame left, ImageFrame right)
    {
        var width = Math.Min(left.Width, right.Width);
        var height = Math.Min(left.Height, right.Height);
        var sum = 0.0;
        for (var y = 0; y < height; y++)
        {
            var a = left.GetRowSpan(y);
            var b = right.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                sum += Math.Abs(a[offset] - b[offset]);
                sum += Math.Abs(a[offset + 1] - b[offset + 1]);
                sum += Math.Abs(a[offset + 2] - b[offset + 2]);
            }
        }

        return sum / (width * height * 3);
    }
}
