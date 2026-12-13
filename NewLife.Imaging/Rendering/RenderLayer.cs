using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>离屏图层，把一组绘制先画到独立的离屏帧，再按脏区合成回父画布</summary>
/// <remarks>
/// 适合"局部改动需要整层重绘"的场景：图层内容在一次更新中只画一次，合成时只把脏区矩形覆盖回父画布，
/// 省掉父画布上整帧重绘的开销。
/// 图层尺寸与像素格式在创建时固定，必须与父画布的对应区域一致；图层只支持一帧，不保存跨帧状态。
/// 被合成的区域按不透明覆盖处理，图层中未被绘制的像素（包括裁掉的透明像素）都会覆盖父画布；
/// 需要保留透明时，先在图层上用 <see cref="RenderCanvas.Clear"/> 铺背景或改用 <see cref="RenderCanvas.CopyFrom"/>。
/// </remarks>
public sealed class RenderLayer
{
    #region 属性
    /// <summary>离屏帧，尺寸与像素格式决定图层边界</summary>
    public ImageFrame Frame { get; }

    /// <summary>离屏画布，所有图层绘制都通过它完成</summary>
    public RenderCanvas Canvas { get; }

    /// <summary>图层左上角在父画布中的设备坐标 X</summary>
    public Int32 Left { get; }

    /// <summary>图层左上角在父画布中的设备坐标 Y</summary>
    public Int32 Top { get; }

    /// <summary>图层宽度</summary>
    public Int32 Width => Frame.Width;

    /// <summary>图层高度</summary>
    public Int32 Height => Frame.Height;

    /// <summary>脏区，自上次 <see cref="ResetDirty"/> 起被改写的图层像素范围</summary>
    public RenderDirtyRegion DirtyRegion => Canvas.DirtyRegion;
    #endregion

    #region 构造
    /// <summary>创建指定尺寸与格式的离屏图层</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式，需与父画布一致</param>
    /// <param name="left">图层左上角在父画布中的设备坐标 X</param>
    /// <param name="top">图层左上角在父画布中的设备坐标 Y</param>
    public RenderLayer(Int32 width, Int32 height, PixelFormat format, Int32 left, Int32 top)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Layer width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Layer height must be positive");

        Frame = ImageFrame.Create(width, height, format);
        Canvas = new RenderCanvas(Frame);
        Left = left;
        Top = top;
    }

    /// <summary>创建与父画布同格式的离屏图层</summary>
    /// <param name="canvas">父画布，用于确定像素格式</param>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="left">图层左上角在父画布中的设备坐标 X</param>
    /// <param name="top">图层左上角在父画布中的设备坐标 Y</param>
    public RenderLayer(RenderCanvas canvas, Int32 width, Int32 height, Int32 left, Int32 top)
        : this(width, height, canvas?.Format ?? throw new ArgumentNullException(nameof(canvas)), left, top) { }
    #endregion

    #region 方法
    /// <summary>把离屏画布上的同一批绘制按脏区合成回父画布</summary>
    /// <param name="target">父画布，像素格式必须与图层一致</param>
    /// <param name="dirty">要合成的脏区；null 表示使用图层自身的 <see cref="DirtyRegion"/></param>
    /// <returns>实际覆盖到父画布上的区域，没有可覆盖区域时为空矩形</returns>
    /// <remarks>
    /// 只覆盖脏区与图层、父画布三者的交集，脏区之外的父画布像素保持不变；
    /// 合成完成后不会自动清空脏区，调用方按需调用 <see cref="ResetDirty"/>。
    /// </remarks>
    public ImageRect Composite(RenderCanvas target, RenderDirtyRegion dirty = null)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (target.Format != Frame.Format)
            throw new ArgumentException("The layer pixel format does not match the target canvas.", nameof(target));

        var region = dirty ?? Canvas.DirtyRegion;
        if (region.IsEmpty) return default;

        // 图层坐标加上偏移后与父画布求交
        var left = Math.Max(0, Left + region.Left);
        var top = Math.Max(0, Top + region.Top);
        var right = Math.Min(target.Width, Left + region.Right);
        var bottom = Math.Min(target.Height, Top + region.Bottom);
        if (left >= right || top >= bottom) return default;

        var bpp = Frame.Format.GetBytesPerPixel();
        var targetPixels = target.Target.GetPixelSpan();
        var stride = target.Target.Stride;

        // 源区域在图层中的偏移，注意父画布越界时起点可能被裁剪
        var sourceX = left - Left;
        var sourceY = top - Top;
        var rowBytes = (right - left) * bpp;
        for (var y = 0; y < bottom - top; y++)
        {
            var source = Frame.GetRowSpan(sourceY + y).Slice(sourceX * bpp, rowBytes);
            source.CopyTo(targetPixels.Slice((top + y) * stride + left * bpp, rowBytes));
        }

        return new ImageRect(left, top, right - left, bottom - top);
    }

    /// <summary>清空图层脏区，表示已有内容已合成</summary>
    public void ResetDirty() => Canvas.ResetDirty();

    #endregion
}
