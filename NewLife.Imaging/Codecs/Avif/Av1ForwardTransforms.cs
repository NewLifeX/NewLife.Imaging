using System.Collections.Concurrent;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 正向变换（编码器用，与 <see cref="Av1Transforms.Inverse2D"/> 严格配套）</summary>
/// <remarks>
/// 逆变换并非严格正交，逐位求逆困难。这里改为“算子求逆”：先用单位冲激测出反变换的线性算子 <c>A</c>
/// （系数 → 残差），再对其做高斯-约当消元求逆，得到 <c>A^-1</c>（残差 → 系数）。冲激响应与消元结果按
/// (尺寸, 类型) 缓存，一次构建多次复用。这样正变换按构造与解码端反变换一致，量化后残留误差仅在量化步长内。
/// </remarks>
internal static class Av1ForwardTransforms
{
    private static readonly ConcurrentDictionary<(Av1TxSize, Av1TxType), Double[][]> _operators = new();

    /// <summary>二维正变换</summary>
    /// <param name="txSz">变换尺寸</param>
    /// <param name="txType">变换类型</param>
    /// <param name="lossless">是否无损（编码器不产出无损，忽略）</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="residual">残差，按行存放，尺寸 w×h</param>
    /// <param name="coeffs">输出的变换系数，尺寸 w×h</param>
    public static void Forward2D(Av1TxSize txSz, Av1TxType txType, Boolean lossless, Int32 bitDepth, Int32[] residual, Int32[] coeffs)
    {
        _ = lossless;
        _ = bitDepth;

        var w = Av1BlockGeometry.TxWidth(txSz);
        var h = Av1BlockGeometry.TxHeight(txSz);
        var n = w * h;
        var inverse = _operators.GetOrAdd((txSz, txType), key => BuildInverse(key.Item1, key.Item2));

        var vector = new Double[n];
        for (var i = 0; i < n; i++) vector[i] = residual[i];

        for (var r = 0; r < n; r++)
        {
            var sum = 0.0;
            var row = inverse[r];
            for (var c = 0; c < n; c++) sum += row[c] * vector[c];
            coeffs[r] = (Int32)Math.Round(sum, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>构建反变换算子的逆矩阵（残差 → 系数）</summary>
    private static Double[][] BuildInverse(Av1TxSize txSz, Av1TxType txType)
    {
        var w = Av1BlockGeometry.TxWidth(txSz);
        var h = Av1BlockGeometry.TxHeight(txSz);
        var n = w * h;

        var a = new Double[n][];
        for (var i = 0; i < n; i++) a[i] = new Double[n];

        var impulse = new Int32[n];
        var output = new Int32[n];
        const Int32 Probe = 16384;
        for (var k = 0; k < n; k++)
        {
            Array.Clear(impulse, 0, n);
            impulse[k] = Probe;
            Array.Clear(output, 0, n);
            Av1Transforms.Inverse2D(txSz, txType, false, 8, impulse, output);
            for (var r = 0; r < n; r++) a[r][k] = (Double)output[r] / Probe;
        }

        return Invert(a);
    }

    /// <summary>带部分主元的高斯-约当消元求逆</summary>
    private static Double[][] Invert(Double[][] matrix)
    {
        var n = matrix.Length;
        var aug = new Double[n][];
        for (var i = 0; i < n; i++)
        {
            aug[i] = new Double[2 * n];
            for (var j = 0; j < n; j++) aug[i][j] = matrix[i][j];
            aug[i][n + i] = 1.0;
        }

        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            var best = Math.Abs(aug[col][col]);
            for (var r = col + 1; r < n; r++)
            {
                var value = Math.Abs(aug[r][col]);
                if (value > best)
                {
                    best = value;
                    pivot = r;
                }
            }

            if (best < 1e-9)
            {
                // 奇异时退化为对角缩放近似，避免除零
                var diag = new Double[n];
                for (var i = 0; i < n; i++) diag[i] = 1.0 / Math.Max(1e-9, Math.Abs(matrix[i][i]));
                for (var i = 0; i < n; i++)
                {
                    aug[i] = new Double[2 * n];
                    aug[i][i] = diag[i];
                }

                break;
            }

            if (pivot != col)
            {
                var swap = aug[pivot];
                aug[pivot] = aug[col];
                aug[col] = swap;
            }

            var d = aug[col][col];
            for (var j = 0; j < 2 * n; j++) aug[col][j] /= d;
            for (var r = 0; r < n; r++)
            {
                if (r == col) continue;

                var factor = aug[r][col];
                if (factor == 0) continue;
                for (var j = 0; j < 2 * n; j++) aug[r][j] -= factor * aug[col][j];
            }
        }

        var result = new Double[n][];
        for (var i = 0; i < n; i++)
        {
            result[i] = new Double[n];
            Array.Copy(aug[i], n, result[i], 0, n);
        }

        return result;
    }
}
