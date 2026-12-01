namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 逆变换（对应规范 7.13.2 / 7.13.3）</summary>
/// <remarks>
/// 一维变换按规范的蝶形网络逐条展开：<c>B</c> 为旋转、<c>H</c> 为 Hadamard，
/// 角度经 <see cref="Cos128"/> 换算；DCT/ADST/恒等变换均在此实现，2D 变换按先行后列执行。
/// </remarks>
internal static class Av1Transforms
{
    #region 常量
    private const Int32 CosBits = 12;

    private const Int32 Sinpi19 = 1321;
    private const Int32 Sinpi29 = 2482;
    private const Int32 Sinpi39 = 3344;
    private const Int32 Sinpi49 = 3803;

    /// <summary>各变换尺寸的行移位（规范 Transform_Row_Shift）</summary>
    private static readonly Byte[] _rowShift =
    [
        0, 1, 2, 2, 2, 0, 0, 1, 1,
        1, 1, 1, 1, 1, 1, 2, 2, 2, 2,
    ];

    /// <summary>cos(angle * pi / 128) * 4096 的前 65 个值</summary>
    private static readonly Int32[] _cos128 =
    [
        4096, 4095, 4091, 4085, 4076, 4065, 4052, 4036,
        4017, 3996, 3973, 3948, 3920, 3889, 3857, 3822,
        3784, 3745, 3703, 3659, 3612, 3564, 3513, 3461,
        3406, 3349, 3290, 3229, 3166, 3102, 3035, 2967,
        2896, 2824, 2751, 2675, 2598, 2520, 2440, 2359,
        2276, 2191, 2106, 2019, 1931, 1842, 1751, 1660,
        1567, 1474, 1380, 1285, 1189, 1092, 995, 897,
        799, 700, 601, 501, 401, 301, 201, 101, 0,
    ];
    #endregion

    #region 基础函数
    /// <summary>cos128(angle)</summary>
    /// <param name="angle">角度</param>
    /// <returns>4096 * cos(angle * pi / 128) 的整数近似</returns>
    public static Int32 Cos128(Int32 angle)
    {
        var angle2 = angle & 255;
        if (angle2 <= 64) return _cos128[angle2];
        if (angle2 <= 128) return -_cos128[128 - angle2];
        if (angle2 <= 192) return -_cos128[angle2 - 128];

        return _cos128[256 - angle2];
    }

    /// <summary>sin128(angle)</summary>
    /// <param name="angle">角度</param>
    /// <returns>4096 * sin(angle * pi / 128) 的整数近似</returns>
    public static Int32 Sin128(Int32 angle) => Cos128(angle - 64);

    /// <summary>按规范 Round2 舍入（算术右移，负数按同式处理）</summary>
    /// <param name="value">被舍入值</param>
    /// <param name="bits">右移位数</param>
    /// <returns>舍入结果</returns>
    public static Int32 Round2(Int32 value, Int32 bits)
    {
        if (bits == 0) return value;

        return (Int32)((value + (1L << (bits - 1))) >> bits);
    }

    private static Int32 Brev(Int32 numBits, Int32 x)
    {
        var result = 0;
        for (var i = 0; i < numBits; i++)
        {
            var bit = (x >> i) & 1;
            result += bit << (numBits - 1 - i);
        }

        return result;
    }

    private static void Butterfly(Int32[] t, Int32 a, Int32 b, Int32 angle, Int32 flipped, Int32 r)
    {
        if ((angle & 127) == 32)
        {
            var v = (angle & 64) != 0 ? t[a] + t[b] : t[a] - t[b];
            var w = (angle & 64) != 0 ? -t[a] + t[b] : t[a] + t[b];
            var c = Cos128(angle);
            t[a] = Round2(v * c, CosBits);
            t[b] = Round2(w * c, CosBits);
        }
        else
        {
            var c = Cos128(angle);
            var s = Sin128(angle);
            var x = t[a] * c - t[b] * s;
            var y = t[a] * s + t[b] * c;
            t[a] = Round2(x, CosBits);
            t[b] = Round2(y, CosBits);
        }

        if (flipped != 0)
        {
            var tmp = t[a];
            t[a] = t[b];
            t[b] = tmp;
        }

        var min = -(1 << (r - 1));
        var max = (1 << (r - 1)) - 1;
        if (t[a] < min) t[a] = min;
        else if (t[a] > max) t[a] = max;
        if (t[b] < min) t[b] = min;
        else if (t[b] > max) t[b] = max;
    }

