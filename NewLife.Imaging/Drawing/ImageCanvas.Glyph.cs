using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Drawing;

/// <summary>画布字形绘制与波形扭曲</summary>
/// <remarks>
/// 字形以 8 位覆盖率位图表示，绘制时通过逆变换逐像素采样，支持缩放、旋转与错切。
/// 每个设备像素取 4×4 个子样本做面积近似，因此点阵字形放大或旋转后仍有平滑边缘。
/// 波形扭曲按行或列位移整幅图像，用于验证码等需要破坏字形规整性的场景。
/// </remarks>
public sealed partial class ImageCanvas
{
    #region 字形绘制
    /// <summary>绘制单个字形</summary>
    /// <param name="glyphs">字形来源</param>
    /// <param name="ch">字符</param>
    /// <param name="x">字形左上角 X 坐标</param>
    /// <param name="y">字形左上角 Y 坐标</param>
    /// <param name="color">颜色</param>
    /// <param name="scale">缩放比例</param>
    /// <param name="rotationDegrees">旋转角度（度），绕字形中心旋转</param>
    /// <param name="shearX">X 方向错切弧度，随 Y 偏移</param>
    /// <param name="shearY">Y 方向错切弧度，随 X 偏移</param>
    /// <returns>字符存在并完成绘制时返回 true</returns>
    public Boolean DrawGlyph(IGlyphSource glyphs, Char ch, Single x, Single y, ImageColor color, Single scale = 1, Single rotationDegrees = 0, Single shearX = 0, Single shearY = 0)
    {
        if (glyphs == null) throw new ArgumentNullException(nameof(glyphs));
        if (scale <= 0) return false;
        if (!glyphs.TryGetGlyph(ch, out var glyph)) return false;

        var centerX = glyph.Width * scale / 2;
        var centerY = glyph.Height * scale / 2;
        var transform = ImageMatrix.CreateTranslation(-glyph.Width / 2f, -glyph.Height / 2f)
            .Multiply(ImageMatrix.CreateScale(scale, scale))
            .Multiply(ImageMatrix.CreateSkew(shearX, shearY))
            .Multiply(ImageMatrix.CreateRotationDegrees(rotationDegrees))
            .Multiply(ImageMatrix.CreateTranslation(x + centerX, y + centerY));

        if (!transform.TryInvert(out var inverse)) return false;

        // 变换后四角包围盒
        var minX = Single.MaxValue;
        var minY = Single.MaxValue;
        var maxX = Single.MinValue;
        var maxY = Single.MinValue;
        for (var i = 0; i < 4; i++)
        {
            var cornerX = (i & 1) == 0 ? 0 : glyph.Width;
            var cornerY = (i & 2) == 0 ? 0 : glyph.Height;
            transform.TransformPoint(cornerX, cornerY, out var deviceX, out var deviceY);
            if (deviceX < minX) minX = deviceX;
            if (deviceY < minY) minY = deviceY;
            if (deviceX > maxX) maxX = deviceX;
            if (deviceY > maxY) maxY = deviceY;
        }

        var left = Math.Max(0, (Int32)Math.Floor(minX));
        var top = Math.Max(0, (Int32)Math.Floor(minY));
        var right = Math.Min(Width, (Int32)Math.Ceiling(maxX));
        var bottom = Math.Min(Height, (Int32)Math.Ceiling(maxY));
        if (left >= right || top >= bottom) return true;

        const Int32 subSamples = 4;
        var sampleCount = subSamples * subSamples;

        for (var py = top; py < bottom; py++)
        {
            for (var px = left; px < right; px++)
            {
                var sum = 0.0;
                for (var sy = 0; sy < subSamples; sy++)
                {
                    for (var sx = 0; sx < subSamples; sx++)
                    {
                        inverse.TransformPoint(
                            px + (sx + 0.5f) / subSamples,
                            py + (sy + 0.5f) / subSamples,
                            out var glyphX, out var glyphY);
                        sum += SampleGlyph(glyph, glyphX, glyphY);
                    }
                }

                var coverage = sum / sampleCount / 255;
                if (coverage <= 0) continue;

                PlotCoverage(px, py, color, coverage);
            }
        }

        return true;
    }

    /// <summary>按字形来源绘制字符串</summary>
    /// <param name="text">文本</param>
    /// <param name="glyphs">字形来源</param>
    /// <param name="x">起始 X 坐标</param>
    /// <param name="y">起始 Y 坐标</param>
    /// <param name="color">颜色</param>
    /// <param name="scale">缩放比例</param>
    /// <param name="rotationDegrees">每个字符的旋转角度（度）</param>
    /// <param name="shearX">X 方向错切弧度</param>
    /// <param name="shearY">Y 方向错切弧度</param>
    /// <param name="spacing">字符间距（像素）</param>
    /// <returns>文本占用的宽度与高度（像素）</returns>
    public (Single Width, Single Height) DrawText(String text, IGlyphSource glyphs, Single x, Single y, ImageColor color, Single scale = 1, Single rotationDegrees = 0, Single shearX = 0, Single shearY = 0, Single spacing = 0)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        if (glyphs == null) throw new ArgumentNullException(nameof(glyphs));

