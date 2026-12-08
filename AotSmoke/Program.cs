using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Native;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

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

// 主包内自研 HEIC 编码器必须能在 AOT 下运行（解码由系统库承接，不计入 AOT 冒烟）
Check("HEIC 编码", () =>
{
    var data = new HeicEncoder().Encode(frame, new HeicEncodeOptions { Quality = 80 });
    if (data.Length < 32) throw new InvalidOperationException("HEIC 输出过短");
    if (!data.AsSpan(4, 4).SequenceEqual("ftyp"u8)) throw new InvalidOperationException("HEIC 缺少 ftyp");
});

var icon = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
icon.GetPixelSpan().Fill(128);
Check("ICO", () => RoundTrip(new IcoCodec(), icon, true));

// 主包内置 JBIG2 解码必须能在 AOT 下运行
Check("JBIG2", () =>
{
    var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "jbig2-s.jb2"));
    var decoded = new Jbig2Codec().Decode(data);
    if (decoded.Width <= 0 || decoded.Height <= 0) throw new InvalidOperationException("jbig2 decode");
});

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

Check("Rendering", () =>
{
    var target = ImageFrame.Create(32, 24, PixelFormat.Rgba32);
    var canvas = new RenderCanvas(target);
    canvas.Clear(ImageColor.White);

    canvas.Save();
    canvas.Translate(4, 4);
    canvas.ClipRect(new ImageRectF(0, 0, 20, 12));
    var path = new ImagePath();
    path.AddEllipse(8, 6, 6, 4);
    canvas.DrawPath(path, new RenderPaint
    {
        Shader = new LinearGradientShader(
            new ImagePointF(0, 0),
            new ImagePointF(20, 0),
            [new(0, ImageColor.Red), new(1, ImageColor.Blue)]),
        Style = RenderPaintStyle.FillAndStroke,
        StrokeWidth = 1.5f,
        StrokeJoin = RenderLineJoin.Round,
        BlendMode = RenderBlendMode.SourceOver,
    });
    canvas.Restore();

    canvas.DrawLine(0, 23, 31, 23, new RenderPaint
    {
        Color = ImageColor.Black,
        Style = RenderPaintStyle.Stroke,
        StrokeWidth = 1,
        StrokeCap = RenderLineCap.Round,
    });
    canvas.FillRect(2, 2, 8, 6, new RenderPaint
    {
        Color = ImageColor.FromArgb(128, 0, 255, 0),
        BlendMode = RenderBlendMode.Multiply,
    });

    if (canvas.Target.Format != PixelFormat.Rgba32 || target.Width != 32) throw new InvalidOperationException("canvas");

    // 脏区登记必须覆盖刚绘制的矩形，重置后为空
    var dirty = canvas.DirtyRegion;
    dirty.Union(dirty);
    if (dirty.IsEmpty || dirty.Left > 2 || dirty.Top > 2 || dirty.Right < 10 || dirty.Bottom < 8) throw new InvalidOperationException("dirty");
    canvas.ResetDirty();
    if (!canvas.DirtyRegion.IsEmpty) throw new InvalidOperationException("resetDirty");

    using var stream = new MemoryStream();
    using (var writer = new GifRenderWriter(stream, 32, 24))
    {
        writer.AddFrame(target, 50);
    }
    if (stream.Length == 0) throw new InvalidOperationException("animation");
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

Check("NativeCodecs", () =>
{
    // 状态查询与注册入口必须在 AOT 下可用；装库时顺带跑一条往返
    var status = NativeCodecs.GetStatus();
    if (status.Count != 8) throw new InvalidOperationException($"status count {status.Count}");

    _ = NativeCodecs.RegisterNative(new NativeRegisterOptions { PreferNative = false });
    if (TurboJpegEncoder.IsAvailable) RoundTripPair(new TurboJpegEncoder(), new TurboJpegDecoder(), frame, false);
    if (LibPngEncoder.IsAvailable) RoundTripPair(new LibPngEncoder(), new LibPngDecoder(), frame, true);
    if (LibWebPEncoder.IsAvailable) RoundTripPair(new LibWebPEncoder(), new LibWebPDecoder(), frame, true);
    if (LibTiffEncoder.IsAvailable) RoundTripPair(new LibTiffEncoder(), new LibTiffDecoder(), frame, true);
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