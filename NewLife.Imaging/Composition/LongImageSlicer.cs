using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>长图切片器，把超长图按固定高度切成多段，并输出可直接拼回的索引</summary>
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

        var count = (image.Height + SliceHeight - 1) / SliceHeight;
        for (var i = 0; i < count; i++)
        {
            var top = i * SliceHeight;
            var height = Math.Min(SliceHeight, image.Height - top);
            var slice = ImageProcessor.Crop(image, 0, top, image.Width, height);
            var file = $"{prefix}-{i + 1:D3}.{Format}";
            File.WriteAllBytes(Path.Combine(OutputDirectory, file), Codecs.ImageCodecs.Encode(slice, Format));

            index.Slices.Add(new SliceEntry { Index = i, File = file, Top = top, Height = height });
        }

        return index;
    }

    /// <summary>按索引把切片按纵向拼回一张图（内存中完成，不落盘）</summary>
    /// <param name="slices">按顺序排列的切片</param>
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

    private static String SafeName(String name)
    {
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
