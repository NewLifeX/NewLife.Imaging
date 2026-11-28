namespace NewLife.Imaging.Drawing;

/// <summary>绘制颜色，使用 8 位直通 Alpha（非预乘）表示 RGBA</summary>
/// <remarks>与 <see cref="PixelFormat"/> 解耦的通用颜色值，供画布与绘制原语使用。</remarks>
public readonly struct ImageColor : IEquatable<ImageColor>
{
    #region 属性
    /// <summary>红色分量</summary>
    public Byte R { get; }

    /// <summary>绿色分量</summary>
    public Byte G { get; }

    /// <summary>蓝色分量</summary>
    public Byte B { get; }

    /// <summary>透明分量，255 表示不透明，0 表示全透明</summary>
    public Byte A { get; }
    #endregion

    #region 静态
    /// <summary>白色（255,255,255,255）</summary>
    public static ImageColor White => new(255, 255, 255);

    /// <summary>黑色（0,0,0,255）</summary>
    public static ImageColor Black => new(0, 0, 0);

    /// <summary>红色（255,0,0,255）</summary>
    public static ImageColor Red => new(255, 0, 0);

    /// <summary>绿色（0,255,0,255）</summary>
    public static ImageColor Green => new(0, 255, 0);

    /// <summary>蓝色（0,0,255,255）</summary>
    public static ImageColor Blue => new(0, 0, 255);

    /// <summary>全透明（0,0,0,0）</summary>
    public static ImageColor Transparent => new(0, 0, 0, 0);

    /// <summary>使用 RGB 分量创建不透明颜色</summary>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <returns>Alpha 为 255 的颜色</returns>
    public static ImageColor FromRgb(Byte r, Byte g, Byte b) => new(r, g, b, 255);

    /// <summary>使用 ARGB 分量创建颜色</summary>
    /// <param name="a">透明分量</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <returns>指定分量的颜色</returns>
    public static ImageColor FromArgb(Byte a, Byte r, Byte g, Byte b) => new(r, g, b, a);
    #endregion

    #region 构造
    /// <summary>使用 RGBA 分量创建颜色</summary>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量，默认 255</param>
    public ImageColor(Byte r, Byte g, Byte b, Byte a = 255)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }
    #endregion

    #region 方法
    /// <summary>判断两个颜色是否相同</summary>
    /// <param name="other">另一个颜色</param>
    /// <returns>RGBA 四个分量完全相同时返回 true</returns>
    public Boolean Equals(ImageColor other) => R == other.R && G == other.G && B == other.B && A == other.A;

    /// <summary>判断与另一个对象是否表示相同颜色</summary>
    /// <param name="obj">待比较对象</param>
    /// <returns>对象为 <see cref="ImageColor"/> 且分量相同时返回 true</returns>
    public override Boolean Equals(Object obj) => obj is ImageColor other && Equals(other);

    /// <summary>获取哈希值</summary>
    /// <returns>由 ARGB 分量拼成的哈希值</returns>
    public override Int32 GetHashCode() => (A << 24) | (R << 16) | (G << 8) | B;

    /// <summary>格式化为十六进制颜色</summary>
    /// <returns>形如 #AARRGGBB 的字符串</returns>
    public override String ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
    #endregion
}
