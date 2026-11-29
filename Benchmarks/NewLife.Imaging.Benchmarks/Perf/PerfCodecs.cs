using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Pbm;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Tiff.Constants;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using ImageMagick;
using SkiaSharp;

using GdiBitmap = System.Drawing.Bitmap;
using GdiImage = System.Drawing.Image;
using GdiImageFormat = System.Drawing.Imaging.ImageFormat;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiEncoder = System.Drawing.Imaging.Encoder;
using GdiEncoderParameter = System.Drawing.Imaging.EncoderParameter;
using GdiEncoderParameters = System.Drawing.Imaging.EncoderParameters;
using GdiImageCodecInfo = System.Drawing.Imaging.ImageCodecInfo;
using GdiImageLockMode = System.Drawing.Imaging.ImageLockMode;
using GdiRectangle = System.Drawing.Rectangle;

using NlPixelFormat = NewLife.Imaging.PixelFormat;
using NlFrame = NewLife.Imaging.ImageFrame;
using NlTiffCompression = NewLife.Imaging.Codecs.TiffCompression;
using IsTiffCompression = SixLabors.ImageSharp.Formats.Tiff.Constants.TiffCompression;
using SdcbAbstractions = Sdcb.SimdCodecs.Abstractions;
using SdcbFacade = Sdcb.SimdCodecs;
using SdcbJpeg = Sdcb.SimdCodecs.Jpeg;
using SdcbPng = Sdcb.SimdCodecs.Png;
using SdcbWebp = Sdcb.SimdCodecs.Webp;

namespace NewLife.Imaging.Benchmarks;

/// <summary>参与对比的图片类型</summary>
public enum PerfFormat
{
    /// <summary>PNG</summary>
    Png,

    /// <summary>JPEG（质量 90，4:2:0）</summary>
    Jpeg,

    /// <summary>GIF（256 色）</summary>
    Gif,

    /// <summary>BMP（24 位）</summary>
    Bmp,

    /// <summary>WebP 无损</summary>
    WebpLossless,

    /// <summary>WebP 有损（仅竞品支持）</summary>
    WebpLossy,

    /// <summary>TIFF（Deflate）</summary>
    Tiff,

    /// <summary>QOI</summary>
    Qoi,

    /// <summary>PNM（P6 二进制）</summary>
    Pnm,
}

/// <summary>编解码器适配器，所有实现从同一份 RGBA32 像素出发，解码统一到 RGBA32</summary>
public interface IPerfCodec
{
    /// <summary>名称</summary>
    String Name { get; }

    /// <summary>是否支持解码</summary>
    Boolean CanDecode(PerfFormat format);

    /// <summary>是否支持编码</summary>
    Boolean CanEncode(PerfFormat format);

    /// <summary>解码（计时用），返回库的自然输出对象</summary>
    Object Decode(Byte[] data);

    /// <summary>解码为 RGBA32（校验用，不计时）</summary>
    Byte[] DecodeToRgba(Byte[] data);

    /// <summary>准备编码源对象，只执行一次，不计入编码计时</summary>
    void Prepare(PerfImage image);

    /// <summary>编码已准备好的图像（计时用）</summary>
    Byte[] Encode(PerfFormat format);

    /// <summary>释放编码源对象</summary>
    void Release();
}

/// <summary>语料与格式的输入编码，统一由 ImageSharp 生成，避免输入偏向某一方</summary>
public static class PerfInputs
{
    /// <summary>PNG 输入使用的滤波方式，默认自适应；用于隔离反滤波开销</summary>
    public static PngFilterMethod PngFilter { get; set; } = PngFilterMethod.Adaptive;

    /// <summary>PNG 输入使用的压缩级别，默认最优；用于隔离解压开销</summary>
    public static PngCompressionLevel PngCompression { get; set; } = PngCompressionLevel.DefaultCompression;

