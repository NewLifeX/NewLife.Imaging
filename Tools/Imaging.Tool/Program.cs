using NewLife.Imaging.Composition;

namespace NewLife.Imaging.Tool;

/// <summary>命令行参数，形如 <c>--key value</c> 或 <c>--flag</c></summary>
public sealed class CommandLine
{
    #region 属性
    /// <summary>子命令</summary>
    public String Command { get; }

    /// <summary>位置参数（不含选项）</summary>
    public IList<String> Arguments { get; } = [];

    /// <summary>选项表，键不含前缀 <c>--</c></summary>
    public Dictionary<String, String> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
    #endregion

    #region 构造
    /// <summary>解析参数</summary>
    /// <param name="args">原始参数</param>
    public CommandLine(String[] args)
    {
        if (args == null) throw new ArgumentNullException(nameof(args));

        Command = args.Length > 0 ? args[0] : String.Empty;
        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var key = arg.Substring(2);
                var equal = key.IndexOf('=');
                if (equal > 0)
                {
                    Options[key.Substring(0, equal)] = key.Substring(equal + 1);
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    Options[key] = args[++i];
                }
                else
                {
                    Options[key] = "true";
                }
            }
            else
            {
                Arguments.Add(arg);
            }
        }
    }
    #endregion

    #region 取值
    /// <summary>取字符串选项</summary>
    /// <param name="name">选项名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>选项值</returns>
    public String Get(String name, String defaultValue = null) => Options.TryGetValue(name, out var value) ? value : defaultValue;

    /// <summary>取整数选项</summary>
    /// <param name="name">选项名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>选项值</returns>
    public Int32 GetInt32(String name, Int32 defaultValue = 0) => Int32.TryParse(Get(name), out var value) ? value : defaultValue;

    /// <summary>取布尔选项</summary>
    /// <param name="name">选项名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>选项值</returns>
    public Boolean GetBoolean(String name, Boolean defaultValue = false) => Boolean.TryParse(Get(name), out var value) ? value : defaultValue;

    /// <summary>取颜色选项，支持 <c>#RRGGBB</c> 与 <c>#AARRGGBB</c></summary>
    /// <param name="name">选项名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>颜色</returns>
    public Drawing.ImageColor GetColor(String name, Drawing.ImageColor defaultValue)
    {
        var text = Get(name)?.TrimStart('#');
        if (String.IsNullOrEmpty(text) || !UInt32.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value))
            return defaultValue;

        return text.Length switch
        {
            6 => Drawing.ImageColor.FromRgb((Byte)(value >> 16), (Byte)(value >> 8), (Byte)value),
            8 => Drawing.ImageColor.FromArgb((Byte)(value >> 24), (Byte)(value >> 16), (Byte)(value >> 8), (Byte)value),
            _ => defaultValue,
        };
    }
    #endregion
}

/// <summary>命令行入口，把各子命令分派到对应的合成能力</summary>
public static class Program
{
    /// <summary>命令行入口</summary>
    /// <param name="args">参数</param>
    /// <returns>进程退出码</returns>
    public static Int32 Main(String[] args)
    {
        var line = new CommandLine(args);
        if (line.Command.Length == 0 || line.Options.ContainsKey("help") || line.Command == "help")
        {
            Usage();

            return 1;
        }

        try
        {
            switch (line.Command.ToLowerInvariant())
            {
                case "cover": return Cover(line);
                case "slice": return Slice(line);
                case "collage": return Collage(line);
                case "watermark": return Watermark(line);
                case "pipeline": return Pipeline(line);
                case "animate": return Animate(line);
                case "tile": return Tile(line);
                case "vector": return Vector(line);
                default:
                    Console.Error.WriteLine($"Unknown command: {line.Command}");
                    Usage();

                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);

            return 2;
        }
    }

