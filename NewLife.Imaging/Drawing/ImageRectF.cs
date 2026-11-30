namespace NewLife.Imaging.Drawing;

/// <summary>二维浮点矩形</summary>
/// <remarks>与 <see cref="ImagePointF"/> 配套的浮点矩形，用于渲染引擎的裁剪、绘制目标与包围盒。</remarks>
public readonly struct ImageRectF
{
    #region 属性
    /// <summary>左上角 X 坐标</summary>
    public Single X { get; }

    /// <summary>左上角 Y 坐标</summary>
    public Single Y { get; }

    /// <summary>宽度，必须为非负值</summary>
    public Single Width { get; }

    /// <summary>高度，必须为非负值</summary>
    public Single Height { get; }

    /// <summary>右边界坐标（不含）</summary>
    public Single Right => X + Width;

    /// <summary>下边界坐标（不含）</summary>
    public Single Bottom => Y + Height;

    /// <summary>是否为空矩形</summary>
    public Boolean IsEmpty => Width <= 0 || Height <= 0;
    #endregion

    #region 构造
    /// <summary>用左上角坐标与宽高创建矩形</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    public ImageRectF(Single x, Single y, Single width, Single height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }
    #endregion

    #region 方法
    /// <summary>用四条边坐标创建矩形</summary>
    /// <param name="left">左边界</param>
    /// <param name="top">上边界</param>
    /// <param name="right">右边界</param>
    /// <param name="bottom">下边界</param>
    /// <returns>左上角坐标与宽高构成的矩形</returns>
    public static ImageRectF FromLtrb(Single left, Single top, Single right, Single bottom) =>
        new(left, top, right - left, bottom - top);

    /// <summary>判断点是否位于矩形内，右边界与下边界不含</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <returns>点位于矩形内时返回 true</returns>
    public Boolean Contains(Single x, Single y) => x >= X && x < Right && y >= Y && y < Bottom;

    /// <summary>格式化为坐标与宽高</summary>
    /// <returns>形如 (x, y, width, height) 的字符串</returns>
    public override String ToString() => $"({X}, {Y}, {Width}, {Height})";
    #endregion
}
