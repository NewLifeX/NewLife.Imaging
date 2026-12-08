using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>合成图层，描述一张图片在合成画布上的位置、尺寸、样式与脏区</summary>
/// <remarks>
/// 图层只描述“画什么、画在哪”，不持有像素管线的实现；渲染统一交给 <see cref="RenderCanvas"/>。
/// 位置与尺寸使用合成画布的坐标，旋转以图层中心为原点；不透明度与混合模式在合成时生效。
/// </remarks>
public sealed class CompositionLayer
{
    #region 属性
    /// <summary>图层名称，便于调试与查找</summary>
    public String Name { get; set; }

    /// <summary>图层内容</summary>
    public ImageFrame Image { get; set; }

    /// <summary>是否参与合成</summary>
    public Boolean Visible { get; set; } = true;

    /// <summary>左上角 X 坐标</summary>
    public Single X { get; set; }

    /// <summary>左上角 Y 坐标</summary>
    public Single Y { get; set; }

    /// <summary>显示宽度；小于等于 0 时按图片原始宽度</summary>
    public Single Width { get; set; }

    /// <summary>显示高度；小于等于 0 时按图片原始高度</summary>
    public Single Height { get; set; }

    /// <summary>顺时针旋转角度，以图层中心为原点</summary>
    public Single Rotation { get; set; }

    /// <summary>整体不透明度，0~1</summary>
    public Single Opacity { get; set; } = 1;

    /// <summary>混合模式，默认 SourceOver</summary>
    public RenderBlendMode BlendMode { get; set; } = RenderBlendMode.SourceOver;

    /// <summary>叠放顺序，数值小的先画（在底层）</summary>
    public Int32 ZIndex { get; set; }

    /// <summary>脏区，记录该图层上一次绘制覆盖的合成画布像素范围</summary>
    /// <remarks>只重绘脏区内的像素即可完成增量合成；调用 <see cref="ClearDirty"/> 表示已提交。</remarks>
    public RenderDirtyRegion DirtyRegion { get; } = new();
    #endregion

    #region 方法
    /// <summary>返回图层在合成画布上的包围盒（设备像素，左闭右开）</summary>
    /// <param name="clipLeft">画布左边界（含）</param>
    /// <param name="clipTop">画布上边界（含）</param>
    /// <param name="clipRight">画布右边界（不含）</param>
    /// <param name="clipBottom">画布下边界（不含）</param>
    /// <returns>与画布求交后的包围盒；图层不可见或未设图片时宽或高为 0</returns>
    public ImageRect GetBounds(Int32 clipLeft, Int32 clipTop, Int32 clipRight, Int32 clipBottom)
    {
        if (Image == null || !Visible) return new ImageRect(clipLeft, clipTop, 0, 0);

        var (width, height) = GetSize();
        if (width <= 0 || height <= 0) return new ImageRect(clipLeft, clipTop, 0, 0);

        var matrix = GetMatrix(width, height);
        var minX = Single.MaxValue;
        var minY = Single.MaxValue;
        var maxX = Single.MinValue;
        var maxY = Single.MinValue;
        foreach (var point in Corners(width, height))
        {
            matrix.TransformPoint(point.X, point.Y, out var x, out var y);
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        var left = Math.Max(clipLeft, (Int32)Math.Floor(minX));
        var top = Math.Max(clipTop, (Int32)Math.Floor(minY));

        // 双线性采样会读到边缘外半个像素，左/上也外扩 1 像素，确保脏区不漏掉抗锯齿像素
        if (left > clipLeft) left--;
        if (top > clipTop) top--;
        var right = Math.Min(clipRight, (Int32)Math.Ceiling(maxX) + 1);
        var bottom = Math.Min(clipBottom, (Int32)Math.Ceiling(maxY) + 1);
        if (left >= right || top >= bottom) return new ImageRect(clipLeft, clipTop, 0, 0);

        return new ImageRect(left, top, right - left, bottom - top);
    }

    /// <summary>把图层画到指定画布</summary>
    /// <param name="canvas">目标画布</param>
    public void DrawTo(RenderCanvas canvas)
    {
        if (canvas == null) throw new ArgumentNullException(nameof(canvas));
        if (Image == null || !Visible) return;

        var (width, height) = GetSize();
        if (width <= 0 || height <= 0) return;

        var paint = new RenderPaint
        {
            Opacity = Math.Max(0, Math.Min(1, Opacity)),
            BlendMode = BlendMode,
        };

        canvas.DrawImage(Image, GetMatrix(width, height), RenderSamplingMode.Bilinear, paint);
    }

    /// <summary>清空图层脏区</summary>
    public void ClearDirty() => DirtyRegion.Clear();

    /// <summary>复制图层结构，图片仍指向同一帧</summary>
    /// <returns>新图层</returns>
    public CompositionLayer Clone() => new()
    {
        Name = Name,
        Image = Image,
        Visible = Visible,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        Rotation = Rotation,
        Opacity = Opacity,
        BlendMode = BlendMode,
        ZIndex = ZIndex,
    };
    #endregion

    #region 辅助
    private (Single Width, Single Height) GetSize()
    {
        var width = Width > 0 ? Width : Image?.Width ?? 0;
        var height = Height > 0 ? Height : Image?.Height ?? 0;

        return (width, height);
    }

    /// <summary>图片像素坐标到合成画布坐标的变换：缩放 → 以中心旋转 → 平移到目标位置</summary>
    private ImageMatrix GetMatrix(Single width, Single height)
    {
        if (Image == null) return ImageMatrix.Identity;

        var matrix = ImageMatrix
            .CreateScale(width / Image.Width, height / Image.Height)
            .Multiply(ImageMatrix.CreateTranslation(-Image.Width / 2f, -Image.Height / 2f));

        if (Rotation != 0) matrix = matrix.Multiply(ImageMatrix.CreateRotationDegrees(Rotation));

        return matrix
            .Multiply(ImageMatrix.CreateTranslation(width / 2f, height / 2f))
            .Multiply(ImageMatrix.CreateTranslation(X, Y));
    }

    private static IEnumerable<ImagePointF> Corners(Single width, Single height)
    {
        yield return new ImagePointF(0, 0);
        yield return new ImagePointF(width, 0);
        yield return new ImagePointF(width, height);
        yield return new ImagePointF(0, height);
    }
    #endregion
}
