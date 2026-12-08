using System.Globalization;
using System.Text;

using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>批量封面构建器，把一批原图统一处理成封面与缩略图，并输出索引</summary>
/// <remarks>
/// 每张原图依次做：等比缩放到封面区域 → 裁剪到封面尺寸 → 圆角遮罩 → 叠加标题水印 → 编码落盘；
/// 同时生成缩略图与索引条目，便于下游按 <see cref="CoverIndexEntry"/> 直接使用。
/// 文件名统一用序号 + 原标题，避免同名覆盖；输出目录不存在时自动创建。
/// </remarks>
/// <example>
/// <code>
/// var batch = new BatchCoverBuilder(outputDir: "covers")
/// {
///     Width = 640,
///     Height = 400,
///     ThumbnailWidth = 160,
///     Title = name => name,
/// };
/// var index = batch.Build(new[] { ("a.jpg", jpegBytes), ("b.png", pngBytes) });
/// File.WriteAllText("covers/index.json", index.ToJson());
/// </code>
/// </example>
public sealed class BatchCoverBuilder
{
    #region 属性
    /// <summary>封面宽度</summary>
    public Int32 Width { get; set; } = 640;

    /// <summary>封面高度</summary>
    public Int32 Height { get; set; } = 400;

    /// <summary>缩略图宽度，缩略图高度按比例计算</summary>
    public Int32 ThumbnailWidth { get; set; } = 160;

    /// <summary>标题栏高度，0 表示不画标题栏</summary>
    public Int32 TitleHeight { get; set; } = 56;

    /// <summary>背景色</summary>
    public ImageColor Background { get; set; } = ImageColor.FromRgb(24, 28, 36);

    /// <summary>标题栏底色</summary>
    public ImageColor TitleBackground { get; set; } = ImageColor.FromRgb(38, 132, 255);

    /// <summary>标题文字颜色</summary>
    public ImageColor TitleColor { get; set; } = ImageColor.White;

    /// <summary>标题字体集合，为 null 时不绘制文字</summary>
    public RenderFontCollection TitleFonts { get; set; }

    /// <summary>封面与缩略图的编码格式，默认 png</summary>
    public String Format { get; set; } = "png";

    /// <summary>内容填充方式，默认铺满裁剪</summary>
    public CoverFitMode FitMode { get; set; } = CoverFitMode.Fill;

    /// <summary>封面圆角半径（像素），封面与缩略图都生效</summary>
    public Single CornerRadius { get; set; }

    /// <summary>封面外侧描边宽度（像素），0 表示不描边</summary>
    public Single BorderWidth { get; set; }

    /// <summary>描边颜色</summary>
    public ImageColor BorderColor { get; set; } = ImageColor.White;

    /// <summary>输出目录，由构建时传入</summary>
    public String OutputDirectory { get; }
    #endregion

    #region 构造
    /// <summary>按输出目录创建批量封面构建器</summary>
    /// <param name="outputDir">输出目录，不存在时创建</param>
    public BatchCoverBuilder(String outputDir)
    {
        if (outputDir == null) throw new ArgumentNullException(nameof(outputDir));

        OutputDirectory = outputDir;
    }
    #endregion

