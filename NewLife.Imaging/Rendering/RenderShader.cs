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

    /// <summary>取某个设备行上的采样基准，供混合器按行增量求值</summary>
    /// <param name="y">设备行号</param>
    /// <param name="x">该行起始像素中心的用户空间 X 坐标</param>
    /// <param name="baseY">该行像素中心的用户空间 Y 坐标</param>
    /// <param name="inverse">画布变换的逆矩阵，用于把设备步进换算成用户空间步进</param>
    /// <returns>行内采样基准；默认不可用，表示逐像素调用 <see cref="GetColorAt"/></returns>
    /// <remarks>渐变类着色器在每一行内只沿一个方向线性变化，可按行求出基准与步进，避免逐像素重复运算（FX-3）。</remarks>
    public virtual RenderSampleBase GetRowSample(Int32 y, Single x, Single baseY, ImageMatrix inverse) => RenderSampleBase.None;
}

/// <summary>着色器行内采样基准</summary>
/// <remarks>
/// <see cref="T0"/> 为行首像素中心的渐变参数，<see cref="Step"/> 为每前进一个设备像素的参数增量；
/// 混合器按 t += Step 逐像素推进，避免逐像素重新做向量运算。
/// </remarks>
public readonly struct RenderSampleBase
{
    /// <summary>不可用的默认值</summary>
    public static readonly RenderSampleBase None = default;

    /// <summary>是否可用</summary>
    public readonly Boolean IsValid;

    /// <summary>行首像素中心的渐变参数</summary>
    public readonly Double T0;

    /// <summary>每个设备像素的渐变参数增量</summary>
    public readonly Double Step;

    /// <summary>创建行内采样基准</summary>
    /// <param name="t0">行首像素中心的渐变参数</param>
    /// <param name="step">每个设备像素的渐变参数增量</param>
    public RenderSampleBase(Double t0, Double step)
    {
        IsValid = true;
        T0 = t0;
        Step = step;
    }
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
