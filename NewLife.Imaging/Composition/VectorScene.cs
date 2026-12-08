using System.Globalization;
using System.Text;

using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Composition;

/// <summary>矢量场景，把要写出为 SVG/PDF 的图元按顺序记录下来</summary>
/// <remarks>
/// 只负责“写出方向”：把已经折线化的路径、文字与图片描述成标准格式，不做文档解析。
/// 坐标使用场景自身的用户空间，写出时原样保留，不做 DPI 换算。
/// </remarks>
/// <example>
/// <code>
/// var scene = new VectorScene(400, 300);
/// scene.FillPath(path, ImageColor.Red);
/// scene.AddText("Hello", 20, 40, 24, ImageColor.Black);
/// File.WriteAllText("out.svg", scene.ToSvg());
/// </code>
/// </example>
public sealed class VectorScene
{
    #region 属性
    /// <summary>画布宽度</summary>
    public Single Width { get; }

    /// <summary>画布高度</summary>
    public Single Height { get; }

    /// <summary>图元列表，按添加顺序写出</summary>
    public IList<VectorItem> Items { get; } = [];
    #endregion

    #region 构造
    /// <summary>按画布尺寸创建矢量场景</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    public VectorScene(Single width, Single height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        Width = width;
        Height = height;
    }
    #endregion

    #region 添加图元
    /// <summary>添加填充路径</summary>
    /// <param name="path">路径，写出时按给定容差折线化</param>
    /// <param name="color">填充色</param>
    /// <param name="tolerance">折线化容差</param>
    /// <returns>场景本身</returns>
    public VectorScene FillPath(ImagePath path, ImageColor color, Single tolerance = 0.5f)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        Items.Add(new VectorItem { Kind = VectorItemKind.Path, Contours = path.FlattenContours(tolerance), Color = color });

        return this;
    }

    /// <summary>添加直线</summary>
    /// <param name="x0">起点 X</param>
    /// <param name="y0">起点 Y</param>
    /// <param name="x1">终点 X</param>
    /// <param name="y1">终点 Y</param>
    /// <param name="color">描边色</param>
    /// <param name="width">线宽</param>
    /// <returns>场景本身</returns>
    public VectorScene DrawLine(Single x0, Single y0, Single x1, Single y1, ImageColor color, Single width = 1)
    {
        Items.Add(new VectorItem
        {
            Kind = VectorItemKind.Line,
            Contours = [[new ImagePointF(x0, y0), new ImagePointF(x1, y1)]],
            Color = color,
            StrokeWidth = width,
        });

        return this;
    }

    /// <summary>添加文字</summary>
    /// <param name="text">文字</param>
    /// <param name="x">基线起点 X</param>
    /// <param name="y">基线 Y</param>
    /// <param name="fontSize">字号</param>
    /// <param name="color">颜色</param>
    /// <param name="fontFamily">字体族名</param>
    /// <returns>场景本身</returns>
    public VectorScene AddText(String text, Single x, Single y, Single fontSize, ImageColor color, String fontFamily = "sans-serif")
    {
        if (text == null) throw new ArgumentNullException(nameof(text));

        Items.Add(new VectorItem
        {
            Kind = VectorItemKind.Text,
            Text = text,
            X = x,
            Y = y,
            FontSize = fontSize,
            FontFamily = fontFamily,
            Color = color,
        });

        return this;
    }

    /// <summary>添加图片，写出时以 PNG 内嵌</summary>
    /// <param name="image">图片</param>
    /// <param name="x">左上角 X</param>
    /// <param name="y">左上角 Y</param>
    /// <param name="width">显示宽度</param>
    /// <param name="height">显示高度</param>
    /// <returns>场景本身</returns>
    public VectorScene AddImage(ImageFrame image, Single x, Single y, Single width, Single height)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        Items.Add(new VectorItem { Kind = VectorItemKind.Image, Image = image, X = x, Y = y, ImageWidth = width, ImageHeight = height });

        return this;
    }
    #endregion

    #region 写出
    /// <summary>写出为 SVG 文本</summary>
    /// <returns>SVG 文档文本</returns>
    public String ToSvg()
    {
        var builder = new StringBuilder();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Format(Width)}\" height=\"{Format(Height)}\" viewBox=\"0 0 {Format(Width)} {Format(Height)}\">");

        var clipIndex = 0;
        foreach (var item in Items)
        {
            switch (item.Kind)
            {
                case VectorItemKind.Path:
                    builder.AppendLine($"  <path d=\"{ToPathData(item.Contours)}\" fill=\"{ToHex(item.Color)}\" fill-rule=\"{item.FillRule}\" opacity=\"{Format(item.Color.A / 255f)}\"/>");
                    break;

                case VectorItemKind.Line:
                    var line = item.Contours[0];
                    builder.AppendLine($"  <line x1=\"{Format(line[0].X)}\" y1=\"{Format(line[0].Y)}\" x2=\"{Format(line[1].X)}\" y2=\"{Format(line[1].Y)}\" stroke=\"{ToHex(item.Color)}\" stroke-width=\"{Format(item.StrokeWidth)}\" opacity=\"{Format(item.Color.A / 255f)}\"/>");
                    break;

                case VectorItemKind.Text:
                    builder.AppendLine($"  <text x=\"{Format(item.X)}\" y=\"{Format(item.Y)}\" font-family=\"{Escape(item.FontFamily)}\" font-size=\"{Format(item.FontSize)}\" fill=\"{ToHex(item.Color)}\" opacity=\"{Format(item.Color.A / 255f)}\">{Escape(item.Text)}</text>");
                    break;

                case VectorItemKind.Image:
                    var png = Codecs.ImageCodecs.Encode(item.Image, "png");
                    builder.AppendLine($"  <image x=\"{Format(item.X)}\" y=\"{Format(item.Y)}\" width=\"{Format(item.ImageWidth)}\" height=\"{Format(item.ImageHeight)}\" href=\"data:image/png;base64,{Convert.ToBase64String(png)}\" clip-path=\"url(#clip{clipIndex})\"/>");
                    builder.AppendLine($"  <clipPath id=\"clip{clipIndex++}\"><rect x=\"{Format(item.X)}\" y=\"{Format(item.Y)}\" width=\"{Format(item.ImageWidth)}\" height=\"{Format(item.ImageHeight)}\"/></clipPath>");
                    break;
            }
        }

        builder.AppendLine("</svg>");

        return builder.ToString();
    }

    /// <summary>写出为 PDF 字节</summary>
    /// <returns>PDF 文档字节</returns>
    /// <remarks>
    /// 只写出矢量路径与文字（使用标准 Helvetica），图片以 PNG 解码后的原始像素作为图像对象嵌入。
    /// 坐标系为 PDF 左下原点，写出时自动翻转 Y 轴。
    /// </remarks>
    public Byte[] ToPdf()
    {
        var content = new StringBuilder();
        var resources = new StringBuilder();
        var images = new List<ImageFrame>();
        var imageIndex = 0;

        foreach (var item in Items)
        {
            switch (item.Kind)
            {
                case VectorItemKind.Path:
                    content.AppendLine($"{ToRgb(item.Color)} rg");
                    foreach (var contour in item.Contours)
                    {
                        if (contour.Length == 0) continue;

                        content.AppendLine($"{Format(contour[0].X)} {Format(Height - contour[0].Y)} m");
                        for (var i = 1; i < contour.Length; i++)
                            content.AppendLine($"{Format(contour[i].X)} {Format(Height - contour[i].Y)} l");
                        content.AppendLine("h f");
                    }
                    break;

                case VectorItemKind.Line:
                    var line = item.Contours[0];
                    content.AppendLine($"{ToRgb(item.Color)} RG {Format(item.StrokeWidth)} w");
                    content.AppendLine($"{Format(line[0].X)} {Format(Height - line[0].Y)} m {Format(line[1].X)} {Format(Height - line[1].Y)} l S");
                    break;

                case VectorItemKind.Text:
                    content.AppendLine("BT");
                    content.AppendLine($"/F1 {Format(item.FontSize)} Tf");
                    content.AppendLine($"{ToRgb(item.Color)} rg");
                    content.AppendLine($"{Format(item.X)} {Format(Height - item.Y)} Td");
                    content.AppendLine($"({EscapePdf(item.Text)}) Tj");
                    content.AppendLine("ET");
                    break;

                case VectorItemKind.Image:
                    images.Add(item.Image);
                    var name = $"Im{imageIndex++}";
                    resources.AppendLine($"/{name} {100 + imageIndex} 0 R");
                    content.AppendLine($"q {Format(item.ImageWidth)} 0 0 {Format(item.ImageHeight)} {Format(item.X)} {Format(Height - item.Y - item.ImageHeight)} cm /{name} Do Q");
                    break;
            }
        }

        return PdfWriter.Write(Width, Height, content.ToString(), resources.ToString(), images);
    }
    #endregion

    #region 辅助
    internal static String Format(Single value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    internal static String ToHex(ImageColor color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static String ToRgb(ImageColor color) =>
        $"{Format(color.R / 255f)} {Format(color.G / 255f)} {Format(color.B / 255f)}";

    internal static String ToPathData(ImagePointF[][] contours)
    {
        var builder = new StringBuilder();
        foreach (var contour in contours)
        {
            if (contour.Length == 0) continue;

            builder.Append($"M {Format(contour[0].X)} {Format(contour[0].Y)} ");
            for (var i = 1; i < contour.Length; i++)
                builder.Append($"L {Format(contour[i].X)} {Format(contour[i].Y)} ");
            builder.Append("Z ");
        }

        return builder.ToString().Trim();
    }

    private static String Escape(String text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static String EscapePdf(String text) =>
        text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    #endregion
}

/// <summary>矢量图元类型</summary>
public enum VectorItemKind
{
    /// <summary>填充路径</summary>
    Path = 0,

    /// <summary>直线</summary>
    Line = 1,

    /// <summary>文字</summary>
    Text = 2,

    /// <summary>图片</summary>
    Image = 3,
}

/// <summary>矢量图元</summary>
public sealed class VectorItem
{
    /// <summary>图元类型</summary>
    public VectorItemKind Kind { get; set; }

    /// <summary>折线化后的轮廓</summary>
    public ImagePointF[][] Contours { get; set; }

    /// <summary>颜色</summary>
    public ImageColor Color { get; set; }

    /// <summary>填充规则</summary>
    public String FillRule { get; set; } = "evenodd";

    /// <summary>线宽</summary>
    public Single StrokeWidth { get; set; } = 1;

    /// <summary>文字内容</summary>
    public String Text { get; set; }

    /// <summary>基线起点 X</summary>
    public Single X { get; set; }

    /// <summary>基线 Y</summary>
    public Single Y { get; set; }

    /// <summary>字号</summary>
    public Single FontSize { get; set; } = 12;

    /// <summary>字体族名</summary>
    public String FontFamily { get; set; } = "sans-serif";

    /// <summary>图片</summary>
    public ImageFrame Image { get; set; }

    /// <summary>图片显示宽度</summary>
    public Single ImageWidth { get; set; }

    /// <summary>图片显示高度</summary>
    public Single ImageHeight { get; set; }
}
