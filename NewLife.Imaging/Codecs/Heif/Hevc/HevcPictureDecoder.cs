namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>纯托管 HEVC 帧内图像解码器</summary>
/// <remarks>
/// 按 H.265 7.3.8 解析单个图像的全部条带片段，完成帧内预测（8.4）、残差与反变换（8.6）与环路滤波（8.7）：
/// CTU 四叉树、CU/PU/TU 语法、35 种亮度帧内模式、色度模式、CABAC 残差、去块滤波与 SAO。
/// 支持 Main/Main 10 的单帧 I 条带、WPP、8/10 位、4:2:0 与单色；瓦片与 PCM 不支持，遇到时明确报错。
/// </remarks>
internal sealed partial class HevcPictureDecoder : IBlockAvailability
{
    private readonly HevcSps _sps;
    private readonly HevcPps _pps;
    private readonly HevcPictureBuffer _picture;
    private readonly Int32 _ctbSize;
    private readonly Int32 _ctbLog2;
    private readonly Int32 _minCbLog2;
    private readonly Int32 _minTbLog2;
    private readonly Int32 _maxTbLog2;
    private readonly Int32 _widthInCtbs;
    private readonly Int32 _heightInCtbs;
    private readonly Int32 _ctbCount;
    private readonly Int32 _w4;
    private readonly Int32 _h4;
    private readonly Int32 _qpBdOffsetY;
    private readonly Int32 _qpBdOffsetC;
    private readonly Int32 _log2MinCuQpDeltaSize;

    private readonly Byte[] _ctDepth;
    private readonly Byte[] _intraMode;
    private readonly Int32[] _qpY;
    private readonly Byte[] _noFilter;
    private readonly Int32[] _decoded;
    private readonly Byte[] _edgeVer;
    private readonly Byte[] _edgeHor;
    private readonly Int32[] _ctbSliceAddr;
    private readonly HevcSliceHeader[] _ctbSlice;
    private readonly HevcSaoParams[] _sao;
    private readonly Int32[] _zscan;
    private readonly Int32 _zshift;

    private readonly Byte[] _states = new Byte[HevcContextSet.Count];
    private readonly Byte[] _wppStates = new Byte[HevcContextSet.Count];
    private readonly Byte[] _dependentStates = new Byte[HevcContextSet.Count];
    private Boolean _wppSaved;
    private Boolean _dependentSaved;

    private readonly Int32[] _coeffs = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _residual = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _temporary = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly Int32[] _prediction = new Int32[IntraSampleSet.MaxSize * IntraSampleSet.MaxSize];
    private readonly IntraSampleSet _samples = new();

    private HevcSliceHeader _slice;
    private ArithmeticDecoder _cabac;
    private Int32 _ctbAddr;
    private Boolean _cuTransquantBypass;
    private Int32 _intraChromaMode;
    private Int32 _qpYPred;
    private Int32 _qpYCurrent;
    private Int32 _lastCuQpY;
    private Boolean _firstQgInSlice;
    private Boolean _firstQgInCtbRow;
    private Boolean _isCuQpDeltaCoded;
    private Int32 _cuQpDeltaVal;