    #region 方法
    /// <summary>批量生成封面、缩略图与索引</summary>
    /// <param name="items">原图列表，每项为名称与图片字节</param>
    /// <param name="title">标题生成器，默认使用文件名不含扩展名部分</param>
    /// <returns>索引</returns>
    public CoverIndex Build(IEnumerable<(String Name, Byte[] Data)> items, Func<String, String> title = null)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));

        Directory.CreateDirectory(OutputDirectory);
        var index = new CoverIndex { Width = Width, Height = Height };
        var order = 0;
        foreach (var item in items)
        {
            if (item.Data == null || item.Data.Length == 0) continue;

            var source = Codecs.ImageCodecs.Decode(item.Data, PixelFormat.Rgba32);
            var name = Escape(item.Name);
            var file = $"{++order:D3}-{name}";
            var caption = title == null ? Path.GetFileNameWithoutExtension(item.Name) : title(item.Name) ?? String.Empty;

            var cover = Render(source, caption);
            var coverPath = Path.Combine(OutputDirectory, $"{file}.{Format}");
            File.WriteAllBytes(coverPath, Codecs.ImageCodecs.Encode(cover, Format));

            var thumbPath = String.Empty;
            if (ThumbnailWidth > 0)
            {
                var thumbHeight = Math.Max(1, ThumbnailWidth * Height / Width);
                var thumb = ImageProcessor.Resize(cover, ThumbnailWidth, thumbHeight, ImageResizeMode.Area);
                thumbPath = Path.Combine(OutputDirectory, $"{file}.thumb.{Format}");
                File.WriteAllBytes(thumbPath, Codecs.ImageCodecs.Encode(thumb, Format));
            }

            index.Items.Add(new CoverIndexEntry
            {
                Name = item.Name,
                Title = caption,
                Cover = Path.GetFileName(coverPath),
                Thumbnail = thumbPath.Length > 0 ? Path.GetFileName(thumbPath) : null,
                Width = Width,
                Height = Height,
            });
        }

        return index;
    }

    /// <summary>把单张原图渲染成封面</summary>
    /// <param name="source">原图</param>
    /// <param name="caption">标题</param>
    /// <returns>封面帧</returns>
    public ImageFrame Render(ImageFrame source, String caption = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var contentHeight = TitleHeight > 0 ? Math.Max(1, Height - TitleHeight) : Height;
        var fitted = Fit(source, Width, contentHeight);

        var doc = new CompositionDocument(Width, Height) { Background = Background };
        doc.Add(new CompositionLayer
        {
            Name = "Photo",
            Image = fitted,
            X = (Width - fitted.Width) / 2f,
            Y = (contentHeight - fitted.Height) / 2f,
        });
        if (TitleHeight > 0)
        {
            var bar = ImageFrame.Create(Width, TitleHeight, PixelFormat.Rgba32);
            new RenderCanvas(bar).Clear(TitleBackground);
            doc.Add(new CompositionLayer { Name = "TitleBar", Image = bar, Y = contentHeight });
        }

        var canvasFrame = doc.Render();
        if (TitleHeight > 0 && TitleFonts != null && !String.IsNullOrEmpty(caption))
        {
            var canvas = new RenderCanvas(canvasFrame);
            var layout = RenderTextLayout.Create(caption, TitleFonts);
            var y = contentHeight + (TitleHeight - layout.Height) / 2;
            canvas.DrawTextLayout(layout, 16, y, new RenderPaint { Color = TitleColor });
        }

        return ApplyRoundCorners(canvasFrame);
    }

    /// <summary>把封面裁成圆角并沿边缘描边，返回新帧</summary>
    /// <param name="frame">封面</param>
    /// <returns>处理后的帧；圆角与描边都为 0 时原样返回</returns>
    /// <remarks>
    /// 圆角内的像素按路径覆盖率抗锯齿；描边沿圆角内侧绘制，宽度取 <see cref="BorderWidth"/>。
    /// </remarks>
    public ImageFrame ApplyRoundCorners(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (CornerRadius <= 0 && BorderWidth <= 0) return frame;

        var result = frame.Clone();
        var width = result.Width;
        var height = result.Height;

        if (BorderWidth > 0)
        {
            // 描边画在圆角范围内侧：外侧半径减去线宽一半，让线条完整落在可见区域内
            var outerRadius = Math.Max(0, Math.Min(CornerRadius > 0 ? CornerRadius : BorderWidth, Math.Min(width, height) / 2f));
            var half = BorderWidth / 2;
            var border = CreateRoundRect(0.5f + half, 0.5f + half, width - 1f - BorderWidth, height - 1f - BorderWidth, Math.Max(0, outerRadius - half));
            new RenderCanvas(result).DrawPath(border, new RenderPaint
            {
                Color = BorderColor,
                Style = RenderPaintStyle.Stroke,
                StrokeWidth = BorderWidth,
            });
        }

        if (CornerRadius > 0) MaskOutside(result, CreateRoundRect(0.5f, 0.5f, width - 1f, height - 1f, Math.Min(CornerRadius, Math.Min(width, height) / 2f)));

        return result;
    }

    private static ImagePath CreateRoundRect(Single x, Single y, Single width, Single height, Single radius)
    {
        var path = new ImagePath();
        if (radius <= 0)
        {
            path.AddRectangle(x, y, width, height);

            return path;
        }

        var right = x + width;
        var bottom = y + height;
        const Single k = 0.5523f;
        var c = radius * k;

        path.MoveTo(x + radius, y);
        path.LineTo(right - radius, y);
        path.CubicTo(right - radius + c, y, right, y + radius - c, right, y + radius);
        path.LineTo(right, bottom - radius);
        path.CubicTo(right, bottom - radius + c, right - radius + c, bottom, right - radius, bottom);
        path.LineTo(x + radius, bottom);
        path.CubicTo(x + radius - c, bottom, x, bottom - radius + c, x, bottom - radius);
        path.LineTo(x, y + radius);
        path.CubicTo(x, y + radius - c, x + radius - c, y, x + radius, y);
        path.Close();

        return path;
    }

    private static void MaskOutside(ImageFrame frame, ImagePath path)
    {
        // 用一次性遮罩记录圆角内覆盖率，遮罩外像素直接清为透明
        var width = frame.Width;
        var height = frame.Height;
        var maskFrame = ImageFrame.Create(width, height, PixelFormat.Gray8);
        var maskCanvas = new RenderCanvas(maskFrame);
        maskCanvas.Clear(ImageColor.Black);
        maskCanvas.FillPath(path, new RenderPaint { Color = ImageColor.White });

        var pixels = frame.GetPixelSpan();
        var mask = maskFrame.GetPixelSpan();
        var bpp = frame.Format.GetBytesPerPixel();
        var hasAlpha = bpp == 4;
        for (var y = 0; y < height; y++)
        {
            var row = y * frame.Stride;
            var maskRow = y * maskFrame.Stride;
            for (var x = 0; x < width; x++)
            {
                var coverage = mask[maskRow + x];
                if (coverage == 255) continue;

                var offset = row + x * bpp;
                if (coverage == 0)
                {
                    if (hasAlpha)
                        for (var i = 0; i < bpp; i++) pixels[offset + i] = 0;
                    else
                        for (var i = 0; i < bpp; i++) pixels[offset + i] = 255;

                    continue;
                }

                if (hasAlpha) pixels[offset + 3] = (Byte)(pixels[offset + 3] * coverage / 255);
            }
        }
    }
    #endregion

    #region 辅助
    /// <summary>按填充方式把原图摆到目标区域，返回结果帧</summary>
    private ImageFrame Fit(ImageFrame source, Int32 width, Int32 height)
    {
        if (FitMode == CoverFitMode.Contain)
        {
            // 等比适配后整体返回，由合成图层居中摆放，四周留出背景色
            var scale = Math.Min(width / (Double)source.Width, height / (Double)source.Height);
            var fitWidth = Math.Max(1, (Int32)Math.Round(source.Width * scale));
            var fitHeight = Math.Max(1, (Int32)Math.Round(source.Height * scale));

            return ImageProcessor.Resize(source, fitWidth, fitHeight, ImageResizeMode.Area);
        }

        var fillScale = Math.Max(width / (Double)source.Width, height / (Double)source.Height);
        var scaledWidth = Math.Max(width, (Int32)Math.Round(source.Width * fillScale));
        var scaledHeight = Math.Max(height, (Int32)Math.Round(source.Height * fillScale));

        var scaled = ImageProcessor.Resize(source, scaledWidth, scaledHeight, ImageResizeMode.Area);
        var x = (scaledWidth - width) / 2;
        var y = (scaledHeight - height) / 2;

        return ImageProcessor.Crop(scaled, x, y, width, height);
    }

    private static String Escape(String name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in Path.GetFileNameWithoutExtension(name ?? String.Empty))
            builder.Append(Char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');

        var result = builder.ToString().Trim('_');

        return result.Length == 0 ? "image" : result;
    }
    #endregion
}

