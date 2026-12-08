using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>长图切片模式</summary>
public enum SliceMode
{
    /// <summary>按固定高度等分</summary>
    Fixed = 0,

    /// <summary>按内容断点：在允许范围内寻找最像空白的横线切开，尽量不截断文字与图形</summary>
    Smart = 1,
}

/// <summary>长图切片器，把超长图按固定高度或内容断点切成多段，并输出可直接拼回的索引</summary>
/// <remarks>
/// 每段等宽等高，最后一段不足时按剩余高度裁齐；段与段在纵向首尾相接，按索引顺序垂直拼接即可还原原图。
/// 常用于公众号长图、扫描件与聊天记录截图的分段上传。
/// </remarks>
/// <example>
/// <code>
/// var slicer = new LongImageSlicer(640, "slices");
/// var index = slicer.Build("long.png", longImageBytes);
/// </code>
/// </example>
public sealed class LongImageSlicer
{
    #region 属性
    /// <summary>每段最大高度（像素）</summary>
    public Int32 SliceHeight { get; set; } = 1000;

    /// <summary>切片模式，默认固定高度</summary>
    public SliceMode Mode { get; set; } = SliceMode.Fixed;

    /// <summary>智能模式下的搜索比例：从段高乘以该比例处开始向下找断点，默认 0.6</summary>
    public Single BreakSearchStart { get; set; } = 0.6f;

    /// <summary>切片宽度，小于等于 0 时按原图宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>输出编码格式，默认 png</summary>
    public String Format { get; set; } = "png";

    /// <summary>输出目录</summary>
    public String OutputDirectory { get; }
    #endregion

    #region 构造
    /// <summary>按段高与输出目录创建切片器</summary>
    /// <param name="sliceHeight">每段最大高度</param>
    /// <param name="outputDir">输出目录</param>
    public LongImageSlicer(Int32 sliceHeight, String outputDir)
    {
        if (sliceHeight <= 0) throw new ArgumentOutOfRangeException(nameof(sliceHeight), sliceHeight, "Slice height must be positive");
        if (outputDir == null) throw new ArgumentNullException(nameof(outputDir));

        SliceHeight = sliceHeight;
        OutputDirectory = outputDir;
    }
    #endregion

    #region 方法
    /// <summary>把长图切成多段并落盘，返回切片索引</summary>
    /// <param name="name">原图名称，用于生成文件名</param>
    /// <param name="data">原图字节</param>
    /// <returns>切片索引</returns>
    public SliceIndex Build(String name, Byte[] data)
    {
        if (data == null || data.Length == 0) throw new ArgumentException("Image data is empty.", nameof(data));

        var source = Codecs.ImageCodecs.Decode(data, PixelFormat.Rgba32);

        return Build(name, source);
    }

    /// <summary>把长图切成多段并落盘，返回切片索引</summary>
    /// <param name="name">原图名称，用于生成文件名</param>
    /// <param name="source">原图</param>
    /// <returns>切片索引</returns>
    public SliceIndex Build(String name, ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        Directory.CreateDirectory(OutputDirectory);

        var image = source;
        if (Width > 0 && Width != source.Width)
            image = ImageProcessor.Resize(source, Width, Math.Max(1, (Int32)Math.Round(source.Height * Width / (Double)source.Width)), ImageResizeMode.Area);

        var prefix = SafeName(name);
        var index = new SliceIndex
        {
            Source = name,
            Width = image.Width,
            SourceHeight = image.Height,
            SliceHeight = SliceHeight,
        };

        var count = Mode == SliceMode.Smart ? CountSmart(image) : (image.Height + SliceHeight - 1) / SliceHeight;
        var top = 0;
        for (var i = 0; i < count && top < image.Height; i++)
        {
            var height = Mode == SliceMode.Smart
                ? GetSmartHeight(image, top, i + 1 == count)
                : Math.Min(SliceHeight, image.Height - top);
            if (height <= 0) break;

            var slice = ImageProcessor.Crop(image, 0, top, image.Width, height);
            var file = $"{prefix}-{i + 1:D3}.{Format}";
            File.WriteAllBytes(Path.Combine(OutputDirectory, file), Codecs.ImageCodecs.Encode(slice, Format));

            index.Slices.Add(new SliceEntry { Index = i, File = file, Top = top, Height = height });
            top += height;
        }

        return index;
    }
    /// <summary>按索引把切片按纵向拼回一张图（内存中完成，不落盘）</summary>    /// <param name="slices">按顺序排列的切片</param>
    /// <returns>拼回的整图</returns>
    public static ImageFrame Join(IEnumerable<ImageFrame> slices)
    {
        if (slices == null) throw new ArgumentNullException(nameof(slices));

        var list = slices.ToList();
        if (list.Count == 0) throw new ArgumentException("No slices to join.", nameof(slices));

        var width = list[0].Width;
        var height = list.Sum(x => x.Height);
        var target = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(target);
        var y = 0;
        foreach (var slice in list)
        {
            canvas.DrawImage(slice, 0, y);
            y += slice.Height;
        }

        return target;
    }

