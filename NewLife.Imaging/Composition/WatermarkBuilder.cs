using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>水印摆放位置</summary>
public enum WatermarkPosition
{
    /// <summary>左上角</summary>
    TopLeft = 0,

    /// <summary>顶部居中</summary>
    TopCenter = 1,

    /// <summary>右上角</summary>
    TopRight = 2,

    /// <summary>中部居中</summary>
    Center = 3,

    /// <summary>左下角</summary>
    BottomLeft = 4,

    /// <summary>底部居中</summary>
    BottomCenter = 5,

    /// <summary>右下角</summary>
    BottomRight = 6,

    /// <summary>平铺整幅，按间距重复</summary>
    Tile = 7,
}

/// <summary>水印，把文字或图片叠加到已有图像上并返回新帧</summary>
/// <remarks>
/// 文字水印先排成 <see cref="RenderTextLayout"/> 再逐字形走渲染管线，与普通路径共用光栅器；
/// 图片水印按目标宽度等比缩放。文字与图片同时设置时优先文字。
/// </remarks>
/// <example>
/// <code>
/// var marked = WatermarkBuilder.WithText("© NewLife", new RenderFontCollection(RenderFont.FromFile("font.ttf", 24)))
///     .At(WatermarkPosition.BottomRight)
///     .WithMargin(16)
///     .WithOpacity(0.6f)
///     .Apply(photo);
/// </code>
/// </example>
public sealed class WatermarkBuilder
{
    #region 属性
    /// <summary>文字水印内容</summary>
    public String Text { get; set; }

    /// <summary>文字水印使用的字体集合，按码点逐字回退</summary>
    public RenderFontCollection Fonts { get; set; }

    /// <summary>图片水印内容</summary>
    public ImageFrame Image { get; set; }

    /// <summary>颜色，文字水印使用</summary>
    public ImageColor Color { get; set; } = ImageColor.White;

    /// <summary>图片水印的目标宽度；小于等于 0 时按原宽</summary>
    public Single ImageWidth { get; set; }

    /// <summary>摆放位置</summary>
    public WatermarkPosition Position { get; set; } = WatermarkPosition.BottomRight;

    /// <summary>与画布边缘的距离（像素）</summary>
    public Single Margin { get; set; } = 8;

    /// <summary>平铺时的横向与纵向间距（像素）</summary>
    public Single TileSpacing { get; set; } = 48;

    /// <summary>整体不透明度，0~1</summary>
    public Single Opacity { get; set; } = 0.5f;

    /// <summary>顺时针旋转角度，常用于对角线水印</summary>
    public Single Rotation { get; set; }
    #endregion

    #region 构造
    /// <summary>创建空水印</summary>
    public WatermarkBuilder() { }

    /// <summary>用图片创建水印</summary>
    /// <param name="image">图片</param>
    /// <returns>水印构建器</returns>
    public static WatermarkBuilder WithImage(ImageFrame image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        return new WatermarkBuilder { Image = image };
    }

    /// <summary>用文字创建水印</summary>
    /// <param name="text">文字</param>
    /// <param name="fonts">字体集合</param>
    /// <returns>水印构建器</returns>
    public static WatermarkBuilder WithText(String text, RenderFontCollection fonts)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        if (fonts == null) throw new ArgumentNullException(nameof(fonts));

