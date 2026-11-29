using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Interop;
using SkiaSharp;
using Xunit;

namespace XUnitTest;

/// <summary>SkiaSharp 位图互转测试</summary>
/// <remarks>SkiaSharp 原生库由测试项目自带 RID 资产提供，跨平台运行。</remarks>
public class SkiaSharpInteropTests
{
    [Fact]
    [DisplayName("图像帧转 Skia 位图后像素一致")]
    public void FrameToBitmapPreservesPixels()
    {
        var frame = CreateFrame();
        using var bitmap = SkiaSharpInterop.ToSKBitmap(frame);

        Assert.Equal(SKColorType.Rgba8888, bitmap.ColorType);
        Assert.Equal(SKAlphaType.Unpremul, bitmap.AlphaType);
        Assert.Equal(frame.Width, bitmap.Width);
        Assert.Equal(frame.Height, bitmap.Height);

        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = y * bitmap.RowBytes + x * 4;
                Assert.Equal(ReadColor(frame, x, y), (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]));
            }
        }
    }

    [Fact]
    [DisplayName("Skia 位图转图像帧后像素一致")]
    public void BitmapToFramePreservesPixels()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(3, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = bitmap.GetPixelSpan();
        for (var i = 0; i < 6; i++)
        {
            var offset = i * 4;
            pixels[offset] = (Byte)(i * 10);
            pixels[offset + 1] = (Byte)(255 - i * 10);
            pixels[offset + 2] = (Byte)(i * 5);
            pixels[offset + 3] = (Byte)(180 + i);
        }

        var frame = SkiaSharpInterop.ToImageFrame(bitmap);

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        for (var i = 0; i < 6; i++)
        {
            var x = i % 3;
            var y = i / 3;
            Assert.Equal((pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]), ReadColor(frame, x, y));
        }
    }

    [Fact]
    [DisplayName("预乘 Alpha 位图按非预乘还原")]
    public void PremultipliedBitmapIsUnpremultiplied()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(2, 1, SKColorType.Rgba8888, SKAlphaType.Premul));
        var pixels = bitmap.GetPixelSpan();
        // 原始颜色 (200,100,50)，Alpha 128 → 预乘后约为 (100,50,25)
        WritePixel(pixels, 0, 100, 50, 25, 128);
        WritePixel(pixels, 4, 128, 128, 128, 255);

        var frame = SkiaSharpInterop.ToImageFrame(bitmap);

        var left = ReadColor(frame, 0, 0);
        Assert.InRange(left.R, 198, 201);
        Assert.InRange(left.G, 98, 101);
        Assert.InRange(left.B, 48, 51);
        Assert.Equal(128, left.A);
        Assert.Equal(((Byte)128, (Byte)128, (Byte)128, (Byte)255), ReadColor(frame, 1, 0));
    }

    [Fact]
    [DisplayName("灰度帧转 Skia 位图后不透明")]
    public void GrayFrameBecomesOpaque()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Gray8);
        frame.GetRowSpan(0)[0] = 40;
        frame.GetRowSpan(0)[1] = 220;

        using var bitmap = SkiaSharpInterop.ToSKBitmap(frame);
        var pixels = bitmap.GetPixelSpan();

        Assert.Equal(((Byte)40, (Byte)40, (Byte)40, (Byte)255), (pixels[0], pixels[1], pixels[2], pixels[3]));
        Assert.Equal(((Byte)220, (Byte)220, (Byte)220, (Byte)255), (pixels[4], pixels[5], pixels[6], pixels[7]));
    }

    [Fact]
    [DisplayName("SKImage 往返一致")]
    public void ImageRoundTrips()
    {
        var frame = CreateFrame();
        using var image = SkiaSharpInterop.ToSKImage(frame);
        Assert.Equal(frame.Width, image.Width);
        Assert.Equal(frame.Height, image.Height);

        var decoded = SkiaSharpInterop.ToImageFrame(image);
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++) Assert.Equal(ReadColor(frame, x, y), ReadColor(decoded, x, y));
        }
    }

    [Fact]
    [DisplayName("空参数被拒绝")]
    public void RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => SkiaSharpInterop.ToSKBitmap(null));
        Assert.Throws<ArgumentNullException>(() => SkiaSharpInterop.ToSKImage(null));
        Assert.Throws<ArgumentNullException>(() => SkiaSharpInterop.ToImageFrame((SKBitmap)null));
        Assert.Throws<ArgumentNullException>(() => SkiaSharpInterop.ToImageFrame((SKImage)null));
    }

    private static ImageFrame CreateFrame()
    {
        var frame = ImageFrame.Create(4, 3, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 50 + 3);
                row[offset + 1] = (Byte)(y * 70 + 9);
                row[offset + 2] = (Byte)(x * 10 + y);
                row[offset + 3] = (Byte)(250 - y * 30);
            }
        }

        return frame;
    }

    private static (Byte R, Byte G, Byte B, Byte A) ReadColor(ImageFrame frame, Int32 x, Int32 y)
    {
        var row = frame.GetRowSpan(y);
        var offset = x * 4;

        return (row[offset], row[offset + 1], row[offset + 2], row[offset + 3]);
    }

    private static void WritePixel(Span<Byte> pixels, Int32 offset, Byte r, Byte g, Byte b, Byte a)
    {
        pixels[offset] = r;
        pixels[offset + 1] = g;
        pixels[offset + 2] = b;
        pixels[offset + 3] = a;
    }
}
