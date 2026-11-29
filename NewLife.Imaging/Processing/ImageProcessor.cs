namespace NewLife.Imaging.Processing;

/// <summary>图像处理器，提供像素格式转换、几何变换与色彩运算</summary>
/// <remarks>
/// 所有方法都不修改源帧，始终返回独立的新帧，且输出帧按行紧密排列（Stride 等于宽度乘以每像素字节数）。
/// 转换支持 8 位、16 位、浮点与 CMYK 像素格式；几何与色彩运算以 8 位格式为主，读取时按行跨度跳过行尾填充。
/// </remarks>
public static partial class ImageProcessor
{
    /// <summary>是否允许使用 GPU 加速；默认 true，检测到可用设备且图像足够大时自动启用</summary>
    public static Boolean GpuEnabled { get; set; } = true;

    #region 格式转换
    /// <summary>转换图像帧的像素格式</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="target">目标像素格式</param>
    /// <returns>转换后的新图像帧</returns>
    /// <remarks>
    /// 目标格式不含 Alpha 通道时丢弃 Alpha，源格式不含 Alpha 通道时补齐为不透明。
    /// Gray8/Gray16 与彩色互转时按 BT.601 加权计算亮度；宽格式按归一化 RGBA 中转。
    /// </remarks>
    public static ImageFrame Convert(ImageFrame source, PixelFormat target)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        if (IsWide(source.Format) || IsWide(target)) return ConvertWide(source, target);

        var dstBytes = GetBytesPerPixel(target, nameof(target));
        if (source.Format == target) return CopyTight(source);

        var fast = ConvertFast(source, target);
        if (fast != null) return fast;

        var srcBytes = GetBytesPerPixel(source.Format, nameof(source));
        var format = source.Format;
        var width = source.Width;
        var height = source.Height;
        var result = new ImageFrame(width, height, target);
        var srcData = source.GetPixelSpan();
        var srcStride = source.Stride;
        var dstData = result.GetPixelSpan();
        var dstStride = result.Stride;