    /// <summary>用 ImageSharp 把 RGBA32 像素编码为指定格式</summary>
    public static Byte[] Encode(PerfImage image, PerfFormat format)
    {
        using var img = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(image.Rgba, image.Width, image.Height);
        using var ms = new MemoryStream();
        switch (format)
        {
            case PerfFormat.Png:
                img.Save(ms, new PngEncoder { FilterMethod = PngFilter, CompressionLevel = PngCompression });
                break;
            case PerfFormat.Jpeg:
                img.Save(ms, new JpegEncoder { Quality = 90 });
                break;
            case PerfFormat.Gif:
                img.Save(ms, new GifEncoder());
                break;
            case PerfFormat.Bmp:
                img.Save(ms, new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel24 });
                break;
            case PerfFormat.WebpLossless:
                img.Save(ms, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless, Quality = 100 });
                break;
            case PerfFormat.WebpLossy:
                img.Save(ms, new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = 90 });
                break;
            case PerfFormat.Tiff:
                img.Save(ms, new TiffEncoder { Compression = IsTiffCompression.Deflate });
                break;
            case PerfFormat.Qoi:
                img.Save(ms, new QoiEncoder());
                break;
            case PerfFormat.Pnm:
                img.Save(ms, new PbmEncoder { Encoding = PbmEncoding.Binary, ColorType = PbmColorType.Rgb });
                break;
            default:
                throw new NotSupportedException(format.ToString());
        }

        return ms.ToArray();
    }
}

/// <summary>探测可选 GPU 后端，避免把回退到托管的解码误当成 GPU</summary>
public static class GpuProbe
{
    private static readonly Lazy<Boolean> _nvJpeg = new(ProbeNvJpeg);

    /// <summary>nvJPEG 是否真正可用</summary>
    public static Boolean NvJpegAvailable => _nvJpeg.Value;

    /// <summary>OpenCL 加速器是否可用；运行中回退后会变 false</summary>
    public static Boolean OpenClAvailable
    {
        get
        {
            try
            {
                var type = typeof(NlFrame).Assembly.GetType("NewLife.Imaging.Processing.GpuAccelerator", false);
                var property = type?.GetProperty("IsAvailable", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                return property?.GetValue(null) is true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static Boolean ProbeNvJpeg()
    {
        try
        {
            var frame = NlFrame.Create(64, 64, NlPixelFormat.Rgba32);
            for (var y = 0; y < frame.Height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < frame.Width; x++)
                {
                    var i = x * 4;
                    row[i] = (Byte)(x * 4);
                    row[i + 1] = (Byte)(y * 4);
                    row[i + 2] = 128;
                    row[i + 3] = 255;
                }
            }

            var jpeg = new JpegCodec().Encode(frame, 90);
            _ = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = NlPixelFormat.Rgba32, UseGpu = true });

            var type = typeof(NlFrame).Assembly.GetType("NewLife.Imaging.Codecs.NvJpegDecoder", false);
            var field = type?.GetField("_available", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return field?.GetValue(null) is true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>NewLife.Imaging GPU 解码适配器；仅 nvJPEG 可用时参与 JPEG 解码</summary>
public sealed class NewLifeGpuCodec : IPerfCodec
{
    private readonly Byte[] _output = new Byte[8 * 1024 * 1024];

    /// <summary>名称</summary>
    public String Name => "NewLife(GPU)";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => format == PerfFormat.Jpeg && GpuProbe.NvJpegAvailable;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => false;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => ImageCodecs.Decode(data, new ImageDecodeOptions { Format = NlPixelFormat.Rgba32, UseGpu = true, OutputBuffer = _output });

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data) => NewLifeCodec.CopyRows(ImageCodecs.Decode(data, new ImageDecodeOptions { Format = NlPixelFormat.Rgba32, UseGpu = true }));

    /// <summary>GPU 适配器不参与编码</summary>
    public void Prepare(PerfImage image) { }

    /// <summary>GPU 适配器不参与编码</summary>
    public Byte[] Encode(PerfFormat format) => throw new NotSupportedException("GPU 适配器仅用于 JPEG 解码");

    /// <summary>释放</summary>
    public void Release() { }
}

/// <summary>NewLife.Imaging 适配器</summary>
public sealed class NewLifeCodec : IPerfCodec
{
    private NlFrame _frame;
    // 复用输出缓冲，模拟池化输出；足够放下 1024×1024 RGBA 等语料
    private readonly Byte[] _output = new Byte[8 * 1024 * 1024];

    /// <summary>名称</summary>
    public String Name => "NewLife(CPU)";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => true;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => true;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => ImageCodecs.Decode(data, new ImageDecodeOptions { Format = NlPixelFormat.Rgba32, OutputBuffer = _output });

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data) => CopyRows(ImageCodecs.Decode(data, NlPixelFormat.Rgba32));

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image)
    {
        var frame = NlFrame.Create(image.Width, image.Height, NlPixelFormat.Rgba32);
        var rowBytes = image.Width * 4;
        for (var y = 0; y < image.Height; y++)
            image.Rgba.AsSpan(y * rowBytes, rowBytes).CopyTo(frame.GetRowSpan(y));

        _frame = frame;
    }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        var name = format switch
        {
            PerfFormat.Png => "png",
            PerfFormat.Jpeg => "jpeg",
            PerfFormat.Gif => "gif",
            PerfFormat.Bmp => "bmp",
            PerfFormat.WebpLossless => "webp",
            PerfFormat.WebpLossy => "webp",
            PerfFormat.Tiff => "tiff",
            PerfFormat.Qoi => "qoi",
            PerfFormat.Pnm => "pnm",
            _ => throw new NotSupportedException(format.ToString()),
        };
        ImageEncodeOptions options = format switch
        {
            PerfFormat.Jpeg => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 },
            PerfFormat.Tiff => new TiffEncodeOptions { Compression = NlTiffCompression.Deflate },
            PerfFormat.WebpLossy => new WebpEncodeOptions { Lossless = false, Quality = 90 },
            _ => null,
        };

        return ImageCodecs.Encode(_frame, name, options);
    }

