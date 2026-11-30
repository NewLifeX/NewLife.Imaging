namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 帧内图像编码器</summary>
/// <remarks>
/// 编码一张 IDR 图像：CTB 16×16，完全落在图像内的 CTB 编成单个 16×16 CU，边缘 CTB 强制四叉树分裂到 8×8；
/// CU 与 TU 同尺寸，亮度遍历 35 种帧内模式按 SAD 选优，色度在平面/直流/水平/垂直/跟随亮度中选优。
/// 不含 SAO、去块滤波与 RDOQ，相应语法开关在 SPS/PPS 中关闭。
/// </remarks>
internal sealed class HevcPictureEncoder : IBlockAvailability, IDisposable
{
    private readonly HevcPictureSettings _settings;
    private readonly Int32 _width;
    private readonly Int32 _height;
    private readonly Int32 _bitDepth;
    private readonly Int32 _chroma;
    private readonly Int32 _maxValue;
    private readonly Int32 _lumaQp;
    private readonly Int32 _chromaQp;
    private readonly UInt16[][] _source;
    private readonly UInt16[][] _recon;
    private readonly Byte[] _depthMap;
    private readonly Byte[] _modeMap;
    private readonly Int32 _blocksWide;
    private readonly Int32 _ctbWide;
    private readonly HevcSliceWriter _slice;
    private readonly IntraSampleSet _samples = new();
    private readonly Int32[] _prediction = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _residual = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _coefficients = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _temporary = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _dequantized = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _levelsLuma = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _levelsCb = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _levelsCr = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];

    private HevcPictureEncoder(HevcPictureSettings settings, UInt16[][] planes)
    {
        _settings = settings;
        _width = settings.Width;
        _height = settings.Height;
        _bitDepth = settings.BitDepth;
        _chroma = settings.ChromaFormatIdc == 0 ? 1 : 3;
        _maxValue = (1 << _bitDepth) - 1;
        _lumaQp = settings.Qp + settings.QpBdOffset;
        _chromaQp = settings.ChromaFormatIdc == 0 ? _lumaQp : BlockTransform.ChromaQp420(settings.Qp) + settings.QpBdOffset;
        _source = planes;
        _recon = new UInt16[_chroma][];
        for (var c = 0; c < _chroma; c++)
        {
            _recon[c] = new UInt16[planes[c].Length];
            Array.Copy(planes[c], _recon[c], planes[c].Length);
        }

        _blocksWide = _width >> 2;
        _ctbWide = (_width + (1 << settings.Log2CtbSize) - 1) / (1 << settings.Log2CtbSize);
        _depthMap = new Byte[_blocksWide * (_height >> 2)];
        _modeMap = new Byte[_blocksWide * (_height >> 2)];
        _slice = new HevcSliceWriter(settings.Qp);
    }

    /// <summary>编码一张 IDR 图像</summary>
    /// <param name="settings">编码参数</param>
    /// <param name="planes">Y/Cb/Cr 或单色 Y 平面，长度均为宽乘高</param>
    /// <returns>VPS、SPS、PPS、IDR 四个 NAL</returns>
    public static List<Byte[]> Encode(HevcPictureSettings settings, UInt16[][] planes)
    {
        settings.Validate();
        if (planes == null) throw new ArgumentNullException(nameof(planes));
        var expected = settings.ChromaFormatIdc == 0 ? 1 : 3;
        if (planes.Length < expected) throw new ArgumentException("Not enough colour planes.", nameof(planes));
        for (var i = 0; i < expected; i++)
        {
            var length = (i == 0 ? settings.Width : settings.Width >> 1) * (i == 0 ? settings.Height : settings.Height >> 1);
            if (planes[i] == null || planes[i].Length < length) throw new ArgumentException("Plane buffer is too small.", nameof(planes));
        }

        using var encoder = new HevcPictureEncoder(settings, planes);
        var slice = encoder.EncodeSlice();

        return
        [
            HevcParameterSets.CreateVps(settings),
            HevcParameterSets.CreateSps(settings),
            HevcParameterSets.CreatePps(settings),
            slice,
        ];
    }

    /// <inheritdoc />
    public Boolean IsCoded(Int32 xCurrent, Int32 yCurrent, Int32 xNeighbour, Int32 yNeighbour) =>
        xNeighbour >= 0 && yNeighbour >= 0 && xNeighbour < _width && yNeighbour < _height
        && ZAddress(xNeighbour, yNeighbour) <= ZAddress(xCurrent, yCurrent);

    /// <inheritdoc />
    public void Dispose() => _slice.Dispose();

    #region 条带
    private Byte[] EncodeSlice()
    {
        var ctuSize = 1 << _settings.Log2CtbSize;
        var ctbsWide = (_width + ctuSize - 1) / ctuSize;
        var ctbsHigh = (_height + ctuSize - 1) / ctuSize;
        var total = ctbsWide * ctbsHigh;
        for (var ctb = 0; ctb < total; ctb++)
        {
            var x = (ctb % ctbsWide) * ctuSize;
            var y = (ctb / ctbsWide) * ctuSize;
            EncodeQuadTree(x, y, _settings.Log2CtbSize, 0);
            _slice.CodeEndOfSlice(ctb == total - 1);
        }

        _slice.Finish();
        var header = HevcParameterSets.CreateSliceHeader(_settings);
        header.WriteBytes(_slice.Data);

        return HevcNal.Wrap(HevcNal.IdrNoLeadingPicture, header.ToArray());
    }

    private void EncodeQuadTree(Int32 x0, Int32 y0, Int32 log2Size, Int32 depth)
    {
        var size = 1 << log2Size;
        var inside = x0 + size <= _width && y0 + size <= _height;
        if (log2Size > HevcPictureSettings.Log2MinCbSize)
        {
            if (!inside)
            {
                var half = size >> 1;
                for (var i = 0; i < 4; i++)
                {
                    var x = x0 + ((i & 1) * half);
                    var y = y0 + ((i >> 1) * half);
                    if (x < _width && y < _height) EncodeQuadTree(x, y, log2Size - 1, depth + 1);
                }

                return;
            }

            _slice.CodeSplitCuFlag(SplitContext(x0, y0, depth), false);
        }

        EncodeCodingUnit(x0, y0, log2Size, depth);
    }

    private void EncodeCodingUnit(Int32 x0, Int32 y0, Int32 log2Size, Int32 depth)
    {
        var size = 1 << log2Size;
        if (log2Size == HevcPictureSettings.Log2MinCbSize) _slice.CodePartMode(false);

        var lumaMode = ChooseLumaMode(x0, y0, log2Size);
        var chromaMode = _chroma != 1 ? ChooseChromaMode(x0, y0, log2Size, lumaMode) : 0;
        DeriveMpm(x0, y0, out var mpm0, out var mpm1, out var mpm2);
        _slice.CodeIntraLumaMode(lumaMode, mpm0, mpm1, mpm2);
        if (_chroma != 1) _slice.CodeChromaMode(ChromaModeSyntax(chromaMode, lumaMode));

        var cbfLuma = ReconstructBlock(0, x0, y0, log2Size, lumaMode, _lumaQp, _levelsLuma);
        var cbfCb = false;
        var cbfCr = false;
        if (_chroma != 1)
        {
            cbfCb = ReconstructBlock(1, x0 >> 1, y0 >> 1, log2Size - 1, chromaMode, _chromaQp, _levelsCb);
            cbfCr = ReconstructBlock(2, x0 >> 1, y0 >> 1, log2Size - 1, chromaMode, _chromaQp, _levelsCr);
            _slice.CodeCbfChroma(cbfCb, 0);
            _slice.CodeCbfChroma(cbfCr, 0);
        }

        _slice.CodeCbfLuma(cbfLuma, 0);

        if (cbfLuma) _slice.CodeResidual(_levelsLuma.AsSpan(0, size * size), log2Size, ScanIndex(lumaMode, log2Size, true), true);
        if (cbfCb) _slice.CodeResidual(_levelsCb.AsSpan(0, (size >> 1) * (size >> 1)), log2Size - 1, ScanIndex(chromaMode, log2Size - 1, false), false);
        if (cbfCr) _slice.CodeResidual(_levelsCr.AsSpan(0, (size >> 1) * (size >> 1)), log2Size - 1, ScanIndex(chromaMode, log2Size - 1, false), false);

        FillDepth(x0, y0, size, depth);
        FillMode(x0, y0, size, lumaMode);
    }
    #endregion

    #region 模式选择
    private Int32 ChooseLumaMode(Int32 x0, Int32 y0, Int32 log2Size)
    {
        var size = 1 << log2Size;
        _samples.Load(_recon[0], _width, x0, y0, size, true, _bitDepth, x0, y0, this);
        var best = 0;
        var bestSad = Int64.MaxValue;
        for (var mode = 0; mode < 35; mode++)
        {
            IntraPredictor.Predict(mode, log2Size, true, _bitDepth, _samples, _prediction);
            var sad = Sad(_prediction, _source[0], _width, x0, y0, size, size, size);
            if (sad >= bestSad) continue;

            bestSad = sad;
            best = mode;
        }

        return best;
    }

    private Int32 ChooseChromaMode(Int32 x0, Int32 y0, Int32 log2Size, Int32 lumaMode)
    {
        var log2Chroma = log2Size - 1;
        var size = 1 << log2Chroma;
        var stride = _width >> 1;
        var x = x0 >> 1;
        var y = y0 >> 1;
        Span<Int32> candidates = stackalloc Int32[5] { 0, 1, 10, 26, lumaMode };
        var best = 1;
        var bestSad = Int64.MaxValue;
        for (var candidate = 0; candidate < candidates.Length; candidate++)
        {
            var mode = candidates[candidate];
            var duplicate = false;
            for (var k = 0; k < candidate; k++)
            {
                if (candidates[k] == mode) duplicate = true;
            }

            if (duplicate) continue;

            var sad = 0L;
            for (var cIdx = 1; cIdx < 3; cIdx++)
            {
                _samples.Load(_recon[cIdx], stride, x, y, size, false, _bitDepth, x0, y0, this);
                IntraPredictor.Predict(mode, log2Chroma, false, _bitDepth, _samples, _prediction);
                sad += Sad(_prediction, _source[cIdx], stride, x, y, size, size, size);
            }

            if (sad >= bestSad) continue;

            bestSad = sad;
            best = mode;
        }

        return best;
    }

    private static Int32 ChromaModeSyntax(Int32 mode, Int32 lumaMode)
    {
        if (mode == lumaMode) return 4;

        return mode switch
        {
            0 => 0,
            26 => 1,
            10 => 2,
            1 => 3,
            _ => 4,
        };
    }

    private void DeriveMpm(Int32 x0, Int32 y0, out Int32 mpm0, out Int32 mpm1, out Int32 mpm2)
    {
        var candA = IsCoded(x0, y0, x0 - 1, y0) ? _modeMap[BlockIndex(x0 - 1, y0)] : 1;
        var candB = 1;
        if (y0 > 0 && IsCoded(x0, y0, x0, y0 - 1) && y0 - 1 >= ((y0 >> _settings.Log2CtbSize) << _settings.Log2CtbSize))
            candB = _modeMap[BlockIndex(x0, y0 - 1)];

        if (candA == candB)
        {
            if (candA < 2)
            {
                mpm0 = 0;
                mpm1 = 1;
                mpm2 = 26;
            }
            else
            {
                mpm0 = candA;
                mpm1 = 2 + ((candA + 29) % 32);
                mpm2 = 2 + ((candA - 1) % 32);
            }
        }
        else
        {
            mpm0 = candA;
            mpm1 = candB;
            mpm2 = candA != 0 && candB != 0 ? 0 : candA != 1 && candB != 1 ? 1 : 26;
        }
    }

    private static Int32 ScanIndex(Int32 mode, Int32 log2Size, Boolean luma)
    {
        if (log2Size == 2 || (log2Size == 3 && luma))
        {
            if (mode is >= 6 and <= 14) return CoefficientScan.Vertical;
            if (mode is >= 22 and <= 30) return CoefficientScan.Horizontal;
        }

        return CoefficientScan.Diagonal;
    }

    private static Int64 Sad(ReadOnlySpan<Int32> prediction, UInt16[] source, Int32 stride, Int32 x0, Int32 y0, Int32 width, Int32 height, Int32 step)
    {
        var sum = 0L;
        for (var y = 0; y < height; y++)
        {
            var row = ((y0 + y) * stride) + x0;
            var index = y * step;
            for (var x = 0; x < width; x++) sum += Math.Abs(prediction[index + x] - source[row + x]);
        }

        return sum;
    }
    #endregion

    #region 重建
    private Boolean ReconstructBlock(Int32 cIdx, Int32 x0, Int32 y0, Int32 log2Size, Int32 mode, Int32 qp, Int32[] levels)
    {
        var size = 1 << log2Size;
        var luma = cIdx == 0;
        var stride = luma ? _width : _width >> 1;
        var shift = luma ? 0 : 1;
        _samples.Load(_recon[cIdx], stride, x0, y0, size, luma, _bitDepth, x0 << shift, y0 << shift, this);
        IntraPredictor.Predict(mode, log2Size, luma, _bitDepth, _samples, _prediction);

        var count = size * size;
        for (var y = 0; y < size; y++)
        {
            var sourceRow = ((y0 + y) * stride) + x0;
            var index = y * size;
            for (var x = 0; x < size; x++) _residual[index + x] = _source[cIdx][sourceRow + x] - _prediction[index + x];
        }

        var dst = luma && log2Size == 2;
        BlockTransform.Forward(_residual.AsSpan(0, count), _coefficients.AsSpan(0, count), _temporary.AsSpan(0, count), log2Size, dst, _bitDepth);
        var nonZero = BlockTransform.Quantize(_coefficients.AsSpan(0, count), levels.AsSpan(0, count), log2Size, qp, _bitDepth) > 0;
        Array.Copy(levels, _dequantized, count);
        BlockTransform.Dequantize(_dequantized.AsSpan(0, count), log2Size, qp, _bitDepth);
        BlockTransform.Inverse(_dequantized.AsSpan(0, count), _residual.AsSpan(0, count), _temporary.AsSpan(0, count), log2Size, dst, _bitDepth);

        for (var y = 0; y < size; y++)
        {
            var destination = ((y0 + y) * stride) + x0;
            var index = y * size;
            for (var x = 0; x < size; x++)
                _recon[cIdx][destination + x] = (UInt16)HevcMath.Clip(_prediction[index + x] + _residual[index + x], 0, _maxValue);
        }

        return nonZero;
    }
    #endregion

    #region 映射表
    private Int32 ZAddress(Int32 x, Int32 y)
    {
        var shift = _settings.Log2CtbSize - 2;
        var xMin = x >> 2;
        var yMin = y >> 2;
        var ctb = (_ctbWide * (yMin >> shift)) + (xMin >> shift);
        var address = ctb << (shift << 1);
        for (var i = 0; i < shift; i++)
        {
            var step = 1 << i;
            if ((xMin & step) != 0) address += step * step;
            if ((yMin & step) != 0) address += 2 * step * step;
        }

        return address;
    }

    private Int32 BlockIndex(Int32 x, Int32 y) => ((y >> 2) * _blocksWide) + (x >> 2);

    private Int32 SplitContext(Int32 x0, Int32 y0, Int32 depth)
    {
        var ctx = 0;
        if (IsCoded(x0, y0, x0 - 1, y0) && _depthMap[BlockIndex(x0 - 1, y0)] > depth) ctx++;
        if (IsCoded(x0, y0, x0, y0 - 1) && _depthMap[BlockIndex(x0, y0 - 1)] > depth) ctx++;

        return ctx;
    }

    private void FillDepth(Int32 x0, Int32 y0, Int32 size, Int32 depth)
    {
        var blocks = size >> 2;
        for (var j = 0; j < blocks; j++)
        {
            var y = y0 + (j << 2);
            if (y >= _height) continue;

            for (var i = 0; i < blocks; i++)
            {
                var x = x0 + (i << 2);
                if (x < _width) _depthMap[BlockIndex(x, y)] = (Byte)depth;
            }
        }
    }

    private void FillMode(Int32 x0, Int32 y0, Int32 size, Int32 mode)
    {
        var blocks = size >> 2;
        for (var j = 0; j < blocks; j++)
        {
            var y = y0 + (j << 2);
            if (y >= _height) continue;

            for (var i = 0; i < blocks; i++)
            {
                var x = x0 + (i << 2);
                if (x < _width) _modeMap[BlockIndex(x, y)] = (Byte)mode;
            }
        }
    }
    #endregion
}
