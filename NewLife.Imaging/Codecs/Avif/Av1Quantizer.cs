namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 量化参数（编码器用，与 <see cref="Av1TileDecoder"/> 的反量化配套）</summary>
/// <remarks>
/// 解码反量化为 <c>dq = quant * q</c>（q 取 Dc_Qlookup / Ac_Qlookup 对应 qindex，量化矩阵级别 15 时无矩阵），
/// 再按块尺寸的 <c>dqDenom</c>（32 系列除 2、64 系列除 4）还原。编码量化取相反过程。
/// </remarks>
internal static class Av1Quantizer
{
    /// <summary>取亮度 DC 量化步长</summary>
    /// <param name="bitDepth">位深</param>
    /// <param name="qindex">量化索引，0~255</param>
    /// <returns>量化步长</returns>
    public static Int32 DcStep(Int32 bitDepth, Int32 qindex) =>
        Av1QuantTables.DcQlookup[((bitDepth - 8) >> 1) * 256 + Clip(qindex)];

    /// <summary>取 AC 量化步长</summary>
    /// <param name="bitDepth">位深</param>
    /// <param name="qindex">量化索引，0~255</param>
    /// <returns>量化步长</returns>
    public static Int32 AcStep(Int32 bitDepth, Int32 qindex) =>
        Av1QuantTables.AcQlookup[((bitDepth - 8) >> 1) * 256 + Clip(qindex)];

    /// <summary>解码反量化所用的除数（32 系列除 2，64 系列除 4）</summary>
    /// <param name="txSz">变换尺寸</param>
    /// <returns>除数</returns>
    public static Int32 DqDenom(Av1TxSize txSz) => txSz switch
    {
        Av1TxSize.Tx32x32 or Av1TxSize.Tx16x32 or Av1TxSize.Tx32x16 or Av1TxSize.Tx16x64 or Av1TxSize.Tx64x16 => 2,
        Av1TxSize.Tx64x64 or Av1TxSize.Tx32x64 or Av1TxSize.Tx64x32 => 4,
        _ => 1,
    };

    /// <summary>把一个变换块的浮点频域系数量化并归一化为解码端可反量化的整数量化值</summary>
    /// <param name="coeffs">正向变换后的频域系数（尺寸 w×h，按行存放）</param>
    /// <param name="quant">输出的量化值（与 coeffs 同尺寸）</param>
    /// <param name="txSz">变换尺寸</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="qindex">量化索引</param>
    /// <param name="plane">平面，0 为亮度</param>
    /// <returns>最后一个非零系数的扫描序号（eob），全零返回 0</returns>
    public static Int32 Quantize(Int32[] coeffs, Int32[] quant, Av1TxSize txSz, Int32 bitDepth, Int32 qindex, Int32 plane, UInt16[] scan)
    {
        var w = Av1BlockGeometry.TxWidth(txSz);
        var h = Av1BlockGeometry.TxHeight(txSz);
        var dc = DcStep(bitDepth, qindex);
        var ac = AcStep(bitDepth, qindex);
        var denom = DqDenom(txSz);

        Array.Clear(quant, 0, w * h);
        var eob = 0;
        for (var i = 0; i < w * h; i++)
        {
            var q = i == 0 ? dc : ac;
            // 解码：dq = quant*q / denom，取整截断；这里取相反过程并四舍五入
            var value = coeffs[i];
            if (value == 0) continue;

            var scaled = (Double)value * denom / q;
            var level = (Int32)Math.Round(scaled, MidpointRounding.AwayFromZero);
            if (level == 0) continue;

            quant[i] = level;
        }

        _ = plane;

        // 求 eob：最后一个非零系数在扫描序中的位置 + 1
        if (scan != null)
        {
            for (var c = 0; c < scan.Length; c++)
            {
                if (quant[scan[c]] != 0) eob = c + 1;
            }
        }
        else
        {
            for (var i = 0; i < w * h; i++)
            {
                if (quant[i] != 0) eob = i + 1;
            }
        }

        return eob;
    }

    private static Int32 Clip(Int32 value) => value < 0 ? 0 : value > 255 ? 255 : value;
}
