namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 加权预测器头</summary>
/// <remarks>与 libjxl <c>weighted::Header</c> 的 <c>VisitFields</c> 对称：先读 all_default 位，为 1 时全部取默认值。</remarks>
internal sealed class JxlWeightedPredictorHeader
{
    /// <summary>误差系数 1</summary>
    public Int32 P1C = 16;

    /// <summary>误差系数 2</summary>
    public Int32 P2C = 10;

    /// <summary>误差系数 3a</summary>
    public Int32 P3Ca = 7;

    /// <summary>误差系数 3b</summary>
    public Int32 P3Cb = 7;

    /// <summary>误差系数 3c</summary>
    public Int32 P3Cc = 7;

    /// <summary>误差系数 3d</summary>
    public Int32 P3Cd;

    /// <summary>误差系数 3e</summary>
    public Int32 P3Ce;

    /// <summary>四个子预测器的权重</summary>
    public Int32[] W = [0xd, 0xc, 0xc, 0xc];

    /// <summary>读取加权预测器头</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>预测器头</returns>
    public static JxlWeightedPredictorHeader Read(JxlBitReader reader)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var header = new JxlWeightedPredictorHeader();
        if (reader.ReadBit()) return header;

        header.P1C = (Int32)reader.ReadBits(5);
        header.P2C = (Int32)reader.ReadBits(5);
        header.P3Ca = (Int32)reader.ReadBits(5);
        header.P3Cb = (Int32)reader.ReadBits(5);
        header.P3Cc = (Int32)reader.ReadBits(5);
        header.P3Cd = (Int32)reader.ReadBits(5);
        header.P3Ce = (Int32)reader.ReadBits(5);
        for (var i = 0; i < 4; i++) header.W[i] = (Int32)reader.ReadBits(4);

        return header;
    }
}

/// <summary>JPEG XL 加权预测器状态</summary>
/// <remarks>逐像素维护四条子预测器的误差并做加权平均，算法与 libjxl <c>weighted::State</c> 一致（定点近似，不用除法）。</remarks>
internal sealed class JxlWeightedPredictorState
{
    private const Int32 kPredExtraBits = 3;
    private const Int64 kPredictionRound = ((1 << kPredExtraBits) >> 1) - 1;

    // (1 << 24) / (i + 1)，i 取 0~63
    private static readonly UInt32[] _divLookup =
    [
        16777216, 8388608, 5592405, 4194304, 3355443, 2796202, 2396745, 2097152,
        1864135, 1677721, 1525201, 1398101, 1290555, 1198372, 1118481, 1048576,
        986895, 932067, 883011, 838860, 798915, 762600, 729444, 699050,
        671088, 645277, 621378, 599186, 578524, 559240, 541200, 524288,
        508400, 493447, 479349, 466033, 453438, 441505, 430185, 419430,
        409200, 399457, 390167, 381300, 372827, 364722, 356962, 349525,
        342392, 335544, 328965, 322638, 316551, 310689, 305040, 299593,
        294337, 289262, 284359, 279620, 275036, 270600, 266305, 262144,
    ];

    private readonly JxlWeightedPredictorHeader _header;
    private readonly Int32 _width;
    private readonly Int64[] _prediction = new Int64[4];
    private readonly Int64[][] _predErrors;
    private readonly Int64[] _error;
    private Int64 _pred;

    /// <summary>以头与通道宽度创建状态</summary>
    /// <param name="header">预测器头</param>
    /// <param name="width">通道宽度</param>
    public JxlWeightedPredictorState(JxlWeightedPredictorHeader header, Int32 width)
    {
        _header = header ?? throw new ArgumentNullException(nameof(header));
        _width = width;

        var size = (width + 2) * 2;
        _predErrors = new Int64[4][];
        for (var i = 0; i < 4; i++) _predErrors[i] = new Int64[size];
        _error = new Int64[size];
    }

