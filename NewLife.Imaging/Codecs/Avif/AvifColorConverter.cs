using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 平面到 RGBA 的色彩转换</summary>
/// <remarks>
/// 按 nclx 的矩阵系数与量化范围反变换；4:2:0/4:2:2 的色度按 1/4、3/4 线性插值上采样。
/// 矩阵 0（identity）按 GBR 平面顺序直取，单色码流只输出灰度。
/// </remarks>
internal static class AvifColorConverter
{
    /// <summary>把解码平面转换成 RGBA 图像</summary>
    /// <param name="decoder">瓦片解码器，提供平面数据</param>
    /// <param name="width">输出宽度</param>
    /// <param name="height">输出高度</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="monochrome">是否单色</param>
    /// <param name="subX">水平色度子采样</param>
    /// <param name="subY">垂直色度子采样</param>
    /// <param name="chromaWidth">色度平面的编码宽度（不含填充）</param>
    /// <param name="chromaHeight">色度平面的编码高度（不含填充）</param>
    /// <param name="color">色彩信息</param>
    /// <param name="alpha">Alpha 平面，长度须为 宽×高，为空表示不透明</param>
    /// <param name="alphaBitDepth">Alpha 位深</param>
    /// <returns>RGBA 图像，位深 8 或 10</returns>
    public static RgbaImage ToRgba(Av1TileDecoder decoder, Int32 width, Int32 height, Int32 bitDepth, Boolean monochrome,
        Int32 subX, Int32 subY, Int32 chromaWidth, Int32 chromaHeight, HeifColorInfo color, Int32[] alpha, Int32 alphaBitDepth)
    {
        if (decoder == null) throw new ArgumentNullException(nameof(decoder));
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "The output size must be positive.");

        var depth = bitDepth > 8 ? 10 : 8;
        var maximum = (1 << depth) - 1;
        var alphaMaximum = alpha == null ? maximum : (1 << alphaBitDepth) - 1;
        var pixels = new UInt16[(Int64)width * height * 4];
        var luma = decoder.GetPlane(0);
        var lumaStride = decoder.GetPlaneWidth(0);

        if (monochrome || decoder.GetPlaneWidth(1) == 0)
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

        var cb = Upsample(decoder.GetPlane(1), decoder.GetPlaneWidth(1), chromaWidth, chromaHeight, width, height);
        var cr = Upsample(decoder.GetPlane(2), decoder.GetPlaneWidth(2), chromaWidth, chromaHeight, width, height);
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

    /// <summary>把色度平面双向线性上采样到目标尺寸</summary>
    /// <param name="plane">源平面数据</param>
    /// <param name="stride">源平面行距（像素）</param>
    /// <param name="sourceWidth">源平面有效宽度</param>
    /// <param name="sourceHeight">源平面有效高度</param>
    /// <param name="width">目标宽度</param>
    /// <param name="height">目标高度</param>
    /// <returns>目标尺寸的平面；无需上采样时直接返回源平面或压缩行距后的副本</returns>
    /// <remarks>
    /// 4 抽头双线性：偶数位取 (3·本位 + 邻位 + 2) >> 2，邻位在奇数位取右/下、偶数位取左/上，越界按边缘钳位。
    /// 该权重与 libdav1d 的色度上采样输出逐位对齐，改动会导致基线校验和失配。
    /// </remarks>
    internal static Int32[] Upsample(Int32[] plane, Int32 stride, Int32 sourceWidth, Int32 sourceHeight, Int32 width, Int32 height)
    {
        if (width == sourceWidth && height == sourceHeight)
        {
            if (stride == width) return plane;

            var packed = new Int32[width * height];
            for (var y = 0; y < height; y++) Array.Copy(plane, y * stride, packed, y * width, width);

            return packed;
        }

        var source = plane;
        var sourceStride = stride;
        if (width != sourceWidth)
        {
            var horizontal = new Int32[width * sourceHeight];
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
                    horizontal[line + x] = (3 * plane[row + u] + plane[row + neighbor] + 2) >> 2;
                }
            }

            source = horizontal;
            sourceStride = width;
        }

        if (height == sourceHeight) return source;

        var result = new Int32[width * height];
        for (var y = 0; y < height; y++)
        {
            var v = y >> 1;
            var neighbor = (y & 1) == 0 ? v - 1 : v + 1;
            if (neighbor < 0) neighbor = 0;
            if (neighbor >= sourceHeight) neighbor = sourceHeight - 1;

            var row = v * sourceStride;
            var other = neighbor * sourceStride;
            var target = y * width;
            for (var x = 0; x < width; x++) result[target + x] = (3 * source[row + x] + source[other + x] + 2) >> 2;
        }

        return result;
    }
}
