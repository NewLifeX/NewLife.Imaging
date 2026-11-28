using NewLife.Imaging.Processing;
using System.Runtime.InteropServices;

namespace NewLife.Imaging.Drawing;

/// <summary>图像画布，在 <see cref="ImageFrame"/> 上直接绘制颜色、图形与文字</summary>
/// <remarks>
/// 画布直接改写所持图像帧的像素缓冲区，不复制数据；同一帧可多次创建画布。
/// 所有坐标按图像边界自动裁剪，越界不抛异常，便于绘制部分位于画外的图形。
/// 32 位格式按 Source Over 规则做 Alpha 混合，24 位与 Gray8 格式忽略 Alpha。
/// </remarks>
public sealed partial class ImageCanvas
{
    #region 属性
    /// <summary>底层图像帧</summary>
    public ImageFrame Frame { get; }

    /// <summary>画布宽度（像素）</summary>
    public Int32 Width => Frame.Width;

    /// <summary>画布高度（像素）</summary>
    public Int32 Height => Frame.Height;

    private readonly Int32 _bytesPerPixel;
    #endregion

    #region 构造
    /// <summary>在指定图像帧上创建画布</summary>
    /// <param name="frame">底层图像帧，画布直接改写其像素缓冲区</param>
    public ImageCanvas(ImageFrame frame)
    {
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        _bytesPerPixel = frame.Format.GetBytesPerPixel();
    }
    #endregion

    #region 像素读写
    /// <summary>用指定颜色填充整幅画布</summary>
    /// <param name="color">填充颜色</param>
    public void Clear(ImageColor color)
    {
        var frame = Frame;
        var pixels = frame.GetPixelSpan();
        var bytesPerPixel = _bytesPerPixel;
        var rowBytes = frame.Width * bytesPerPixel;

        // 32 位不透明色按 UInt32 整行填充，省去逐像素格式分派
        if (bytesPerPixel == 4 && color.A == 255)
        {
            var packed = PackRgba(frame.Format, color);
            for (var y = 0; y < frame.Height; y++)
                MemoryMarshal.Cast<Byte, UInt32>(pixels.Slice(y * frame.Stride, rowBytes)).Fill(packed);
            return;
        }

        for (var y = 0; y < frame.Height; y++)
        {
            var row = pixels.Slice(y * frame.Stride, rowBytes);
            for (var x = 0; x < row.Length; x += bytesPerPixel)
                ImagePixels.Write(row, x, frame.Format, color.R, color.G, color.B, color.A);
        }
    }

    /// <summary>设置单个像素的颜色，坐标越界时忽略</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <param name="color">颜色，32 位格式按 Alpha 混合</param>
    public void SetPixel(Int32 x, Int32 y, ImageColor color) => SetPixel(Frame.GetPixelSpan(), x, y, color);

    private void SetPixel(Span<Byte> pixels, Int32 x, Int32 y, ImageColor color)
    {
        var frame = Frame;
        if ((UInt32)x >= (UInt32)frame.Width || (UInt32)y >= (UInt32)frame.Height) return;
        if (!InClip(x, y)) return;

        var alpha = ApplyMask(x, y, color.A);
        ImagePixels.Blend(pixels, y * frame.Stride + x * _bytesPerPixel, frame.Format, color.R, color.G, color.B, alpha);
    }

    /// <summary>读取单个像素的颜色，坐标越界时返回全透明</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <returns>像素颜色；Gray8 返回 R=G=B=灰度，Alpha 为 255</returns>
    public ImageColor GetPixel(Int32 x, Int32 y)
    {
        var frame = Frame;
        if ((UInt32)x >= (UInt32)frame.Width || (UInt32)y >= (UInt32)frame.Height) return ImageColor.Transparent;

        ImagePixels.Read(frame.GetPixelSpan(), y * frame.Stride + x * _bytesPerPixel, frame.Format, out var r, out var g, out var b, out var a);

        return new ImageColor(r, g, b, a);
    }
    #endregion

