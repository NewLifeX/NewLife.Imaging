using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 符号解码器（算术解码，对应规范 8.2 节）</summary>
/// <remarks>
/// 按 AV1 规范 8.2「符号解码」逐式实现：初始 15 位窗口、<c>read_symbol</c> 的多符号区间划分、
/// 反归一化与 CDF 自适应。码流字节按高位在前读取；码流耗尽后以 0 补齐（与规范 SymbolMaxBits 为负的语义一致）。
/// </remarks>
internal sealed class Av1SymbolDecoder
{
    #region 常量
    /// <summary>CDF 精度降低位数</summary>
    private const Int32 ProbShift = 6;

    /// <summary>每个符号的最小概率</summary>
    private const Int32 MinProb = 4;

    private const Int32 Window = 15;
    private const Int32 Full = 1 << Window;
    private const Int32 Half = Full >> 1;
    #endregion

    #region 属性
    private readonly Byte[] _data;
    private Int32 _bit;
    private Int32 _value;
    private Int32 _range;
    private Int32 _maxBits;

    /// <summary>是否禁用 CDF 自适应（<c>disable_cdf_update</c>）</summary>
    public Boolean DisableCdfUpdate { get; set; }

    /// <summary>已解码符号数</summary>
    public Int32 SymbolCount { get; private set; }

    /// <summary>剩余可用位数，为负表示已借用补齐位</summary>
    public Int32 MaxBits => _maxBits;
    #endregion

    #region 构造
    /// <summary>在指定字节区间上初始化解码器</summary>
    /// <param name="data">源数据</param>
    /// <param name="offset">起始字节偏移</param>
    /// <param name="length">可用字节数</param>
    public Av1SymbolDecoder(Byte[] data, Int32 offset, Int32 length)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (offset < 0 || offset > data.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        if (length < 0 || offset + length > data.Length) throw new ArgumentOutOfRangeException(nameof(length));

        _data = data;
        _bit = offset * 8;

        var bits = Math.Min(length * 8, Window);
        var buf = ReadBits(bits);
        var padded = buf << (Window - bits);
        _value = (Full - 1) ^ padded;
        _range = Full;
        _maxBits = 8 * length - Window;
    }
    #endregion

    #region 符号解码
    /// <summary>解码一个多符号单元（自适应概率）</summary>
    /// <param name="cdf">累积分布，长度 N+1：前 N 项为递增累积值（末项为 1&lt;&lt;15），最后一项为已解码次数计数</param>
    /// <param name="adapt">是否执行 CDF 自适应</param>
    /// <returns>符号值</returns>
    public Int32 ReadSymbol(UInt16[] cdf, Boolean adapt = true)
    {
        if (cdf == null) throw new ArgumentNullException(nameof(cdf));

        return ReadSymbol(cdf, 0, cdf.Length, adapt);
    }

    /// <summary>解码一个多符号单元（在共享 CDF 表中取一段）</summary>
    /// <param name="cdf">共享 CDF 表</param>
    /// <param name="offset">当前 CDF 在表中的起始位置</param>
    /// <param name="width">当前 CDF 的项数（含末尾计数位）</param>
    /// <param name="adapt">是否执行 CDF 自适应</param>
    /// <returns>符号值</returns>
    public Int32 ReadSymbol(UInt16[] cdf, Int32 offset, Int32 width, Boolean adapt = true)
    {
        if (cdf == null) throw new ArgumentNullException(nameof(cdf));
        if (width < 3) throw new ArgumentException("CDF 至少需要 3 项（含计数位）。", nameof(width));
        if (offset < 0 || offset + width > cdf.Length) throw new ArgumentOutOfRangeException(nameof(offset));

        var n = width - 1;
        var cur = _range;
        var prev = cur;
        var symbol = -1;
        do
        {
            symbol++;
            if (symbol >= n) throw new InvalidDataException("AV1 符号超出 CDF 字母表范围。");

            prev = cur;
            var f = Full - cdf[offset + symbol];
            cur = ((_range >> 8) * (f >> ProbShift)) >> (7 - ProbShift);
            cur += MinProb * (n - symbol - 1);
        } while (_value < cur);

        _range = prev - cur;
        _value -= cur;

        var bits = Window - FloorLog2(_range);
        _range <<= bits;
        var numBits = Math.Min(bits, Math.Max(0, _maxBits));
        var padded = ReadBits(numBits) << (bits - numBits);
        _value = padded ^ (((_value + 1) << bits) - 1);
        _maxBits -= bits;

        if (adapt && !DisableCdfUpdate) Adapt(cdf, offset, n, symbol);

        SymbolCount++;
        return symbol;
    }

    /// <summary>按规范退出符号解码，并校验尾部填充</summary>
    /// <remarks>
    /// 对应规范 8.2.4「Exit process for symbol decoder」：尾部标记位必须为 1，其后到字节对齐处必须全为 0。
    /// 语法完全对齐时该检查必然通过，因此可作为瓦片语法解码正确性的判据。
    /// </remarks>
    /// <returns>尾部填充符合规范时返回 true</returns>
    public Boolean ExitSymbol()
    {
        if (_maxBits < -14) return false;

        var trailingBitPosition = _bit - Math.Min(15, _maxBits + 15);
        var skip = Math.Max(0, _maxBits);
        _bit += skip;
        _maxBits -= skip;

        var paddingEnd = _bit;
        if (trailingBitPosition < 0 || paddingEnd > _data.Length * 8) return false;
        if (ReadRawBit(trailingBitPosition) != 1) return false;
        for (var position = trailingBitPosition + 1; position < paddingEnd; position++)
        {
            if (ReadRawBit(position) != 0) return false;
        }

        return true;
    }

    private Int32 ReadRawBit(Int32 position)
    {
        var index = position >> 3;

        return index < _data.Length ? (_data[index] >> (7 - (position & 7))) & 1 : 0;
    }

    /// <summary>解码一个等概率位（<c>read_bool</c>）</summary>
    /// <returns>0 或 1</returns>
    public Int32 ReadBool() => ReadSymbol([Half, Full, 0], false);

    /// <summary>解码定长字面量（<c>read_literal</c>）</summary>
    /// <param name="n">位数</param>
    /// <returns>解码值</returns>
    public Int32 ReadLiteral(Int32 n)
    {
        var x = 0;
        for (var i = 0; i < n; i++) x = 2 * x + ReadBool();

        return x;
    }
    #endregion

    #region 辅助
    private void Adapt(UInt16[] cdf, Int32 offset, Int32 n, Int32 symbol)
    {
        var rate = 3 + (cdf[offset + n] > 15 ? 1 : 0) + (cdf[offset + n] > 31 ? 1 : 0) + Math.Min(FloorLog2(n), 2);
        var tmp = 0;
        for (var i = 0; i < n - 1; i++)
        {
            if (i == symbol) tmp = Full;
            if (tmp < cdf[offset + i])
                cdf[offset + i] -= (UInt16)((cdf[offset + i] - tmp) >> rate);
            else
                cdf[offset + i] += (UInt16)((tmp - cdf[offset + i]) >> rate);
        }
        if (cdf[offset + n] < 32) cdf[offset + n]++;
    }

    private Int32 ReadBits(Int32 n)
    {
        var value = 0;
        for (var i = 0; i < n; i++) value = (value << 1) | ReadBit();

        return value;
    }

    private Int32 ReadBit()
    {
        var index = _bit >> 3;
        var bit = _bit & 7;
        _bit++;

        return index < _data.Length ? (_data[index] >> (7 - bit)) & 1 : 0;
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
}
