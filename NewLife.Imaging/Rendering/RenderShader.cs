using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染着色器，按用户空间坐标计算颜色</summary>
/// <remarks>
/// 画布先把设备像素中心反变换回用户空间，再调用 <see cref="GetColorAt"/>，
/// 因此着色器坐标与几何使用同一套用户空间，随画布变换一起移动、缩放与旋转。
/// </remarks>
public abstract class RenderShader
{
    /// <summary>按用户空间坐标计算颜色</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    public abstract void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a);
}

/// <summary>纯色着色器</summary>
public sealed class SolidColorShader : RenderShader
{
    #region 属性
    /// <summary>颜色</summary>
    public ImageColor Color { get; }
    #endregion

    #region 构造
    /// <summary>用指定颜色创建纯色着色器</summary>
    /// <param name="color">颜色</param>
    public SolidColorShader(ImageColor color) => Color = color;
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        r = Color.R;
        g = Color.G;
        b = Color.B;
        a = Color.A;
    }
    #endregion
}