    private static void Hadamard(Int32[] t, Int32 a, Int32 b, Int32 flipped, Int32 r)
    {
        if (flipped != 0)
        {
            var tmp = a;
            a = b;
            b = tmp;
        }

        var x = t[a];
        var y = t[b];
        var min = -(1 << (r - 1));
        var max = (1 << (r - 1)) - 1;
        var sum = x + y;
        var difference = x - y;
        t[a] = sum < min ? min : sum > max ? max : sum;
        t[b] = difference < min ? min : difference > max ? max : difference;
    }
    #endregion

    #region 一维变换
    private static void DctPermutation(Int32[] t, Int32 n)
    {
        var copy = (Int32[])t.Clone();
        var length = 1 << n;
        for (var i = 0; i < length; i++) t[i] = copy[Brev(n, i)];
    }

    /// <summary>逆 DCT（长度 2^n）</summary>
    /// <param name="t">变换数组</param>
    /// <param name="n">长度的以 2 为底对数</param>
    /// <param name="r">中间钳位位宽</param>
    public static void InverseDct(Int32[] t, Int32 n, Int32 r)
    {
        DctPermutation(t, n);

        if (n == 6)
        {
            for (var i = 0; i < 16; i++) Butterfly(t, 32 + i, 63 - i, 63 - 4 * Brev(4, i), 0, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 8; i++) Butterfly(t, 16 + i, 31 - i, 6 + (Brev(3, 7 - i) << 3), 0, r);
        }

        if (n == 6)
        {
            for (var i = 0; i < 16; i++) Hadamard(t, 32 + i * 2, 33 + i * 2, i & 1, r);
        }

        if (n >= 4)
        {
            for (var i = 0; i < 4; i++) Butterfly(t, 8 + i, 15 - i, 12 + (Brev(2, 3 - i) << 4), 0, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 8; i++) Hadamard(t, 16 + 2 * i, 17 + 2 * i, i & 1, r);
        }

        if (n == 6)
        {
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 2; j++) Butterfly(t, 62 - i * 4 - j, 33 + i * 4 + j, 60 - 16 * Brev(2, i) + 64 * j, 1, r);
            }
        }

        if (n >= 3)
        {
            for (var i = 0; i < 2; i++) Butterfly(t, 4 + i, 7 - i, 56 - 32 * i, 0, r);
        }

        if (n >= 4)
        {
            for (var i = 0; i < 4; i++) Hadamard(t, 8 + 2 * i, 9 + 2 * i, i & 1, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++) Butterfly(t, 30 - 4 * i - j, 17 + 4 * i + j, 24 + (j << 6) + ((1 - i) << 5), 1, r);
            }
        }

        if (n == 6)
        {
            for (var i = 0; i < 8; i++)
            {
                for (var j = 0; j < 2; j++) Hadamard(t, 32 + i * 4 + j, 35 + i * 4 - j, i & 1, r);
            }
        }

        for (var i = 0; i < 2; i++) Butterfly(t, 2 * i, 2 * i + 1, 32 + 16 * i, 1 - i, r);

        if (n >= 3)
        {
            for (var i = 0; i < 2; i++) Hadamard(t, 4 + 2 * i, 5 + 2 * i, i, r);
        }

        if (n >= 4)
        {
            for (var i = 0; i < 2; i++) Butterfly(t, 14 - i, 9 + i, 48 + 64 * i, 1, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 2; j++) Hadamard(t, 16 + 4 * i + j, 19 + 4 * i - j, i & 1, r);
            }
        }

        if (n == 6)
        {
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 4; j++) Butterfly(t, 61 - i * 8 - j, 34 + i * 8 + j, 56 - i * 32 + (j >> 1) * 64, 1, r);
            }
        }

        for (var i = 0; i < 2; i++) Hadamard(t, i, 3 - i, 0, r);

        if (n >= 3) Butterfly(t, 6, 5, 32, 1, r);

        if (n >= 4)
        {
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++) Hadamard(t, 8 + 4 * i + j, 11 + 4 * i - j, i, r);
            }
        }

        if (n >= 5)
        {
            for (var i = 0; i < 4; i++) Butterfly(t, 29 - i, 18 + i, 48 + (i >> 1) * 64, 1, r);
        }

        if (n == 6)
        {
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++) Hadamard(t, 32 + 8 * i + j, 39 + 8 * i - j, i & 1, r);
            }
        }

        if (n >= 3)
        {
            for (var i = 0; i < 4; i++) Hadamard(t, i, 7 - i, 0, r);
        }

        if (n >= 4)
        {
            for (var i = 0; i < 2; i++) Butterfly(t, 13 - i, 10 + i, 32, 1, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 4; j++) Hadamard(t, 16 + i * 8 + j, 23 + i * 8 - j, i, r);
            }
        }

        if (n == 6)
        {
            for (var i = 0; i < 8; i++) Butterfly(t, 59 - i, 36 + i, i < 4 ? 48 : 112, 1, r);
        }

        if (n >= 4)
        {
            for (var i = 0; i < 8; i++) Hadamard(t, i, 15 - i, 0, r);
        }

        if (n >= 5)
        {
            for (var i = 0; i < 4; i++) Butterfly(t, 27 - i, 20 + i, 32, 1, r);
        }

        if (n == 6)
        {
            for (var i = 0; i < 8; i++)
            {
                Hadamard(t, 32 + i, 47 - i, 0, r);
                Hadamard(t, 48 + i, 63 - i, 1, r);
            }
        }

        if (n >= 5)
        {
            for (var i = 0; i < 16; i++) Hadamard(t, i, 31 - i, 0, r);
        }

        if (n == 6)
        {
            for (var i = 0; i < 8; i++) Butterfly(t, 55 - i, 40 + i, 32, 1, r);

            for (var i = 0; i < 32; i++) Hadamard(t, i, 63 - i, 0, r);
        }
    }

    private static void AdstInputPermutation(Int32[] t, Int32 n)
    {
        var length = 1 << n;
        var copy = (Int32[])t.Clone();
        for (var i = 0; i < length; i++)
        {
            var index = (i & 1) != 0 ? i - 1 : length - i - 1;
            t[i] = copy[index];
        }
    }

    private static void AdstOutputPermutation(Int32[] t, Int32 n)
    {
        var length = 1 << n;
        var copy = (Int32[])t.Clone();
        for (var i = 0; i < length; i++)
        {
            var a = (i >> 3) & 1;
            var b = ((i >> 2) & 1) ^ ((i >> 3) & 1);
            var c = ((i >> 1) & 1) ^ ((i >> 2) & 1);
            var d = (i & 1) ^ ((i >> 1) & 1);
            var index = ((d << 3) | (c << 2) | (b << 1) | a) >> (4 - n);
            t[i] = (i & 1) != 0 ? -copy[index] : copy[index];
        }
    }

    private static void InverseAdst4(Int32[] t)
    {
        var s = new Int32[7];
        s[0] = Sinpi19 * t[0];
        s[1] = Sinpi29 * t[0];
        s[2] = Sinpi39 * t[1];
        s[3] = Sinpi49 * t[2];
        s[4] = Sinpi19 * t[2];
        s[5] = Sinpi29 * t[3];
        s[6] = Sinpi49 * t[3];

        var a7 = t[0] - t[2];
        var b7 = a7 + t[3];
        s[0] += s[3];
        s[1] -= s[4];
        s[3] = s[2];
        s[2] = Sinpi39 * b7;
        s[0] += s[5];
        s[1] -= s[6];

        var x0 = s[0] + s[3];
        var x1 = s[1] + s[3];
        var x2 = s[2];
        var x3 = s[0] + s[1] - s[3];

        t[0] = Round2(x0, CosBits);
        t[1] = Round2(x1, CosBits);
        t[2] = Round2(x2, CosBits);
        t[3] = Round2(x3, CosBits);
    }

    private static void InverseAdst8(Int32[] t, Int32 r)
    {
        AdstInputPermutation(t, 3);

        for (var i = 0; i < 4; i++) Butterfly(t, 2 * i, 2 * i + 1, 60 - 16 * i, 1, r);
        for (var i = 0; i < 4; i++) Hadamard(t, i, 4 + i, 0, r);
        for (var i = 0; i < 2; i++) Butterfly(t, 4 + 3 * i, 5 + i, 48 - 32 * i, 1, r);

        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 2; j++) Hadamard(t, 4 * j + i, 2 + 4 * j + i, 0, r);
        }

        for (var i = 0; i < 2; i++) Butterfly(t, 2 + 4 * i, 3 + 4 * i, 32, 1, r);

        AdstOutputPermutation(t, 3);
    }

    private static void InverseAdst16(Int32[] t, Int32 r)
    {
        AdstInputPermutation(t, 4);

        for (var i = 0; i < 8; i++) Butterfly(t, 2 * i, 2 * i + 1, 62 - 8 * i, 1, r);
        for (var i = 0; i < 8; i++) Hadamard(t, i, 8 + i, 0, r);

        for (var i = 0; i < 2; i++)
        {
            Butterfly(t, 8 + 2 * i, 9 + 2 * i, 56 - 32 * i, 1, r);
            Butterfly(t, 13 + 2 * i, 12 + 2 * i, 8 + 32 * i, 1, r);
        }

        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 2; j++) Hadamard(t, 8 * j + i, 4 + 8 * j + i, 0, r);
        }

        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 2; j++) Butterfly(t, 4 + 8 * j + 3 * i, 5 + 8 * j + i, 48 - 32 * i, 1, r);
        }

        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 4; j++) Hadamard(t, 4 * j + i, 2 + 4 * j + i, 0, r);
        }

        for (var i = 0; i < 4; i++) Butterfly(t, 2 + 4 * i, 3 + 4 * i, 32, 1, r);

        AdstOutputPermutation(t, 4);
    }

    /// <summary>逆 ADST（长度 4/8/16）</summary>
    /// <param name="t">变换数组</param>
    /// <param name="n">长度的以 2 为底对数</param>
    /// <param name="r">中间钳位位宽</param>
    public static void InverseAdst(Int32[] t, Int32 n, Int32 r)
    {
        if (n == 2)
            InverseAdst4(t);
        else if (n == 3)
            InverseAdst8(t, r);
        else
            InverseAdst16(t, r);
    }

    private static void InverseWalshHadamard(Int32[] t, Int32 shift)
    {
        var a = t[0] >> shift;
        var c = t[1] >> shift;
        var d = t[2] >> shift;
        var b = t[3] >> shift;

        a += c;
        d -= b;
        var e = (a - d) >> 1;
        b = e - b;
        c = e - c;
        a -= b;
        d += c;

        t[0] = a;
        t[1] = b;
        t[2] = c;
        t[3] = d;
    }

    private static void InverseIdentity(Int32[] t, Int32 n)
    {
        var length = 1 << n;
        switch (n)
        {
            case 2:
                for (var i = 0; i < length; i++) t[i] = Round2(t[i] * 5793, CosBits);

                break;
            case 3:
                for (var i = 0; i < length; i++) t[i] *= 2;

                break;
            case 4:
                for (var i = 0; i < length; i++) t[i] = Round2(t[i] * 11586, CosBits);

                break;
            default:
                for (var i = 0; i < length; i++) t[i] *= 4;

                break;
        }
    }
    #endregion

    #region 2D 变换
    private enum TransformKind
    {
        Dct,
        Adst,
        Identity,
    }

    private static TransformKind RowKind(Av1TxType txType) => txType switch
    {
        Av1TxType.DctDct or Av1TxType.AdstDct or Av1TxType.FlipadstDct or Av1TxType.HDct => TransformKind.Dct,
        Av1TxType.DctAdst or Av1TxType.AdstAdst or Av1TxType.DctFlipadst or Av1TxType.FlipadstFlipadst
            or Av1TxType.AdstFlipadst or Av1TxType.FlipadstAdst or Av1TxType.HAdst or Av1TxType.HFlipadst => TransformKind.Adst,
        _ => TransformKind.Identity,
    };

    private static TransformKind ColumnKind(Av1TxType txType) => txType switch
    {
        Av1TxType.DctDct or Av1TxType.DctAdst or Av1TxType.DctFlipadst or Av1TxType.VDct => TransformKind.Dct,
        Av1TxType.AdstDct or Av1TxType.AdstAdst or Av1TxType.FlipadstDct or Av1TxType.FlipadstFlipadst
            or Av1TxType.AdstFlipadst or Av1TxType.FlipadstAdst or Av1TxType.VAdst or Av1TxType.VFlipadst => TransformKind.Adst,
        _ => TransformKind.Identity,
    };

    /// <summary>2D 逆变换（规范 7.13.3）</summary>
    /// <param name="txSz">变换尺寸</param>
    /// <param name="txType">变换类型</param>
    /// <param name="lossless">是否无损（走 Walsh-Hadamard）</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="dequant">反量化后的系数，按行存放，尺寸 w×h</param>
    /// <param name="residual">输出的残差，尺寸 w×h</param>
    public static void Inverse2D(Av1TxSize txSz, Av1TxType txType, Boolean lossless, Int32 bitDepth, Int32[] dequant, Int32[] residual)
    {
        var log2W = Av1BlockGeometry.TxWidthLog2(txSz);
        var log2H = Av1BlockGeometry.TxHeightLog2(txSz);
        var w = 1 << log2W;
        var h = 1 << log2H;
        var rowShift = lossless ? 0 : _rowShift[(Int32)txSz];
        var colShift = lossless ? 0 : 4;
        var rowClamp = bitDepth + 8;
        var colClamp = Math.Max(bitDepth + 6, 16);
        var rowKind = RowKind(txType);
        var colKind = ColumnKind(txType);

        var t = new Int32[Math.Max(w, h)];
        var scaledRect = Math.Abs(log2W - log2H) == 1;
        var rowMin = -(1 << (rowClamp - 1));
        var rowMax = (1 << (rowClamp - 1)) - 1;
        var colMin = -(1 << (colClamp - 1));
        var colMax = (1 << (colClamp - 1)) - 1;

        for (var i = 0; i < h; i++)
        {
            for (var j = 0; j < w; j++) t[j] = dequant[i * w + j];

            if (scaledRect)
            {
                for (var j = 0; j < w; j++) t[j] = Round2(t[j] * 2896, CosBits);
            }

            if (lossless)
                InverseWalshHadamard(t, 2);
            else if (rowKind == TransformKind.Dct)
                InverseDct(t, log2W, rowClamp);
            else if (rowKind == TransformKind.Adst)
                InverseAdst(t, log2W, rowClamp);
            else
                InverseIdentity(t, log2W);

            for (var j = 0; j < w; j++)
            {
                var value = Round2(t[j], rowShift);
                if (value < rowMin) value = rowMin;
                else if (value > rowMax) value = rowMax;
                residual[i * w + j] = value;
            }
        }

        for (var j = 0; j < w; j++)
        {
            for (var i = 0; i < h; i++)
            {
                var value = residual[i * w + j];
                t[i] = value < colMin ? colMin : value > colMax ? colMax : value;
            }

            if (lossless)
                InverseWalshHadamard(t, 0);
            else if (colKind == TransformKind.Dct)
                InverseDct(t, log2H, colClamp);
            else if (colKind == TransformKind.Adst)
                InverseAdst(t, log2H, colClamp);
            else
                InverseIdentity(t, log2H);

            for (var i = 0; i < h; i++) residual[i * w + j] = Round2(t[i], colShift);
        }
    }
    #endregion
}
