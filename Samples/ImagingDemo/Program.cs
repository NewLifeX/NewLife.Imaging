using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;

// 创建一个 8x4 的 RGBA 图像帧，并逐行写入渐变像素
var frame = ImageFrame.Create(8, 4, PixelFormat.Rgba32);
for (var y = 0; y < frame.Height; y++)
{
    var row = frame.GetRowSpan(y);
    for (var x = 0; x < frame.Width; x++)
    {
        var offset = x * 4;
        row[offset] = (Byte)(x * 32);
        row[offset + 1] = (Byte)(y * 64);
        row[offset + 2] = 128;
        row[offset + 3] = 255;
    }
}

var info = ImageInfo.From(frame);
Console.WriteLine($"ImageInfo: {info}");

// 编码为 PNG 并读回文件头
var png = new PngCodec().Encode(frame);
Console.WriteLine($"PNG: {png.Length} bytes, {ImageCodecs.DetectFormat(png)}");
if (ImageCodecs.TryReadInfo(png, out var fileInfo)) Console.WriteLine($"FileInfo: {fileInfo}");

// 解码 PNG，并演示按行访问
var decoded = ImageCodecs.Decode(png, PixelFormat.Rgba32);
var rowSpan = decoded.GetRowSpan(2);
Console.WriteLine($"Decoded: {decoded.Width}x{decoded.Height}, Row 2 first pixel R={rowSpan[0]}, G={rowSpan[1]}, B={rowSpan[2]}, A={rowSpan[3]}");

// 编码为 JPEG 并解码
var jpeg = new JpegCodec().Encode(frame, 90);
var jpegFrame = ImageCodecs.Decode(jpeg);
Console.WriteLine($"JPEG: {jpeg.Length} bytes, decoded {jpegFrame.Width}x{jpegFrame.Height}");

// ---- 合成：封面图（拼版 + 标题栏 + 水印）与增量重绘 ----
var output = Path.GetFullPath("Samples/ImagingDemo/output");
Directory.CreateDirectory(output);

var cover = new CompositionDocument(640, 400) { Background = ImageColor.FromRgb(24, 28, 36) };
cover.Add(new CompositionLayer { Name = "Banner", Image = Frame(640, 90, ImageColor.FromRgb(38, 132, 255)), Y = 310 });
cover.Add(new CompositionLayer { Name = "Hero", Image = Gradient(560, 240), X = 40, Y = 40 });
var coverFrame = cover.Render();
File.WriteAllBytes(Path.Combine(output, "cover.png"), ImageCodecs.Encode(coverFrame, "png"));
Console.WriteLine($"Cover: {coverFrame.Width}x{coverFrame.Height} -> cover.png");

// 增量重绘：挪动 Hero 后只重绘变化区域，结果与整幅重绘逐像素一致
var hero = cover.Find("Hero");
hero.X = 60;
hero.Y = 60;
var dirty = cover.RenderIncremental(coverFrame);
var full = cover.Render();
Console.WriteLine($"Incremental dirty={dirty.X},{dirty.Y} {dirty.Width}x{dirty.Height}, same={full.ToArray().AsSpan().SequenceEqual(coverFrame.ToArray())}");

// ---- 拼版：三列网格 ----
var collage = new CollageBuilder(900, 300, columns: 3) { Padding = 8, Spacing = 8, Background = ImageColor.White };
collage.Add(Gradient(200, 120));
collage.Add(Frame(200, 120, ImageColor.FromRgb(230, 120, 60)));
collage.Add(Frame(200, 120, ImageColor.FromRgb(80, 200, 120)));
File.WriteAllBytes(Path.Combine(output, "collage.png"), ImageCodecs.Encode(collage.Build(), "png"));
Console.WriteLine("Collage -> collage.png");

// ---- 水印：平铺图片水印 ----
var mark = Frame(24, 24, ImageColor.FromArgb(120, 255, 255, 255));
var marked = WatermarkBuilder.WithImage(mark)
    .At(WatermarkPosition.Tile)
    .WithMargin(12)
    .WithOpacity(0.35f)
    .Apply(coverFrame);
File.WriteAllBytes(Path.Combine(output, "watermark.png"), ImageCodecs.Encode(marked, "png"));
Console.WriteLine("Watermark -> watermark.png");

// ---- 处理管线：文本 DSL 与 builder 等价 ----
var source = Gradient(320, 240);
var byText = ProcessPipeline.Parse("resize:160x120|crop:20,20,120,80|grayscale|sharpen").Execute(source);
var byBuilder = new ProcessPipeline()
    .Resize(160, 120)
    .Crop(20, 20, 120, 80)
    .Grayscale()
    .Sharpen()
    .Execute(source);
