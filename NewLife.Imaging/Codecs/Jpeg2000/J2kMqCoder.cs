namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>MQ 算术编码上下文</summary>
internal struct J2kMqContext
{
    /// <summary>状态索引 0~46</summary>
    public Int32 State;

    /// <summary>最大概率符号</summary>
    public Int32 Mps;
}

/// <summary>MQ 算术编码器状态表</summary>
/// <remarks>JPEG 2000 标准表 C.2；Qe 为条件概率估计，Nmps/Nlps 为状态转移，Switch 表示 LPS 时是否交换 MPS。</remarks>
internal static class J2kMqTables
{
    /// <summary>状态数</summary>
    public const Int32 StateCount = 47;

    /// <summary>Qe 值</summary>
    public static readonly UInt16[] Qe =
    [
        0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801,
        0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401, 0x5101, 0x4801, 0x3801, 0x3401,
        0x3001, 0x2801, 0x2401, 0x2201, 0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101,
        0x0AC1, 0x09C1, 0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085,
        0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601,
    ];

    /// <summary>MPS 转移</summary>
    public static readonly Byte[] Nmps =
    [
        1, 2, 3, 4, 5, 38, 7, 8, 9, 10,
        11, 12, 13, 29, 15, 16, 17, 18, 19, 20,
        21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 32, 33, 34, 35, 36, 37, 38, 39, 40,
        41, 42, 43, 44, 45, 45, 46,
    ];

    /// <summary>LPS 转移</summary>
    public static readonly Byte[] Nlps =
    [
        1, 6, 9, 12, 29, 33, 6, 14, 14, 14,
        17, 18, 20, 21, 14, 14, 15, 16, 17, 18,
        19, 19, 20, 21, 22, 23, 24, 25, 26, 27,
        28, 29, 30, 31, 32, 33, 34, 35, 36, 37,
        38, 39, 40, 41, 42, 43, 46,
    ];

    /// <summary>LPS 转移是否交换 MPS</summary>
    public static readonly Boolean[] Switch =
    [
        true, false, false, false, false, false, true, false, false, false,
        false, false, false, false, true, false, false, false, false, false,
        false, false, false, false, false, false, false, false, false, false,
        false, false, false, false, false, false, false, false, false, false,
        false, false, false, false, false, false, false,
    ];
}

/// <summary>MQ 算术解码器</summary>
/// <remarks>按 ISO 15444-1 附录 C 实现，包含字节填充与 0xFF 之后的位填充规则。</remarks>
internal sealed class J2kMqDecoder
{
    private readonly Byte[] _data;
    private readonly Int32 _end;
    private Int32 _bp;
    private UInt32 _c;
    private UInt32 _a;
    private Int32 _ct;
    private readonly J2kMqContext[] _contexts = new J2kMqContext[19];

    public J2kMqDecoder(Byte[] data, Int32 offset, Int32 length)
    {
        _data = data;
        _end = offset + length;
        _bp = offset;

        Reset();

        _c = length == 0 ? 0xFFu << 16 : (UInt32)data[_bp] << 16;
        ByteIn();
        _c <<= 7;
        _ct -= 7;
        _a = 0x8000;
    }

    /// <summary>重置上下文状态</summary>
    public void Reset()
    {
        for (var i = 0; i < _contexts.Length; i++)
        {
            _contexts[i].State = 0;
            _contexts[i].Mps = 0;
        }

        _contexts[0].State = 4;
        _contexts[17].State = 3;
        _contexts[18].State = 46;
    }

    /// <summary>解码一个二元判决</summary>
    public Int32 Decode(Int32 ctxNo)
    {
        ref var ctx = ref _contexts[ctxNo];
        var qe = J2kMqTables.Qe[ctx.State];

        _a -= qe;
        if ((_c >> 16) < qe)
        {
            // LPS 交换
            Int32 d;
            if (_a < qe)
            {
                _a = qe;
                d = ctx.Mps;
                ctx.State = J2kMqTables.Nmps[ctx.State];
            }
            else
            {
                _a = qe;
                d = 1 - ctx.Mps;
                if (J2kMqTables.Switch[ctx.State]) ctx.Mps = 1 - ctx.Mps;
                ctx.State = J2kMqTables.Nlps[ctx.State];
            }

            Renormalize();

            return d;
        }

        _c -= (UInt32)qe << 16;
        if ((_a & 0x8000) == 0)
        {
            Int32 d;
            if (_a < qe)
            {
                d = 1 - ctx.Mps;
                if (J2kMqTables.Switch[ctx.State]) ctx.Mps = 1 - ctx.Mps;
                ctx.State = J2kMqTables.Nlps[ctx.State];
            }
            else
            {
                d = ctx.Mps;
                ctx.State = J2kMqTables.Nmps[ctx.State];
            }

            Renormalize();

            return d;
        }

        return ctx.Mps;
    }

    private void Renormalize()
    {
        do
        {
            if (_ct == 0) ByteIn();
            _a <<= 1;
            _c <<= 1;
            _ct--;
        } while ((_a & 0x8000) == 0);
    }