    #region 子命令
    private static Int32 Cover(CommandLine line)
    {
        var output = line.Get("out", "covers");
        var batch = new BatchCoverBuilder(output)
        {
            Width = line.GetInt32("width", 640),
            Height = line.GetInt32("height", 400),
            ThumbnailWidth = line.GetInt32("thumb", 160),
            TitleHeight = line.GetInt32("title-height", 0),
            Format = line.Get("format", "png"),
            FitMode = line.GetBoolean("contain") ? CoverFitMode.Contain : FitMode(line.Get("fit", "fill")),
            CornerRadius = (Single)(Decimal.TryParse(line.Get("radius"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var radius) ? radius : 0),
            BorderWidth = (Single)(Decimal.TryParse(line.Get("border"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var border) ? border : 0),
            BorderColor = line.GetColor("border-color", Drawing.ImageColor.White),
        };

        var items = line.Arguments.Where(File.Exists).Select(x => (Path.GetFileName(x), File.ReadAllBytes(x)));
        var index = batch.Build(items);
        File.WriteAllText(Path.Combine(output, "index.json"), index.ToJson());
        Console.WriteLine($"Cover: {index.Items.Count} items -> {Path.Combine(output, "index.json")}");

        return 0;
    }

    private static Int32 Slice(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("slice needs at least one input image.");

        var output = line.Get("out", "slices");
        var slicer = new LongImageSlicer(line.GetInt32("height", 1000), output)
        {
            Width = line.GetInt32("width", 0),
            Format = line.Get("format", "png"),
            Mode = String.Equals(line.Get("mode"), "smart", StringComparison.OrdinalIgnoreCase) ? SliceMode.Smart : SliceMode.Fixed,
        };

        foreach (var file in line.Arguments)
        {
            var index = slicer.Build(Path.GetFileName(file), File.ReadAllBytes(file));
            File.WriteAllText(Path.Combine(output, Path.GetFileNameWithoutExtension(file) + ".json"), index.ToJson());
            Console.WriteLine($"Slice: {file} -> {index.Slices.Count} parts");
        }

        return 0;
    }

    private static Int32 Collage(CommandLine line)
    {
        var output = line.Get("out", "collage.png");
        var images = line.Arguments.Where(File.Exists).Select(x => Codecs.ImageCodecs.Decode(File.ReadAllBytes(x), PixelFormat.Rgba32)).ToList();
        if (images.Count == 0) throw new ArgumentException("collage needs at least one input image.");

        var collage = new CollageBuilder(line.GetInt32("width", 1200), line.GetInt32("height", 900),
            Math.Max(1, line.GetInt32("columns", Math.Min(3, images.Count))))
        {
            Padding = line.GetInt32("padding", 8),
            Spacing = line.GetInt32("spacing", 8),
            Background = line.GetColor("background", Drawing.ImageColor.White),
        };
        foreach (var image in images) collage.Add(image);

        var frame = collage.Build();
        File.WriteAllBytes(output, Codecs.ImageCodecs.Encode(frame, line.Get("format", "png")));
        Console.WriteLine($"Collage: {images.Count} images -> {output}");

        return 0;
    }

    private static Int32 Watermark(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("watermark needs an input image.");

        var input = line.Arguments[0];
        var output = line.Get("out", "watermark.png");
        var source = Codecs.ImageCodecs.Decode(File.ReadAllBytes(input), PixelFormat.Rgba32);
        var text = line.Get("text");
        WatermarkBuilder builder;
        if (!String.IsNullOrEmpty(text))
        {
            var fontFile = line.Get("font");
            if (fontFile == null || !File.Exists(fontFile)) throw new ArgumentException("watermark text needs --font pointing to a ttf file.");

            builder = WatermarkBuilder.WithText(text, Rendering.RenderFont.FromFile(fontFile, line.GetInt32("size", 24)));
        }
        else
        {
            var markFile = line.Get("image");
            if (markFile == null || !File.Exists(markFile)) throw new ArgumentException("watermark needs --image or --text.");

            builder = WatermarkBuilder.WithImage(Codecs.ImageCodecs.Decode(File.ReadAllBytes(markFile), PixelFormat.Rgba32));
        }

        var position = Enum.TryParse<WatermarkPosition>(line.Get("position"), true, out var value) ? value : WatermarkPosition.BottomRight;
        var marked = builder
            .At(position)
            .WithMargin(line.GetInt32("margin", 12))
            .WithOpacity((Single)(Decimal.TryParse(line.Get("opacity"), out var opacity) ? opacity : 0.5m))
            .WithRotation(line.GetInt32("rotation", 0))
            .Apply(source);

        File.WriteAllBytes(output, Codecs.ImageCodecs.Encode(marked, line.Get("format", "png")));
        Console.WriteLine($"Watermark: {input} -> {output}");

        return 0;
    }

    private static Int32 Pipeline(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("pipeline needs an input image.");

        var chain = line.Get("steps") ?? line.Get("pipeline");
        if (String.IsNullOrEmpty(chain)) throw new ArgumentException("pipeline needs --steps \"resize:800x600|grayscale\".");

        var source = Codecs.ImageCodecs.Decode(File.ReadAllBytes(line.Arguments[0]), PixelFormat.Rgba32);
        var output = ProcessPipeline.Parse(chain).Execute(source);
        var file = line.Get("out", "pipeline.png");
        File.WriteAllBytes(file, Codecs.ImageCodecs.Encode(output, line.Get("format", "png")));
        Console.WriteLine($"Pipeline: {chain} -> {file}");

        return 0;
    }

    private static Int32 Animate(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("animate needs at least one input image.");

        var output = line.Get("out", "animation.gif");
        var timeline = new CompositionTimeline(line.GetInt32("width", 320), line.GetInt32("height", 200))
        {
            Duration = line.GetInt32("duration", 1000),
            Fps = line.GetInt32("fps", 12),
            Background = line.GetColor("background", Drawing.ImageColor.FromRgb(20, 20, 20)),
        };
        var fromX = line.GetInt32("from-x", 0);
        var toX = line.GetInt32("to-x", timeline.Width - 64);
        foreach (var file in line.Arguments.Where(File.Exists))
        {
            var image = Codecs.ImageCodecs.Decode(File.ReadAllBytes(file), PixelFormat.Rgba32);
            var layer = timeline.Add(image);
            layer.AddKeyframe(new CompositionKeyframe { Time = 0, X = fromX, Y = 20, Opacity = 0.2f });
            layer.AddKeyframe(new CompositionKeyframe { Time = timeline.Duration / 2.0, X = toX, Y = 20, Opacity = 1 });
            layer.AddKeyframe(new CompositionKeyframe { Time = timeline.Duration, X = fromX, Y = 20, Opacity = 0.2f });
        }

        File.WriteAllBytes(output, timeline.Encode(line.Get("format", "gif")));
        Console.WriteLine($"Animate: {timeline.GetFrameCount()} frames -> {output}");

        return 0;
    }

    private static Int32 Tile(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("tile needs an input image.");

        var output = line.Get("out", "tiles");
        Directory.CreateDirectory(output);
        var source = Codecs.ImageCodecs.Decode(File.ReadAllBytes(line.Arguments[0]), PixelFormat.Rgba32);
        var pyramid = new TilePyramid(source, line.GetInt32("size", 256), line.GetInt32("min", 32));
        for (var level = 0; level < pyramid.LevelCount; level++)
        {
            var folder = Path.Combine(output, level.ToString());
            Directory.CreateDirectory(folder);
            for (var row = 0; row < pyramid.GetRows(level); row++)
                for (var column = 0; column < pyramid.GetColumns(level); column++)
                {
                    var tile = pyramid.GetTile(level, column, row);
                    File.WriteAllBytes(Path.Combine(folder, $"{column}_{row}.png"), Codecs.ImageCodecs.Encode(tile, "png"));
                }
        }

        Console.WriteLine($"Tile: {pyramid.LevelCount} levels -> {output}");

        return 0;
    }

    private static Int32 Vector(CommandLine line)
    {
        if (line.Arguments.Count == 0) throw new ArgumentException("vector needs an input image.");

        var input = line.Arguments[0];
        var output = line.Get("out", "scene.svg");
        var width = line.GetInt32("width", 320);
        var height = line.GetInt32("height", 160);
        var scene = new VectorScene(width, height);
        scene.AddImage(Codecs.ImageCodecs.Decode(File.ReadAllBytes(input), PixelFormat.Rgba32), 0, 0, width, height);
        scene.AddText(line.Get("text", Path.GetFileName(input)), 8, 20, line.GetInt32("size", 16), Drawing.ImageColor.White);

        if (output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            File.WriteAllBytes(output, scene.ToPdf());
        else
            File.WriteAllText(output, scene.ToSvg());

        Console.WriteLine($"Vector: {input} -> {output}");

        return 0;
    }
    #endregion

    #region 辅助
    /// <summary>把填充方式文本转成枚举</summary>
    /// <param name="value">填充方式文本</param>
    /// <returns>填充方式</returns>
    internal static CoverFitMode FitMode(String value)
    {
        var text = value?.Trim().ToLowerInvariant();

        return text is "contain" or "fit" or "letterbox" ? CoverFitMode.Contain : CoverFitMode.Fill;
    }
    #endregion

    #region 帮助
    private static void Usage()
    {
        Console.WriteLine("""
NewLife.Imaging.Tool - 图像批处理命令行

用法: imaging <command> [options] [files...]

命令:
  cover     [--out dir] [--width 640] [--height 400] [--thumb 160] [--title-height 56]
            [--fit fill|contain] [--radius 16] [--border 3] [--border-color #FFFFFF] [--format png] <files...>
            批量生成封面、缩略图与 index.json
  slice     [--out dir] [--height 1000] [--width 0] [--mode fixed|smart] [--format png] <files...>
            长图切片，smart 模式按内容空白行断开，输出 <name>.json
  collage   [--out file] [--width 1200] [--height 900] [--columns 3] [--padding 8]
            [--spacing 8] [--background #FFFFFF] <files...>
  watermark [--out file] [--text 文案 --font a.ttf --size 24 | --image mark.png]
            [--position TopLeft..Tile] [--margin 12] [--opacity 0.5] [--rotation 0] <file>
  pipeline  [--steps "resize:800x600|crop:0,0,800,480|grayscale"] [--out file] <file>
  animate   [--out gif] [--width 320] [--height 200] [--duration 1000] [--fps 12]
            [--from-x 0] [--to-x 256] <files...>
  tile      [--out dir] [--size 256] [--min 32] <file>
            输出多级瓦片目录 <level>/<column>_<row>.png
  vector    [--out scene.svg|scene.pdf] [--width 320] [--height 160] [--text 标题] <file>
""");
    }
    #endregion
}