        return new WatermarkBuilder { Text = text, Fonts = fonts };
    }

    /// <summary>用文字创建水印</summary>
    /// <param name="text">文字</param>
    /// <param name="font">字体</param>
    /// <returns>水印构建器</returns>
    public static WatermarkBuilder WithText(String text, RenderFont font) => WithText(text, new RenderFontCollection(font));
    #endregion

    #region 链式配置
    /// <summary>设置摆放位置</summary>
    /// <param name="position">位置</param>
    /// <returns>水印构建器</returns>
    public WatermarkBuilder At(WatermarkPosition position)
    {
        Position = position;

        return this;
    }

    /// <summary>设置与画布边缘的距离</summary>
    /// <param name="margin">距离（像素）</param>
    /// <returns>水印构建器</returns>
    public WatermarkBuilder WithMargin(Single margin)
    {
        Margin = margin;

        return this;
    }

    /// <summary>设置整体不透明度</summary>
    /// <param name="opacity">不透明度，0~1</param>
    /// <returns>水印构建器</returns>
    public WatermarkBuilder WithOpacity(Single opacity)
    {
        Opacity = opacity;

        return this;
    }

    /// <summary>设置顺时针旋转角度</summary>
    /// <param name="degrees">角度</param>
    /// <returns>水印构建器</returns>
    public WatermarkBuilder WithRotation(Single degrees)
    {
        Rotation = degrees;

        return this;
    }
    #endregion

    #region 应用
    /// <summary>把水印叠加到图片上，返回新帧</summary>
    /// <param name="source">原图</param>
    /// <returns>叠加水印后的新帧</returns>
    public ImageFrame Apply(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        // 保留原图 Alpha：先直接拷贝源帧，再叠加水印
        var output = source.Clone();
        var canvas = new RenderCanvas(output);

        var (width, height) = GetContentSize();
        if (width <= 0 || height <= 0) return output;

        var paint = new RenderPaint
        {
            Color = Color,
            Opacity = Math.Max(0, Math.Min(1, Opacity)),
        };
        foreach (var (x, y) in GetPositions(source.Width, source.Height, width, height))
        {
            if (Text != null && Fonts != null)
            {
                canvas.Save();
                canvas.Translate(x + width / 2, y + height / 2);
                if (Rotation != 0) canvas.RotateDegrees(Rotation);
                canvas.Translate(-width / 2, -height / 2);
                canvas.DrawTextLayout(RenderTextLayout.Create(Text, Fonts), 0, 0, paint);
                canvas.Restore();
            }
            else if (Image != null)
            {
                var matrix = ImageMatrix
                    .CreateScale(width / Image.Width, height / Image.Height)
                    .Multiply(ImageMatrix.CreateTranslation(x, y));

                // 图片水印以自身中心为原点旋转后再摆到目标位置
                if (Rotation != 0)
                    matrix = ImageMatrix
                        .CreateScale(width / Image.Width, height / Image.Height)
                        .Multiply(ImageMatrix.CreateTranslation(-Image.Width / 2f, -Image.Height / 2f))
                        .Multiply(ImageMatrix.CreateRotationDegrees(Rotation))
                        .Multiply(ImageMatrix.CreateTranslation(width / 2f, height / 2f))
                        .Multiply(ImageMatrix.CreateTranslation(x, y));

                canvas.DrawImage(Image, matrix, RenderSamplingMode.Bilinear, paint);
            }
        }

        return output;
    }
    #endregion

    #region 辅助
    private (Single Width, Single Height) GetContentSize()
    {
        if (Text != null && Fonts != null)
        {
            var layout = RenderTextLayout.Create(Text, Fonts);

            return (layout.Width, layout.Height);
        }

        if (Image != null)
        {
            var width = ImageWidth > 0 ? ImageWidth : Image.Width;

            return (width, width * Image.Height / Image.Width);
        }

        return (0, 0);
    }

    private IEnumerable<(Single X, Single Y)> GetPositions(Int32 canvasWidth, Int32 canvasHeight, Single width, Single height)
    {
        var left = Margin;
        var top = Margin;
        var right = Math.Max(left, canvasWidth - Margin - width);
        var bottom = Math.Max(top, canvasHeight - Margin - height);
        var centerX = Math.Max(left, (canvasWidth - width) / 2);
        var centerY = Math.Max(top, (canvasHeight - height) / 2);

        if (Position == WatermarkPosition.Tile)
        {
            var stepX = Math.Max(1, width + TileSpacing);
            var stepY = Math.Max(1, height + TileSpacing);
            for (var y = Margin; y < canvasHeight; y += stepY)
                for (var x = Margin; x < canvasWidth; x += stepX)
                    yield return (x, y);

            yield break;
        }

        var (px, py) = Position switch
        {
            WatermarkPosition.TopLeft => (left, top),
            WatermarkPosition.TopCenter => (centerX, top),
            WatermarkPosition.TopRight => (right, top),
            WatermarkPosition.Center => (centerX, centerY),
            WatermarkPosition.BottomLeft => (left, bottom),
            WatermarkPosition.BottomCenter => (centerX, bottom),
            _ => (right, bottom),
        };

        yield return (px, py);
    }
    #endregion
}