    /// <summary>释放</summary>
    public void Release() => _frame = null;

    internal static Byte[] CopyRows(NlFrame frame)
    {
        var rgba = new Byte[frame.Width * frame.Height * 4];
        var rowBytes = frame.Width * 4;
        for (var y = 0; y < frame.Height; y++)
            frame.GetRowSpan(y).CopyTo(rgba.AsSpan(y * rowBytes));

        return rgba;
    }
}

/// <summary>ImageSharp 3.1.12 适配器</summary>
public sealed class ImageSharpCodec : IPerfCodec
{
    private SixLabors.ImageSharp.Image<Rgba32> _image;

    /// <summary>名称</summary>
    public String Name => "ImageSharp";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => true;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => true;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => SixLabors.ImageSharp.Image.Load<Rgba32>(data);

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data)
    {
        using var img = SixLabors.ImageSharp.Image.Load<Rgba32>(data);
        var rgba = new Byte[img.Width * img.Height * 4];
        img.CopyPixelDataTo(rgba);
        return rgba;
    }

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image) => _image = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(image.Rgba, image.Width, image.Height);

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        using var ms = new MemoryStream();
        SixLabors.ImageSharp.Formats.IImageEncoder encoder = format switch
        {
            PerfFormat.Png => new PngEncoder(),
            PerfFormat.Jpeg => new JpegEncoder { Quality = 90 },
            PerfFormat.Gif => new GifEncoder(),
            PerfFormat.Bmp => new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel24 },
            PerfFormat.WebpLossless => new WebpEncoder { FileFormat = WebpFileFormatType.Lossless, Quality = 100 },
            PerfFormat.WebpLossy => new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = 90 },
            PerfFormat.Tiff => new TiffEncoder { Compression = IsTiffCompression.Deflate },
            PerfFormat.Qoi => new QoiEncoder(),
            PerfFormat.Pnm => new PbmEncoder { Encoding = PbmEncoding.Binary, ColorType = PbmColorType.Rgb },
            _ => throw new NotSupportedException(format.ToString()),
        };
        _image.Save(ms, encoder);
        return ms.ToArray();
    }

    /// <summary>释放</summary>
    public void Release()
    {
        _image?.Dispose();
        _image = null;
    }
}