/// <summary>封面填充方式</summary>
public enum CoverFitMode
{
    /// <summary>等比铺满后居中裁剪，不留白但会裁掉超出部分</summary>
    Fill = 0,

    /// <summary>等比适配后居中留白，完整显示原图</summary>
    Contain = 1,
}

/// <summary>封面索引，记录批量生成结果</summary>
public sealed class CoverIndex
{
    /// <summary>封面宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>封面高度</summary>
    public Int32 Height { get; set; }

    /// <summary>条目列表，按原图顺序</summary>
    public IList<CoverIndexEntry> Items { get; } = [];

    /// <summary>输出为 JSON 文本</summary>
    /// <returns>JSON 文本</returns>
    /// <remarks>只写必要字段，不引入序列化框架依赖，便于示例与脚本直接消费。</remarks>
    public String ToJson()
    {
        var builder = new StringBuilder();
        builder.Append("{\n");
        builder.Append("  \"width\": ").Append(Width).Append(",\n");
        builder.Append("  \"height\": ").Append(Height).Append(",\n");
        builder.Append("  \"items\": [\n");
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            builder.Append("    { \"name\": \"").Append(JsonEscape(item.Name)).Append("\", ");
            builder.Append("\"title\": \"").Append(JsonEscape(item.Title)).Append("\", ");
            builder.Append("\"cover\": \"").Append(JsonEscape(item.Cover)).Append("\", ");
            builder.Append("\"thumbnail\": ").Append(item.Thumbnail == null ? "null" : $"\"{JsonEscape(item.Thumbnail)}\"").Append(" }");
            builder.Append(i + 1 < Items.Count ? ",\n" : "\n");
        }
        builder.Append("  ]\n}\n");