File.WriteAllBytes(Path.Combine(output, "pipeline.png"), ImageCodecs.Encode(byText, "png"));
Console.WriteLine($"Pipeline: text={byText.Width}x{byText.Height}, builder equal={byText.ToArray().AsSpan().SequenceEqual(byBuilder.ToArray())}");

// ---- 动画：关键帧移动，导出 GIF ----
var timeline = new CompositionTimeline(240, 160) { Duration = 1000, Fps = 8, Background = ImageColor.FromRgb(20, 20, 20) };
var moving = timeline.Add(Frame(48, 48, ImageColor.FromRgb(255, 200, 0)));
moving.AddKeyframe(new CompositionKeyframe { Time = 0, X = 0, Y = 56, Opacity = 0.2f });
moving.AddKeyframe(new CompositionKeyframe { Time = 500, X = 96, Y = 20, Opacity = 1 });
moving.AddKeyframe(new CompositionKeyframe { Time = 1000, X = 192, Y = 56, Opacity = 0.2f });
File.WriteAllBytes(Path.Combine(output, "timeline.gif"), timeline.Encode("gif"));
Console.WriteLine($"Timeline: {timeline.GetFrameCount()} frames -> timeline.gif");

// ---- 瓦片：构建金字塔并按区域取视图 ----
var pyramid = new TilePyramid(Gradient(1024, 768), tileSize: 256, minSize: 64);
var tile = pyramid.GetTile(1, 1, 1);
var region = pyramid.RenderRegion(512, 384, 256, 192, 128, 96);
Console.WriteLine($"Tiles: levels={pyramid.LevelCount}, level1 tile={tile.Width}x{tile.Height}, region={region.Width}x{region.Height}");

// ---- 批量封面：原图 → 统一封面 + 缩略图 + 索引 JSON ----
var sources = new List<(String Name, Byte[] Data)>
{
    ("雪山.jpg", ImageCodecs.Encode(Gradient(800, 500), "png")),
    ("海岸线.jpg", ImageCodecs.Encode(Frame(1200, 400, ImageColor.FromRgb(40, 160, 190)), "png")),
    ("森林.jpg", ImageCodecs.Encode(Frame(500, 900, ImageColor.FromRgb(60, 140, 70)), "png")),
};
var batch = new BatchCoverBuilder(Path.Combine(output, "covers"))
{
    Width = 480,
    Height = 300,
    ThumbnailWidth = 120,
    CornerRadius = 16,
    BorderWidth = 3,
    BorderColor = ImageColor.FromRgb(38, 132, 255),
};
var index = batch.Build(sources);
File.WriteAllText(Path.Combine(output, "covers", "index.json"), index.ToJson());
Console.WriteLine($"Batch: {index.Items.Count} covers + thumbnails -> covers/index.json");

// ---- 长图切片：切成多段后拼回，验证逐像素一致 ----
var slicer = new LongImageSlicer(120, Path.Combine(output, "slices")) { Mode = SliceMode.Smart };
var longImage = Gradient(200, 420);
var sliceIndex = slicer.Build("long", longImage);
var rejoined = LongImageSlicer.Join(sliceIndex.Slices.Select(x => ImageCodecs.Decode(File.ReadAllBytes(Path.Combine(output, "slices", x.File)))));
Console.WriteLine($"Slice: {sliceIndex.Slices.Count} parts, rejoined same={rejoined.ToArray().AsSpan().SequenceEqual(longImage.ToArray())}");

// ---- 矢量写出：路径 + 文字 + 内嵌图片 ----
var scene = new VectorScene(320, 160);
var path = new ImagePath();
path.AddEllipse(80, 80, 60, 40);
scene.FillPath(path, ImageColor.FromRgb(38, 132, 255));
scene.AddText("NewLife.Imaging", 20, 20, 18, ImageColor.FromRgb(24, 28, 36));
scene.AddImage(Gradient(64, 64), 200, 60, 96, 96);
File.WriteAllText(Path.Combine(output, "scene.svg"), scene.ToSvg());
File.WriteAllBytes(Path.Combine(output, "scene.pdf"), scene.ToPdf());
Console.WriteLine($"Vector: svg={new FileInfo(Path.Combine(output, "scene.svg")).Length}B, pdf={new FileInfo(Path.Combine(output, "scene.pdf")).Length}B");
Console.WriteLine($"Output: {output}");

static ImageFrame Frame(Int32 width, Int32 height, ImageColor color)
{
    var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
    new RenderCanvas(frame).Clear(color);

    return frame;
}

static ImageFrame Gradient(Int32 width, Int32 height)
{
    var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
    var canvas = new RenderCanvas(frame);
    canvas.FillRect(0, 0, width, height, new RenderPaint
    {
        Shader = new LinearGradientShader(
            new ImagePointF(0, 0),
            new ImagePointF(width, height),
            [new(0, ImageColor.FromRgb(38, 132, 255)), new(1, ImageColor.FromRgb(120, 60, 220))]),
    });

    return frame;
}