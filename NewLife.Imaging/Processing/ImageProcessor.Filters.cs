namespace NewLife.Imaging.Processing;

/// <summary>图像处理器：卷积、直方图与调色板量化</summary>
/// <remarks>
/// 与 <see cref="ImageProcessor"/> 的几何变换一样，所有方法不修改源帧并返回新帧；
/// 卷积与量化内部统一按 RGBA 处理，输出格式与源一致（Sobel 固定输出 Gray8）。
/// </remarks>
public static partial class ImageProcessor
{
    #region 卷积
    /// <summary>创建高斯卷积核</summary>
    /// <param name="size">核边长，必须为正奇数</param>
    /// <param name="sigma">标准差，小于等于 0 时按 0.3 * ((size - 1) * 0.5 - 1) + 0.8 估算</param>
    /// <returns>归一化的行优先核</returns>
    public static Double[] CreateGaussianKernel(Int32 size, Double sigma = 0)
    {
        if (size < 1 || size % 2 == 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Kernel size must be a positive odd number");
        if (sigma <= 0) sigma = 0.3 * ((size - 1) * 0.5 - 1) + 0.8;

        var kernel = new Double[size * size];
        var center = (size - 1) * 0.5;
        var sum = 0d;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x - center;
                var dy = y - center;
                var value = Math.Exp(-(dx * dx + dy * dy) / (2 * sigma * sigma));
                kernel[y * size + x] = value;
                sum += value;
            }
        }

        for (var i = 0; i < kernel.Length; i++) kernel[i] /= sum;

