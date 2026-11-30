namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>帧内角度预测</summary>
/// <remarks>
/// 实现 H.265 8.4.4.2.4 平面、8.4.4.2.5 直流与 8.4.4.2.6 的 33 种角模式。
/// 角模式的关键步骤：负角度时按 invAngle 把侧边参考样本投影到主参考方向，
/// 再按 (row+1)*angle 做 1/32 像素线性插值；10/26 模式按规范平滑首行或首列。
/// 仅支持 4×4 至 32×32。
/// </remarks>
internal static class IntraPredictor
{
    /// <summary>intraPredAngle 表，按角度偏移的绝对值 0~8 索引</summary>
    private static readonly Int32[] _angles = [0, 2, 5, 9, 13, 17, 21, 26, 32];

    /// <summary>与角度表对应的 invAngle</summary>
    private static readonly Int32[] _inverses = [0, 4096, 1638, 910, 630, 482, 390, 315, 256];

    /// <summary>预测一个变换块</summary>
    /// <param name="mode">预测模式：0 平面、1 直流、2~34 角度</param>
    /// <param name="log2Size">块边长的 log2，2~5</param>
    /// <param name="luma">是否亮度分量</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="samples">参考样本集</param>
    /// <param name="destination">预测结果，行优先，长度不小于 size²</param>
    public static void Predict(Int32 mode, Int32 log2Size, Boolean luma, Int32 bitDepth, IntraSampleSet samples, Span<Int32> destination)
    {
        var size = 1 << log2Size;
        var filtered = false;
        if (luma && mode != 1 && log2Size > 2)
        {
            var distance = Math.Min(Math.Abs(mode - 26), Math.Abs(mode - 10));
            filtered = log2Size == 3 ? distance > 7 : log2Size == 4 ? distance > 1 : true;
        }

        if (filtered) samples.BuildSmoothed(size, log2Size, bitDepth, true);
        var top = filtered ? samples.SmoothTop : samples.Top;
        var left = filtered ? samples.SmoothLeft : samples.Left;

        if (mode == 0) PredictPlanar(size, log2Size, top, left, destination);
        else if (mode == 1) PredictDc(size, log2Size, top, left, destination, luma);
        else PredictAngular(size, mode, top, left, destination, luma, bitDepth);
    }

    private static void PredictPlanar(Int32 size, Int32 log2Size, Int32[] top, Int32[] left, Span<Int32> destination)
    {
        var shift = log2Size + 1;
        var topRight = top[1 + size];
        var bottomLeft = left[1 + size];
        for (var y = 0; y < size; y++)
        {
            var row = y * size;
            var leftSample = left[1 + y];
            var weightTop = size - 1 - y;
            var weightBottom = y + 1;
            for (var x = 0; x < size; x++)
            {
                destination[row + x] = (((size - 1 - x) * leftSample) + ((x + 1) * topRight)
                    + (weightTop * top[1 + x]) + (weightBottom * bottomLeft) + size) >> shift;
            }
        }
    }

    private static void PredictDc(Int32 size, Int32 log2Size, Int32[] top, Int32[] left, Span<Int32> destination, Boolean luma)
    {
        var sum = size;
        for (var i = 0; i < size; i++) sum += top[1 + i] + left[1 + i];

        var dc = sum >> (log2Size + 1);
        destination.Slice(0, size * size).Fill(dc);
        if (!luma || size >= 32) return;

        destination[0] = (left[1] + (2 * dc) + top[1] + 2) >> 2;
        for (var x = 1; x < size; x++) destination[x] = (top[1 + x] + (3 * dc) + 2) >> 2;
        for (var y = 1; y < size; y++) destination[y * size] = (left[1 + y] + (3 * dc) + 2) >> 2;
    }

    private static void PredictAngular(Int32 size, Int32 mode, Int32[] top, Int32[] left, Span<Int32> destination, Boolean luma, Int32 bitDepth)
    {
        var vertical = mode >= 18;
        var offset = vertical ? mode - 26 : 10 - mode;
        var absolute = Math.Abs(offset);
        var angle = offset < 0 ? -_angles[absolute] : _angles[absolute];
        var main = vertical ? top : left;
        var side = vertical ? left : top;

        // 以 MaxSize 为原点扩展主参考样本，负角度时把侧边样本投影到原点左侧
        Span<Int32> extended = stackalloc Int32[(IntraSampleSet.MaxSize * 3) + 2];
        const Int32 origin = IntraSampleSet.MaxSize;
        for (var k = 0; k <= size * 2; k++) extended[origin + k] = main[k];
        if (angle < 0)
        {
            var last = (size * angle) >> 5;
            if (last < -1)
            {
                var inverse = _inverses[absolute];
                var position = 128;
                for (var k = -1; k >= last; k--)
                {
                    position += inverse;
                    extended[origin + k] = side[position >> 8];
                }
            }
        }

        for (var row = 0; row < size; row++)
        {
            var scaled = (row + 1) * angle;
            var whole = scaled >> 5;
            var fraction = scaled & 31;
            for (var column = 0; column < size; column++)
            {
                var index = origin + column + whole + 1;
                var value = fraction == 0
                    ? extended[index]
                    : (((32 - fraction) * extended[index]) + (fraction * extended[index + 1]) + 16) >> 5;

                if (vertical) destination[(row * size) + column] = value;
                else destination[(column * size) + row] = value;
            }
        }

        if (absolute != 0 || !luma || size >= 32) return;

        // 水平/垂直模式的边界平滑，只改首行或首列
        var maximum = (1 << bitDepth) - 1;
        for (var k = 0; k < size; k++)
        {
            var value = HevcMath.Clip(main[1] + ((side[1 + k] - side[0]) >> 1), 0, maximum);
            if (vertical) destination[k * size] = value;
            else destination[k] = value;
        }
    }
}