/// <summary>Sdcb.SimdCodecs 2.1.0 适配器（纯托管）</summary>
public sealed class SdcbCodec : IPerfCodec
{
    private Byte[] _rgba;
    private Int32 _width;
    private Int32 _height;

    /// <summary>名称</summary>
    public String Name => "Sdcb";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => true;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => true;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => SdcbFacade.ImageCodecs.Decode(data, SdcbAbstractions.PixelFormat.Rgba32);

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data)
    {
        using var buffer = SdcbFacade.ImageCodecs.Decode(data, SdcbAbstractions.PixelFormat.Rgba32);
        var rgba = new Byte[buffer.Width * buffer.Height * 4];
        var rowBytes = buffer.Width * 4;
        for (var y = 0; y < buffer.Height; y++)
            buffer.Pixels.Slice(y * buffer.Stride, rowBytes).CopyTo(rgba.AsSpan(y * rowBytes));

        return rgba;
    }

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image)
    {
        _rgba = image.Rgba;
        _width = image.Width;
        _height = image.Height;
    }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        var (imageFormat, options) = format switch
        {
            PerfFormat.Png => (SdcbAbstractions.ImageFormat.Png, (SdcbAbstractions.EncodeOptions)new SdcbPng.PngWriteOptions { CompressionLevel = System.IO.Compression.CompressionLevel.Optimal }),
            PerfFormat.Jpeg => (SdcbAbstractions.ImageFormat.Jpeg, new SdcbJpeg.JpegEncodeOptions { Quality = 90 }),
            PerfFormat.Gif => (SdcbAbstractions.ImageFormat.Gif, null),
            PerfFormat.Bmp => (SdcbAbstractions.ImageFormat.Bmp, null),
            PerfFormat.WebpLossless => (SdcbAbstractions.ImageFormat.Webp, new SdcbWebp.WebpLosslessEncodeOptions()),
            PerfFormat.WebpLossy => (SdcbAbstractions.ImageFormat.Webp, new SdcbWebp.WebpLossyEncodeOptions { Quality = 90 }),
            PerfFormat.Tiff => (SdcbAbstractions.ImageFormat.Tiff, null),
            PerfFormat.Qoi => (SdcbAbstractions.ImageFormat.Qoi, null),
            PerfFormat.Pnm => (SdcbAbstractions.ImageFormat.Pnm, null),
            _ => throw new NotSupportedException(format.ToString()),
        };

        using var ms = new MemoryStream();
        SdcbFacade.ImageCodecs.Encode(_rgba, _width, _height, SdcbAbstractions.PixelFormat.Rgba32, imageFormat, ms, _width * 4, options);
        return ms.ToArray();
    }

    /// <summary>释放</summary>
    public void Release() => _rgba = null;
}

/// <summary>SkiaSharp 3.119.4 适配器（原生 Skia）</summary>
public sealed class SkiaCodec : IPerfCodec
{
    private SKImage _image;