        for (var y = 0; y < height; y++)
        {
            var srcRow = y * srcStride;
            var dstRow = y * dstStride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(srcData, srcRow + x * srcBytes, format, out var r, out var g, out var b, out var a);
                ImagePixels.Write(dstData, dstRow + x * dstBytes, target, r, g, b, a);
            }
        }

        return result;
    }
    #endregion

    #region 几何变换
    /// <summary>缩放图像帧</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="width">目标宽度（像素）</param>
    /// <param name="height">目标高度（像素）</param>
    /// <param name="mode">插值模式，默认双线性</param>
    /// <returns>缩放后的新图像帧，像素格式与源一致</returns>
    /// <remarks>双线性按像素中心对齐采样，超出边界的采样点钳位到边缘，避免黑边。</remarks>
    public static ImageFrame Resize(ImageFrame source, Int32 width, Int32 height, ImageResizeMode mode = ImageResizeMode.Bilinear)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");
        if (mode != ImageResizeMode.NearestNeighbor && mode != ImageResizeMode.Bilinear && mode != ImageResizeMode.Bicubic && mode != ImageResizeMode.Area)
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported resize mode");

        if (mode == ImageResizeMode.Bicubic) return ResizeBicubic(source, width, height);
        if (mode == ImageResizeMode.Area) return ResizeArea(source, width, height);

        var format = source.Format;
        var bytesPerPixel = GetBytesPerPixel(format, nameof(source));
        var srcWidth = source.Width;
        var srcHeight = source.Height;
        var srcStride = source.Stride;
        var result = new ImageFrame(width, height, format);
        var dstStride = result.Stride;

        var scaleX = (Double)srcWidth / width;
        var scaleY = (Double)srcHeight / height;

        void ResizeRow(Int32 y)
        {
            var srcData = source.GetPixelSpan();
            var dstData = result.GetPixelSpan();
            var dstRow = y * dstStride;
            if (mode == ImageResizeMode.NearestNeighbor)
            {
                var sy = (Int32)(y * scaleY);
                if (sy >= srcHeight) sy = srcHeight - 1;

                var srcRow = sy * srcStride;
                for (var x = 0; x < width; x++)
                {
                    var sx = (Int32)(x * scaleX);
                    if (sx >= srcWidth) sx = srcWidth - 1;

                    ImagePixels.Read(srcData, srcRow + sx * bytesPerPixel, format, out var r, out var g, out var b, out var a);
                    ImagePixels.Write(dstData, dstRow + x * bytesPerPixel, format, r, g, b, a);
                }
            }
            else
            {
                var (y0, y1, wy) = Locate(y, scaleY, srcHeight);
                var srcRow0 = y0 * srcStride;
                var srcRow1 = y1 * srcStride;

                for (var x = 0; x < width; x++)
                {
                    var (x0, x1, wx) = Locate(x, scaleX, srcWidth);

                    ImagePixels.Read(srcData, srcRow0 + x0 * bytesPerPixel, format, out var r00, out var g00, out var b00, out var a00);
                    ImagePixels.Read(srcData, srcRow0 + x1 * bytesPerPixel, format, out var r10, out var g10, out var b10, out var a10);
                    ImagePixels.Read(srcData, srcRow1 + x0 * bytesPerPixel, format, out var r01, out var g01, out var b01, out var a01);
                    ImagePixels.Read(srcData, srcRow1 + x1 * bytesPerPixel, format, out var r11, out var g11, out var b11, out var a11);

                    var r = Interpolate(Interpolate(r00, r10, wx), Interpolate(r01, r11, wx), wy);
                    var g = Interpolate(Interpolate(g00, g10, wx), Interpolate(g01, g11, wx), wy);
                    var b = Interpolate(Interpolate(b00, b10, wx), Interpolate(b01, b11, wx), wy);
                    var a = Interpolate(Interpolate(a00, a10, wx), Interpolate(a01, a11, wx), wy);

                    ImagePixels.Write(dstData, dstRow + x * bytesPerPixel, format, r, g, b, a);
                }
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, ResizeRow);
        else
            for (var y = 0; y < height; y++) ResizeRow(y);

        return result;
    }

    /// <summary>裁剪图像帧的指定矩形区域</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">裁剪宽度（像素）</param>
    /// <param name="height">裁剪高度（像素）</param>
    /// <returns>裁剪后的新图像帧，像素格式与源一致</returns>
    public static ImageFrame Crop(ImageFrame source, Int32 x, Int32 y, Int32 width, Int32 height)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (x < 0) throw new ArgumentOutOfRangeException(nameof(x), x, "X must not be negative");
        if (y < 0) throw new ArgumentOutOfRangeException(nameof(y), y, "Y must not be negative");
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");
        if ((Int64)x + width > source.Width) throw new ArgumentOutOfRangeException(nameof(width), width, "Crop rectangle exceeds the source width");
        if ((Int64)y + height > source.Height) throw new ArgumentOutOfRangeException(nameof(height), height, "Crop rectangle exceeds the source height");

        var bytesPerPixel = GetBytesPerPixel(source.Format, nameof(source));
        var result = new ImageFrame(width, height, source.Format);
        var srcOffset = x * bytesPerPixel;
        var rowBytes = width * bytesPerPixel;
        var srcSpan = source.GetPixelSpan();
        var dstSpan = result.GetPixelSpan();

        for (var row = 0; row < height; row++)
            srcSpan.Slice((y + row) * source.Stride + srcOffset, rowBytes).CopyTo(dstSpan.Slice(row * result.Stride, rowBytes));

        return result;
    }

    /// <summary>按直角旋转图像帧</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="degrees">顺时针旋转角度，仅支持 90、180、270</param>
    /// <returns>旋转后的新图像帧，像素格式与源一致</returns>
    public static ImageFrame Rotate(ImageFrame source, Int32 degrees)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (degrees != 90 && degrees != 180 && degrees != 270)
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "Only 90, 180 and 270 degrees are supported");

        var format = source.Format;
        var bytesPerPixel = GetBytesPerPixel(format, nameof(source));
        var srcWidth = source.Width;
        var srcHeight = source.Height;
        var dstWidth = degrees == 180 ? srcWidth : srcHeight;
        var dstHeight = degrees == 180 ? srcHeight : srcWidth;
        var srcData = source.GetPixelSpan();
        var srcStride = source.Stride;
        var result = new ImageFrame(dstWidth, dstHeight, format);
        var dstData = result.GetPixelSpan();
        var dstStride = result.Stride;

        for (var y = 0; y < dstHeight; y++)
        {
            var dstRow = y * dstStride;
            for (var x = 0; x < dstWidth; x++)
            {
                Int32 sx, sy;
                switch (degrees)
                {
                    case 90:
                        sx = y;
                        sy = srcHeight - 1 - x;
                        break;

                    case 180:
                        sx = srcWidth - 1 - x;
                        sy = srcHeight - 1 - y;
                        break;

                    default:
                        sx = srcWidth - 1 - y;
                        sy = x;
                        break;
                }

                ImagePixels.Read(srcData, sy * srcStride + sx * bytesPerPixel, format, out var r, out var g, out var b, out var a);
                ImagePixels.Write(dstData, dstRow + x * bytesPerPixel, format, r, g, b, a);
            }
        }

        return result;
    }

    /// <summary>翻转图像帧</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="horizontal">是否水平翻转（左右镜像）</param>
    /// <param name="vertical">是否垂直翻转（上下镜像）</param>
    /// <returns>翻转后的新图像帧，像素格式与源一致</returns>
    public static ImageFrame Flip(ImageFrame source, Boolean horizontal, Boolean vertical)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!horizontal && !vertical) return CopyTight(source);

        var format = source.Format;
        var bytesPerPixel = GetBytesPerPixel(format, nameof(source));
        var width = source.Width;
        var height = source.Height;
        var srcStride = source.Stride;
        var result = new ImageFrame(width, height, format);
        var dstStride = result.Stride;
        var rowBytes = width * bytesPerPixel;

        void FlipRow(Int32 y)
        {
            var srcSpan = source.GetPixelSpan();
            var dstSpan = result.GetPixelSpan();
            var sy = vertical ? height - 1 - y : y;
            var srcRow = sy * srcStride;
            var dstRow = y * dstStride;
            if (!horizontal)
            {
                srcSpan.Slice(srcRow, rowBytes).CopyTo(dstSpan.Slice(dstRow, rowBytes));
                return;
            }

            for (var x = 0; x < width; x++)
            {
                var sx = width - 1 - x;
                srcSpan.Slice(srcRow + sx * bytesPerPixel, bytesPerPixel).CopyTo(dstSpan.Slice(dstRow + x * bytesPerPixel, bytesPerPixel));
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, FlipRow);
        else
            for (var y = 0; y < height; y++) FlipRow(y);

        return result;
    }
    #endregion

    #region 色彩运算
    /// <summary>转换为 8 位灰度图</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>Gray8 格式的新图像帧</returns>
    /// <remarks>按 BT.601 系数 0.299R + 0.587G + 0.114B 加权计算亮度，源为 Gray8 时直接复制。</remarks>
    public static ImageFrame ToGrayscale(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (source.Format == PixelFormat.Gray8) return CopyTight(source);

        var bytesPerPixel = GetBytesPerPixel(source.Format, nameof(source));
        var width = source.Width;
        var height = source.Height;
        var format = source.Format;
        var srcStride = source.Stride;
        var result = new ImageFrame(width, height, PixelFormat.Gray8);
        var dstStride = result.Stride;

        void GrayRow(Int32 y)
        {
            var srcData = source.GetPixelSpan();
            var dstData = result.GetPixelSpan();
            var srcRow = y * srcStride;
            var dstRow = y * dstStride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(srcData, srcRow + x * bytesPerPixel, format, out var r, out var g, out var b, out _);
                dstData[dstRow + x] = ImagePixels.ToGray(r, g, b);
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, GrayRow);
        else
            for (var y = 0; y < height; y++) GrayRow(y);

        return result;
    }

    /// <summary>按固定阈值二值化</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="threshold">阈值，灰度值大于等于该值的像素置为 255，否则置为 0</param>
    /// <returns>Gray8 格式的新图像帧，像素值只有 0 与 255</returns>
    public static ImageFrame Binarize(ImageFrame source, Byte threshold)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var gray = ToGrayscale(source);
        var data = gray.GetPixelSpan();
        if (TryBinarizeSimd(data, gray.Stride, gray.Width, gray.Height, threshold)) return gray;

        var width = gray.Width;
        var height = gray.Height;
        var stride = gray.Stride;

        void BinarizeRow(Int32 y)
        {
            var rowData = gray.GetPixelSpan();
            var row = y * stride;
            for (var x = 0; x < width; x++)
                rowData[row + x] = rowData[row + x] >= threshold ? (Byte)255 : (Byte)0;
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, BinarizeRow);
        else
            for (var y = 0; y < height; y++) BinarizeRow(y);

        return gray;
    }

    /// <summary>计算 Otsu 自动阈值</summary>
    /// <param name="source">源图像帧，彩色格式先按 BT.601 转灰度统计</param>
    /// <returns>使类间方差最大的灰度阈值</returns>
    /// <remarks>返回值为下类的最大灰度值，可直接传给 <see cref="Binarize"/>。</remarks>
    public static Byte OtsuThreshold(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var histogram = Histogram(source).Luminance;
        var total = (Int64)source.Width * source.Height;
        var sum = 0L;
        for (var i = 0; i < histogram.Length; i++) sum += (Int64)i * histogram[i];

        var sumBack = 0L;
        var countBack = 0L;
        var maxVariance = 0D;
        var threshold = 0;

        for (var t = 0; t < histogram.Length; t++)
        {
            countBack += histogram[t];
            if (countBack == 0) continue;

            var countFore = total - countBack;
            if (countFore == 0) break;

            sumBack += (Int64)t * histogram[t];
            var meanBack = (Double)sumBack / countBack;
            var meanFore = (Double)(sum - sumBack) / countFore;
            var variance = (Double)countBack * countFore * (meanBack - meanFore) * (meanBack - meanFore);
            if (variance > maxVariance)
            {
                maxVariance = variance;
                threshold = t;
            }
        }

        return (Byte)threshold;
    }

    /// <summary>调整亮度与对比度</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="brightness">亮度增量，范围 -255 到 255，0 表示不变</param>
    /// <param name="contrast">对比度系数，范围 0 到 10，1 表示不变，0 表示全部压成中灰</param>
    /// <returns>调整后的新图像帧，像素格式与源一致，Alpha 通道不变</returns>
    /// <remarks>按 (v - 128) × contrast + 128 + brightness 逐通道计算并钳位到 0-255。</remarks>
    public static ImageFrame Adjust(ImageFrame source, Double brightness, Double contrast)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (Double.IsNaN(brightness) || brightness < -255 || brightness > 255)
            throw new ArgumentOutOfRangeException(nameof(brightness), brightness, "Brightness must be between -255 and 255");
        if (Double.IsNaN(contrast) || contrast < 0 || contrast > 10)
            throw new ArgumentOutOfRangeException(nameof(contrast), contrast, "Contrast must be between 0 and 10");

        var format = source.Format;
        var bytesPerPixel = GetBytesPerPixel(format, nameof(source));
        var width = source.Width;
        var height = source.Height;
        var srcStride = source.Stride;
        var result = new ImageFrame(width, height, format);
        var dstStride = result.Stride;

        var table = new Byte[256];
        for (var i = 0; i < table.Length; i++)
        {
            var value = (i - 128) * contrast + 128 + brightness;
            table[i] = value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
        }

        void AdjustRow(Int32 y)
        {
            var srcData = source.GetPixelSpan();
            var dstData = result.GetPixelSpan();
            var srcRow = y * srcStride;
            var dstRow = y * dstStride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(srcData, srcRow + x * bytesPerPixel, format, out var r, out var g, out var b, out var a);
                ImagePixels.Write(dstData, dstRow + x * bytesPerPixel, format, table[r], table[g], table[b], a);
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, AdjustRow);
        else
            for (var y = 0; y < height; y++) AdjustRow(y);

        return result;
    }
    #endregion

    #region 辅助
    /// <summary>判断是否对行级独立运算启用多核并行</summary>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <returns>像素数达到 512×512 且当前机器有多核时返回 true</returns>
    private static Boolean UseParallel(Int32 width, Int32 height) => UseParallel(width, height, 262144);

    /// <summary>判断是否对行级独立运算启用多核并行</summary>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <param name="minPixels">启用并行的最小像素数</param>
    /// <returns>像素数达到阈值且当前机器有多核时返回 true</returns>
    private static Boolean UseParallel(Int32 width, Int32 height, Int32 minPixels) =>
        Environment.ProcessorCount > 1 && (Int64)width * height >= minPixels;

    private static Int32 GetBytesPerPixel(PixelFormat format, String paramName) => format switch
    {
        PixelFormat.Gray8 => 1,
        PixelFormat.Rgb24 or PixelFormat.Bgr24 => 3,
        PixelFormat.Rgba32 or PixelFormat.Bgra32 => 4,
        _ => throw new ArgumentOutOfRangeException(paramName, format, "Unsupported pixel format"),
    };

    private static ImageFrame CopyTight(ImageFrame source)
    {
        var result = new ImageFrame(source.Width, source.Height, source.Format);
        var rowBytes = source.Width * GetBytesPerPixel(source.Format, nameof(source));
        var srcSpan = source.GetPixelSpan();
        var dstSpan = result.GetPixelSpan();
        for (var y = 0; y < source.Height; y++)
            srcSpan.Slice(y * source.Stride, rowBytes).CopyTo(dstSpan.Slice(y * result.Stride, rowBytes));

        return result;
    }

    /// <summary>计算目标坐标在源图上的采样位置与权重</summary>
    private static (Int32 Index0, Int32 Index1, Double Weight) Locate(Int32 position, Double scale, Int32 sourceSize)
    {
        var value = (position + 0.5) * scale - 0.5;
        var index0 = (Int32)Math.Floor(value);
        var weight = value - index0;

        if (index0 < 0)
        {
            index0 = 0;
            weight = 0;
        }
        if (index0 >= sourceSize)
        {
            index0 = sourceSize - 1;
            weight = 0;
        }

        var index1 = index0 + 1 < sourceSize ? index0 + 1 : index0;

        return (index0, index1, weight);
    }

    private static Byte Interpolate(Byte v0, Byte v1, Double weight)
    {
        var value = v0 * (1 - weight) + v1 * weight + 0.5;

        return value >= 255 ? (Byte)255 : value <= 0 ? (Byte)0 : (Byte)value;
    }
    #endregion
}

