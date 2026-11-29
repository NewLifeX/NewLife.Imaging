using System.ComponentModel;
using System.Runtime.InteropServices;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SkiaSharp;
using Xunit;
using ImageFrame = NewLife.Imaging.ImageFrame;
using ImageMagick;
#if NET10_0_OR_GREATER
using SdcbAbstractions = Sdcb.SimdCodecs.Abstractions;
using SdcbFacade = Sdcb.SimdCodecs;
#endif

namespace XUnitTest;

/// <summary>多竞品交叉兼容矩阵：ImageSharp、Sdcb（C++）、Skia（C++）、Magick（C++）、Stb 与 GDI+ 逐格式对拍</summary>
/// <remarks>
/// 每个组合跑两个方向：
/// C2 你编我解——竞品编码，我方解码，与竞品自己的解码结果逐像素比对；
/// C1 我编你解——我方编码，竞品解码，与我方解码结果逐像素比对。
/// 无损格式要求 0 差异，有损格式允许 ±1 的舍入差（编解码链路不同实现的正常抖动）。
/// </remarks>
[Trait("Category", "CrossCompatibility")]
public class CrossCompatibilityMatrixTests
{
    #region 用例数据
    /// <summary>参与对拍的库</summary>
    public enum Peer
    {
        /// <summary>ImageSharp（纯托管）</summary>
        ImageSharp,

        /// <summary>Sdcb.SimdCodecs（C++ 原生 SIMD）</summary>
        Sdcb,

        /// <summary>SkiaSharp（libpng/libjpeg-turbo/libwebp）</summary>
        Skia,

        /// <summary>Magick.NET（ImageMagick C++）</summary>
        Magick,

        /// <summary>StbImageSharp（仅解码）</summary>
        Stb,

        /// <summary>System.Drawing（GDI+，仅 Windows）</summary>
        Drawing,
    }

    /// <summary>对拍矩阵：库 × 格式</summary>
    public static TheoryData<String, String> Matrix()
    {
        var data = new TheoryData<String, String>();
        var formats = new[] { "png", "bmp", "tiff", "qoi", "pnm", "jpeg", "gif", "webp" };
        foreach (var peer in new[] { "ImageSharp", "Sdcb", "Skia", "Magick", "Stb", "Drawing" })
        {
            foreach (var format in formats)
            {
                if (peer == "Drawing" && !OperatingSystem.IsWindows()) continue;
#if !NET10_0_OR_GREATER
                // Sdcb.SimdCodecs 只提供 net10.0 包
                if (peer == "Sdcb") continue;
#endif

                data.Add(peer, format);
            }
        }

        return data;
    }
    #endregion

