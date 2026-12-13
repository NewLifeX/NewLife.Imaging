using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>渐变着色器基类，统一处理色标与平铺</summary>
/// <remarks>色标按 Offset 升序排列；同一位置有多个色标时按顺序取最后一个。</remarks>
public abstract class RenderGradientShader : RenderShader
{
    #region 属性
    /// <summary>色标，已复制并按 Offset 升序排列</summary>
    public ImageGradientStop[] Stops { get; }

    /// <summary>平铺模式</summary>
    public RenderTileMode TileMode { get; }
    #endregion

    #region 构造
    /// <summary>用色标与平铺模式创建渐变着色器</summary>
    /// <param name="stops">色标，至少 1 个</param>
    /// <param name="tileMode">平铺模式</param>
    protected RenderGradientShader(ImageGradientStop[] stops, RenderTileMode tileMode)
    {
        if (stops == null) throw new ArgumentNullException(nameof(stops));
        if (stops.Length == 0) throw new ArgumentException("At least one gradient stop is required", nameof(stops));

        var copy = new ImageGradientStop[stops.Length];
        Array.Copy(stops, copy, stops.Length);
        Array.Sort(copy, static (a, b) => a.Offset.CompareTo(b.Offset));

        Stops = copy;
        TileMode = tileMode;
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override RenderSampleBase GetRowSample(Int32 y, Single x, Single baseY, ImageMatrix inverse) => RowSampleOf(x, baseY, inverse);

    /// <summary>计算行内采样基准</summary>
    /// <param name="x">该行起始像素中心的用户空间 X 坐标</param>
    /// <param name="baseY">该行像素中心的用户空间 Y 坐标</param>
    /// <param name="inverse">画布变换的逆矩阵</param>
    /// <returns>行内采样基准；默认不可用</returns>
    protected virtual RenderSampleBase RowSampleOf(Single x, Single baseY, ImageMatrix inverse) => RenderSampleBase.None;

    /// <summary>行内增量采样：把原始渐变参数 t 平铺后查色标</summary>
    /// <param name="t">原始渐变参数（未平铺）</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    /// <remarks>供混合器按 <see cref="RenderSampleBase"/> 推进参数时调用，语义与逐像素求值一致。</remarks>
    internal void SampleRow(Double t, out Byte r, out Byte g, out Byte b, out Byte a) => Sample(Tile(t), out r, out g, out b, out a);

    /// <summary>把渐变参数 t 按平铺模式映射到 0~1</summary>
    /// <param name="t">原始渐变参数</param>
    /// <returns>映射后的参数</returns>
    protected Double Tile(Double t)
    {
        switch (TileMode)
        {
            case RenderTileMode.Repeat:
                t -= Math.Floor(t);
                break;

            case RenderTileMode.Mirror:
                t %= 2;
                if (t < 0) t += 2;
                if (t > 1) t = 2 - t;
                break;

            default:
                if (t < 0) t = 0;
                if (t > 1) t = 1;
                break;
        }

        return t;
    }

    /// <summary>按参数 t 在色标之间插值</summary>
    /// <param name="t">0~1 的渐变参数</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    protected void Sample(Double t, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        var stops = Stops;
        if (stops.Length == 1 || t <= stops[0].Offset)
        {
            var color = stops[0].Color;
            r = color.R;
            g = color.G;
            b = color.B;
            a = color.A;

            return;
        }

        var last = stops.Length - 1;
        if (t >= stops[last].Offset)
        {
            var color = stops[last].Color;
            r = color.R;
            g = color.G;
            b = color.B;
            a = color.A;

            return;
        }

        // 二分查找所在区间，色标数量通常很少
        var low = 0;
        var high = last;
        while (low + 1 < high)
        {
            var mid = (low + high) >> 1;
            if (stops[mid].Offset <= t) low = mid;
            else high = mid;
        }

        var start = stops[low].Color;
        var end = stops[high].Color;
        var span = stops[high].Offset - stops[low].Offset;
        var k = span <= 0 ? 0 : (t - stops[low].Offset) / span;

        r = Lerp(start.R, end.R, k);
        g = Lerp(start.G, end.G, k);
        b = Lerp(start.B, end.B, k);
        a = Lerp(start.A, end.A, k);
    }

    private static Byte Lerp(Byte start, Byte end, Double k)
    {
        var value = start + (end - start) * k;

        return value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
    }
    #endregion
}

/// <summary>线性渐变着色器</summary>
public sealed class LinearGradientShader : RenderGradientShader
{
    #region 属性
    /// <summary>渐变起点</summary>
    public ImagePointF Start { get; }