    /// <summary>按参数集构造解码器</summary>
    /// <param name="sps">序列参数集</param>
    /// <param name="pps">图像参数集</param>
    public HevcPictureDecoder(HevcSps sps, HevcPps pps)
    {
        if (sps == null) throw new ArgumentNullException(nameof(sps));
        if (pps == null) throw new ArgumentNullException(nameof(pps));
        if (sps.SeparateColourPlane) throw new NotSupportedException("Separate colour planes are not supported.");
        if (sps.PcmEnabled) throw new NotSupportedException("HEVC PCM coding is not supported.");
        if (pps.TilesEnabled) throw new NotSupportedException("HEVC tiles are not supported.");
        if (sps.ScalingListEnabled || pps.ScalingListPresent) throw new NotSupportedException("HEVC scaling lists are not supported.");
        if (sps.ChromaFormatIdc is not (0 or 1)) throw new NotSupportedException($"HEVC chroma_format_idc {sps.ChromaFormatIdc} is not supported; only 4:2:0 and monochrome.");
        if (sps.BitDepthLuma is < 8 or > 16) throw new NotSupportedException("HEVC bit depths above 16 are not supported.");

        _sps = sps;
        _pps = pps;
        _picture = new HevcPictureBuffer(sps);
        _ctbLog2 = sps.Log2CtbSize;
        _ctbSize = 1 << _ctbLog2;
        _minCbLog2 = sps.Log2MinCbSize;
        _minTbLog2 = sps.Log2MinTbSize;
        _maxTbLog2 = sps.Log2MaxTbSize;
        _widthInCtbs = sps.PicWidthInCtbs;
        _heightInCtbs = sps.PicHeightInCtbs;
        _ctbCount = _widthInCtbs * _heightInCtbs;
        _w4 = (sps.CodedWidth + 3) >> 2;
        _h4 = (sps.CodedHeight + 3) >> 2;
        _qpBdOffsetY = 6 * (sps.BitDepthLuma - 8);
        _qpBdOffsetC = 6 * (sps.BitDepthChroma - 8);
        _log2MinCuQpDeltaSize = Math.Max(_minCbLog2, _ctbLog2 - pps.DiffCuQpDeltaDepth);

        var blocks = _w4 * _h4;
        _ctDepth = new Byte[blocks];
        _intraMode = new Byte[blocks];
        _qpY = new Int32[blocks];
        _noFilter = new Byte[blocks];
        _decoded = new Int32[blocks];
        _decoded.AsSpan().Fill(-1);
        _edgeVer = new Byte[blocks];
        _edgeHor = new Byte[blocks];
        _ctbSliceAddr = new Int32[_ctbCount];
        _ctbSliceAddr.AsSpan().Fill(-1);
        _ctbSlice = new HevcSliceHeader[_ctbCount];
        _sao = new HevcSaoParams[_ctbCount];

        _zshift = _ctbLog2 - _minTbLog2;
        var side = 1 << _zshift;
        _zscan = new Int32[side * side];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var z = 0;
                for (var bit = 0; bit < _zshift; bit++)
                {
                    z |= ((x >> bit) & 1) << (2 * bit);
                    z |= ((y >> bit) & 1) << ((2 * bit) + 1);
                }

                _zscan[(y * side) + x] = z;
            }
        }
    }

    /// <summary>解码结果</summary>
    public HevcPictureBuffer Picture => _picture;


    #region 入口
    /// <summary>解码一个图像的全部条带片段</summary>
    /// <param name="slices">NAL 类型与 NAL 单元</param>
    /// <returns>重建后的图像</returns>
    public HevcPictureBuffer Decode(IReadOnlyList<(Int32 NalType, Byte[] Nal)> slices)
    {
        if (slices == null) throw new ArgumentNullException(nameof(slices));
        HevcSliceHeader previous = null;
        var decoded = 0;
        foreach (var (nalType, nal) in slices)
        {
            if (!HevcSliceHeader.TryParse(nal, _sps, _pps, previous, out var header))
                throw new InvalidDataException("The HEVC slice segment header is malformed.");

            if (header.PpsId != _pps.Id)
                throw new InvalidDataException("The slice segment refers to an unknown picture parameter set.");
            if (previous == null && !header.FirstSliceSegment)
                throw new InvalidDataException("The first slice segment of the picture is missing.");
            if (header.SliceType != 2)
                throw new NotSupportedException("Only I slices are supported in HEIF image items.");

            decoded += DecodeSliceSegment(header, nal);
            previous = header;
        }

        if (decoded != _ctbCount || Array.IndexOf(_ctbSliceAddr, -1) >= 0)
            throw new InvalidDataException("The picture's slice segments do not cover every coding tree block.");

        FilterPicture();

        return _picture;
    }
    #endregion

    #region 条带片段
    private Int32 DecodeSliceSegment(HevcSliceHeader header, Byte[] nal)
    {
        _slice = header;
        _ctbAddr = header.SegmentAddress;
        if ((UInt32)_ctbAddr >= (UInt32)_ctbCount) throw new InvalidDataException("slice_segment_address is out of range.");

        var rbsp = HevcBitReader.Unescape(nal);
        _cabac = new ArithmeticDecoder(rbsp, header.DataOffset, rbsp.Length - header.DataOffset);
        var substreams = MapSubstreamStarts(nal, header);

        if (!header.DependentSliceSegment)
        {
            _firstQgInSlice = true;
            _lastCuQpY = header.SliceQp;
        }

        var count = 0;
        var first = true;
        while (true)
        {
            if (_ctbAddr >= _ctbCount) throw new InvalidDataException($"Slice data runs past the last coding tree block (ctb={_ctbAddr}, count={_ctbCount}, bit={_cabac.BitPosition}, length={rbsp.Length - header.DataOffset}).");
            if (_ctbSliceAddr[_ctbAddr] != -1) throw new InvalidDataException("Slice segments overlap.");

            var ctbX = _ctbAddr % _widthInCtbs;
            var ctbY = _ctbAddr / _widthInCtbs;

            if (first || (_pps.EntropyCodingSync && ctbX == 0)) InitializeContexts(first, ctbX, ctbY);
            if (_pps.EntropyCodingSync && ctbX == 0) _firstQgInCtbRow = true;
            first = false;

            _ctbSliceAddr[_ctbAddr] = header.SliceAddrRs;
            _ctbSlice[_ctbAddr] = header;

            CodingTreeUnit(ctbX, ctbY);
            count++;

            if (_pps.EntropyCodingSync && ctbX == 1)
            {
                Array.Copy(_states, _wppStates, _states.Length);
                _wppSaved = true;
            }

            var endOfSlice = _cabac.DecodeTerminate();
            _ctbAddr++;
            if (endOfSlice)
            {
                Array.Copy(_states, _dependentStates, _states.Length);
                _dependentSaved = true;

                return count;
            }

            if (_pps.EntropyCodingSync && _ctbAddr < _ctbCount && (_ctbAddr % _widthInCtbs) == 0)
            {
                // 子流边界：码流里有入口点偏移时按偏移直接定位，比逐位校验 end_of_subset_one_bit 更稳健
                var subset = (_ctbAddr / _widthInCtbs) - (header.SegmentAddress / _widthInCtbs) - 1;
                if (subset >= 0 && subset < header.EntryPointOffsets.Length)
                {
                    var start = substreams[subset + 1];
                    if (start > substreams[subset] && start < rbsp.Length)
                    {
                        _cabac.Restart(start - header.DataOffset);
                        continue;
                    }
                }

                if (!_cabac.DecodeTerminate()) throw new InvalidDataException("end_of_subset_one_bit is not 1.");
                _cabac.Restart((_cabac.BitPosition + 7) >> 3);
            }
        }
    }

    /// <summary>把入口点偏移换算成 RBSP 字节位置</summary>
    /// <remarks>
    /// H.265 7.4.7.1 规定 entry_point_offset 以 NAL 单元负载字节计、含防竞争字节；
    /// 算术解码器工作在去掉防竞争字节的 RBSP 上，直接拿偏移重定位会错位，
    /// 只要子流里出现过 00 00 03 就会把整行语法解歪。
    /// </remarks>
    /// <param name="nal">含 2 字节头的 NAL 单元</param>
    /// <param name="header">条带片段头</param>
    /// <returns>每个子流起点在 RBSP 中的字节位置，第一个元素为条带数据起点</returns>
    private static Int32[] MapSubstreamStarts(Byte[] nal, HevcSliceHeader header)
    {
        var offsets = header.EntryPointOffsets;
        var starts = new Int32[offsets.Length + 1];
        starts[0] = header.DataOffset;
        if (offsets.Length == 0) return starts;

        var targets = new Int32[offsets.Length + 1];
        for (var i = 0; i < offsets.Length; i++) targets[i + 1] = targets[i] + offsets[i];

        var zeros = 0;
        var kept = 0;
        var payload = -1;
        var row = 1;
        foreach (var value in nal)
        {
            if (zeros == 2 && value == 3)
            {
                // 防竞争字节不写入 RBSP，但仍占用入口点偏移
                zeros = 0;
                if (payload >= 0) payload++;

                continue;
            }

            zeros = value == 0 ? zeros + 1 : 0;
            if (payload < 0)
            {
                if (kept == header.DataOffset) payload = 0;
            }
            else
            {
                payload++;
            }

            if (payload >= 0 && row < starts.Length && payload == targets[row])
            {
                starts[row] = kept;
                row++;
            }

            kept++;
        }

        return starts;
    }

    private void InitializeContexts(Boolean segmentStart, Int32 ctbX, Int32 ctbY)
    {
        if (segmentStart && _slice.DependentSliceSegment && _dependentSaved)
        {
            Array.Copy(_dependentStates, _states, _states.Length);

            return;
        }

        if (_pps.EntropyCodingSync && ctbX == 0 && ctbY > 0)
        {
            var available = _wppSaved && ctbX + 1 < _widthInCtbs && _ctbSliceAddr[((ctbY - 1) * _widthInCtbs) + ctbX + 1] == _slice.SliceAddrRs;
            if (available)
            {
                Array.Copy(_wppStates, _states, _states.Length);

                return;
            }
        }

        HevcContextSet.Initialize(_states, _slice.SliceQp);
    }
    #endregion

    #region 可用性
    private Int32 ZAddress(Int32 x, Int32 y)
    {
        var ctbAddr = ((y >> _ctbLog2) * _widthInCtbs) + (x >> _ctbLog2);
        var mask = _ctbSize - 1;
        var inner = _zscan[(((y & mask) >> _minTbLog2) << _zshift) + ((x & mask) >> _minTbLog2)];

        return (ctbAddr << (_zshift * 2)) + inner;
    }

    private Boolean Available(Int32 xCurrent, Int32 yCurrent, Int32 xNeighbour, Int32 yNeighbour)
    {
        if (xNeighbour < 0 || yNeighbour < 0 || xNeighbour >= _sps.CodedWidth || yNeighbour >= _sps.CodedHeight) return false;
        if (ZAddress(xNeighbour, yNeighbour) > ZAddress(xCurrent, yCurrent)) return false;
        var ctb = ((yNeighbour >> _ctbLog2) * _widthInCtbs) + (xNeighbour >> _ctbLog2);

        return _ctbSliceAddr[ctb] == _slice.SliceAddrRs;
    }

    /// <inheritdoc />
    public Boolean IsCoded(Int32 xCurrent, Int32 yCurrent, Int32 xNeighbour, Int32 yNeighbour) =>
        (UInt32)xNeighbour < (UInt32)_sps.CodedWidth && (UInt32)yNeighbour < (UInt32)_sps.CodedHeight
        && _decoded[((yNeighbour >> 2) * _w4) + (xNeighbour >> 2)] == _slice.SliceAddrRs;

    private Int32 Block(Int32 x, Int32 y) => ((y >> 2) * _w4) + (x >> 2);

    private void MarkDecoded(Int32 x0, Int32 y0, Int32 size)
    {
        var xEnd = Math.Min(x0 + size, _sps.CodedWidth);
        var yEnd = Math.Min(y0 + size, _sps.CodedHeight);
        var sliceAddr = _slice.SliceAddrRs;
        for (var y = y0; y < yEnd; y += 4) _decoded.AsSpan(Block(x0, y), (xEnd - x0 + 3) >> 2).Fill(sliceAddr);
    }
    #endregion

    #region CTU 与编码四叉树
    private void CodingTreeUnit(Int32 ctbX, Int32 ctbY)
    {
        if (_slice.SaoLuma || _slice.SaoChroma) ParseSao(ctbX, ctbY);

        CodingQuadtree(ctbX << _ctbLog2, ctbY << _ctbLog2, _ctbLog2, 0);
    }

    private void CodingQuadtree(Int32 x0, Int32 y0, Int32 log2CbSize, Int32 depth)
    {
        var size = 1 << log2CbSize;
        Boolean split;
        if (x0 + size <= _sps.CodedWidth && y0 + size <= _sps.CodedHeight && log2CbSize > _minCbLog2)
        {
            var ctxInc = 0;
            if (Available(x0, y0, x0 - 1, y0) && _ctDepth[Block(x0 - 1, y0)] > depth) ctxInc++;
            if (Available(x0, y0, x0, y0 - 1) && _ctDepth[Block(x0, y0 - 1)] > depth) ctxInc++;
            split = _cabac.DecodeBin(ref _states[HevcContextSet.SplitCu + ctxInc]);
        }
        else
        {
            split = log2CbSize > _minCbLog2;
        }

        if (log2CbSize >= _log2MinCuQpDeltaSize)
        {
            _isCuQpDeltaCoded = false;
            _cuQpDeltaVal = 0;
            StartQuantizationGroup(x0, y0);
        }

        if (split)
        {
            var half = size >> 1;
            var x1 = x0 + half;
            var y1 = y0 + half;
            CodingQuadtree(x0, y0, log2CbSize - 1, depth + 1);
            if (x1 < _sps.CodedWidth) CodingQuadtree(x1, y0, log2CbSize - 1, depth + 1);
            if (y1 < _sps.CodedHeight) CodingQuadtree(x0, y1, log2CbSize - 1, depth + 1);
            if (x1 < _sps.CodedWidth && y1 < _sps.CodedHeight) CodingQuadtree(x1, y1, log2CbSize - 1, depth + 1);
        }
        else
        {
            CodingUnit(x0, y0, log2CbSize, depth);
        }
    }

    private void StartQuantizationGroup(Int32 xQg, Int32 yQg)
    {
        var previous = _firstQgInSlice || _firstQgInCtbRow ? _slice.SliceQp : _lastCuQpY;
        var ctbMask = _ctbSize - 1;
        var qpA = (xQg & ctbMask) != 0 && Available(xQg, yQg, xQg - 1, yQg) ? _qpY[Block(xQg - 1, yQg)] : previous;
        var qpB = (yQg & ctbMask) != 0 && Available(xQg, yQg, xQg, yQg - 1) ? _qpY[Block(xQg, yQg - 1)] : previous;
        _qpYPred = (qpA + qpB + 1) >> 1;
    }

    private void UpdateCuQp() =>
        _qpYCurrent = (((_qpYPred + _cuQpDeltaVal + 52 + (2 * _qpBdOffsetY)) % (52 + _qpBdOffsetY)) - _qpBdOffsetY);

    private void CodingUnit(Int32 x0, Int32 y0, Int32 log2CbSize, Int32 depth)
    {
        var size = 1 << log2CbSize;
        _cuTransquantBypass = _pps.TransquantBypass && _cabac.DecodeBin(ref _states[HevcContextSet.TransquantBypass]);
        UpdateCuQp();

        var partNxN = log2CbSize == _minCbLog2 && !_cabac.DecodeBin(ref _states[HevcContextSet.PartMode]);

        var pbOffset = partNxN ? size >> 1 : size;
        var xEnd = Math.Min(x0 + size, _sps.CodedWidth);
        var yEnd = Math.Min(y0 + size, _sps.CodedHeight);
        for (var y = y0; y < yEnd; y += 4)
        {
            for (var x = x0; x < xEnd; x += 4)
            {
                var b = Block(x, y);
                _ctDepth[b] = (Byte)depth;
                _noFilter[b] = (Byte)(_cuTransquantBypass ? 1 : 0);
            }
        }

        Span<Boolean> prevFlags = stackalloc Boolean[4];
        var pbCount = partNxN ? 4 : 1;
        for (var i = 0; i < pbCount; i++) prevFlags[i] = _cabac.DecodeBin(ref _states[HevcContextSet.PrevIntraLumaPred]);

        for (var i = 0; i < pbCount; i++)
        {
            var xPb = x0 + ((i & 1) * pbOffset);
            var yPb = y0 + ((i >> 1) * pbOffset);
            Int32 mode;
            if (prevFlags[i])
            {
                var mpmIdx = _cabac.DecodeBypass() ? (_cabac.DecodeBypass() ? 2 : 1) : 0;
                mode = DeriveLumaMode(xPb, yPb, mpmIdx, -1);
            }
            else
            {
                mode = DeriveLumaMode(xPb, yPb, -1, (Int32)_cabac.DecodeBypassBits(5));
            }

            var pbEndX = Math.Min(xPb + pbOffset, _sps.CodedWidth);
            var pbEndY = Math.Min(yPb + pbOffset, _sps.CodedHeight);
            for (var y = yPb; y < pbEndY; y += 4)
            {
                for (var x = xPb; x < pbEndX; x += 4) _intraMode[Block(x, y)] = (Byte)mode;
            }
        }

        // 单色图像不出现 intra_chroma_pred_mode 语法元素
        var chromaSyntax = _sps.ChromaArrayType == 0
            ? 4
            : _cabac.DecodeBin(ref _states[HevcContextSet.IntraChromaPredMode]) ? (Int32)_cabac.DecodeBypassBits(2) : 4;
        var lumaMode = _intraMode[Block(x0, y0)];
        if (_sps.ChromaArrayType == 0)
        {
            _intraChromaMode = 1;
        }
        else if (chromaSyntax == 4)
        {
            _intraChromaMode = lumaMode;
        }
        else
        {
            var candidate = chromaSyntax switch { 0 => 0, 1 => 26, 2 => 10, _ => 1 };
            _intraChromaMode = candidate == lumaMode ? 34 : candidate;
        }

        var maxTrafoDepth = _sps.MaxTransformHierarchyDepthIntra + (partNxN ? 1 : 0);
        TransformTree(x0, y0, x0, y0, log2CbSize, 0, 0, maxTrafoDepth, partNxN, true, true);

        UpdateCuQp();
        for (var y = y0; y < yEnd; y += 4)
        {
            for (var x = x0; x < xEnd; x += 4) _qpY[Block(x, y)] = _qpYCurrent;
        }

        _lastCuQpY = _qpYCurrent;
        _firstQgInSlice = false;
        _firstQgInCtbRow = false;
    }

    private Int32 DeriveLumaMode(Int32 xPb, Int32 yPb, Int32 mpmIdx, Int32 remMode)
    {
        var candA = Available(xPb, yPb, xPb - 1, yPb) ? _intraMode[Block(xPb - 1, yPb)] : 1;
        var candB = 1;
        var ctbTop = (yPb >> _ctbLog2) << _ctbLog2;
        if (yPb - 1 >= ctbTop && Available(xPb, yPb, xPb, yPb - 1)) candB = _intraMode[Block(xPb, yPb - 1)];

        Span<Int32> list = stackalloc Int32[3];
        if (candA == candB)
        {
            if (candA < 2)
            {
                list[0] = 0;
                list[1] = 1;
                list[2] = 26;
            }
            else
            {
                list[0] = candA;
                list[1] = 2 + ((candA + 29) % 32);
                list[2] = 2 + ((candA - 1) % 32);
            }
        }
        else
        {
            list[0] = candA;
            list[1] = candB;
            list[2] = candA != 0 && candB != 0 ? 0 : candA != 1 && candB != 1 ? 1 : 26;
        }

        if (mpmIdx >= 0) return list[mpmIdx];

        if (list[0] > list[1]) (list[0], list[1]) = (list[1], list[0]);
        if (list[0] > list[2]) (list[0], list[2]) = (list[2], list[0]);
        if (list[1] > list[2]) (list[1], list[2]) = (list[2], list[1]);
        var mode = remMode;
        for (var i = 0; i < 3; i++)
        {
            if (mode >= list[i]) mode++;
        }

        return mode;
    }
    #endregion

    #region 变换树
    private void TransformTree(Int32 x0, Int32 y0, Int32 xBase, Int32 yBase, Int32 log2Size, Int32 depth, Int32 blkIdx,
        Int32 maxTrafoDepth, Boolean intraSplit, Boolean parentCbfCb, Boolean parentCbfCr)
    {
        Boolean split;
        if (log2Size <= _maxTbLog2 && log2Size > _minTbLog2 && depth < maxTrafoDepth && !(intraSplit && depth == 0))
        {
            split = _cabac.DecodeBin(ref _states[HevcContextSet.SplitTransform + 5 - log2Size]);
        }
        else
        {
            split = log2Size > _maxTbLog2 || (intraSplit && depth == 0);
        }

        Boolean cbfCb;
        Boolean cbfCr;
        if (_sps.ChromaArrayType == 0)
        {
            // 单色图像没有 cbf_cb/cbf_cr 语法元素，一律视为 0：否则会把每个 TU 都当成有残差，
            // 进而多读一次 cu_qp_delta 让 CABAC 失步
            cbfCb = false;
            cbfCr = false;
        }
        else if (log2Size > 2)
        {
            var ctx = HevcContextSet.CbfChroma + Math.Min(depth, 4);
            cbfCb = (depth == 0 || parentCbfCb) && _cabac.DecodeBin(ref _states[ctx]);
            cbfCr = (depth == 0 || parentCbfCr) && _cabac.DecodeBin(ref _states[ctx]);
        }
        else
        {
            cbfCb = parentCbfCb;
            cbfCr = parentCbfCr;
        }

        if (split)
        {
            var half = 1 << (log2Size - 1);
            TransformTree(x0, y0, x0, y0, log2Size - 1, depth + 1, 0, maxTrafoDepth, intraSplit, cbfCb, cbfCr);
            TransformTree(x0 + half, y0, x0, y0, log2Size - 1, depth + 1, 1, maxTrafoDepth, intraSplit, cbfCb, cbfCr);
            TransformTree(x0, y0 + half, x0, y0, log2Size - 1, depth + 1, 2, maxTrafoDepth, intraSplit, cbfCb, cbfCr);
            TransformTree(x0 + half, y0 + half, x0, y0, log2Size - 1, depth + 1, 3, maxTrafoDepth, intraSplit, cbfCb, cbfCr);

            return;
        }

        var cbfLuma = _cabac.DecodeBin(ref _states[HevcContextSet.CbfLuma + (depth == 0 ? 1 : 0)]);
        TransformUnit(x0, y0, xBase, yBase, log2Size, blkIdx, cbfLuma, cbfCb, cbfCr);
    }

    private void TransformUnit(Int32 x0, Int32 y0, Int32 xBase, Int32 yBase, Int32 log2Size, Int32 blkIdx,
        Boolean cbfLuma, Boolean cbfCb, Boolean cbfCr)
    {
        if ((cbfLuma || cbfCb || cbfCr) && _pps.CuQpDeltaEnabled && !_isCuQpDeltaCoded) DecodeCuQpDelta();

        var lumaMode = _intraMode[Block(x0, y0)];
        PredictIntra(0, x0, y0, log2Size, lumaMode);
        if (cbfLuma) ResidualAndReconstruct(0, x0, y0, log2Size, lumaMode);
        MarkTransformEdges(x0, y0, 1 << log2Size);
        MarkDecoded(x0, y0, 1 << log2Size);

        if (_sps.ChromaArrayType == 0) return;

        if (log2Size > 2)
        {
            var xC = x0 / _sps.SubWidthC;
            var yC = y0 / _sps.SubHeightC;
            var chromaLog2 = log2Size - 1;
            PredictIntra(1, xC, yC, chromaLog2, _intraChromaMode);
            if (cbfCb) ResidualAndReconstruct(1, xC, yC, chromaLog2, _intraChromaMode);
            PredictIntra(2, xC, yC, chromaLog2, _intraChromaMode);
            if (cbfCr) ResidualAndReconstruct(2, xC, yC, chromaLog2, _intraChromaMode);
        }
        else if (blkIdx == 3)
        {
            var xC = xBase / _sps.SubWidthC;
            var yC = yBase / _sps.SubHeightC;
            PredictIntra(1, xC, yC, 2, _intraChromaMode);
            if (cbfCb) ResidualAndReconstruct(1, xC, yC, 2, _intraChromaMode);
            PredictIntra(2, xC, yC, 2, _intraChromaMode);
            if (cbfCr) ResidualAndReconstruct(2, xC, yC, 2, _intraChromaMode);
        }
    }

    private void DecodeCuQpDelta()
    {
        var abs = 0;
        if (_cabac.DecodeBin(ref _states[HevcContextSet.CuQpDelta]))
        {
            abs = 1;
            while (abs < 5 && _cabac.DecodeBin(ref _states[HevcContextSet.CuQpDelta + 1])) abs++;
            if (abs == 5)
            {
                var escape = 0;
                var order = 0;
                while (_cabac.DecodeBypass() && order < 32)
                {
                    escape += 1 << order;
                    order++;
                }

                abs += escape + (Int32)_cabac.DecodeBypassBits(order);
            }
        }

        _isCuQpDeltaCoded = true;
        var delta = abs != 0 && _cabac.DecodeBypass() ? -abs : abs;
        var limit = 26 + (_qpBdOffsetY / 2);
        if (delta < -limit || delta > limit - 1) throw new InvalidDataException("CuQpDeltaVal is out of range.");

        _cuQpDeltaVal = delta;
        UpdateCuQp();
    }
    #endregion

    #region 帧内预测
    private void PredictIntra(Int32 cIdx, Int32 xTb, Int32 yTb, Int32 log2Size, Int32 mode)
    {
        var size = 1 << log2Size;
        var luma = cIdx == 0;
        var plane = _picture.Planes[cIdx];
        var stride = _picture.Strides[cIdx];
        var bitDepth = luma ? _sps.BitDepthLuma : _sps.BitDepthChroma;
        var subWidth = luma ? 1 : _sps.SubWidthC;
        var subHeight = luma ? 1 : _sps.SubHeightC;

        _samples.Load(plane, stride, xTb, yTb, size, luma, bitDepth, xTb * subWidth, yTb * subHeight, subWidth, subHeight, this);
        IntraPredictor.Predict(mode, log2Size, luma, bitDepth, _samples, _prediction);

        for (var y = 0; y < size; y++)
        {
            var row = (yTb + y) * stride;
            var index = y * size;
            for (var x = 0; x < size; x++) plane[row + xTb + x] = (UInt16)_prediction[index + x];
        }
    }
    #endregion

    #region 滤波
    private void FilterPicture()
    {
        Deblock();
        ApplySao();
    }
    #endregion
}