    /// <summary>名称</summary>
    public String Name => "Skia";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => format is PerfFormat.Png or PerfFormat.Jpeg or PerfFormat.Gif or PerfFormat.Bmp or PerfFormat.WebpLossless or PerfFormat.WebpLossy;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => format is PerfFormat.Png or PerfFormat.Jpeg or PerfFormat.WebpLossless or PerfFormat.WebpLossy;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => SKBitmap.Decode(data);

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data)
    {
        using var bitmap = SKBitmap.Decode(data);
        using var pixmap = bitmap.PeekPixels();
        var src = pixmap.GetPixelSpan();
        var swap = bitmap.ColorType == SKColorType.Bgra8888;
        var premul = bitmap.AlphaType == SKAlphaType.Premul;
        var rgba = new Byte[src.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            var r = swap ? src[i + 2] : src[i];
            var g = src[i + 1];
            var b = swap ? src[i] : src[i + 2];
            var a = src[i + 3];
            if (premul && a is > 0 and < 255)
            {
                // 预乘 Alpha 反算为直通值，便于与其它解码器逐像素比较
                r = (Byte)Math.Min(255, r * 255 / a);
                g = (Byte)Math.Min(255, g * 255 / a);
                b = (Byte)Math.Min(255, b * 255 / a);
            }

            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        return rgba;
    }

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        Marshal.Copy(image.Rgba, 0, bitmap.GetPixels(), image.Rgba.Length);
        _image = SKImage.FromBitmap(bitmap);
        bitmap.Dispose();
    }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        var (encoded, quality) = format switch
        {
            PerfFormat.Png => (SKEncodedImageFormat.Png, 100),
            PerfFormat.Jpeg => (SKEncodedImageFormat.Jpeg, 90),
            PerfFormat.WebpLossless => (SKEncodedImageFormat.Webp, 100),
            PerfFormat.WebpLossy => (SKEncodedImageFormat.Webp, 90),
            _ => throw new NotSupportedException(format.ToString()),
        };
        using var data = _image.Encode(encoded, quality);
        return data.ToArray();
    }

    /// <summary>释放</summary>
    public void Release()
    {
        _image?.Dispose();
        _image = null;
    }
}

/// <summary>Magick.NET 15.1.1 适配器（原生 ImageMagick，C/C++）</summary>
public sealed class MagickCodec : IPerfCodec
{
    private MagickImage _image;

    /// <summary>名称</summary>
    public String Name => "Magick";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => true;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => true;

    /// <summary>解码（计时用）</summary>
    public Object Decode(Byte[] data) => new MagickImage(data);

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data)
    {
        using var image = new MagickImage(data);

        return image.ToByteArray(MagickFormat.Rgba);
    }

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image) =>
        _image = new MagickImage(image.Rgba, new PixelReadSettings((UInt32)image.Width, (UInt32)image.Height, StorageType.Char, PixelMapping.RGBA));

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        _image.Format = format switch
        {
            PerfFormat.Png => MagickFormat.Png,
            PerfFormat.Jpeg => MagickFormat.Jpeg,
            PerfFormat.Gif => MagickFormat.Gif,
            PerfFormat.Bmp => MagickFormat.Bmp3,
            PerfFormat.WebpLossless or PerfFormat.WebpLossy => MagickFormat.WebP,
            PerfFormat.Tiff => MagickFormat.Tiff,
            PerfFormat.Qoi => MagickFormat.Qoi,
            PerfFormat.Pnm => MagickFormat.Pnm,
            _ => throw new NotSupportedException(format.ToString()),
        };
        _image.Quality = 90;
        _image.Settings.SetDefine(MagickFormat.WebP, "lossless", format == PerfFormat.WebpLossless);

        return _image.ToByteArray();
    }

    /// <summary>释放</summary>
    public void Release()
    {
        _image?.Dispose();
        _image = null;
    }
}

/// <summary>StbImageSharp 2.30.16 适配器（纯托管，仅解码）</summary>
public sealed class StbCodec : IPerfCodec
{
    /// <summary>名称</summary>
    public String Name => "Stb";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => format is PerfFormat.Png or PerfFormat.Jpeg or PerfFormat.Gif or PerfFormat.Bmp;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => false;

    /// <summary>解码</summary>
    public Object Decode(Byte[] data) => StbImageSharp.ImageResult.FromMemory(data, StbImageSharp.ColorComponents.RedGreenBlueAlpha);

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data) => (Decode(data) as StbImageSharp.ImageResult)?.Data;

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image) { }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format) => throw new NotSupportedException(format.ToString());

    /// <summary>释放</summary>
    public void Release() { }
}


/// <summary>System.Drawing（GDI+，Windows 原生）适配器，只覆盖 GDI+ 支持的位图格式</summary>
public sealed class DrawingCodec : IPerfCodec
{
    private GdiBitmap _bitmap;

