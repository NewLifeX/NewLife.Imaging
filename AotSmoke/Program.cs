using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Processing;

// AOT 冒烟：覆盖全部内置编解码、处理、绘制与内存来源。
// 所有路径都必须无反射、无动态代码，NativeAOT 发布后才能正常运行。

var frame = ImageFrame.Create(32, 24, PixelFormat.Rgba32);
for (var y = 0; y < frame.Height; y++)
{
    var row = frame.GetRowSpan(y);
    for (var x = 0; x < frame.Width; x++)
    {
        var offset = x * 4;
        row[offset] = (Byte)(x * 8);
        row[offset + 1] = (Byte)(y * 10);
        row[offset + 2] = (Byte)((x + y) * 4);
        row[offset + 3] = 255;
    }
}

var failures = 0;
Check("PNG", () => RoundTrip(new PngCodec(), frame, true));
Check("JPEG", () => RoundTrip(new JpegCodec(), frame, false));
Check("GIF", () => RoundTrip(new GifCodec(), frame, false));
Check("BMP", () => RoundTrip(new BmpCodec(), frame, true));
Check("TIFF", () => RoundTrip(new TiffCodec(), frame, true));
Check("WebP", () => RoundTrip(new WebPCodec(), frame, true));
Check("QOI", () => RoundTrip(new QoiCodec(), frame, true));
Check("PNM", () => RoundTrip(new PnmCodec(), frame, true));

// net10.0 纯托管重型 codec：编码/解码与容器解析都必须能在 AOT 下运行
Check("HEIC", () => RoundTripPair(new HeicEncoder(), new HeifDecoder(), frame, false));
Check("AVIF", () => RoundTrip(new AvifCodec(), frame, false));
Check("JPEG XL", () => RoundTrip(new JpegXlCodec(), frame, true, new JxlEncodeOptions { Lossless = true, Effort = 1 }));
Check("JPEG XL 动画", () =>
{
    var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "libjxl-cropped-traffic-light.jxl"));
    using var reader = new JpegXlCodec().OpenFrames(data);
    if (reader.FrameCount != 4) throw new InvalidOperationException("JXL frame count");
    var decoded = reader.DecodeFrame(2);
    if (decoded.Width != 50 || decoded.Height != 80) throw new InvalidOperationException("JXL animation size");
});
Check("JBIG2", () =>
{
    var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "text-page.jb2"));
    var decoded = new Jbig2Decoder().Decode(data);
    if (decoded.Width < 1000 || decoded.Height < 1000) throw new InvalidOperationException("JBIG2 size");
});
Check("JPEG 2000", () =>
{
    var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "openjpeg-odd.jp2"));
    var decoded = new Jpeg2000Decoder().Decode(data);
    if (decoded.Width != 17 || decoded.Height != 9) throw new InvalidOperationException("JP2 size");
});

var icon = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
icon.GetPixelSpan().Fill(128);
Check("ICO", () => RoundTrip(new IcoCodec(), icon, true));

Check("Processing", () =>
{
    var resized = ImageProcessor.Resize(frame, 16, 12);
    if (resized.Width != 16 || resized.Height != 12) throw new InvalidOperationException("resize");

    var gray = ImageProcessor.ToGrayscale(frame);
    if (gray.Format != PixelFormat.Gray8) throw new InvalidOperationException("grayscale");

    var blurred = ImageProcessor.Blur(frame, 1);
    if (blurred.Width != frame.Width) throw new InvalidOperationException("blur");
});

Check("Drawing", () =>
{
    var canvas = new ImageCanvas(ImageFrame.Create(32, 24, PixelFormat.Rgba32));
    canvas.Clear(ImageColor.Black);
    canvas.FillRectangle(2, 2, 12, 8, ImageColor.Red);
    canvas.DrawLine(0, 0, 31, 23, ImageColor.Green);
    canvas.DrawText("A1", 2, 14, ImageColor.White, 1);
    if (canvas.GetPixel(4, 4).R < 200) throw new InvalidOperationException("fill");
    if (canvas.GetPixel(0, 0).G < 200) throw new InvalidOperationException("line");
});

Check("Memory", () =>
{
    using var lease = ImageMemory.RentFrame(4, 4, PixelFormat.Rgba32);
    lease.Frame.Data.Span[0] = 1;
    if (lease.Frame.Data.Length != 64) throw new InvalidOperationException("pooled length");

    using var native = ImageMemory.AllocateNative(64);
    var nativeFrame = new ImageFrame(4, 4, PixelFormat.Rgba32, 0, native.Memory);
    nativeFrame.Data.Span[63] = 2;
    if (nativeFrame.Data.Span[63] != 2) throw new InvalidOperationException("native access");
});

// 新增能力同样要能在 AOT 下加载：TTF 字形走纯托管解析，系统 libheif 走 NativeLibrary 探测
Check("Fonts", () =>
{
    try
    {
        TrueTypeFont.Load([1, 2, 3]);
        throw new InvalidOperationException("invalid data accepted");
    }
    catch (InvalidDataException)
    {
    }
});

Check("LibHeif", () =>
{
    // 未安装 libheif 时返回 false，安装后返回 true；两种结果都必须可执行
    _ = LibHeifCodec.IsAvailable;
    _ = LibHeifCodec.LibraryVersion;
});

Console.WriteLine($"AOT smoke failures={failures}");
return failures == 0 ? 0 : 1;

void Check(String name, Action action)
{
    try
    {
        action();
        Console.WriteLine($"[通过] {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"[失败] {name}: {ex.GetType().Name}: {ex.Message}");
    }
}

static void RoundTrip(IImageCodecInfo info, ImageFrame source, Boolean lossless, ImageEncodeOptions options = null)
{
    if (info is not IImageEncoder encoder || info is not IImageDecoder decoder)
        throw new InvalidOperationException("codec role missing");

    RoundTripPair(encoder, decoder, source, lossless, options);
}

static void RoundTripPair(IImageEncoder encoder, IImageDecoder decoder, ImageFrame source, Boolean lossless, ImageEncodeOptions options = null)
{
    var data = encoder.Encode(source, options);
    var decoded = decoder.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
    if (decoded.Width != source.Width || decoded.Height != source.Height)
        throw new InvalidOperationException($"size {decoded.Width}x{decoded.Height}");

    if (!lossless) return;
    if (!source.GetPixelSpan().SequenceEqual(decoded.GetPixelSpan()))
        throw new InvalidOperationException("pixel mismatch");
}