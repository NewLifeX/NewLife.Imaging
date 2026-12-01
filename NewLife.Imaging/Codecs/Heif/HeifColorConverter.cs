using NewLife.Imaging.Codecs.Heif.Hevc;

namespace NewLife.Imaging.Codecs.Heif;

/// <summary>YCbCr 到 RGBA 转换</summary>
/// <remarks>
/// 按 nclx 的矩阵系数与量化范围反变换；4:2:0/4:2:2/4:4:0 的色度按 1/4、3/4 线性插值上采样。
/// 矩阵 0（identity）按 GBR 平面顺序直取。
/// </remarks>
internal static class HeifColorConverter
{
    /// <summary>把解码平面转换成 RGBA 图像</summary>
    /// <param name="picture">解码后的平面</param>
    /// <param name="width">输出宽度，不超过编码宽度</param>
    /// <param name="height">输出高度，不超过编码高度</param>
    /// <param name="color">色彩信息</param>
    /// <param name="alpha">Alpha 平面，长度须为 宽×高，为空表示不透明</param>
    /// <param name="alphaBitDepth">Alpha 平面位深，alpha 为空时忽略</param>
    /// <returns>RGBA 图像，位深 8 或 10</returns>
    public static RgbaImage ToRgba(HevcPictureBuffer picture, Int32 width, Int32 height, HeifColorInfo color, UInt16[] alpha, Int32 alphaBitDepth)
    {
        if (picture == null) throw new ArgumentNullException(nameof(picture));
        if (width <= 0 || height <= 0 || width > picture.Width || height > picture.Height)
            throw new ArgumentOutOfRangeException(nameof(width), "The output size exceeds the coded picture.");

        var bitDepth = picture.BitDepthLuma;
        var depth = bitDepth > 8 ? 10 : 8;
        var maximum = (1 << depth) - 1;
        var alphaMaximum = alpha == null ? maximum : (1 << alphaBitDepth) - 1;
        var pixels = new UInt16[(Int64)width * height * 4];
        var luma = picture.Planes[0];
        var lumaStride = picture.Strides[0];

        if (picture.ChromaArrayType == 0)
        {
            for (var y = 0; y < height; y++)
            {
                var source = (Int64)y * lumaStride;
                var target = (Int64)y * width * 4;
                for (var x = 0; x < width; x++)
                {
                    var value = (UInt16)Scale(ToLuma(luma[source + x], bitDepth, color.FullRange), maximum);
                    var index = target + (x * 4);
                    pixels[index] = value;
                    pixels[index + 1] = value;
                    pixels[index + 2] = value;
                    pixels[index + 3] = (UInt16)(alpha == null ? maximum : Scale(alpha[(y * width) + x], alphaMaximum, maximum));
                }
            }

            return RgbaImage.Create(width, height, depth, pixels);
        }

        var cb = Upsample(picture.Planes[1], picture.Strides[1], picture.PlaneWidths[1], picture.PlaneHeights[1], width, height, picture.SubWidthC, picture.SubHeightC);
        var cr = Upsample(picture.Planes[2], picture.Strides[2], picture.PlaneWidths[2], picture.PlaneHeights[2], width, height, picture.SubWidthC, picture.SubHeightC);
        var identity = color.Matrix == 0;
        var (kr, kb) = GetLumaWeights(color.Matrix);
        var kg = 1.0 - kr - kb;
        for (var y = 0; y < height; y++)
        {
            var source = (Int64)y * lumaStride;
            var target = (Int64)y * width * 4;
            var line = y * width;
            for (var x = 0; x < width; x++)
            {
                Double r, g, b;
                if (identity)
                {
                    r = ToLuma(cr[line + x], bitDepth, color.FullRange);
                    g = ToLuma(luma[source + x], bitDepth, color.FullRange);
                    b = ToLuma(cb[line + x], bitDepth, color.FullRange);
                }
                else
                {
                    var yy = ToLuma(luma[source + x], bitDepth, color.FullRange);
                    var u = ToChroma(cb[line + x], bitDepth, color.FullRange);
                    var v = ToChroma(cr[line + x], bitDepth, color.FullRange);
                    r = yy + (2 * (1 - kr) * v);
                    g = yy - ((2 * kb * (1 - kb) / kg) * u) - ((2 * kr * (1 - kr) / kg) * v);
                    b = yy + (2 * (1 - kb) * u);
                }

                var index = target + (x * 4);
                pixels[index] = (UInt16)Scale(r, maximum);
                pixels[index + 1] = (UInt16)Scale(g, maximum);
                pixels[index + 2] = (UInt16)Scale(b, maximum);
                pixels[index + 3] = (UInt16)(alpha == null ? maximum : Scale(alpha[line + x], alphaMaximum, maximum));
            }
        }

        return RgbaImage.Create(width, height, depth, pixels);
    }

