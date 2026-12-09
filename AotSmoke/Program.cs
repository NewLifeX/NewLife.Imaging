using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;
using NewLife.Imaging.Native;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

#if WINDOWS
using NewLife.Imaging.Interop;

// 依赖系统组件（WIC、libheif 等）的编解码器不参与纯托管格式矩阵
String[] systemCodecs = ["WindowsImagingCodec"];
#else
String[] systemCodecs = [];
#endif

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

// 格式矩阵：注册表里所有内置纯托管编解码器都必须能被构造与调用，AOT 下不允许因裁剪而丢失。
// 系统/原生实现（WIC、libheif、libjxl 等）依赖外部组件，按各自专项检查处理，不参与往返。
Check("CodecMatrix", () =>
{
    var codecs = ImageCodecs.Codecs;
    if (codecs.Count < 20) throw new InvalidOperationException($"codec count {codecs.Count}");

    var managed = codecs.Where(e => e.GetType().Assembly == typeof(PngCodec).Assembly && !systemCodecs.Contains(e.GetType().Name)).ToArray();
    if (managed.Length < 14) throw new InvalidOperationException($"managed count {managed.Length}");

    // 纯托管编码器输出必须可被同族解码器识别（EXR/PFM 等单角色格式跳过）
    foreach (var codec in managed)
    {
        if (codec is not IImageEncoder encoder || codec is not IImageDecoder decoder) continue;

        var data = encoder.Encode(frame, new ImageEncodeOptions());
        if (data.Length == 0) throw new InvalidOperationException($"{codec.Name} empty");
        _ = ImageCodecs.TryReadInfo(data, out _);
        if (!decoder.CanDecode(data)) throw new InvalidOperationException($"{codec.Name} detect");
    }
});

// 门面闭环：自动识别 + 文件读写路径同样不能含反射
Check("Facade", () =>
{
    var png = new PngCodec().Encode(frame, null);
    var detected = ImageCodecs.FindByData(png);
    if (detected == null) throw new InvalidOperationException("detect png");

    var decoded = ImageCodecs.Decode(png);
    if (decoded.Width != frame.Width) throw new InvalidOperationException("decode png");

    if (!ImageCodecs.TryReadInfo(png, out var info) || info.Width != frame.Width) throw new InvalidOperationException("read info");

    var path = Path.Combine(Path.GetTempPath(), $"aotsmoke-{Guid.NewGuid():N}.png");
    try
    {
        ImageFile.Save(frame, path);
        var loaded = ImageFile.Load(path);
        if (loaded.Width != frame.Width) throw new InvalidOperationException("file load");
        if (ImageFile.GetInfo(path) == null) throw new InvalidOperationException("file info");
    }
    finally
    {
        File.Delete(path);
    }
});

Check("Gpu", () =>
{
    // GPU 可用性探测与卷积回退路径必须能在 AOT 下执行，不能依赖反射或动态代码
    var result = ImageProcessor.Convolve(frame, [0d, -1d, 0d, -1d, 4d, -1d, 0d, -1d, 0d], 3);
    if (result.Width != frame.Width || result.Height != frame.Height) throw new InvalidOperationException("gpu fallback");
});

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

// 字体提供器在 AOT 下必须可加载：目录扫描、族名匹配与位图字形绘制都不能依赖反射
Check("FontProvider", () =>
{
    var provider = new FontProvider([Path.GetTempPath()], false);
    if (provider.HasFonts) throw new InvalidOperationException("unexpected fonts in temp");

    if (provider.FindFont("Arial") != null && !provider.IncludeSystemFonts)
        throw new InvalidOperationException("system fonts leaked");

    // 系统字体目录可用时，按字形覆盖度挑选并绘制；不可用时返回 null，同样必须可执行
    var system = FontProvider.CreateDefault();
    var font = system.GetFont(null, 18, "Hello");
    if (font == null) return;

    if (font.GetGlyphIndex('H') <= 0) throw new InvalidOperationException("glyph index");
    if (font.GetAdvance(font.GetGlyphIndex('H')) <= 0) throw new InvalidOperationException("advance");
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

#if WINDOWS
// Windows 目标框架专属：WIC 系统图像管线与 SoftwareBitmap 互转同样必须无反射
Check("WindowsImaging", () =>
{
    if (!WindowsImagingCodec.IsSupported) return;

    var codec = WindowsImagingCodec.Create("png");
    if (codec == null) throw new InvalidOperationException("wic png");
    TryRoundTrip(codec);

    TrySoftwareBitmap();
});

// WinRT 投影默认依赖内置 COM 互操作；NativeAOT 若关闭该开关，调用必须抛出可预期的异常而不是崩溃
static void TryRoundTrip(IImageCodecInfo info)
{
    if (info is not IImageEncoder encoder || info is not IImageDecoder decoder) throw new InvalidOperationException("codec role missing");

    try
    {
        RoundTripPair(encoder, decoder, ImageFrame.Create(8, 8, PixelFormat.Rgba32), false);
    }
    catch (PlatformNotSupportedException)
    {
    }
    catch (NotSupportedException)
    {
    }
}

static void TrySoftwareBitmap()
{
    try
    {
        var source = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
        using var bitmap = SoftwareBitmapInterop.ToSoftwareBitmap(source);
        var back = SoftwareBitmapInterop.ToImageFrame(bitmap);
        if (back.Width != source.Width) throw new InvalidOperationException("software bitmap");
    }
    catch (PlatformNotSupportedException)
    {
    }
    catch (NotSupportedException)
    {
    }
}
#endif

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