    /// <summary>按内容断点估算段数</summary>
    private Int32 CountSmart(ImageFrame image)
    {
        var count = 0;
        var top = 0;
        while (top < image.Height)
        {
            var height = GetSmartHeight(image, top, false);
            if (height <= 0) break;

            top += height;
            count++;
        }

        return Math.Max(1, count);
    }

    /// <summary>在 [起点 + 段高×搜索比例, 起点 + 段高] 内找出最像空白的一行作为断点</summary>
    /// <param name="image">原图</param>
    /// <param name="top">当前段起点</param>
    /// <param name="lastSegment">是否为最后一段，是则直接取到末尾</param>
    /// <returns>本段高度</returns>
    /// <remarks>
    /// 空白度用“横向相邻像素差之和”衡量：整行越接近纯色，说明越可能落在段落间隙或图形边缘之外。
    /// 找不到明显空白时退回固定段高，保证不会因为找不到断点而无限缩小。
    /// </remarks>
    private Int32 GetSmartHeight(ImageFrame image, Int32 top, Boolean lastSegment)
    {
        var remaining = image.Height - top;
        if (lastSegment || remaining <= SliceHeight) return remaining;

        var start = Math.Min(top + SliceHeight, top + Math.Max(1, (Int32)(SliceHeight * Math.Max(0, Math.Min(1, BreakSearchStart)))));
        var end = Math.Min(image.Height - 1, top + SliceHeight);
        if (start >= end) return Math.Min(SliceHeight, remaining);

        var bestRow = end;
        var bestScore = Double.MaxValue;
        var pixels = image.GetPixelSpan();
        var bpp = image.Format.GetBytesPerPixel();
        var step = Math.Max(1, image.Width / 128);

        // 空白行判据：与“左侧大部分像素”的差异之和。纯色行得分接近 0，正文行因为文字笔画而明显偏高
        for (var y = start; y <= end; y++)
        {
            var row = y * image.Stride;
            var score = 0.0;
            for (var x = 0; x < image.Width; x += step)
            {
                Processing.ImagePixels.Read(pixels, row + x * bpp, image.Format, out var r1, out var g1, out var b1, out _);
                Processing.ImagePixels.Read(pixels, row, image.Format, out var r2, out var g2, out var b2, out _);
                score += Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2);
            }

            // 同分时取靠后一行，让每段尽量接近上限，减少段数
            if (score <= bestScore)
            {
                bestScore = score;
                bestRow = y;
            }
        }

        var height = bestRow - top;
        if (height <= 0) height = Math.Min(SliceHeight, remaining);

        return height;
    }

    private static String SafeName(String name)    {
        var stem = Path.GetFileNameWithoutExtension(name ?? String.Empty);
        var chars = new List<Char>(stem.Length);
        foreach (var ch in stem) chars.Add(Char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');

        var result = new String(chars.ToArray()).Trim('_');

        return result.Length == 0 ? "image" : result;
    }
    #endregion
}

/// <summary>切片索引</summary>
public sealed class SliceIndex
{
    /// <summary>原图名称</summary>
    public String Source { get; set; }

    /// <summary>切片宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>原图高度（缩放后）</summary>
    public Int32 SourceHeight { get; set; }

    /// <summary>每段高度上限</summary>
    public Int32 SliceHeight { get; set; }

    /// <summary>切片列表，按纵向顺序</summary>
    public IList<SliceEntry> Slices { get; } = [];

    /// <summary>输出为 JSON 文本</summary>
    /// <returns>JSON 文本</returns>
    public String ToJson()
    {
        var builder = new System.Text.StringBuilder();
        builder.Append("{\n");
        builder.Append("  \"source\": \"").Append(Escape(Source)).Append("\",\n");
        builder.Append("  \"width\": ").Append(Width).Append(",\n");
        builder.Append("  \"sourceHeight\": ").Append(SourceHeight).Append(",\n");
        builder.Append("  \"slices\": [\n");
        for (var i = 0; i < Slices.Count; i++)
        {
            var slice = Slices[i];
            builder.Append($"    {{ \"index\": {slice.Index}, \"file\": \"{Escape(slice.File)}\", \"top\": {slice.Top}, \"height\": {slice.Height} }}");
            builder.Append(i + 1 < Slices.Count ? ",\n" : "\n");
        }
        builder.Append("  ]\n}\n");

        return builder.ToString();
    }

    private static String Escape(String text) => (text ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
}

/// <summary>切片条目</summary>
public sealed class SliceEntry
{
    /// <summary>序号，从 0 开始</summary>
    public Int32 Index { get; set; }

    /// <summary>切片文件名</summary>
    public String File { get; set; }

    /// <summary>在原图中的纵向起点</summary>
    public Int32 Top { get; set; }

    /// <summary>切片高度</summary>
    public Int32 Height { get; set; }
}
