namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 变换与量化</summary>
/// <remarks>
/// 实现 H.265 8.6.2 反量化、8.6.3 正变换与量化、8.6.4 反变换。
/// 采用可分离的矩阵乘法：4/8/16/32 点 DCT 矩阵从 32 点基矩阵每隔 32/N 行抽取，
/// 4×4 帧内亮度使用 DST-VII。全部标量实现，不依赖 SIMD。
/// </remarks>
internal static class BlockTransform
{
    private const Int32 DynamicRangeBits = 15;
    private const Int32 QuantShift = 14;
    private const Int32 InverseQuantShift = 6;

    private static readonly Int32[] _dct = CreateDctMatrix();
    private static readonly Int32[] _dst = CreateDstMatrix();

    private static ReadOnlySpan<Int32> DequantScale => [40, 45, 51, 57, 64, 72];

    private static ReadOnlySpan<Int32> QuantScale => [26214, 23302, 20560, 18396, 16384, 14564];

    private static ReadOnlySpan<Byte> ChromaQpTable420 =>
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29,
        29, 30, 31, 32, 33, 33, 34, 34, 35, 35, 36, 36, 37, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51,
    ];

    /// <summary>正变换：残差 → 变换系数</summary>
    /// <param name="residual">残差，行优先</param>
    /// <param name="coefficients">系输出，行优先</param>
    /// <param name="temporary">中间缓冲</param>
    /// <param name="log2Size">块尺寸的 log2，2~5</param>
    /// <param name="dst">是否使用 4×4 DST-VII</param>
    /// <param name="bitDepth">位深</param>
    public static void Forward(ReadOnlySpan<Int32> residual, Span<Int32> coefficients, Span<Int32> temporary, Int32 log2Size, Boolean dst, Int32 bitDepth)
    {
        var size = 1 << log2Size;
        var matrix = dst ? _dst : _dct;
        var stride = 32 >> log2Size;
        var shift1 = log2Size + bitDepth - 9;
        var offset1 = 1 << (shift1 - 1);
        var shift2 = log2Size + 6;
        var offset2 = 1 << (shift2 - 1);

        for (var y = 0; y < size; y++)
        {
            var row = residual.Slice(y * size, size);
            for (var k = 0; k < size; k++)
            {
                var basis = (k * stride) * 32;
                var sum = 0;
                for (var n = 0; n < size; n++) sum += row[n] * matrix[basis + n];
                temporary[(k * size) + y] = (sum + offset1) >> shift1;
            }
        }

        for (var k1 = 0; k1 < size; k1++)
        {
            var line = temporary.Slice(k1 * size, size);
            for (var k2 = 0; k2 < size; k2++)
            {
                var basis = (k2 * stride) * 32;
                var sum = 0;
                for (var y = 0; y < size; y++) sum += line[y] * matrix[basis + y];
                coefficients[(k2 * size) + k1] = (sum + offset2) >> shift2;
            }
        }
    }

    /// <summary>反变换：变换系数 → 残差</summary>
    /// <param name="coefficients">反量化后的系数，行优先</param>
    /// <param name="residual">残差输出</param>
    /// <param name="temporary">中间缓冲</param>
    /// <param name="log2Size">块尺寸的 log2，2~5</param>
    /// <param name="dst">是否使用 4×4 DST-VII</param>
    /// <param name="bitDepth">位深</param>
    public static void Inverse(ReadOnlySpan<Int32> coefficients, Span<Int32> residual, Span<Int32> temporary, Int32 log2Size, Boolean dst, Int32 bitDepth)
    {
        var size = 1 << log2Size;
        var matrix = dst ? _dst : _dct;
        var stride = dst ? 1 : 32 >> log2Size;
        var basisWidth = dst ? 4 : 32;

        for (var x = 0; x < size; x++)
        {
            for (var y = 0; y < size; y++)
            {
                var sum = 0;
                for (var k = 0; k < size; k++) sum += coefficients[(k * size) + x] * matrix[((k * stride) * basisWidth) + y];
                temporary[(y * size) + x] = HevcMath.Clip((sum + 64) >> 7, -32768, 32767);
            }
        }

        var shift = 20 - bitDepth;
        var offset = 1 << (shift - 1);
        var minimum = -(1 << DynamicRangeBits);
        var maximum = (1 << DynamicRangeBits) - 1;
        for (var y = 0; y < size; y++)
        {
            var line = temporary.Slice(y * size, size);
            for (var x = 0; x < size; x++)
            {
                var sum = 0;
                for (var k = 0; k < size; k++) sum += line[k] * matrix[((k * stride) * basisWidth) + x];
                residual[(y * size) + x] = HevcMath.Clip((sum + offset) >> shift, minimum, maximum);
            }
        }
    }

    /// <summary>量化：变换系数 → 量化电平</summary>
    /// <param name="coefficients">变换系数</param>
    /// <param name="levels">电平输出</param>
    /// <param name="log2Size">块尺寸的 log2</param>
    /// <param name="qp">量化参数（含位深偏移）</param>
    /// <param name="bitDepth">位深</param>
    /// <returns>非零电平个数</returns>
    public static Int32 Quantize(ReadOnlySpan<Int32> coefficients, Span<Int32> levels, Int32 log2Size, Int32 qp, Int32 bitDepth)
    {
        var count = 1 << (log2Size * 2);
        var transformShift = DynamicRangeBits - bitDepth - log2Size;
        var qBits = QuantShift + (qp / 6) + transformShift;
        var add = 171L << (qBits - 9);
        var scale = QuantScale[qp % 6];
        var nonZero = 0;
        for (var i = 0; i < count; i++)
        {
            var coefficient = coefficients[i];
            var level = ((Math.Abs((Int64)coefficient) * scale) + add) >> qBits;
            var value = level > 32767 ? 32767 : (Int32)level;
            levels[i] = coefficient < 0 ? -value : value;
            if (value != 0) nonZero++;
        }

        return nonZero;
    }

    /// <summary>反量化：量化电平 → 变换系数</summary>
    /// <param name="levels">量化电平，输入输出同缓冲</param>
    /// <param name="log2Size">块尺寸的 log2</param>
    /// <param name="qp">量化参数（含位深偏移）</param>
    /// <param name="bitDepth">位深</param>
    public static void Dequantize(Span<Int32> levels, Int32 log2Size, Int32 qp, Int32 bitDepth)
    {
        var count = 1 << (log2Size * 2);
        var transformShift = DynamicRangeBits - bitDepth - log2Size;
        var per = qp / 6;
        var shift = InverseQuantShift - (transformShift + per);
        var scale = DequantScale[qp % 6];
        var minimum = -(1 << DynamicRangeBits);
        var maximum = (1 << DynamicRangeBits) - 1;
        for (var i = 0; i < count; i++)
        {
            var level = levels[i];
            if (level == 0) continue;

            Int64 value;
            if (shift > 0) value = (((Int64)level * scale) + (1L << (shift - 1))) >> shift;
            else value = ((Int64)level * scale) << -shift;

            levels[i] = (Int32)(value < minimum ? minimum : value > maximum ? maximum : value);
        }
    }

    /// <summary>4:2:0 的色度 QP 映射（H.265 表 8-10）</summary>
    /// <param name="qPi">色度量化参数</param>
    /// <returns>QpC，未加位深偏移</returns>
    public static Int32 ChromaQp420(Int32 qPi)
    {
        if (qPi < 30) return qPi;
        if (qPi > 42) return qPi - 6;
        return ChromaQpTable420[qPi];
    }

    /// <summary>读取 32 点 DCT 基矩阵元素，便于单元测试核对</summary>
    /// <param name="k">基函数行</param>
    /// <param name="n">采样列</param>
    /// <returns>矩阵元素</returns>
    public static Int32 DctEntry(Int32 k, Int32 n) => _dct[(k * 32) + n];

    /// <summary>读取反量化缩放表</summary>
    /// <param name="index">qP 模 6</param>
    /// <returns>缩放系数</returns>
    internal static Int32 DequantScaleAt(Int32 index) => DequantScale[index];

    private static Int32[] CreateDctMatrix()
    {
        // H.265 8.6.4 的 32 点 DCT 基矩阵：magnitude 表按角度（π/64 为单位）给出绝对值，
        // 其余项由 cos 的对称性推导。整数表不能由浮点四舍五入得到，个别项会差 1。
        ReadOnlySpan<Byte> magnitude =
        [
            64, 90, 90, 90, 89, 88, 87, 85, 83, 82, 80, 78, 75, 73, 70, 67,
            64, 61, 57, 54, 50, 46, 43, 38, 36, 31, 25, 22, 18, 13, 9, 4, 0,
        ];
        var matrix = new Int32[32 * 32];
        for (var k = 0; k < 32; k++)
        {
            for (var n = 0; n < 32; n++)
            {
                var angle = ((2 * n) + 1) * k % 128;
                if (angle > 64) angle = 128 - angle;
                matrix[(k * 32) + n] = angle > 32 ? -magnitude[64 - angle] : magnitude[angle];
            }
        }

        return matrix;
    }

    private static Int32[] CreateDstMatrix()
    {
        // DST-VII（N=4）：M[k][n] = 256/sqrt(2N+1) * sin(π(2k+1)(n+1)/(2N+1))
        var matrix = new Int32[16];
        var amplitude = 256.0 / Math.Sqrt(9.0);
        for (var k = 0; k < 4; k++)
        {
            for (var n = 0; n < 4; n++)
            {
                matrix[(k * 4) + n] = (Int32)Math.Round(
                    amplitude * Math.Sin(((2 * k) + 1) * (n + 1) * Math.PI / 9.0), MidpointRounding.AwayFromZero);
            }
        }

        return matrix;
    }
}