    /// <summary>计算预测值</summary>
    /// <param name="x">列</param>
    /// <param name="y">行</param>
    /// <param name="north">上方像素</param>
    /// <param name="west">左侧像素</param>
    /// <param name="northEast">右上像素</param>
    /// <param name="northWest">左上像素</param>
    /// <param name="northNorth">上上方像素</param>
    /// <param name="property">输出属性值（误差绝对值的较大者），不需要时传 null</param>
    /// <returns>预测值</returns>
    public Int64 Predict(Int32 x, Int32 y, Int64 north, Int64 west, Int64 northEast, Int64 northWest, Int64 northNorth, out Int64 property)
    {
        var curRow = (y & 1) != 0 ? 0 : _width + 2;
        var prevRow = (y & 1) != 0 ? _width + 2 : 0;
        var posN = prevRow + x;
        var posNE = x < _width - 1 ? posN + 1 : posN;
        var posNW = x > 0 ? posN - 1 : posN;

        Span<UInt32> weights = stackalloc UInt32[4];
        for (var i = 0; i < 4; i++)
        {
            var sum = _predErrors[i][posN] + _predErrors[i][posNE] + _predErrors[i][posNW];
            weights[i] = ErrorWeight(sum, _header.W[i]);
        }

        var n = AddBits(north);
        var w = AddBits(west);
        var ne = AddBits(northEast);
        var nw = AddBits(northWest);
        var nn = AddBits(northNorth);

        var teW = x == 0 ? 0 : _error[curRow + x - 1];
        var teN = _error[posN];
        var teNW = _error[posNW];
        var sumWN = teN + teW;
        var teNE = _error[posNE];

        var p = teW;
        if (Math.Abs(teN) > Math.Abs(p)) p = teN;
        if (Math.Abs(teNW) > Math.Abs(p)) p = teNW;
        if (Math.Abs(teNE) > Math.Abs(p)) p = teNE;
        property = p;

        _prediction[0] = w + ne - n;
        _prediction[1] = n - ((sumWN + teNE) * _header.P1C >> 5);
        _prediction[2] = w - ((sumWN + teNW) * _header.P2C >> 5);
        _prediction[3] = n - ((teNW * _header.P3Ca + teN * _header.P3Cb + teNE * _header.P3Cc + (nn - n) * _header.P3Cd + (nw - w) * _header.P3Ce) >> 5);

        _pred = WeightedAverage(weights);

        // 三个误差同号时不做夹取
        if (((teN ^ teW) | (teN ^ teNW)) > 0) return (_pred + kPredictionRound) >> kPredExtraBits;

        var max = Math.Max(w, Math.Max(ne, n));
        var min = Math.Min(w, Math.Min(ne, n));
        _pred = Math.Max(min, Math.Min(max, _pred));

        return (_pred + kPredictionRound) >> kPredExtraBits;
    }

    /// <summary>用实际像素更新误差</summary>
    /// <param name="value">实际像素</param>
    /// <param name="x">列</param>
    /// <param name="y">行</param>
    public void UpdateErrors(Int64 value, Int32 x, Int32 y)
    {
        var curRow = (y & 1) != 0 ? 0 : _width + 2;
        var prevRow = (y & 1) != 0 ? _width + 2 : 0;

        value = AddBits(value);
        _error[curRow + x] = _pred - value;
        for (var i = 0; i < 4; i++)
        {
            var err = (Math.Abs(_prediction[i] - value) + kPredictionRound) >> kPredExtraBits;
            _predErrors[i][curRow + x] = err;
            _predErrors[i][prevRow + x + 1] += err;
        }
    }

    private static Int64 AddBits(Int64 value) => value << kPredExtraBits;

    private static UInt32 ErrorWeight(Int64 value, Int32 maxWeight)
    {
        var shift = JxlMath.FloorLog2((UInt32)Math.Min(value + 1, UInt32.MaxValue)) - 5;
        if (shift < 0) shift = 0;

        return (UInt32)(4 + ((Int64)maxWeight * _divLookup[value >> shift] >> shift));
    }

    private Int64 WeightedAverage(Span<UInt32> weights)
    {
        var weightSum = 0u;
        for (var i = 0; i < 4; i++) weightSum += weights[i];

        var logWeight = JxlMath.FloorLog2(weightSum);
        weightSum = 0;
        for (var i = 0; i < 4; i++)
        {
            weights[i] >>= logWeight - 4;
            weightSum += weights[i];
        }

        var sum = (Int64)(weightSum >> 1) - 1;
        for (var i = 0; i < 4; i++) sum += _prediction[i] * weights[i];

        return sum * _divLookup[weightSum - 1] >> 24;
    }
}
