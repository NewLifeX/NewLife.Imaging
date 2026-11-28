namespace NewLife.Imaging.Drawing;

/// <summary>画布裁剪区域与蒙版</summary>
/// <remarks>
/// 裁剪区域限定后续绘制的矩形范围，蒙版按灰度覆盖度（0 全透明、255 全绘制）逐像素衰减 Alpha。
/// 两者都可随时重置；<see cref="ImageCanvas.Frame"/> 的整幅操作（如 Clear）不受影响。
/// </remarks>
public sealed partial class ImageCanvas
{
    private Boolean _hasClip;
    private Int32 _clipLeft, _clipTop, _clipRight, _clipBottom;
    private ImageFrame _mask;

    #region 裁剪区域
    /// <summary>设置矩形裁剪区域</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <remarks>区域与画布求交，超出部分自动忽略；宽或高小于等于 0 时后续绘制全部被裁掉。</remarks>
    public void SetClip(Int32 x, Int32 y, Int32 width, Int32 height)
    {
        _clipLeft = Math.Max(0, x);
        _clipTop = Math.Max(0, y);
        _clipRight = (Int32)Math.Min((Int64)x + Math.Max(0, width), Width);
        _clipBottom = (Int32)Math.Min((Int64)y + Math.Max(0, height), Height);
        _hasClip = true;
    }

    /// <summary>取消裁剪区域</summary>
    public void ResetClip() => _hasClip = false;

    /// <summary>当前裁剪区域，未设置时为整幅画布</summary>
    public (Int32 X, Int32 Y, Int32 Width, Int32 Height) Clip => _hasClip
        ? (_clipLeft, _clipTop, Math.Max(0, _clipRight - _clipLeft), Math.Max(0, _clipBottom - _clipTop))
        : (0, 0, Width, Height);
    #endregion

    #region 蒙版
    /// <summary>设置灰度蒙版</summary>
    /// <param name="mask">蒙版帧，必须是 Gray8 且与画布同尺寸</param>
    /// <remarks>蒙版值作为覆盖率乘到 Alpha 上：0 不绘制，255 完全绘制。</remarks>
    public void SetMask(ImageFrame mask)
    {
        if (mask == null) throw new ArgumentNullException(nameof(mask));
        if (mask.Format != PixelFormat.Gray8) throw new ArgumentException("Mask must be Gray8", nameof(mask));
        if (mask.Width != Width || mask.Height != Height) throw new ArgumentException("Mask size must match the canvas", nameof(mask));

        _mask = mask;
    }

    /// <summary>取消蒙版</summary>
    public void ClearMask() => _mask = null;

    /// <summary>当前蒙版，未设置时为 null</summary>
    public ImageFrame Mask => _mask;
    #endregion

    #region 内部
    /// <summary>判断坐标是否被裁剪区域接受</summary>
    private Boolean InClip(Int32 x, Int32 y) => !_hasClip || (x >= _clipLeft && x < _clipRight && y >= _clipTop && y < _clipBottom);

    /// <summary>按蒙版衰减 Alpha</summary>
    private Byte ApplyMask(Int32 x, Int32 y, Byte alpha)
    {
        var mask = _mask;
        if (mask == null) return alpha;

        var coverage = mask.GetPixelSpan()[y * mask.Stride + x];

        return coverage >= 255 ? alpha : (Byte)(alpha * coverage / 255);
    }
    #endregion
}