    #region 图形绘制
    /// <summary>绘制直线段</summary>
    /// <param name="x0">起点 X 坐标</param>
    /// <param name="y0">起点 Y 坐标</param>
    /// <param name="x1">终点 X 坐标</param>
    /// <param name="y1">终点 Y 坐标</param>
    /// <param name="color">颜色</param>
    /// <remarks>使用 Bresenham 整数算法，超出画布的部分自动裁剪。</remarks>
    public void DrawLine(Int32 x0, Int32 y0, Int32 x1, Int32 y1, ImageColor color)
    {
        var pixels = Frame.GetPixelSpan();
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;

        while (true)
        {
            SetPixel(pixels, x0, y0, color);
            if (x0 == x1 && y0 == y1) break;

            var e2 = err * 2;
            if (e2 > -dy)
            {
                err -= dy;
                x0 += sx;
            }
            if (e2 < dx)
            {
                err += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>绘制矩形边框</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度，小于等于 0 时忽略</param>
    /// <param name="height">高度，小于等于 0 时忽略</param>
    /// <param name="color">颜色</param>
    public void DrawRectangle(Int32 x, Int32 y, Int32 width, Int32 height, ImageColor color)
    {
        if (width <= 0 || height <= 0) return;

        var right = (Int32)Math.Min((Int64)x + width - 1, Int32.MaxValue);
        var bottom = (Int32)Math.Min((Int64)y + height - 1, Int32.MaxValue);

        DrawLine(x, y, right, y, color);
        if (bottom != y) DrawLine(x, bottom, right, bottom, color);
        if (bottom != y) DrawLine(x, y, x, bottom, color);
        if (right != x) DrawLine(right, y, right, bottom, color);
    }

    /// <summary>填充矩形区域</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度，小于等于 0 时忽略</param>
    /// <param name="height">高度，小于等于 0 时忽略</param>
    /// <param name="color">颜色</param>
    public void FillRectangle(Int32 x, Int32 y, Int32 width, Int32 height, ImageColor color)
    {
        if (width <= 0 || height <= 0) return;

        var left = Math.Max(x, 0);
        var top = Math.Max(y, 0);
        var right = (Int32)Math.Min((Int64)x + width, Width);
        var bottom = (Int32)Math.Min((Int64)y + height, Height);
        if (right <= left || bottom <= top) return;

        var frame = Frame;
        var pixels = frame.GetPixelSpan();

        // 32 位不透明色按 UInt32 整行填充，省去逐像素格式分派；有裁剪或蒙版时退回逐像素
        if (_bytesPerPixel == 4 && color.A == 255 && !_hasClip && _mask == null)
        {
            var packed = PackRgba(frame.Format, color);
            var length = (right - left) * 4;
            for (var py = top; py < bottom; py++)
                MemoryMarshal.Cast<Byte, UInt32>(pixels.Slice(py * frame.Stride + left * 4, length)).Fill(packed);
            return;
        }

        for (var py = top; py < bottom; py++)
        {
            for (var px = left; px < right; px++) SetPixel(pixels, px, py, color);
        }
    }
    #endregion

    #region 文字绘制
    /// <summary>绘制文本</summary>
    /// <param name="text">文本，支持 \n 换行，未收录字符回退为 '?'</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="color">颜色，32 位格式按 Alpha 混合</param>
    /// <param name="scale">字符放大倍数，1 表示 8x8 原始大小</param>
    /// <returns>文本占用的宽度与高度（像素），文本为空时均为 0</returns>
    /// <remarks>使用 <see cref="BitmapFont"/> 内置 8x8 点阵字体，等宽排版；需要 8x16 字形时用 scaleX=1、scaleY=2。</remarks>
    public (Int32 Width, Int32 Height) DrawText(String text, Int32 x, Int32 y, ImageColor color, Int32 scale = 1) => DrawTextCore(text, x, y, color, scale, scale, null);

    /// <summary>按横向与纵向不同倍数绘制文本</summary>
    /// <param name="text">文本，支持 \n 换行</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="color">文字颜色</param>
    /// <param name="scaleX">横向放大倍数，1 表示 8 像素宽</param>
    /// <param name="scaleY">纵向放大倍数，2 表示 16 像素高</param>
    /// <returns>文本占用的宽度与高度（像素）</returns>
    public (Int32 Width, Int32 Height) DrawText(String text, Int32 x, Int32 y, ImageColor color, Int32 scaleX, Int32 scaleY) =>
        DrawTextCore(text, x, y, color, scaleX, scaleY, null);

    /// <summary>绘制带背景色的文本</summary>
    /// <param name="text">文本，支持 \n 换行</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="color">文字颜色</param>
    /// <param name="scale">字符放大倍数</param>
    /// <param name="background">每个字符格的背景色</param>
    /// <returns>文本占用的宽度与高度（像素）</returns>
    public (Int32 Width, Int32 Height) DrawText(String text, Int32 x, Int32 y, ImageColor color, Int32 scale, ImageColor background) =>
        DrawTextCore(text, x, y, color, scale, scale, background);

    /// <summary>按横向与纵向不同倍数绘制带背景色的文本</summary>
    /// <param name="text">文本，支持 \n 换行</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="color">文字颜色</param>
    /// <param name="scaleX">横向放大倍数</param>
    /// <param name="scaleY">纵向放大倍数</param>
    /// <param name="background">每个字符格的背景色</param>
    /// <returns>文本占用的宽度与高度（像素）</returns>
    public (Int32 Width, Int32 Height) DrawText(String text, Int32 x, Int32 y, ImageColor color, Int32 scaleX, Int32 scaleY, ImageColor background) =>
        DrawTextCore(text, x, y, color, scaleX, scaleY, background);

    private (Int32 Width, Int32 Height) DrawTextCore(String text, Int32 x, Int32 y, ImageColor color, Int32 scaleX, Int32 scaleY, ImageColor? background)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        if (scaleX <= 0) throw new ArgumentOutOfRangeException(nameof(scaleX), scaleX, "ScaleX must be positive");
        if (scaleY <= 0) throw new ArgumentOutOfRangeException(nameof(scaleY), scaleY, "ScaleY must be positive");
        if (text.Length == 0) return (0, 0);

        var charWidth = BitmapFont.CharWidth * scaleX;
        var charHeight = BitmapFont.CharHeight * scaleY;
        var cursorX = x;
        var cursorY = y;
        var maxWidth = 0;
        var lines = 1;
        var pixels = Frame.GetPixelSpan();

        foreach (var ch in text)
        {
            if (ch == '\r') continue;

            if (ch == '\n')
            {
                if (cursorX - x > maxWidth) maxWidth = cursorX - x;
                cursorX = x;
                cursorY += charHeight;
                lines++;
                continue;
            }

            if (background.HasValue) FillRectangle(cursorX, cursorY, charWidth, charHeight, background.Value);

            var glyph = BitmapFont.GetGlyph(ch);
            for (var row = 0; row < BitmapFont.CharHeight; row++)
            {
                var mask = glyph[row];
                if (mask == 0) continue;

                for (var col = 0; col < BitmapFont.CharWidth; col++)
                {
                    if ((mask & (0x80 >> col)) == 0) continue;

                    var px = cursorX + col * scaleX;
                    var py = cursorY + row * scaleY;
                    for (var sy = 0; sy < scaleY; sy++)
                    {
                        for (var sx = 0; sx < scaleX; sx++)
                            SetPixel(pixels, px + sx, py + sy, color);
                    }
                }
            }

            cursorX += charWidth;
        }

        if (cursorX - x > maxWidth) maxWidth = cursorX - x;

        return (maxWidth, lines * charHeight);
    }
    #endregion

    #region 图像绘制
    /// <summary>在当前画布上绘制另一幅图像，左上角对齐到指定坐标</summary>
    /// <param name="source">源图像帧，与画布格式不同时自动转换</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <remarks>按 Alpha 规则逐像素混合，超出画布的部分自动裁剪。</remarks>
    public void DrawImage(ImageFrame source, Int32 x, Int32 y)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var frame = source.Format == Frame.Format ? source : ImageProcessor.Convert(source, Frame.Format);
        var bytesPerPixel = _bytesPerPixel;
        var srcPixels = frame.GetPixelSpan();
        var pixels = Frame.GetPixelSpan();
        for (var sy = 0; sy < frame.Height; sy++)
        {
            var row = sy * frame.Stride;
            for (var sx = 0; sx < frame.Width; sx++)
            {
                ImagePixels.Read(srcPixels, row + sx * bytesPerPixel, frame.Format, out var r, out var g, out var b, out var a);
                SetPixel(pixels, x + sx, y + sy, new ImageColor(r, g, b, a));
            }
        }
    }
    #endregion

    #region 辅助
    /// <summary>把颜色打包为 32 位的行填充值，按像素格式决定通道顺序</summary>
    private static UInt32 PackRgba(PixelFormat format, ImageColor color) => format == PixelFormat.Rgba32
        ? (UInt32)(color.R | color.G << 8 | color.B << 16 | color.A << 24)
        : (UInt32)(color.B | color.G << 8 | color.R << 16 | color.A << 24);
    #endregion
}
