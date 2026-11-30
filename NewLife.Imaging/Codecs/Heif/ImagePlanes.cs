namespace NewLife.Imaging.Codecs.Heif;

/// <summary>采样平面构建</summary>
/// <remarks>
/// 按 BT.601 全范围把 RGBA 转为 Y/Cb/Cr：Y = 0.299R + 0.587G + 0.114B，
/// Cb/Cr 以 2×2 平均后加位深中值。单色与 Alpha 只输出 Y 平面。坐标超界时复制边缘像素。
/// </remarks>
internal static class ImagePlanes
{
    /// <summary>构建一个编码块的平面</summary>
    /// <param name="image">RGBA 源</param>
    /// <param name="chromaFormatIdc">1 为 4:2:0，0 为单色</param>
    /// <param name="alpha">为 true 时 Y 平面取 Alpha 通道</param>
    /// <param name="x0">源左上角 X</param>
    /// <param name="y0">源左上角 Y</param>
    /// <param name="width">编码宽度，8 的倍数</param>
    /// <param name="height">编码高度，8 的倍数</param>
    /// <returns>平面数组</returns>
    public static UInt16[][] Build(RgbaImage image, Int32 chromaFormatIdc, Boolean alpha, Int32 x0, Int32 y0, Int32 width, Int32 height)
    {
        if (chromaFormatIdc == 0) return [BuildLuma(image, alpha, x0, y0, width, height)];

        var luma = new UInt16[width * height];
        var chromaWidth = width >> 1;
        var chromaHeight = height >> 1;
        var cb = new UInt16[chromaWidth * chromaHeight];
        var cr = new UInt16[chromaWidth * chromaHeight];
        var maximum = image.Maximum;
        var middle = 1 << (image.Depth - 1);
        var pixels = image.Pixels;
        var sourceWidth = image.Width;
        var sourceHeight = image.Height;
        for (var y = 0; y < height; y += 2)
        {
            var sy0 = Math.Min(y0 + y, sourceHeight - 1);
            var sy1 = Math.Min(y0 + y + 1, sourceHeight - 1);
            for (var x = 0; x < width; x += 2)
            {
                var sx0 = Math.Min(x0 + x, sourceWidth - 1);
                var sx1 = Math.Min(x0 + x + 1, sourceWidth - 1);
                var sumCb = 0.0;
                var sumCr = 0.0;
                for (var dy = 0; dy < 2; dy++)
                {
                    var row = ((dy == 0 ? sy0 : sy1) * sourceWidth) * 4;
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var index = row + ((dx == 0 ? sx0 : sx1) * 4);
                        var r = (Int32)pixels[index];
                        var g = (Int32)pixels[index + 1];
                        var b = (Int32)pixels[index + 2];
                        var yy = (0.299 * r) + (0.587 * g) + (0.114 * b);
                        luma[((y + dy) * width) + x + dx] = (UInt16)Hevc.HevcMath.Clip((Int32)Math.Round(yy), 0, maximum);
                        sumCb += (b - yy) / 1.772;
                        sumCr += (r - yy) / 1.402;
                    }
                }

                var target = ((y >> 1) * chromaWidth) + (x >> 1);
                cb[target] = (UInt16)Hevc.HevcMath.Clip((Int32)Math.Round(middle + (sumCb / 4)), 0, maximum);
                cr[target] = (UInt16)Hevc.HevcMath.Clip((Int32)Math.Round(middle + (sumCr / 4)), 0, maximum);
            }
        }

        return [luma, cb, cr];
    }

    private static UInt16[] BuildLuma(RgbaImage image, Boolean alpha, Int32 x0, Int32 y0, Int32 width, Int32 height)
    {
        var plane = new UInt16[width * height];
        var maximum = image.Maximum;
        var pixels = image.Pixels;
        var sourceWidth = image.Width;
        var sourceHeight = image.Height;
        for (var y = 0; y < height; y++)
        {
            var sourceRow = (Math.Min(y0 + y, sourceHeight - 1) * sourceWidth) * 4;
            var targetRow = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = sourceRow + (Math.Min(x0 + x, sourceWidth - 1) * 4);
                if (alpha)
                {
                    plane[targetRow + x] = pixels[index + 3];
                }
                else
                {
                    var yy = (0.299 * pixels[index]) + (0.587 * pixels[index + 1]) + (0.114 * pixels[index + 2]);
                    plane[targetRow + x] = (UInt16)Hevc.HevcMath.Clip((Int32)Math.Round(yy), 0, maximum);
                }
            }
        }

        return plane;
    }
}