    /// <summary>名称</summary>
    public String Name => "Drawing";

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => format is PerfFormat.Png or PerfFormat.Jpeg or PerfFormat.Gif or PerfFormat.Bmp or PerfFormat.Tiff;

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => format is PerfFormat.Png or PerfFormat.Jpeg or PerfFormat.Gif or PerfFormat.Bmp or PerfFormat.Tiff;

    /// <summary>解码；GDI+ 要求流在图像生命周期内保持打开，这里克隆成独立位图</summary>
    public Object Decode(Byte[] data)
    {
        using var stream = new MemoryStream(data, false);
        using var image = GdiImage.FromStream(stream);

        return new GdiBitmap(image);
    }

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data)
    {
        using var bitmap = (GdiBitmap)Decode(data);

        return ReadPixels(bitmap);
    }

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image)
    {
        var bitmap = new GdiBitmap(image.Width, image.Height, GdiPixelFormat.Format32bppArgb);
        var rect = new GdiRectangle(0, 0, image.Width, image.Height);
        var locked = bitmap.LockBits(rect, GdiImageLockMode.WriteOnly, GdiPixelFormat.Format32bppArgb);
        try
        {
            // GDI+ 的 32bppArgb 在内存里是 BGRA 序
            var row = new Byte[image.Width * 4];
            for (var y = 0; y < image.Height; y++)
            {
                var source = y * image.Width * 4;
                for (var x = 0; x < image.Width; x++)
                {
                    var i = source + x * 4;
                    var o = x * 4;
                    row[o] = image.Rgba[i + 2];
                    row[o + 1] = image.Rgba[i + 1];
                    row[o + 2] = image.Rgba[i];
                    row[o + 3] = image.Rgba[i + 3];
                }

                Marshal.Copy(row, 0, locked.Scan0 + y * locked.Stride, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }

        _bitmap = bitmap;
    }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format)
    {
        using var stream = new MemoryStream();
        switch (format)
        {
            case PerfFormat.Png:
                _bitmap.Save(stream, GdiImageFormat.Png);
                break;
            case PerfFormat.Jpeg:
                // 与其他库对齐，质量 90
                var encoder = GetEncoder(GdiImageFormat.Jpeg);
                using (var parameters = new GdiEncoderParameters(1))
                {
                    parameters.Param[0] = new GdiEncoderParameter(GdiEncoder.Quality, 90L);
                    _bitmap.Save(stream, encoder, parameters);
                }
                break;
            case PerfFormat.Bmp:
                _bitmap.Save(stream, GdiImageFormat.Bmp);
                break;
            case PerfFormat.Gif:
                _bitmap.Save(stream, GdiImageFormat.Gif);
                break;
            case PerfFormat.Tiff:
                _bitmap.Save(stream, GdiImageFormat.Tiff);
                break;
            default:
                throw new NotSupportedException(format.ToString());
        }

        return stream.ToArray();
    }

    /// <summary>释放编码源对象</summary>
    public void Release()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private static Byte[] ReadPixels(GdiBitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var rgba = new Byte[width * height * 4];
        var rect = new GdiRectangle(0, 0, width, height);
        var locked = bitmap.LockBits(rect, GdiImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
        try
        {
            var row = new Byte[width * 4];
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(locked.Scan0 + y * locked.Stride, row, 0, row.Length);
                var offset = y * width * 4;
                for (var x = 0; x < width; x++)
                {
                    var i = x * 4;
                    var o = offset + i;
                    rgba[o] = row[i + 2];
                    rgba[o + 1] = row[i + 1];
                    rgba[o + 2] = row[i];
                    rgba[o + 3] = row[i + 3];
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }

        return rgba;
    }

    private static GdiImageCodecInfo GetEncoder(GdiImageFormat format)
    {
        foreach (var codec in GdiImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == format.Guid) return codec;
        }

        return null;
    }
}