        var cursor = 0f;
        var height = 0f;
        foreach (var ch in text)
        {
            if (!glyphs.TryGetGlyph(ch, out var glyph)) continue;

            DrawGlyph(glyphs, ch, x + cursor, y, color, scale, rotationDegrees, shearX, shearY);
            cursor += glyph.Advance * scale + spacing;

            var glyphHeight = glyph.Height * scale;
            if (glyphHeight > height) height = glyphHeight;
        }

        return (cursor, height);
    }

    private static Double SampleGlyph(BitmapGlyph glyph, Single x, Single y)
    {
        // 覆盖率网格的像素中心位于整数 +0.5
        var sampleX = x - 0.5f;
        var sampleY = y - 0.5f;
        var width = glyph.Width;
        var height = glyph.Height;
        if (sampleX < -0.5f || sampleY < -0.5f || sampleX > width - 0.5f || sampleY > height - 0.5f) return 0;

        var x0 = (Int32)Math.Floor(sampleX);
        var y0 = (Int32)Math.Floor(sampleY);
        var fractionX = sampleX - x0;
        var fractionY = sampleY - y0;
        var x1 = x0 + 1;
        var y1 = y0 + 1;

        if (x0 < 0)
        {
            x0 = 0;
            x1 = 0;
            fractionX = 0;
        }
        if (y0 < 0)
        {
            y0 = 0;
            y1 = 0;
            fractionY = 0;
        }
        if (x0 >= width) x0 = width - 1;
        if (y0 >= height) y0 = height - 1;
        if (x1 >= width) x1 = width - 1;
        if (y1 >= height) y1 = height - 1;

        var coverage = glyph.Coverage;
        var v00 = coverage[y0 * width + x0];
        var v10 = coverage[y0 * width + x1];
        var v01 = coverage[y1 * width + x0];
        var v11 = coverage[y1 * width + x1];

        var top = v00 + (v10 - v00) * fractionX;
        var bottom = v01 + (v11 - v01) * fractionX;

        return top + (bottom - top) * fractionY;
    }
    #endregion

    #region 波形扭曲
    /// <summary>按正弦波形扭曲整幅图像</summary>
    /// <param name="amplitude">最大位移（像素），0 表示不处理</param>
    /// <param name="frequency">波数，沿图像宽度或高度方向的完整周期数</param>
    /// <param name="vertical">为 true 时按 X 位移 Y，否则按 Y 位移 X</param>
    /// <remarks>就地改写当前帧，使用双线性采样，边缘像素钳制到画布内。</remarks>
    public void DistortWave(Single amplitude, Single frequency, Boolean vertical = false)
    {
        if (amplitude <= 0 || frequency <= 0 || Width == 0 || Height == 0) return;

        var source = Frame.Clone();
        var sourceCanvas = new ImageCanvas(source);
        var width = Width;
        var height = Height;
        var pixels = Frame.GetPixelSpan();
        var format = Frame.Format;
        var stride = Frame.Stride;
        var bytesPerPixel = _bytesPerPixel;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var sourceX = (Single)x;
                var sourceY = (Single)y;
                if (vertical)
                    sourceY += amplitude * (Single)Math.Sin(2 * Math.PI * frequency * x / width);
                else
                    sourceX += amplitude * (Single)Math.Sin(2 * Math.PI * frequency * y / height);

                // 直接写入采样结果，避免对半透明帧重复合成
                var color = SampleFrame(sourceCanvas, sourceX, sourceY);
                ImagePixels.Write(pixels, y * stride + x * bytesPerPixel, format, color.R, color.G, color.B, color.A);
            }
        }
    }

    private static ImageColor SampleFrame(ImageCanvas canvas, Single x, Single y)
    {
        var width = canvas.Width;
        var height = canvas.Height;
        if (x < 0) x = 0;
        else if (x > width - 1) x = width - 1;
        if (y < 0) y = 0;
        else if (y > height - 1) y = height - 1;

        var x0 = (Int32)Math.Floor(x);
        var y0 = (Int32)Math.Floor(y);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var fractionX = x - x0;
        var fractionY = y - y0;

        var c00 = canvas.GetPixel(x0, y0);
        var c10 = canvas.GetPixel(x1, y0);
        var c01 = canvas.GetPixel(x0, y1);
        var c11 = canvas.GetPixel(x1, y1);

        return ImageColor.FromArgb(
            MixBilinear(c00.A, c10.A, c01.A, c11.A, fractionX, fractionY),
            MixBilinear(c00.R, c10.R, c01.R, c11.R, fractionX, fractionY),
            MixBilinear(c00.G, c10.G, c01.G, c11.G, fractionX, fractionY),
            MixBilinear(c00.B, c10.B, c01.B, c11.B, fractionX, fractionY));
    }

    private static Byte MixBilinear(Byte v00, Byte v10, Byte v01, Byte v11, Single fractionX, Single fractionY)
    {
        var top = v00 + (v10 - v00) * fractionX;
        var bottom = v01 + (v11 - v01) * fractionX;
        var value = top + (bottom - top) * fractionY;

        return value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5f);
    }
    #endregion
}
