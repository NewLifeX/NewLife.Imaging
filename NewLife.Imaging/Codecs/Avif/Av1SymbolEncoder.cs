using System;
using System.Collections.Generic;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 符号编码器（算术编码，规范 8.2 符号解码的逆过程）</summary>
/// <remarks>
/// 与 <see cref="Av1SymbolDecoder"/> 精确对称：15 位窗口、同一套多符号区间划分、同一套 CDF 自适应。
/// 编码侧先正向规划每一步的区间与归一化位数，再为每个符号搜索一个可行的归一位 <c>padded</c>，
/// 使解码器还原出的 <c>value</c> 落在下一步目标符号的区间内，保证逐符号往返一致。
/// 归一化位数取解码器使用的 <c>15 - floor_log2(range)</c>。
/// </remarks>
internal sealed class Av1SymbolEncoder
{
    #region 常量
    private const Int32 ProbShift = 6;
    private const Int32 MinProb = 4;
    private const Int32 Window = 15;
    private const Int32 Full = 1 << Window;

    private const Int32 InitialCapacity = 4096;
    #endregion

    #region 字段
    private Byte[] _buffer = new Byte[InitialCapacity];
    private Int32 _length;
    private UInt32 _partial;
    private Int32 _partialBits;

    /// <summary>是否禁用 CDF 自适应（<c>disable_cdf_update</c>）</summary>
    public Boolean DisableCdfUpdate { get; set; }

    /// <summary>已编码符号数</summary>
    public Int32 SymbolCount { get; private set; }
    #endregion

    #region 符号编码
    /// <summary>一次编码整个符号序列（CDF 按同一张表自适应）</summary>
    /// <param name="cdf">累积分布表，长度 N+1：前 N 项递增，末项为自适应计数</param>
    /// <param name="symbols">待编码符号序列</param>
    /// <returns>有效字节数</returns>
    public Int32 WriteSymbols(UInt16[] cdf, IReadOnlyList<Int32> symbols)
    {
        if (cdf == null) throw new ArgumentNullException(nameof(cdf));
        if (symbols == null) throw new ArgumentNullException(nameof(symbols));
        if (symbols.Count == 0) return 0;

        var n = cdf.Length - 1;
        if (n < 1) throw new ArgumentException("CDF 至少需要 2 项（一个符号 + 计数位）。", nameof(cdf));
        foreach (var symbol in symbols)
        {
            if (symbol < 0 || symbol >= n) throw new ArgumentOutOfRangeException(nameof(symbols));
        }

        Encode(cdf, n, symbols);

        return _length;
    }

    /// <summary>取编码结果</summary>
    /// <param name="length">有效字节数</param>
    /// <returns>符号流</returns>
    public ReadOnlySpan<Byte> GetBytes(Int32 length) => new(_buffer, 0, length);
    #endregion

    #region 编码实现
    /// <summary>单步规划：区间上下界、所在 range、归一化位数</summary>
    private readonly struct Step(Int32 lower, Int32 upper, Int32 range, Int32 bits)
    {
        public readonly Int32 Lower = lower;
        public readonly Int32 Upper = upper;
        public readonly Int32 Range = range;
        public readonly Int32 Bits = bits;
    }

    private void Encode(UInt16[] cdf, Int32 n, IReadOnlyList<Int32> symbols)
    {
        var steps = Plan(cdf, n, symbols);

        // 首符号：搜索一个能支撑整条序列的 value
        var first = steps[0];
        var initial = -1;
        for (var candidate = first.Lower; candidate < first.Upper; candidate++)
        {
            if (Feasible(candidate, steps, symbols, 0)) { initial = candidate; break; }
        }

        if (initial < 0) throw new InvalidOperationException("AV1 首个符号在当前 CDF 下不可编码。");

        var window = (Full - 1) ^ initial;
        for (var i = Window - 1; i >= 0; i--) WriteBit((window >> i) & 1);

        // 逐符号推进：nv 相对当前步下界，归一位决定下一步 value
        var value = initial;
        for (var index = 0; index < steps.Length - 1; index++)
        {
            var step = steps[index];
            var next = steps[index + 1];
            var nv = value - step.Lower;
            var bits = step.Bits;
            var limit = 1 << bits;
            var padded = 0;
            var candidate = 0;

            for (var p = 0; p < limit; p++)
            {
                candidate = p ^ (((nv + 1) << bits) - 1);
                if (Feasible(candidate, steps, symbols, index + 1)) { padded = p; break; }
            }

            for (var i = bits - 1; i >= 0; i--) WriteBit((padded >> i) & 1);

            value = candidate;
        }

        FlushBits();
    }