    /// <summary>渐变终点</summary>
    public ImagePointF End { get; }

    private readonly Double _dx;
    private readonly Double _dy;
    private readonly Double _lengthSquared;
    #endregion

    #region 构造
    /// <summary>用起点、终点、色标与平铺模式创建线性渐变</summary>
    /// <param name="start">渐变起点，参数 t=0</param>
    /// <param name="end">渐变终点，参数 t=1</param>
    /// <param name="stops">色标，至少 1 个</param>
    /// <param name="tileMode">平铺模式</param>
    public LinearGradientShader(ImagePointF start, ImagePointF end, ImageGradientStop[] stops, RenderTileMode tileMode = RenderTileMode.Clamp)
        : base(stops, tileMode)
    {
        Start = start;
        End = end;
        _dx = end.X - start.X;
        _dy = end.Y - start.Y;
        _lengthSquared = _dx * _dx + _dy * _dy;
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        var t = _lengthSquared <= 1e-12
            ? 0
            : ((x - Start.X) * _dx + (y - Start.Y) * _dy) / _lengthSquared;

        Sample(Tile(t), out r, out g, out b, out a);
    }

    /// <inheritdoc/>
    protected override RenderSampleBase RowSampleOf(Single x, Single baseY, ImageMatrix inverse)
    {
        if (_lengthSquared <= 1e-12) return new RenderSampleBase(0, 0);

        // 一维线性形式 t = a·x + b·y + c：行内只算一次基准，再按设备像素步进累加
        var t0 = ((x - Start.X) * _dx + (baseY - Start.Y) * _dy) / _lengthSquared;
        var step = inverse.M11 * _dx / _lengthSquared + inverse.M21 * _dy / _lengthSquared;

        return new RenderSampleBase(t0, step);
    }
    #endregion
}

/// <summary>径向渐变着色器</summary>
public sealed class RadialGradientShader : RenderGradientShader
{
    #region 属性
    /// <summary>圆心</summary>
    public ImagePointF Center { get; }

    /// <summary>半径，必须为正</summary>
    public Single Radius { get; }
    #endregion

    #region 构造
    /// <summary>用圆心、半径、色标与平铺模式创建径向渐变</summary>
    /// <param name="center">圆心</param>
    /// <param name="radius">半径</param>
    /// <param name="stops">色标，至少 1 个</param>
    /// <param name="tileMode">平铺模式</param>
    public RadialGradientShader(ImagePointF center, Single radius, ImageGradientStop[] stops, RenderTileMode tileMode = RenderTileMode.Clamp)
        : base(stops, tileMode)
    {
        if (radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius), radius, "Radius must be positive");

        Center = center;
        Radius = radius;
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        var dx = x - Center.X;
        var dy = y - Center.Y;
        var t = Math.Sqrt(dx * dx + dy * dy) / Radius;

        Sample(Tile(t), out r, out g, out b, out a);
    }
    #endregion
}

/// <summary>扫掠渐变着色器</summary>
public sealed class SweepGradientShader : RenderGradientShader
{
    #region 属性
    /// <summary>圆心</summary>
    public ImagePointF Center { get; }

    /// <summary>起始角度（度），参数 t=0</summary>
    public Single StartAngle { get; }

    /// <summary>结束角度（度），参数 t=1</summary>
    public Single EndAngle { get; }
    #endregion

    #region 构造
    /// <summary>用圆心、角度范围、色标与平铺模式创建扫掠渐变</summary>
    /// <param name="center">圆心</param>
    /// <param name="startAngle">起始角度（度）</param>
    /// <param name="endAngle">结束角度（度）</param>
    /// <param name="stops">色标，至少 1 个</param>
    /// <param name="tileMode">平铺模式</param>
    public SweepGradientShader(ImagePointF center, Single startAngle, Single endAngle, ImageGradientStop[] stops, RenderTileMode tileMode = RenderTileMode.Clamp)
        : base(stops, tileMode)
    {
        if (endAngle <= startAngle) endAngle = startAngle + 360;

        Center = center;
        StartAngle = startAngle;
        EndAngle = endAngle;
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        var degrees = Math.Atan2(y - Center.Y, x - Center.X) * 180 / Math.PI;
        if (degrees < 0) degrees += 360;

        // 把角度对齐到起始角所在的 360 度周期
        while (degrees < StartAngle) degrees += 360;
        while (degrees > StartAngle + 360) degrees -= 360;

        var t = (degrees - StartAngle) / (EndAngle - StartAngle);

        Sample(Tile(t), out r, out g, out b, out a);
    }
    #endregion
}
