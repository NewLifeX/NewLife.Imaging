using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>图像帧像素格式转换单元测试</summary>
public class ImageFrameRgbTests
{
    [Fact]
    [DisplayName("RGB24 帧按行原样拷贝为紧密排列")]
    public void ConvertsRgb24()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Rgb24);
        for (var i = 0; i < frame.Data.Length; i++) frame.Data.Span[i] = (Byte)(i + 1);

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(frame.Data.ToArray(), rgb);
    }

    [Fact]
    [DisplayName("BGR24 帧交换红蓝通道")]
    public void ConvertsBgr24()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Bgr24);
        // 像素0: B=10 G=20 R=30，像素1: B=40 G=50 R=60
        frame.Data.Span[0] = 10; frame.Data.Span[1] = 20; frame.Data.Span[2] = 30;
        frame.Data.Span[3] = 40; frame.Data.Span[4] = 50; frame.Data.Span[5] = 60;

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(new Byte[] { 30, 20, 10, 60, 50, 40 }, rgb);
    }

    [Fact]
    [DisplayName("RGBA32 帧丢弃透明通道")]
    public void ConvertsRgba32()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Rgba32);
        frame.Data.Span[0] = 1; frame.Data.Span[1] = 2; frame.Data.Span[2] = 3; frame.Data.Span[3] = 4;
        frame.Data.Span[4] = 5; frame.Data.Span[5] = 6; frame.Data.Span[6] = 7; frame.Data.Span[7] = 8;

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(new Byte[] { 1, 2, 3, 5, 6, 7 }, rgb);
    }

    [Fact]
    [DisplayName("BGRA32 帧交换红蓝通道并丢弃透明通道")]
    public void ConvertsBgra32()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Bgra32);
        frame.Data.Span[0] = 1; frame.Data.Span[1] = 2; frame.Data.Span[2] = 3; frame.Data.Span[3] = 4;
        frame.Data.Span[4] = 5; frame.Data.Span[5] = 6; frame.Data.Span[6] = 7; frame.Data.Span[7] = 8;

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(new Byte[] { 3, 2, 1, 7, 6, 5 }, rgb);
    }

    [Fact]
    [DisplayName("Gray8 帧复制为三通道灰度")]
    public void ConvertsGray8()
    {
        var frame = ImageFrame.Create(3, 1, PixelFormat.Gray8);
        frame.Data.Span[0] = 0;
        frame.Data.Span[1] = 128;
        frame.Data.Span[2] = 255;

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(new Byte[] { 0, 0, 0, 128, 128, 128, 255, 255, 255 }, rgb);
    }

    [Fact]
    [DisplayName("行跨度大于紧密排列时忽略行尾填充")]
    public void ConvertsStridedFrame()
    {
        var frame = new ImageFrame(2, 2, PixelFormat.Bgr24, 8);
        // 每行 6 字节有效数据 + 2 字节填充
        frame.Data.Span[0] = 10; frame.Data.Span[1] = 20; frame.Data.Span[2] = 30;
        frame.Data.Span[3] = 40; frame.Data.Span[4] = 50; frame.Data.Span[5] = 60;
        frame.Data.Span[6] = 0xEE; frame.Data.Span[7] = 0xEE;
        frame.Data.Span[8] = 70; frame.Data.Span[9] = 80; frame.Data.Span[10] = 90;
        frame.Data.Span[11] = 100; frame.Data.Span[12] = 110; frame.Data.Span[13] = 120;
        frame.Data.Span[14] = 0xEE; frame.Data.Span[15] = 0xEE;

        var rgb = ImageFrameRgb.ToRgb24(frame);

        Assert.Equal(new Byte[] { 30, 20, 10, 60, 50, 40, 90, 80, 70, 120, 110, 100 }, rgb);
    }

    [Fact]
    [DisplayName("空图像帧抛出参数异常")]
    public void RejectsNullFrame() => Assert.Throws<ArgumentNullException>(() => ImageFrameRgb.ToRgb24(null));

    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [InlineData(PixelFormat.Bgr24)]
    [InlineData(PixelFormat.Rgba32)]
    [InlineData(PixelFormat.Bgra32)]
    [DisplayName("逐行读取 RGB24 与整幅转换结果一致")]
    public void ReadRowMatchesToRgb24(PixelFormat format)
    {
        var frame = TestImages.CreateGradient(5, 3, format);
        var rgb = ImageFrameRgb.ToRgb24(frame);
        var row = new Byte[frame.Width * 3];

        for (var y = 0; y < frame.Height; y++)
        {
            ImageFrameRgb.ReadRow(frame, y, row);

            var offset = y * frame.Width * 3;
            Assert.Equal(rgb[offset..(offset + frame.Width * 3)], row);
        }
    }

    [Fact]
    [DisplayName("逐行读取忽略行跨度填充")]
    public void ReadRowIgnoresStridePadding()
    {
        var frame = new ImageFrame(2, 2, PixelFormat.Rgb24, 8);
        frame.Data.Span[0] = 1; frame.Data.Span[1] = 2; frame.Data.Span[2] = 3;
        frame.Data.Span[3] = 4; frame.Data.Span[4] = 5; frame.Data.Span[5] = 6;
        frame.Data.Span[6] = 0xEE; frame.Data.Span[7] = 0xEE;
        frame.Data.Span[8] = 7; frame.Data.Span[9] = 8; frame.Data.Span[10] = 9;
        frame.Data.Span[11] = 10; frame.Data.Span[12] = 11; frame.Data.Span[13] = 12;
        frame.Data.Span[14] = 0xEE; frame.Data.Span[15] = 0xEE;

        var row = new Byte[6];

        ImageFrameRgb.ReadRow(frame, 0, row);
        Assert.Equal(new Byte[] { 1, 2, 3, 4, 5, 6 }, row);

        ImageFrameRgb.ReadRow(frame, 1, row);
        Assert.Equal(new Byte[] { 7, 8, 9, 10, 11, 12 }, row);
    }

    [Fact]
    [DisplayName("行缓冲不足时抛出参数异常")]
    public void ReadRowValidatesDestination()
    {
        var frame = TestImages.CreateGradient(2, 2, PixelFormat.Rgb24);

        Assert.Throws<ArgumentException>(() => ImageFrameRgb.ReadRow(frame, 0, new Byte[5]));
        Assert.Throws<ArgumentException>(() => ImageFrameRgb.ReadRowRgba(frame, 0, new Byte[7]));
    }

    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [InlineData(PixelFormat.Bgr24)]
    [InlineData(PixelFormat.Rgba32)]
    [InlineData(PixelFormat.Bgra32)]
    [DisplayName("逐行读取 RGBA32 与手工展开结果一致")]
    public void ReadRowRgbaMatchesExpected(PixelFormat format)
    {
        var frame = TestImages.CreateGradient(4, 2, format);
        var expected = ExpandRgba(frame);
        var row = new Byte[frame.Width * 4];

        for (var y = 0; y < frame.Height; y++)
        {
            ImageFrameRgb.ReadRowRgba(frame, y, row);

            var offset = y * frame.Width * 4;
            Assert.Equal(expected[offset..(offset + frame.Width * 4)], row);
        }
    }

    private static Byte[] ExpandRgba(ImageFrame frame)
    {
        var width = frame.Width;
        var height = frame.Height;
        var stride = frame.Stride;
        var bytesPerPixel = frame.Format.GetBytesPerPixel();
        var bytes = frame.ToArray();
        var result = new Byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var s = y * stride + x * bytesPerPixel;
                var d = (y * width + x) * 4;
                switch (frame.Format)
                {
                    case PixelFormat.Gray8:
                        result[d] = bytes[s];
                        result[d + 1] = bytes[s];
                        result[d + 2] = bytes[s];
                        result[d + 3] = 255;
                        break;
                    case PixelFormat.Rgb24:
                        result[d] = bytes[s];
                        result[d + 1] = bytes[s + 1];
                        result[d + 2] = bytes[s + 2];
                        result[d + 3] = 255;
                        break;
                    case PixelFormat.Bgr24:
                        result[d] = bytes[s + 2];
                        result[d + 1] = bytes[s + 1];
                        result[d + 2] = bytes[s];
                        result[d + 3] = 255;
                        break;
                    case PixelFormat.Rgba32:
                        result[d] = bytes[s];
                        result[d + 1] = bytes[s + 1];
                        result[d + 2] = bytes[s + 2];
                        result[d + 3] = bytes[s + 3];
                        break;
                    case PixelFormat.Bgra32:
                        result[d] = bytes[s + 2];
                        result[d + 1] = bytes[s + 1];
                        result[d + 2] = bytes[s];
                        result[d + 3] = bytes[s + 3];
                        break;
                }
            }
        }

        return result;
    }
}

