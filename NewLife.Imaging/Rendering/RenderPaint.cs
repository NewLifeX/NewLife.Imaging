using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染画笔，描述一次绘制使用的颜色、样式、描边参数与混合方式</summary>
/// <remarks>
/// 画笔只是参数集合，可重复用于多次绘制；在绘制调用开始时读取当前值，调用期间修改不影响本次绘制。
/// 着色器不为 null 时忽略 <see cref="Color"/>，由着色器按坐标计算颜色。
/// </remarks>
public sealed class RenderPaint
{
    #region 属性
    /// <summary>纯色颜色；使用着色器时忽略</summary>
    public ImageColor Color { get; set; } = ImageColor.Black;

    /// <summary>整体不透明度，0 表示全透明，1 表示不透明，默认 1</summary>
    public Single Opacity { get; set; } = 1;

    /// <summary>绘制样式，默认只填充</summary>
    public RenderPaintStyle Style { get; set; } = RenderPaintStyle.Fill;

    /// <summary>描边线宽（用户空间单位），默认 1</summary>
    public Single StrokeWidth { get; set; } = 1;

    /// <summary>线帽样式，默认平头</summary>
    public RenderLineCap StrokeCap { get; set; } = RenderLineCap.Butt;

    /// <summary>拐角样式，默认尖角</summary>
    public RenderLineJoin StrokeJoin { get; set; } = RenderLineJoin.Miter;

    /// <summary>斜接限制，尖角长度超过线宽一半的该倍数时退化为斜切，默认 4</summary>
    public Single MiterLimit { get; set; } = 4;

    /// <summary>虚线模式，交替表示实线段与空白段长度（用户空间单位）；null 或空数组表示实线</summary>
    public Single[] DashArray { get; set; }

    /// <summary>虚线起始相位（用户空间单位），默认 0</summary>
    public Single DashPhase { get; set; }

    /// <summary>是否启用抗锯齿，默认 true；关闭后覆盖率按 50% 阈值取整</summary>
    public Boolean AntiAlias { get; set; } = true;

    /// <summary>着色器，null 表示使用 <see cref="Color"/> 纯色填充</summary>
    public RenderShader Shader { get; set; }

    /// <summary>混合模式，默认 SourceOver</summary>
    public RenderBlendMode BlendMode { get; set; } = RenderBlendMode.SourceOver;
    #endregion
}

/// <summary>渲染画笔的运行时快照</summary>
internal sealed class RenderPaintState
{
    public ImageColor Color;
    public Single Opacity;
    public RenderShader Shader;
    public RenderBlendMode BlendMode;
    public Boolean AntiAlias;
    public RenderPaintStyle Style;
    public Single StrokeWidth;
    public RenderLineCap StrokeCap;
    public RenderLineJoin StrokeJoin;
    public Single MiterLimit;
    public Single[] DashArray;
    public Single DashPhase;

    public Boolean IsSolid => Shader == null;

    public static RenderPaintState FromPaint(RenderPaint paint)
    {
        if (paint == null) throw new ArgumentNullException(nameof(paint));

        var opacity = paint.Opacity;
        if (opacity < 0) opacity = 0;
        if (opacity > 1) opacity = 1;

        return new RenderPaintState
        {
            Color = paint.Color,
            Opacity = opacity,
            Shader = paint.Shader,
            BlendMode = paint.BlendMode,
            AntiAlias = paint.AntiAlias,
            Style = paint.Style,
            StrokeWidth = paint.StrokeWidth,
            StrokeCap = paint.StrokeCap,
            StrokeJoin = paint.StrokeJoin,
            MiterLimit = paint.MiterLimit,
            DashArray = paint.DashArray,
            DashPhase = paint.DashPhase,
        };
    }
}