    private void ByteIn()
    {
        var next = _bp + 1 < _end ? _data[_bp + 1] : (Byte)0xFF;
        if (_bp < _end && _data[_bp] == 0xFF)
        {
            if (next > 0x8F)
            {
                _c += 0xFF00;
                _ct = 8;
            }
            else
            {
                _bp++;
                _c += (UInt32)next << 9;
                _ct = 7;
            }
        }
        else
        {
            _bp++;
            _c += (UInt32)next << 8;
            _ct = 8;
        }
    }
}

/// <summary>MQ 算术编码器</summary>
/// <remarks>按 ISO 15444-1 附录 C 实现，输出带前导哑字节，最终按已写长度截取。</remarks>
internal sealed class J2kMqEncoder
{
    private readonly List<Byte> _bytes = [0];
    private Int32 _bp;
    private UInt32 _c;
    private UInt32 _a;
    private Int32 _ct;
    private readonly J2kMqContext[] _contexts = new J2kMqContext[19];

    public J2kMqEncoder()
    {
        _bp = 0;
        _a = 0x8000;
        _c = 0;
        _ct = 12;

        for (var i = 0; i < _contexts.Length; i++)
        {
            _contexts[i].State = 0;
            _contexts[i].Mps = 0;
        }

        _contexts[0].State = 4;
        _contexts[17].State = 3;
        _contexts[18].State = 46;
    }

    /// <summary>编码一个二元判决</summary>
    public void Encode(Int32 ctxNo, Int32 value)
    {
        ref var ctx = ref _contexts[ctxNo];
        if (ctx.Mps == value)
            CodeMps(ref ctx);
        else
            CodeLps(ref ctx);
    }

    /// <summary>刷新编码器并返回码流</summary>
    public Byte[] Flush()
    {
        // C.2.9 终止：setbits 后连续两次 byteout
        var tempC = _c + _a;
        _c |= 0xFFFF;
        if (_c >= tempC) _c -= 0x8000;

        _c <<= _ct;
        ByteOut();
        _c <<= _ct;
        ByteOut();

        if (_bytes[_bp] != 0xFF) _bp++;

        // 跳过前导哑字节，输出已写出的有效字节
        var count = Math.Max(0, _bp - 1);
        var result = new Byte[count];
        for (var i = 0; i < count; i++) result[i] = _bytes[i + 1];

        return result;
    }

    private void CodeMps(ref J2kMqContext ctx)
    {
        var qe = J2kMqTables.Qe[ctx.State];
        _a -= qe;

        if ((_a & 0x8000) == 0)
        {
            if (_a < qe)
                _a = qe;
            else
                _c += qe;

            ctx.State = J2kMqTables.Nmps[ctx.State];
            Renormalize();
        }
        else
        {
            _c += qe;
        }
    }

    private void CodeLps(ref J2kMqContext ctx)
    {
        var qe = J2kMqTables.Qe[ctx.State];
        _a -= qe;

        if (_a < qe)
            _c += qe;
        else
            _a = qe;

        if (J2kMqTables.Switch[ctx.State]) ctx.Mps = 1 - ctx.Mps;
        ctx.State = J2kMqTables.Nlps[ctx.State];
        Renormalize();
    }

    private void Renormalize()
    {
        do
        {
            _a <<= 1;
            _c <<= 1;
            _ct--;
            if (_ct == 0) ByteOut();
        } while ((_a & 0x8000) == 0);
    }

    private void ByteOut()
    {
        if (_bytes[_bp] == 0xFF)
        {
            _bp++;
            _bytes.Add((Byte)(_c >> 20));
            _c &= 0xFFFFF;
            _ct = 7;
        }
        else if ((_c & 0x8000000) == 0)
        {
            _bp++;
            _bytes.Add((Byte)(_c >> 19));
            _c &= 0x7FFFF;
            _ct = 8;
        }
        else
        {
            _bytes[_bp]++;
            if (_bytes[_bp] == 0xFF)
            {
                _c &= 0x7FFFFFF;
                _bp++;
                _bytes.Add((Byte)(_c >> 20));
                _c &= 0xFFFFF;
                _ct = 7;
            }
            else
            {
                _bp++;
                _bytes.Add((Byte)(_c >> 19));
                _c &= 0x7FFFF;
                _ct = 8;
            }
        }
    }
}

/// <summary>原始比特解码器，用于 EBCOT 的 BYPASS/LAZY 模式</summary>
internal sealed class J2kRawDecoder
{
    private readonly Byte[] _data;
    private readonly Int32 _end;
    private Int32 _bp;
    private Int32 _c;
    private Int32 _ct;

    public J2kRawDecoder(Byte[] data, Int32 offset, Int32 length)
    {
        _data = data;
        _bp = offset;
        _end = offset + length;
        _c = 0;
        _ct = 0;
    }

    /// <summary>读取一个比特</summary>
    public Int32 ReadBit()
    {
        if (_ct == 0)
        {
            var next = _bp < _end ? _data[_bp] : 0xFF;
            if (_c == 0xFF)
            {
                if (next > 0x8F)
                {
                    _c = 0xFF;
                    _ct = 8;
                }
                else
                {
                    _c = next;
                    _bp++;
                    _ct = 7;
                }
            }
            else
            {
                _c = next;
                _bp++;
                _ct = 8;
            }
        }

        _ct--;

        return (_c >> _ct) & 1;
    }
}
