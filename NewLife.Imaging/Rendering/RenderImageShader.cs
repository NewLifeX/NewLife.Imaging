using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Rendering;

/// <summary>图片着色器，把一张图片按平铺模式作为颜色来源</summary>
/// <remarks>
/// <see cref="Matrix"/> 把图片像素坐标映射到用户空间；绘制时用其逆矩阵把用户坐标映射回图片坐标。
/// 采样使用最近邻，适合平铺背景与纹理；需要缩放质量的单图绘制请使用画布的 DrawImage。
/// </remarks>
public sealed class ImageShader : RenderShader
{
    #region 属性
    /// <summary>源图片</summary>
    public ImageFrame Image { get; }

    /// <summary>平铺模式</summary>
    public RenderTileMode TileMode { get; }

    /// <summary>图片坐标到用户空间的变换矩阵</summary>
    public ImageMatrix Matrix { get; }

    private readonly ImageMatrix _inverse;
    private readonly Boolean _invertible;
    #endregion

    #region 构造
    /// <summary>用图片、平铺模式与变换矩阵创建图片着色器</summary>
    /// <param name="image">源图片</param>
    /// <param name="tileMode">平铺模式</param>
    /// <param name="matrix">图片坐标到用户空间的变换矩阵，null 表示单位矩阵</param>
    public ImageShader(ImageFrame image, RenderTileMode tileMode = RenderTileMode.Repeat, ImageMatrix? matrix = null)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        TileMode = tileMode;
        Matrix = matrix ?? ImageMatrix.Identity;
        _invertible = Matrix.TryInvert(out _inverse);
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public override void GetColorAt(Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        r = g = b = a = 0;
        if (!_invertible) return;

        _inverse.TransformPoint(x, y, out var ix, out var iy);

        var width = Image.Width;
        var height = Image.Height;

        switch (TileMode)
        {
            case RenderTileMode.Repeat:
                ix -= (Single)Math.Floor(ix / width) * width;
                iy -= (Single)Math.Floor(iy / height) * height;
                break;

            case RenderTileMode.Mirror:
                ix = Mirror(ix, width);
                iy = Mirror(iy, height);
                break;

            default:
                if (ix < 0) ix = 0;
                if (iy < 0) iy = 0;
                if (ix > width - 1) ix = width - 1;
                if (iy > height - 1) iy = height - 1;
                break;
        }

        var px = (Int32)ix;
        var py = (Int32)iy;
        if ((UInt32)px >= (UInt32)width || (UInt32)py >= (UInt32)height) return;

        ImagePixels.Read(Image.GetPixelSpan(), py * Image.Stride + px * Image.Format.GetBytesPerPixel(), Image.Format, out r, out g, out b, out a);
    }

    private static Single Mirror(Single value, Int32 size)
    {
        var period = size * 2.0;
        var t = value % period;
        if (t < 0) t += period;
        if (t > size) t = period - t;

        return (Single)t;
    }
    #endregion
}