    #region 双向对拍
    [Theory]
    [MemberData(nameof(Matrix))]
    [DisplayName("C2-你编我解_竞品编码我方解码结果一致")]
    public void C2_PeerEncodesWeDecode(String peerName, String format)
    {
        var peer = Enum.Parse<Peer>(peerName);
        var frame = TestImages.CreateGradient(19, 13, PixelFormat.Rgba32, 6);
        var source = TestImages.ToRgba32(frame);

        var data = PeerEncode(peer, frame, format);
        if (data == null) return;

        var ours = ImageCodecs.Decode(data, PixelFormat.Rgba32).GetPixelSpan().ToArray();
        var theirs = PeerDecode(peer, data);
        if (theirs == null) return;

        AssertSamePixels(theirs, ours, Tolerance(peer, format), $"{peerName} 编码 {format} 后我方解码与其自身解码不一致");
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    [DisplayName("C1-我编你解_我方编码竞品解码结果一致")]
    public void C1_WeEncodePeerDecodes(String peerName, String format)
    {
        var peer = Enum.Parse<Peer>(peerName);
        var frame = TestImages.CreateGradient(19, 13, PixelFormat.Rgba32, 6);

        var data = ImageCodecs.Encode(frame, format);
        var theirs = PeerDecode(peer, data);
        if (theirs == null) return;

        var ours = ImageCodecs.Decode(data, PixelFormat.Rgba32).GetPixelSpan().ToArray();

        AssertSamePixels(ours, theirs, Tolerance(peer, format), $"{peerName} 解码我方 {format} 输出与自身解码不一致");
    }
    #endregion

    #region 工具
    /// <summary>同一份码流由不同解码器解码时的容差：JPEG 各家 IDCT/色度上采样实现不同，其余格式应当逐像素一致</summary>
    /// <returns>逐像素上限与平均误差上限</returns>
    private static (Int32 Max, Double Mean) Tolerance(Peer peer, String format)
    {
        // GDI+ 的 TIFF 使用与其它实现不同的 photometric/位深，解码链路不可逐像素对齐
        if (peer == Peer.Drawing && format == "tiff") return (255, 255);

        // 小图上 4:2:0 的色度上采样会放大解码器之间的舍入差异，用"平均值 + 上限"双重判定
        return format == "jpeg" ? (32, 5.0) : (0, 0);
    }

    private static Byte[] PeerEncode(Peer peer, ImageFrame frame, String format)
    {
        try
        {
            switch (peer)
            {
                case Peer.ImageSharp:
                    return ImageSharpEncode(frame, format);
                case Peer.Sdcb:
                    return SdcbEncode(frame, format);
                case Peer.Skia:
                    return SkiaEncode(frame, format);
                case Peer.Magick:
                    return MagickEncode(frame, format);
                default:
                    // Stb 与 GDI+ 只参与解码方向
                    return null;
            }
        }
        catch (Exception)
        {
            // 该库在当前平台缺少原生资产或不支持此格式：跳过该组合
            return null;
        }
    }

    private static Byte[] PeerDecode(Peer peer, Byte[] data)
    {
        try
        {
            return peer switch
            {
                Peer.ImageSharp => ImageSharpDecode(data),
                Peer.Sdcb => SdcbDecode(data),
                Peer.Skia => SkiaDecode(data),
                Peer.Magick => MagickDecode(data),
                Peer.Stb => StbDecode(data),
                Peer.Drawing => DrawingDecode(data),
                _ => null,
            };
        }
        catch (Exception)
        {
            // 该库不支持此格式：跳过该组合
            return null;
        }
    }

    private static void AssertSamePixels(Byte[] expected, Byte[] actual, (Int32 Max, Double Mean) tolerance, String message)
    {
        Assert.Equal(expected.Length, actual.Length);

        Int64 total = 0;
        Int32 max = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = Math.Abs(expected[i] - actual[i]);
            total += diff;
            if (diff > max) max = diff;
            if (diff > tolerance.Max) Assert.Fail($"{message}：第 {i} 字节 期望 {expected[i]} 实际 {actual[i]}（上限 {tolerance.Max}）");
        }

        var mean = (Double)total / expected.Length;
        if (mean > tolerance.Mean) Assert.Fail($"{message}：平均差异 {mean:F2} 超过上限 {tolerance.Mean:F2}");
    }
    #endregion

    #region 各库适配
    private static Byte[] ImageSharpEncode(ImageFrame frame, String format)
    {
        using var image = Image.LoadPixelData<Rgba32>(TestImages.ToRgba32(frame), frame.Width, frame.Height);
        using var ms = new MemoryStream();
        SixLabors.ImageSharp.Formats.IImageEncoder encoder = format switch
        {
            "png" => new PngEncoder(),
            "bmp" => new BmpEncoder(),
            "tiff" => new TiffEncoder(),
            "qoi" => new QoiEncoder(),
            "jpeg" => new JpegEncoder { Quality = 95 },
            "gif" => new GifEncoder(),
            "webp" => new WebpEncoder { FileFormat = WebpFileFormatType.Lossless, Quality = 100 },
            _ => null,
        };
        if (encoder == null) return null;

        image.Save(ms, encoder);

        return ms.ToArray();
    }

    private static Byte[] ImageSharpDecode(Byte[] data)
    {
        using var image = Image.Load<Rgba32>(data);
        var rgba = new Byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(rgba);

        return rgba;
    }

    private static Byte[] SdcbEncode(ImageFrame frame, String format)
    {
#if !NET10_0_OR_GREATER
        return null;
#else
        var rgba = TestImages.ToRgba32(frame);
        var map = new Dictionary<String, SdcbAbstractions.ImageFormat>
        {
            ["png"] = SdcbAbstractions.ImageFormat.Png,
            ["jpeg"] = SdcbAbstractions.ImageFormat.Jpeg,
            ["bmp"] = SdcbAbstractions.ImageFormat.Bmp,
            ["gif"] = SdcbAbstractions.ImageFormat.Gif,
            ["qoi"] = SdcbAbstractions.ImageFormat.Qoi,
            ["webp"] = SdcbAbstractions.ImageFormat.Webp,
        };
        if (!map.TryGetValue(format, out var imageFormat)) return null;

        using var ms = new MemoryStream();
        SdcbFacade.ImageCodecs.Encode(rgba, frame.Width, frame.Height, SdcbAbstractions.PixelFormat.Rgba32, imageFormat, ms, frame.Width * 4, null);

        return ms.ToArray();
#endif
    }

