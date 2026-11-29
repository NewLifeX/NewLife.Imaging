using System;
using System.ComponentModel;
using System.Runtime.Versioning;

using NewLife.Imaging;
using NewLife.Imaging.Interop;

using Windows.Graphics.Imaging;

using Xunit;

namespace NewLife.Imaging.Interop.Windows.Tests;

/// <summary>SoftwareBitmap 与 ImageFrame 互转测试</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public class SoftwareBitmapInteropTests
{
    [Fact]
    [DisplayName("图像帧转 SoftwareBitmap 再读回，像素一致")]
    public void RoundTripsBgra32()
    {
        var frame = ImageFrame.Create(6, 4, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (Byte)(i * 3 % 256);
            pixels[i + 1] = (Byte)(i * 5 % 256);
            pixels[i + 2] = (Byte)(i * 7 % 256);
            pixels[i + 3] = 255;
        }

        using var bitmap = SoftwareBitmapInterop.ToSoftwareBitmap(frame);
        Assert.Equal(6, bitmap.PixelWidth);
        Assert.Equal(4, bitmap.PixelHeight);
        Assert.Equal(BitmapPixelFormat.Bgra8, bitmap.BitmapPixelFormat);

        var decoded = SoftwareBitmapInterop.ToImageFrame(bitmap, PixelFormat.Rgba32);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("半透明像素直通 Alpha 往返不失真")]
    public void KeepsSemiTransparentPixels()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        pixels[0] = 200; pixels[1] = 100; pixels[2] = 50; pixels[3] = 128;
        pixels[4] = 10; pixels[5] = 20; pixels[6] = 30; pixels[7] = 64;

        using var bitmap = SoftwareBitmapInterop.ToSoftwareBitmap(frame);
        Assert.Equal(BitmapAlphaMode.Straight, bitmap.BitmapAlphaMode);

        var decoded = SoftwareBitmapInterop.ToImageFrame(bitmap, PixelFormat.Rgba32);
        Assert.Equal(frame.Data.ToArray(), decoded.Data.ToArray());
    }

    [Fact]
    [DisplayName("预乘写出的位图读回后还原颜色")]
    public void HandlesPremultipliedAlpha()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        pixels[0] = 200; pixels[1] = 100; pixels[2] = 50; pixels[3] = 128;

        using var bitmap = SoftwareBitmapInterop.ToSoftwareBitmap(frame, premultiplyAlpha: true);
        Assert.Equal(BitmapAlphaMode.Premultiplied, bitmap.BitmapAlphaMode);

        var decoded = SoftwareBitmapInterop.ToImageFrame(bitmap, PixelFormat.Rgba32);
        var actual = decoded.Data.ToArray();
        Assert.InRange(actual[0], 198, 202);
        Assert.InRange(actual[1], 98, 102);
        Assert.InRange(actual[2], 48, 52);
        Assert.Equal(128, actual[3]);
    }

    [Fact]
    [DisplayName("灰度与 RGB 帧写出时自动转为 BGRA")]
    public void ConvertsOtherFormats()
    {
        var gray = ImageFrame.Create(2, 1, PixelFormat.Gray8);
        var grayPixels = gray.GetPixelSpan();
        grayPixels[0] = 10;
        grayPixels[1] = 200;

        using var grayBitmap = SoftwareBitmapInterop.ToSoftwareBitmap(gray);
        var decoded = SoftwareBitmapInterop.ToImageFrame(grayBitmap, PixelFormat.Gray8);
        Assert.Equal(new Byte[] { 10, 200 }, decoded.Data.ToArray());

        var rgb = ImageFrame.Create(1, 1, PixelFormat.Rgb24);
        var rgbPixels = rgb.GetPixelSpan();
        rgbPixels[0] = 1;
        rgbPixels[1] = 2;
        rgbPixels[2] = 3;

        using var rgbBitmap = SoftwareBitmapInterop.ToSoftwareBitmap(rgb);
        var actual = SoftwareBitmapInterop.ToImageFrame(rgbBitmap, PixelFormat.Rgb24).Data.ToArray();
        Assert.Equal(new Byte[] { 1, 2, 3 }, actual);
    }

    [Fact]
    [DisplayName("空参数被拒绝")]
    public void RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => SoftwareBitmapInterop.ToImageFrame(null!));
        Assert.Throws<ArgumentNullException>(() => SoftwareBitmapInterop.ToSoftwareBitmap(null!));
    }
}
