using System.ComponentModel;
using System.Drawing;
using NewLife.Imaging;
using NewLife.Imaging.Interop;
using Xunit;
using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>System.Drawing.Bitmap 互转测试</summary>
/// <remarks>System.Drawing.Common 只在 Windows 运行，非 Windows 环境直接跳过。</remarks>
public class SystemDrawingInteropTests
{
    [Fact]
    [DisplayName("图像帧转位图后像素与格式正确")]
    public void FrameToBitmapPreservesPixels()
    {
        if (!OperatingSystem.IsWindows()) return;

        var frame = CreateFrame();
        using var bitmap = SystemDrawingInterop.ToBitmap(frame);

        Assert.Equal(frame.Width, bitmap.Width);
        Assert.Equal(frame.Height, bitmap.Height);
        Assert.Equal(System.Drawing.Imaging.PixelFormat.Format32bppArgb, bitmap.PixelFormat);

        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var expected = ReadColor(frame, x, y);
                var actual = bitmap.GetPixel(x, y);
                Assert.Equal(expected, (actual.R, actual.G, actual.B, actual.A));
            }
        }
    }

    [Fact]
    [DisplayName("位图转图像帧后像素一致")]
    public void BitmapToFramePreservesPixels()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var bitmap = new Bitmap(4, 3, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 4; x++) bitmap.SetPixel(x, y, Color.FromArgb(10 + x * 20, 30 + y * 40, 50 + x * 10, 70 + y * 5));
        }

        var frame = SystemDrawingInterop.ToImageFrame(bitmap);

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var color = bitmap.GetPixel(x, y);
                Assert.Equal((color.R, color.G, color.B, color.A), ReadColor(frame, x, y));
            }
        }
    }

    [Fact]
    [DisplayName("灰度帧转位图补满 Alpha")]
    public void GrayFrameExpandsToOpaque()
    {
        if (!OperatingSystem.IsWindows()) return;

        var frame = ImageFrame.Create(2, 2, PixelFormat.Gray8);
        frame.GetRowSpan(0)[0] = 0;
        frame.GetRowSpan(0)[1] = 128;
        frame.GetRowSpan(1)[0] = 200;
        frame.GetRowSpan(1)[1] = 255;

        using var bitmap = SystemDrawingInterop.ToBitmap(frame);

        Assert.Equal((0, 0, 0, 255), ReadDrawingColor(bitmap, 0, 0));
        Assert.Equal((128, 128, 128, 255), ReadDrawingColor(bitmap, 1, 0));
        Assert.Equal((255, 255, 255, 255), ReadDrawingColor(bitmap, 1, 1));
    }

    [Fact]
    [DisplayName("24 位位图转换后 Alpha 为不透明")]
    public void NonArgbBitmapBecomesOpaque()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var bitmap = new Bitmap(2, 1, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        bitmap.SetPixel(0, 0, Color.FromArgb(12, 34, 56));
        bitmap.SetPixel(1, 0, Color.FromArgb(78, 90, 123));

        var frame = SystemDrawingInterop.ToImageFrame(bitmap);

        Assert.Equal((12, 34, 56, 255), ReadColor(frame, 0, 0));
        Assert.Equal((78, 90, 123, 255), ReadColor(frame, 1, 0));
    }

    [Fact]
    [DisplayName("位图经编码解码往返一致")]
    public void BitmapRoundTripsThroughCodecs()
    {
        if (!OperatingSystem.IsWindows()) return;

        var frame = CreateFrame();
        using var bitmap = SystemDrawingInterop.ToBitmap(frame);
        var data = SystemDrawingInterop.Encode(bitmap, "png");
        using var decoded = SystemDrawingInterop.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++) Assert.Equal(ReadColor(frame, x, y), ReadDrawingColor(decoded, x, y));
        }
    }

    [Fact]
    [DisplayName("空参数被拒绝")]
    public void RejectsNullArguments()
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.Throws<ArgumentNullException>(() => SystemDrawingInterop.ToBitmap(null));
        Assert.Throws<ArgumentNullException>(() => SystemDrawingInterop.ToImageFrame(null));
        Assert.Throws<ArgumentNullException>(() => SystemDrawingInterop.Decode(null));
        using var bitmap = new Bitmap(1, 1);
        Assert.Throws<ArgumentNullException>(() => SystemDrawingInterop.Encode(bitmap, null));
    }

    private static ImageFrame CreateFrame()
    {
        var frame = ImageFrame.Create(5, 3, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 40 + 5);
                row[offset + 1] = (Byte)(y * 60 + 7);
                row[offset + 2] = (Byte)(x + y * 10);
                row[offset + 3] = (Byte)(200 - y * 20);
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

    private static (Byte R, Byte G, Byte B, Byte A) ReadDrawingColor(Bitmap bitmap, Int32 x, Int32 y)
    {
        var color = bitmap.GetPixel(x, y);

        return (color.R, color.G, color.B, color.A);
    }
}