    /// <summary>正向规划每一步的区间与归一化位数</summary>
    private Step[] Plan(UInt16[] cdf, Int32 n, IReadOnlyList<Int32> symbols)
    {
        var copy = (UInt16[])cdf.Clone();
        var steps = new Step[symbols.Count];
        var range = Full;

        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            var lower = UpperBound(range, copy, n, symbol);
            var upper = symbol > 0 ? UpperBound(range, copy, n, symbol - 1) : range;
            var width = upper - lower;
            var bits = Window - FloorLog2(width);

            steps[i] = new Step(lower, upper, width << bits, bits);
            range = width << bits;

            // 与解码器一致：禁用自适应时保持 CDF 不变
            if (!DisableCdfUpdate) Adapt(copy, n, symbol);
        }

        return steps;
    }

    /// <summary>判断候选 value 能否支撑从 index 开始的后续符号</summary>
    private static Boolean Feasible(Int32 value, Step[] steps, IReadOnlyList<Int32> symbols, Int32 index)
    {
        if (index >= steps.Length) return true;

        var step = steps[index];
        if (value < step.Lower || value >= step.Upper) return false;
        if (index == steps.Length - 1) return true;

        var nv = value - step.Lower;
        var limit = 1 << step.Bits;
        for (var p = 0; p < limit; p++)
        {
            var candidate = p ^ (((nv + 1) << step.Bits) - 1);
            if (Feasible(candidate, steps, symbols, index + 1)) return true;
        }

        return false;
    }

    /// <summary>求解码器第 index 个符号的上界（cum 值）</summary>
    private static Int32 UpperBound(Int32 range, UInt16[] cdf, Int32 n, Int32 index)
    {
        var cur = range;
        for (var i = 0; i <= index; i++)
        {
            var f = Full - cdf[i];
            cur = ((range >> 8) * (f >> ProbShift)) >> (7 - ProbShift);
            cur += MinProb * (n - i - 1);
        }

        return cur;
    }

    private static void Adapt(UInt16[] cdf, Int32 n, Int32 symbol)
    {
        var rate = 3 + (cdf[n] > 15 ? 1 : 0) + (cdf[n] > 31 ? 1 : 0) + Math.Min(FloorLog2(n), 2);
        var tmp = 0;
        for (var i = 0; i < n - 1; i++)
        {
            if (i == symbol) tmp = Full;
            if (tmp < cdf[i])
                cdf[i] -= (UInt16)((cdf[i] - tmp) >> rate);
            else
                cdf[i] += (UInt16)((tmp - cdf[i]) >> rate);
        }
        if (cdf[n] < 32) cdf[n]++;
    }

    private static Int32 FloorLog2(Int32 value)
    {
        var result = 0;
        while (value >= 2)
        {
            value >>= 1;
            result++;
        }

        return result;
    }
    #endregion

    #region 位输出
    private void WriteBit(Int32 bit)
    {
        _partial = (_partial << 1) | (UInt32)(bit & 1);
        if (++_partialBits != 8) return;

        if (_length >= _buffer.Length)
        {
            var next = new Byte[_buffer.Length << 1];
            Array.Copy(_buffer, next, _length);
            _buffer = next;
        }

        _buffer[_length++] = (Byte)_partial;
        _partial = 0;
        _partialBits = 0;
    }

    private void FlushBits()
    {
        while (_partialBits != 0) WriteBit(1);
    }
    #endregion
}