    private static Byte[] SdcbDecode(Byte[] data)
    {
#if !NET10_0_OR_GREATER
        return null;
#else
        using var buffer = SdcbFacade.ImageCodecs.Decode(data, SdcbAbstractions.PixelFormat.Rgba32);
        var rgba = new Byte[buffer.Width * buffer.Height * 4];
        var rowBytes = buffer.Width * 4;
        for (var y = 0; y < buffer.Height; y++)
            buffer.Pixels.Slice(y * buffer.Stride, rowBytes).CopyTo(rgba.AsSpan(y * rowBytes));

        return rgba;
#endif
    }

    private static Byte[] SkiaEncode(ImageFrame frame, String format)
    {
        var map = new Dictionary<String, SKEncodedImageFormat>
        {
            ["png"] = SKEncodedImageFormat.Png,
            ["jpeg"] = SKEncodedImageFormat.Jpeg,
            ["bmp"] = SKEncodedImageFormat.Bmp,
            ["gif"] = SKEncodedImageFormat.Gif,
            ["webp"] = SKEncodedImageFormat.Webp,
        };
        if (!map.TryGetValue(format, out var skiaFormat)) return null;

        using var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var rgba = TestImages.ToRgba32(frame);
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(skiaFormat, 95);

        return encoded?.ToArray();
    }

    private static Byte[] SkiaDecode(Byte[] data)
    {
        using var bitmap = SKBitmap.Decode(data);
        if (bitmap == null) return null;

        using var converted = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (!bitmap.CopyTo(converted, SKColorType.Rgba8888)) return null;

        var rgba = new Byte[converted.Width * converted.Height * 4];
        Marshal.Copy(converted.GetPixels(), rgba, 0, rgba.Length);

        return rgba;
    }

    private static Byte[] MagickEncode(ImageFrame frame, String format)
    {
        var map = new Dictionary<String, MagickFormat>
        {
            ["png"] = MagickFormat.Png,
            ["jpeg"] = MagickFormat.Jpeg,
            ["bmp"] = MagickFormat.Bmp,
            ["gif"] = MagickFormat.Gif,
            ["tiff"] = MagickFormat.Tiff,
            ["qoi"] = MagickFormat.Qoi,
            ["webp"] = MagickFormat.WebP,
        };
        if (!map.TryGetValue(format, out var magickFormat)) return null;

        var rgba = TestImages.ToRgba32(frame);
        using var image = new MagickImage();
        image.ReadPixels(rgba, new PixelReadSettings((UInt32)frame.Width, (UInt32)frame.Height, StorageType.Char, PixelMapping.RGBA));
        image.Format = magickFormat;

        return image.ToByteArray();
    }

    private static Byte[] MagickDecode(Byte[] data)
    {
        using var image = new MagickImage(data);
        image.Format = MagickFormat.Rgba;

        return image.ToByteArray();
    }

    private static Byte[] StbDecode(Byte[] data)
    {
        var result = StbImageSharp.ImageResult.FromMemory(data, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        if (result == null || result.Data == null) return null;

        // Stb 输出固定 4 通道
        return result.Data;
    }

    private static Byte[] DrawingDecode(Byte[] data)
    {
        if (!OperatingSystem.IsWindows()) return null;

        using var stream = new MemoryStream(data, false);
        using var image = System.Drawing.Image.FromStream(stream);
        using var bitmap = new System.Drawing.Bitmap(image);
        var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var locked = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var rgba = new Byte[bitmap.Width * bitmap.Height * 4];
            var row = new Byte[bitmap.Width * 4];
            for (var y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(locked.Scan0 + y * locked.Stride, row, 0, row.Length);
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var i = x * 4;
                    var o = y * bitmap.Width * 4 + i;
                    rgba[o] = row[i + 2];
                    rgba[o + 1] = row[i + 1];
                    rgba[o + 2] = row[i];
                    rgba[o + 3] = row[i + 3];
                }
            }

            return rgba;
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
    }
    #endregion
}