        return builder.ToString();
    }

    /// <summary>从 JSON 文本还原索引</summary>
    /// <param name="json">JSON 文本</param>
    /// <returns>索引</returns>
    /// <remarks>只解析 <see cref="ToJson"/> 写出的固定结构，遇到未知字段忽略。</remarks>
    public static CoverIndex FromJson(String json)
    {
        if (json == null) throw new ArgumentNullException(nameof(json));

        var index = new CoverIndex();
        index.Width = ReadInt(json, "\"width\":");
        index.Height = ReadInt(json, "\"height\":");

        var position = 0;
        while (true)
        {
            var start = json.IndexOf("\"name\": \"", position, StringComparison.Ordinal);
            if (start < 0) break;

            var end = json.IndexOf('}', start);
            if (end < 0) break;
            var body = json.Substring(start, end - start);

            index.Items.Add(new CoverIndexEntry
            {
                Name = ReadField(body, "name"),
                Title = ReadField(body, "title"),
                Cover = ReadField(body, "cover"),
                Thumbnail = ReadField(body, "thumbnail"),
                Width = index.Width,
                Height = index.Height,
            });

            position = end + 1;
        }

        return index;
    }

    private static String ReadField(String body, String name)
    {
        var key = $"\"{name}\": \"";
        var start = body.IndexOf(key, StringComparison.Ordinal);
        if (start < 0) return null;
        start += key.Length;

        // 跳过转义序列，找到未被转义的结束引号
        var builder = new StringBuilder();
        for (var i = start; i < body.Length; i++)
        {
            var ch = body[i];
            if (ch == '\\' && i + 1 < body.Length)
            {
                builder.Append(body[++i]);

                continue;
            }
            if (ch == '"') break;

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private static Int32 ReadInt(String json, String key)
    {
        var start = json.IndexOf(key, StringComparison.Ordinal);
        if (start < 0) return 0;
        start += key.Length;
        var end = start;
        while (end < json.Length && (Char.IsDigit(json[end]) || json[end] == ' ')) end++;

        return Int32.TryParse(json.Substring(start, end - start).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }




    private static String JsonEscape(String text) =>
        (text ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static String JsonUnescape(String text)
    {
        if (text == null) return null;

        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                builder.Append(text[++i]);

                continue;
            }

            builder.Append(text[i]);
        }

        return builder.ToString();
    }
}

/// <summary>封面索引条目</summary>
public sealed class CoverIndexEntry
{
    /// <summary>原图名称</summary>
    public String Name { get; set; }

    /// <summary>标题文字</summary>
    public String Title { get; set; }

    /// <summary>封面文件名</summary>
    public String Cover { get; set; }

    /// <summary>缩略图文件名，未生成时为 null</summary>
    public String Thumbnail { get; set; }

    /// <summary>封面宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>封面高度</summary>
    public Int32 Height { get; set; }
}
