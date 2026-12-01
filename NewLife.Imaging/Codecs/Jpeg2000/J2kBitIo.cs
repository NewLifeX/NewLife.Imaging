namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>JPEG 2000 包头比特读取器</summary>
/// <remarks>按高位优先读取，遵循 0xFF 之后的位填充规则（0xFF 之后的下一个字节只使用低 7 位）。</remarks>
internal sealed class J2kBitReader
{
    private readonly Byte[] _data;
    private readonly Int32 _end;
    private readonly Int32 _startByte;
    private Int32 _bitPos;

    public J2kBitReader(Byte[] data, Int32 offset, Int32 end)
    {
        _data = data;
        _bitPos = offset * 8;
        _startByte = offset;
        _end = end * 8;
    }

    /// <summary>当前比特位置</summary>
    public Int32 BitPosition => _bitPos;

    /// <summary>当前字节位置（向上取整）</summary>
    public Int32 BytePosition => (_bitPos + 7) >> 3;

    /// <summary>对齐到字节边界</summary>
    /// <remarks>若最后一个字节为 0xFF，按位填充规则跳过随后写入的填充字节。</remarks>
    public void Align()
    {
        var bytePos = (_bitPos + 7) >> 3;
        if (bytePos > _startByte && bytePos - 1 < _data.Length && _data[bytePos - 1] == 0xFF) bytePos++;
        _bitPos = bytePos << 3;
    }

    /// <summary>读取一个比特</summary>
    public Int32 ReadBit()
    {
        if (_bitPos >= _end) return 0;

        var byteIndex = _bitPos >> 3;
        var offset = _bitPos & 7;
        if (offset == 0 && byteIndex > _startByte && _data[byteIndex - 1] == 0xFF)
        {
            _bitPos++;
            offset = 1;
        }

        var b = _data[byteIndex];
        var bit = (b >> (7 - offset)) & 1;
        _bitPos++;

        return bit;
    }

    /// <summary>读取指定位数，高位优先</summary>
    public Int32 ReadBits(Int32 count)
    {
        var value = 0;
        for (var i = 0; i < count; i++) value = (value << 1) | ReadBit();

        return value;
    }

    /// <summary>读取逗号码：连续 1 的个数，以 0 结束</summary>
    public Int32 ReadCommaCode()
    {
        var n = 0;
        while (ReadBit() != 0) n++;

        return n;
    }
}

/// <summary>JPEG 2000 包头比特写入器</summary>
internal sealed class J2kBitWriter
{
    private readonly List<Byte> _bytes = [];
    private Int32 _bitCount;

    /// <summary>已写入字节数</summary>
    public Int32 Length => _bytes.Count;

    /// <summary>写入一个比特</summary>
    public void WriteBit(Int32 bit)
    {
        var index = _bitCount >> 3;
        var offset = _bitCount & 7;
        if (index >= _bytes.Count) _bytes.Add(0);

        if (offset == 0 && index > 0 && _bytes[index - 1] == 0xFF)
        {
            // 0xFF 之后的下一个字节只使用低 7 位
            _bitCount++;
            index = _bitCount >> 3;
            offset = 1;
            if (index >= _bytes.Count) _bytes.Add(0);
        }

        if (bit != 0) _bytes[index] |= (Byte)(1 << (7 - offset));
        _bitCount++;
    }

    /// <summary>写入指定位数，高位优先</summary>
    public void WriteBits(Int32 value, Int32 count)
    {
        for (var i = count - 1; i >= 0; i--) WriteBit((value >> i) & 1);
    }

    /// <summary>写入逗号码</summary>
    public void WriteCommaCode(Int32 value)
    {
        for (var i = 0; i < value; i++) WriteBit(1);
        WriteBit(0);
    }

    /// <summary>补齐到字节边界并返回数据</summary>
    public Byte[] ToArray()
    {
        _bitCount = (_bitCount + 7) >> 3 << 3;

        // 末字节为 0xFF 时追加一个全零填充字节，供解码端对齐时跳过
        if (_bytes.Count > 0 && _bytes[_bytes.Count - 1] == 0xFF) _bytes.Add(0);

        return [.. _bytes];
    }
}

/// <summary>JPEG 2000 标签树</summary>
/// <remarks>用于包头中的包含信息与零位平面信息编码，节点值上限 999。</remarks>
internal sealed class J2kTagTree
{
    private readonly Int32[] _parent;
    private readonly Int32[] _value;
    private readonly Int32[] _low;
    private readonly Boolean[] _known;

    public J2kTagTree(Int32 width, Int32 height)
    {
        var levels = new List<(Int32 Width, Int32 Height, Int32 Offset)>();
        var w = width;
        var h = height;
        var total = 0;
        while (true)
        {
            levels.Add((w, h, total));
            total += w * h;
            if (w == 1 && h == 1) break;

            w = (w + 1) >> 1;
            h = (h + 1) >> 1;
        }

        _parent = new Int32[total];
        _value = new Int32[total];
        _low = new Int32[total];
        _known = new Boolean[total];

        for (var i = 0; i < total; i++) _value[i] = 999;

        // 叶子在前、逐层向上，父节点坐标为子节点坐标的一半
        for (var l = 0; l < levels.Count - 1; l++)
        {
            var cur = levels[l];
            var next = levels[l + 1];
            for (var y = 0; y < cur.Height; y++)
            {
                for (var x = 0; x < cur.Width; x++)
                {
                    _parent[cur.Offset + y * cur.Width + x] = next.Offset + (y >> 1) * next.Width + (x >> 1);
                }
            }
        }

        _parent[total - 1] = -1;
    }

    /// <summary>重置状态</summary>
    public void Reset()
    {
        for (var i = 0; i < _value.Length; i++)
        {
            _value[i] = 999;
            _low[i] = 0;
            _known[i] = false;
        }
    }

    /// <summary>设置叶子节点值，并向上收紧父节点</summary>
    public void SetValue(Int32 leafNo, Int32 value)
    {
        var node = leafNo;
        while (node >= 0 && _value[node] > value)
        {
            _value[node] = value;
            node = _parent[node];
        }
    }

    /// <summary>编码叶子节点值</summary>
    public void Encode(J2kBitWriter writer, Int32 leafNo, Int32 threshold)
    {
        var path = BuildPath(leafNo);
        var low = 0;
        for (var i = path.Length - 1; i >= 0; i--)
        {
            var node = path[i];
            if (low > _low[node])
                _low[node] = low;
            else
                low = _low[node];

            while (low < threshold)
            {
                if (low >= _value[node])
                {
                    if (!_known[node])
                    {
                        writer.WriteBit(1);
                        _known[node] = true;
                    }
                    break;
                }

                writer.WriteBit(0);
                low++;
            }

            _low[node] = low;
        }
    }

    /// <summary>解码叶子节点是否低于阈值</summary>
    public Int32 Decode(J2kBitReader reader, Int32 leafNo, Int32 threshold)
    {
        var path = BuildPath(leafNo);
        var low = 0;
        for (var i = path.Length - 1; i >= 0; i--)
        {
            var node = path[i];
            if (low > _low[node])
                _low[node] = low;
            else
                low = _low[node];

            while (low < threshold && low < _value[node])
            {
                if (reader.ReadBit() != 0)
                    _value[node] = low;
                else
                    low++;
            }

            _low[node] = low;
        }

        return _value[leafNo] < threshold ? 1 : 0;
    }

    private Int32[] BuildPath(Int32 leafNo)
    {
        var path = new List<Int32>(8);
        var node = leafNo;
        while (node >= 0)
        {
            path.Add(node);
            node = _parent[node];
        }

        return [.. path];
    }
}