        return kernel;
    }

    /// <summary>卷积运算</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="kernel">卷积核，行优先展开</param>
    /// <param name="size">卷积核边长（正奇数）</param>
    /// <param name="divisor">除数，小于等于 0 时取核元素之和（和为零时取 1）</param>
    /// <param name="bias">结果偏移量</param>
    /// <returns>卷积后的新图像帧，像素格式与源一致</returns>
    /// <remarks>边界按最近像素钳位，不做补零，避免边缘发黑。</remarks>
    public static ImageFrame Convolve(ImageFrame source, Double[] kernel, Int32 size, Double divisor = 0, Double bias = 0)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (kernel == null) throw new ArgumentNullException(nameof(kernel));
        if (size < 1 || size % 2 == 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Kernel size must be a positive odd number");
        if (kernel.Length != size * size) throw new ArgumentException("Kernel length must equal size * size", nameof(kernel));

        if (divisor <= 0)
        {
            divisor = 0;
            foreach (var value in kernel) divisor += value;
            if (Math.Abs(divisor) < 1e-9) divisor = 1;
        }

        var width = source.Width;
        var height = source.Height;
        var work = Convert(source, PixelFormat.Rgba32);
        var src = work.GetPixelSpan();
        var stride = work.Stride;
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);
        var dst = result.GetPixelSpan();
        var half = size / 2;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var r = 0d;
                var g = 0d;
                var b = 0d;
                var a = 0d;
                for (var ky = 0; ky < size; ky++)
                {
                    var sy = y + ky - half;
                    if (sy < 0) sy = 0;
                    else if (sy >= height) sy = height - 1;

                    var row = sy * stride;
                    for (var kx = 0; kx < size; kx++)
                    {
                        var sx = x + kx - half;
                        if (sx < 0) sx = 0;
                        else if (sx >= width) sx = width - 1;

                        var weight = kernel[ky * size + kx];
                        var offset = row + sx * 4;
                        r += src[offset] * weight;
                        g += src[offset + 1] * weight;
                        b += src[offset + 2] * weight;
                        a += src[offset + 3] * weight;
                    }
                }

                var target = y * result.Stride + x * 4;
                dst[target] = ToByte(r / divisor + bias);
                dst[target + 1] = ToByte(g / divisor + bias);
                dst[target + 2] = ToByte(b / divisor + bias);
                dst[target + 3] = ToByte(a / divisor + bias);
            }
        }

        return Restore(result, source.Format);
    }

    /// <summary>均值模糊</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="radius">模糊半径（像素），必须大于 0</param>
    /// <returns>模糊后的新图像帧</returns>
    /// <remarks>用行、列两趟滑动求和实现，复杂度与半径无关。</remarks>
    public static ImageFrame Blur(ImageFrame source, Int32 radius)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius), radius, "Radius must be greater than zero");

        var width = source.Width;
        var height = source.Height;
        var work = Convert(source, PixelFormat.Rgba32);
        var horizontal = new ImageFrame(width, height, PixelFormat.Rgba32);
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);

        // 横向：每行滑动窗口求和，窗口越界时按边缘像素钳位
        var src = work.GetPixelSpan();
        var dst = horizontal.GetPixelSpan();
        var window = radius * 2 + 1;
        for (var y = 0; y < height; y++)
        {
            var row = y * work.Stride;
            var target = y * horizontal.Stride;
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var i = -radius; i <= radius; i++)
                {
                    var sx = i < 0 ? 0 : i >= width ? width - 1 : i;
                    sum += src[row + sx * 4 + c];
                }

                for (var x = 0; x < width; x++)
                {
                    dst[target + x * 4 + c] = (Byte)(sum / window);

                    var add = x + radius + 1;
                    if (add >= width) add = width - 1;
                    sum += src[row + add * 4 + c];

                    var remove = x - radius;
                    if (remove < 0) remove = 0;
                    sum -= src[row + remove * 4 + c];
                }
            }
        }

        // 纵向：在横向上采样结果上再做一次
        var middle = horizontal.GetPixelSpan();
        var final = result.GetPixelSpan();
        for (var x = 0; x < width; x++)
        {
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var i = -radius; i <= radius; i++)
                {
                    var sy = i < 0 ? 0 : i >= height ? height - 1 : i;
                    sum += middle[sy * horizontal.Stride + x * 4 + c];
                }

                for (var y = 0; y < height; y++)
                {
                    final[y * result.Stride + x * 4 + c] = (Byte)(sum / window);

                    var add = y + radius + 1;
                    if (add >= height) add = height - 1;
                    sum += middle[add * horizontal.Stride + x * 4 + c];

                    var remove = y - radius;
                    if (remove < 0) remove = 0;
                    sum -= middle[remove * horizontal.Stride + x * 4 + c];
                }
            }
        }

        return Restore(result, source.Format);
    }

    /// <summary>高斯模糊</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="sigma">标准差，必须大于 0</param>
    /// <returns>模糊后的新图像帧</returns>
    /// <remarks>核边长按 3σ 估算（最小 3，最大 31），使用分离式一维卷积。</remarks>
    public static ImageFrame GaussianBlur(ImageFrame source, Double sigma)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (sigma <= 0) throw new ArgumentOutOfRangeException(nameof(sigma), sigma, "Sigma must be greater than zero");

        var radius = (Int32)Math.Ceiling(sigma * 3);
        if (radius < 1) radius = 1;
        if (radius > 15) radius = 15;

        return ConvolveSeparable(source, CreateGaussianLine(radius, sigma));
    }

    /// <summary>锐化</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>锐化后的新图像帧</returns>
    /// <remarks>使用 3×3 拉普拉斯核（中心 5、四邻 -1），增强边缘同时保持整体亮度。</remarks>
    public static ImageFrame Sharpen(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        return Convolve(source, [0d, -1d, 0d, -1d, 5d, -1d, 0d, -1d, 0d], 3);
    }

    /// <summary>Sobel 边缘检测</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="threshold">梯度阈值，低于该值的像素置黑</param>
    /// <returns>边缘强度图（Gray8）</returns>
    public static ImageFrame Sobel(ImageFrame source, Double threshold = 0)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var gray = ToGrayscale(source);
        var width = gray.Width;
        var height = gray.Height;
        var src = gray.GetPixelSpan();
        var stride = gray.Stride;
        var result = new ImageFrame(width, height, PixelFormat.Gray8);
        var dst = result.GetPixelSpan();

        for (var y = 0; y < height; y++)
        {
            var up = (y > 0 ? y - 1 : 0) * stride;
            var down = (y < height - 1 ? y + 1 : height - 1) * stride;
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var left = x > 0 ? x - 1 : 0;
                var right = x < width - 1 ? x + 1 : width - 1;

                var gx = src[up + right] + 2 * src[row + right] + src[down + right]
                    - src[up + left] - 2 * src[row + left] - src[down + left];
                var gy = src[down + left] + 2 * src[down + x] + src[down + right]
                    - src[up + left] - 2 * src[up + x] - src[up + right];
                var magnitude = Math.Sqrt(gx * gx + gy * gy);

                dst[y * result.Stride + x] = magnitude < threshold ? (Byte)0 : ToByte(magnitude);
            }
        }

        return result;
    }
    #endregion

    #region 直方图与色阶
    /// <summary>统计图像直方图</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>按通道统计的直方图</returns>
    public static ImageHistogram Histogram(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var histogram = new ImageHistogram();
        var format = source.Format;
        var src = source.GetPixelSpan();
        var stride = source.Stride;
        for (var y = 0; y < source.Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < source.Width; x++)
            {
                ImagePixels.Read(src, row + x * format.GetBytesPerPixel(), format, out var r, out var g, out var b, out _);
                histogram.Red[r]++;
                histogram.Green[g]++;
                histogram.Blue[b]++;
                histogram.Luminance[ImagePixels.ToGray(r, g, b)]++;
                histogram.Total++;
            }
        }

        return histogram;
    }

    /// <summary>自动色阶</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="clipPercent">两端各自裁掉的像素比例（0~0.5），默认 0</param>
    /// <returns>拉伸后的新图像帧</returns>
    /// <remarks>按通道把 [低分位, 高分位] 线性拉伸到 [0, 255]，灰阶格式只处理单通道。</remarks>
    public static ImageFrame AutoLevel(ImageFrame source, Double clipPercent = 0)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (clipPercent < 0 || clipPercent >= 0.5) throw new ArgumentOutOfRangeException(nameof(clipPercent), clipPercent, "Clip percent must be in [0, 0.5)");

        var histogram = Histogram(source);
        var total = histogram.Total;
        var clip = (Int32)(total * clipPercent);
        var gray = source.Format == PixelFormat.Gray8;

        var lutR = BuildLevelLut(histogram.Red, total, clip);
        var lutG = gray ? lutR : BuildLevelLut(histogram.Green, total, clip);
        var lutB = gray ? lutR : BuildLevelLut(histogram.Blue, total, clip);

        return ApplyLut(source, lutR, lutG, lutB);
    }

    /// <summary>直方图均衡化</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>均衡化后的新图像帧</returns>
    /// <remarks>按亮度累积分布生成查找表，对三个色彩通道施加同一映射，避免改变色相。</remarks>
    public static ImageFrame Equalize(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var histogram = Histogram(source);
        var total = histogram.Total;
        var lut = new Byte[256];

        // 首个非零桶作为起点，保证最暗像素映射到 0
        var first = 0;
        while (first < 256 && histogram.Luminance[first] == 0) first++;
        if (first >= 256) return CopyTight(source);

        var baseCount = histogram.Luminance[first];
        var span = Math.Max(1, total - baseCount);
        var cumulative = 0;
        for (var i = 0; i < 256; i++)
        {
            cumulative += histogram.Luminance[i];
            lut[i] = ToByte((cumulative - baseCount) * 255d / span);
        }

        return ApplyLut(source, lut, lut, lut);
    }

    private static Byte[] BuildLevelLut(Int32[] channel, Int32 total, Int32 clip)
    {
        var low = 0;
        var high = 255;
        if (clip > 0)
        {
            var sum = 0;
            while (low < 255 && sum + channel[low] <= clip)
            {
                sum += channel[low];
                low++;
            }

            sum = 0;
            while (high > 0 && sum + channel[high] <= clip)
            {
                sum += channel[high];
                high--;
            }
        }
        else
        {
            while (low < 255 && channel[low] == 0) low++;
            while (high > 0 && channel[high] == 0) high--;
        }

        var lut = new Byte[256];
        var span = high - low;
        for (var i = 0; i < 256; i++)
        {
            var value = span <= 0 ? i : (i - low) * 255 / span;
            lut[i] = ToByte(value);
        }

        return lut;
    }

    private static ImageFrame ApplyLut(ImageFrame source, Byte[] lutR, Byte[] lutG, Byte[] lutB)
    {
        var format = source.Format;
        var result = new ImageFrame(source.Width, source.Height, format);
        var src = source.GetPixelSpan();
        var dst = result.GetPixelSpan();
        var bytes = format.GetBytesPerPixel();

        for (var y = 0; y < source.Height; y++)
        {
            var row = y * source.Stride;
            var target = y * result.Stride;
            for (var x = 0; x < source.Width; x++)
            {
                ImagePixels.Read(src, row + x * bytes, format, out var r, out var g, out var b, out var a);
                ImagePixels.Write(dst, target + x * bytes, format, lutR[r], lutG[g], lutB[b], a);
            }
        }

        return result;
    }
    #endregion

    #region 量化与抖动
    /// <summary>构建中位切割调色板</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="colors">目标颜色数（1~256）</param>
    /// <returns>调色板</returns>
    public static ImagePalette BuildPalette(ImageFrame source, Int32 colors = 256)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (colors < 1 || colors > 256) throw new ArgumentOutOfRangeException(nameof(colors), colors, "Color count must be in [1, 256]");

        return ImagePalette.FromImage(source, colors);
    }

    /// <summary>把图像量化到指定颜色数</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="colors">目标颜色数（1~256）</param>
    /// <param name="dither">是否启用 Floyd–Steinberg 误差扩散</param>
    /// <returns>量化后的新图像帧，像素格式与源一致</returns>
    public static ImageFrame Quantize(ImageFrame source, Int32 colors = 256, Boolean dither = true)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var palette = BuildPalette(source, colors);
        var width = source.Width;
        var height = source.Height;
        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var src = source.GetPixelSpan();
        var result = new ImageFrame(width, height, format);
        var dst = result.GetPixelSpan();

        if (!dither)
        {
            for (var y = 0; y < height; y++)
            {
                var row = y * source.Stride;
                var target = y * result.Stride;
                for (var x = 0; x < width; x++)
                {
                    ImagePixels.Read(src, row + x * bytes, format, out var r, out var g, out var b, out var a);
                    palette.FindNearest(r, g, b, out var nr, out var ng, out var nb);
                    ImagePixels.Write(dst, target + x * bytes, format, nr, ng, nb, a);
                }
            }

            return result;
        }

        // Floyd–Steinberg：误差按 7/16、3/16、5/16、1/16 扩散到右、左下、下、右下
        var current = new Int32[width * 3];
        var next = new Int32[width * 3];
        for (var y = 0; y < height; y++)
        {
            var row = y * source.Stride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(src, row + x * bytes, format, out var r, out var g, out var b, out _);
                current[x * 3] += r;
                current[x * 3 + 1] += g;
                current[x * 3 + 2] += b;
            }

            var target = y * result.Stride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(src, row + x * bytes, format, out _, out _, out _, out var a);

                var r = ClampComponent(current[x * 3]);
                var g = ClampComponent(current[x * 3 + 1]);
                var b = ClampComponent(current[x * 3 + 2]);

                palette.FindNearest(r, g, b, out var nr, out var ng, out var nb);
                ImagePixels.Write(dst, target + x * bytes, format, nr, ng, nb, a);

                var er = r - nr;
                var eg = g - ng;
                var eb = b - nb;
                if (x + 1 < width) Accumulate(current, x + 1, er * 7 / 16, eg * 7 / 16, eb * 7 / 16);
                if (x > 0) Accumulate(next, x - 1, er * 3 / 16, eg * 3 / 16, eb * 3 / 16);
                Accumulate(next, x, er * 5 / 16, eg * 5 / 16, eb * 5 / 16);
                if (x + 1 < width) Accumulate(next, x + 1, er / 16, eg / 16, eb / 16);
            }

            var swap = current;
            current = next;
            next = swap;
            Array.Clear(next, 0, next.Length);
        }

        return result;
    }

    private static void Accumulate(Int32[] line, Int32 index, Int32 r, Int32 g, Int32 b)
    {
        line[index * 3] += r;
        line[index * 3 + 1] += g;
        line[index * 3 + 2] += b;
    }

    private static Byte ClampComponent(Int32 value) => value < 0 ? (Byte)0 : value > 255 ? (Byte)255 : (Byte)value;
    #endregion

    #region 辅助
    private static Byte ToByte(Double value) => value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);

    /// <summary>按源格式返回结果帧，内部统一用 RGBA 计算</summary>
    private static ImageFrame Restore(ImageFrame rgba, PixelFormat format) => format == PixelFormat.Rgba32 ? rgba : Convert(rgba, format);

    private static Double[] CreateGaussianLine(Int32 radius, Double sigma)
    {
        var size = radius * 2 + 1;
        var line = new Double[size];
        var sum = 0d;
        for (var i = 0; i < size; i++)
        {
            var d = i - radius;
            var value = Math.Exp(-(d * d) / (2 * sigma * sigma));
            line[i] = value;
            sum += value;
        }

        for (var i = 0; i < size; i++) line[i] /= sum;

        return line;
    }

    /// <summary>分离式一维卷积，先横向后纵向</summary>
    private static ImageFrame ConvolveSeparable(ImageFrame source, Double[] line)
    {
        var width = source.Width;
        var height = source.Height;
        var radius = line.Length / 2;
        var work = Convert(source, PixelFormat.Rgba32);
        var horizontal = new ImageFrame(width, height, PixelFormat.Rgba32);
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);

        var src = work.GetPixelSpan();
        var dst = horizontal.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            var row = y * work.Stride;
            var target = y * horizontal.Stride;
            for (var x = 0; x < width; x++)
            {
                var r = 0d;
                var g = 0d;
                var b = 0d;
                var a = 0d;
                for (var k = 0; k < line.Length; k++)
                {
                    var sx = x + k - radius;
                    if (sx < 0) sx = 0;
                    else if (sx >= width) sx = width - 1;

                    var weight = line[k];
                    var offset = row + sx * 4;
                    r += src[offset] * weight;
                    g += src[offset + 1] * weight;
                    b += src[offset + 2] * weight;
                    a += src[offset + 3] * weight;
                }

                var index = target + x * 4;
                dst[index] = ToByte(r);
                dst[index + 1] = ToByte(g);
                dst[index + 2] = ToByte(b);
                dst[index + 3] = ToByte(a);
            }
        }

        var middle = horizontal.GetPixelSpan();
        var final = result.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var r = 0d;
                var g = 0d;
                var b = 0d;
                var a = 0d;
                for (var k = 0; k < line.Length; k++)
                {
                    var sy = y + k - radius;
                    if (sy < 0) sy = 0;
                    else if (sy >= height) sy = height - 1;

                    var weight = line[k];
                    var offset = sy * horizontal.Stride + x * 4;
                    r += middle[offset] * weight;
                    g += middle[offset + 1] * weight;
                    b += middle[offset + 2] * weight;
                    a += middle[offset + 3] * weight;
                }

                var index = y * result.Stride + x * 4;
                final[index] = ToByte(r);
                final[index + 1] = ToByte(g);
                final[index + 2] = ToByte(b);
                final[index + 3] = ToByte(a);
            }
        }

        return Restore(result, source.Format);
    }
    #endregion
}