    private static (Double Kr, Double Kb) GetLumaWeights(Int32 matrix) => matrix switch
    {
        1 => (0.2126, 0.0722),        // BT.709
        4 => (0.30, 0.11),            // FCC
        7 => (0.212, 0.087),          // SMPTE 240M
        9 or 10 => (0.2627, 0.0593),  // BT.2020
        _ => (0.299, 0.114),          // BT.601（5/6/8）与缺省
    };

    private static Double ToLuma(Int32 value, Int32 bitDepth, Boolean fullRange)
    {
        var maximum = (1 << bitDepth) - 1;
        if (fullRange) return (Double)value / maximum;

        var low = 16.0 * maximum / 255;
        var high = 235.0 * maximum / 255;

        return Math.Min(1.0, Math.Max(0.0, (value - low) / (high - low)));
    }

    private static Double ToChroma(Int32 value, Int32 bitDepth, Boolean fullRange)
    {
        var maximum = (1 << bitDepth) - 1;
        if (fullRange) return ((Double)value - (1 << (bitDepth - 1))) / maximum;

        var low = 16.0 * maximum / 255;
        var high = 240.0 * maximum / 255;

        return Math.Min(0.5, Math.Max(-0.5, (value - ((low + high) / 2)) / (high - low)));
    }

    private static Int32 Scale(Double value, Int32 maximum)
    {
        var scaled = (Int32)Math.Round(value * maximum);
        if (scaled < 0) return 0;
        if (scaled > maximum) return maximum;

        return scaled;
    }

    private static Int32 Scale(Int32 value, Int32 sourceMaximum, Int32 maximum) =>
        sourceMaximum == maximum ? value : (Int32)((((Int64)value * maximum) + (sourceMaximum >> 1)) / sourceMaximum);

    /// <summary>把色度平面线性插值放大到亮度分辨率</summary>
    /// <param name="plane">色度平面</param>
    /// <param name="stride">平面行跨度</param>
    /// <param name="sourceWidth">色度平面宽度</param>
    /// <param name="sourceHeight">色度平面高度</param>
    /// <param name="width">目标宽度</param>
    /// <param name="height">目标高度</param>
    /// <param name="subWidthC">水平抽样因子</param>
    /// <param name="subHeightC">垂直抽样因子</param>
    /// <returns>目标尺寸的色度样本；无需放大时返回入参平面</returns>
    private static UInt16[] Upsample(UInt16[] plane, Int32 stride, Int32 sourceWidth, Int32 sourceHeight, Int32 width, Int32 height, Int32 subWidthC, Int32 subHeightC)
    {
        if (subWidthC == 1 && subHeightC == 1) return plane;

        // 先横向，再纵向；两个方向都按 1/4、3/4 的线性插值放大一倍
        var source = plane;
        var sourceStride = stride;
        if (width != sourceWidth)
        {
            var horizontal = new UInt16[width * sourceHeight];
            for (var y = 0; y < sourceHeight; y++)
            {
                var row = y * stride;
                var line = y * width;
                for (var x = 0; x < width; x++)
                {
                    var u = x >> 1;
                    var neighbor = (x & 1) == 0 ? u - 1 : u + 1;
                    if (neighbor < 0) neighbor = 0;
                    if (neighbor >= sourceWidth) neighbor = sourceWidth - 1;
                    horizontal[line + x] = (UInt16)(((3 * plane[row + u]) + plane[row + neighbor] + 2) >> 2);
                }
            }

            source = horizontal;
            sourceStride = width;
        }

        if (height == sourceHeight) return source;

        var result = new UInt16[width * height];
        for (var y = 0; y < height; y++)
        {
            var v = y >> 1;
            var neighbor = (y & 1) == 0 ? v - 1 : v + 1;
            if (neighbor < 0) neighbor = 0;
            if (neighbor >= sourceHeight) neighbor = sourceHeight - 1;

            var row = v * sourceStride;
            var other = neighbor * sourceStride;
            var target = y * width;
            for (var x = 0; x < width; x++) result[target + x] = (UInt16)(((3 * source[row + x]) + source[other + x] + 2) >> 2);
        }

        return result;
    }
}
