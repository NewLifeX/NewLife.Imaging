namespace NewLife.Imaging.Rendering;

/// <summary>绘制样式：填充、描边或两者都画</summary>
public enum RenderPaintStyle
{
    /// <summary>只填充</summary>
    Fill = 0,

    /// <summary>只描边</summary>
    Stroke = 1,

    /// <summary>先填充再描边</summary>
    FillAndStroke = 2
}

/// <summary>描边线帽样式</summary>
public enum RenderLineCap
{
    /// <summary>平头，线条在端点处直接结束</summary>
    Butt = 0,

    /// <summary>圆头，以端点为中心画半圆</summary>
    Round = 1,

    /// <summary>方头，向端点外延伸半个线宽</summary>
    Square = 2
}

/// <summary>描边拐角样式</summary>
public enum RenderLineJoin
{
    /// <summary>尖角，超过斜接限制时退化为斜切</summary>
    Miter = 0,

    /// <summary>圆角</summary>
    Round = 1,

    /// <summary>斜切角</summary>
    Bevel = 2
}

/// <summary>着色器平铺模式</summary>
public enum RenderTileMode
{
    /// <summary>超出范围时钳制到边缘颜色</summary>
    Clamp = 0,

    /// <summary>重复平铺</summary>
    Repeat = 1,

    /// <summary>镜像重复平铺</summary>
    Mirror = 2
}

/// <summary>图片采样模式</summary>
public enum RenderSamplingMode
{
    /// <summary>最近邻，放大时保留硬边</summary>
    Nearest = 0,

    /// <summary>双线性插值，缩放时更平滑</summary>
    Bilinear = 1
}

/// <summary>混合模式</summary>
/// <remarks>
/// 前 13 种为 Porter-Duff 合成模式，其后 11 种为可分离混合模式，
/// 最后 4 种为不可分离混合模式；公式遵循 W3C Compositing and Blending Level 1。
/// </remarks>
public enum RenderBlendMode
{
    /// <summary>源覆盖目标，默认</summary>
    SourceOver = 0,

    /// <summary>只保留源</summary>
    Source = 1,

    /// <summary>清空目标</summary>
    Clear = 2,

    /// <summary>源与目标 Alpha 相交部分</summary>
    SrcIn = 3,

    /// <summary>源位于目标之外的部分</summary>
    SrcOut = 4,

    /// <summary>源覆盖在目标 Alpha 范围内的部分</summary>
    SrcATop = 5,

    /// <summary>只保留目标</summary>
    Destination = 6,

    /// <summary>目标与源 Alpha 相交部分</summary>
    DestIn = 7,

    /// <summary>目标位于源之外的部分</summary>
    DestOut = 8,

    /// <summary>目标覆盖在源 Alpha 范围内的部分</summary>
    DestATop = 9,

    /// <summary>目标覆盖源</summary>
    DestOver = 10,

    /// <summary>源与目标不相交的部分</summary>
    Xor = 11,

    /// <summary>源与目标相加并钳制</summary>
    Plus = 12,

    /// <summary>正片叠底</summary>
    Multiply = 13,

    /// <summary>滤色</summary>
    Screen = 14,

    /// <summary>叠加</summary>
    Overlay = 15,

    /// <summary>变暗</summary>
    Darken = 16,

    /// <summary>变亮</summary>
    Lighten = 17,

    /// <summary>颜色减淡</summary>
    ColorDodge = 18,

    /// <summary>颜色加深</summary>
    ColorBurn = 19,

    /// <summary>强光</summary>
    HardLight = 20,

    /// <summary>柔光</summary>
    SoftLight = 21,

    /// <summary>差值</summary>
    Difference = 22,

    /// <summary>排除</summary>
    Exclusion = 23,

    /// <summary>色相</summary>
    Hue = 24,

    /// <summary>饱和度</summary>
    Saturation = 25,

    /// <summary>颜色</summary>
    Color = 26,

    /// <summary>明度</summary>
    Luminosity = 27
}
