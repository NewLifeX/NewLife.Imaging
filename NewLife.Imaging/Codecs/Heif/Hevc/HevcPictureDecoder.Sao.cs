namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>SAO 参数：一个 CTB 一个分量</summary>
internal struct HevcSaoComponent
{
    /// <summary>类型：0 关闭、1 带偏移、2 边缘偏移</summary>
    public Byte Type;

    /// <summary>带偏移起始带号</summary>
    public Byte Band;

    /// <summary>边缘偏移方向类别</summary>
    public Byte Class;

    /// <summary>四个带/类别偏移，边缘偏移已按类别符号取反</summary>
    public Int32 O0;

    /// <summary>第二个偏移</summary>
    public Int32 O1;

    /// <summary>第三个偏移</summary>
    public Int32 O2;

    /// <summary>第四个偏移</summary>
    public Int32 O3;

    /// <summary>按序号取偏移</summary>
    /// <param name="index">0~3</param>
    /// <returns>偏移值</returns>
    public Int32 Offset(Int32 index) => index switch { 0 => O0, 1 => O1, 2 => O2, _ => O3 };
}

/// <summary>SAO 参数：一个 CTB 的三个分量</summary>
internal struct HevcSaoParams
{
    /// <summary>亮度分量参数</summary>
    public HevcSaoComponent Y;

    /// <summary>Cb 分量参数</summary>
    public HevcSaoComponent Cb;

    /// <summary>Cr 分量参数</summary>
    public HevcSaoComponent Cr;

    /// <summary>按分量取参数</summary>
    /// <param name="cIdx">0 亮度、1 Cb、2 Cr</param>
    /// <returns>分量参数</returns>
    public HevcSaoComponent Component(Int32 cIdx) => cIdx == 0 ? Y : cIdx == 1 ? Cb : Cr;
}

/// <summary>HEVC 采样自适应偏移（H.265 8.7.3）</summary>
/// <remarks>
/// 每个 CTB 解析合并标志、类型、四个偏移、带位置与边缘方向；应用时从去块后的图像读取，
/// 带偏移直接写回，边缘偏移按相邻样本比较结果选择类别并按表 8-13 的方向取邻居。
/// </remarks>
internal sealed partial class HevcPictureDecoder
{
    private void ParseSao(Int32 rx, Int32 ry)
    {
        var mergeLeft = false;
        var mergeUp = false;
        if (rx > 0 && _ctbAddr - 1 >= _slice.SliceAddrRs) mergeLeft = _cabac.DecodeBin(ref _states[HevcContextSet.SaoMerge]);
        if (ry > 0 && !mergeLeft && _ctbAddr - _widthInCtbs >= _slice.SliceAddrRs) mergeUp = _cabac.DecodeBin(ref _states[HevcContextSet.SaoMerge]);

        if (mergeLeft)
        {
            _sao[_ctbAddr] = _sao[_ctbAddr - 1];

            return;
        }

        if (mergeUp)
        {
            _sao[_ctbAddr] = _sao[_ctbAddr - _widthInCtbs];

            return;
        }

        var luma = new HevcSaoComponent();
        if (_slice.SaoLuma) ReadSaoComponent(ref luma, 0);

        var cb = new HevcSaoComponent();
        var cr = new HevcSaoComponent();
        if (_sps.ChromaArrayType != 0 && _slice.SaoChroma)
        {
            ReadSaoComponent(ref cb, 1);
            if (cb.Type != 0)
            {
                cr.Type = cb.Type;
                cr.Class = cb.Class;
                if (cb.Type == 1)
                {
                    ReadSaoOffsets(ref cr, 2, true, false);
                    cr.Band = (Byte)_cabac.DecodeBypassBits(5);
                }
                else
                {
                    ReadSaoOffsets(ref cr, 2, false, true);
                }
            }
        }

        _sao[_ctbAddr] = new HevcSaoParams { Y = luma, Cb = cb, Cr = cr };
    }

    private void ReadSaoComponent(ref HevcSaoComponent component, Int32 cIdx)
    {
        component.Type = _cabac.DecodeBin(ref _states[HevcContextSet.SaoType])
            ? (Byte)(_cabac.DecodeBypass() ? 2 : 1)
            : (Byte)0;
        if (component.Type == 0) return;

        if (component.Type == 1)
        {
            ReadSaoOffsets(ref component, cIdx, true, false);
            component.Band = (Byte)_cabac.DecodeBypassBits(5);
        }
        else
        {
            ReadSaoOffsets(ref component, cIdx, false, true);
            component.Class = (Byte)_cabac.DecodeBypassBits(2);
        }
    }

    private void ReadSaoOffsets(ref HevcSaoComponent component, Int32 cIdx, Boolean band, Boolean edge)
    {
        var bitDepth = cIdx == 0 ? _sps.BitDepthLuma : _sps.BitDepthChroma;
        var maximum = (1 << (Math.Min(bitDepth, 10) - 5)) - 1;
        Span<Int32> values = stackalloc Int32[4];
        for (var i = 0; i < 4; i++)
        {
            var abs = 0;
            while (abs < maximum && _cabac.DecodeBypass()) abs++;
            values[i] = abs;
        }

        if (band)
        {
            for (var i = 0; i < 4; i++)
            {
                if (values[i] != 0 && _cabac.DecodeBypass()) values[i] = -values[i];
            }
        }
        else if (edge)
        {
            values[2] = -values[2];
            values[3] = -values[3];
        }

        component.O0 = values[0];
        component.O1 = values[1];
        component.O2 = values[2];
        component.O3 = values[3];
    }

    private void ApplySao()
    {
        if (!_sps.SaoEnabled) return;

        for (var c = 0; c < _picture.Planes.Length; c++)
        {
            var source = (UInt16[])_picture.Planes[c].Clone();
            var stride = _picture.Strides[c];
            var width = _picture.PlaneWidths[c];
            var height = _picture.PlaneHeights[c];
            var plane = _picture.Planes[c];
            var ctbSize = c == 0 ? _ctbSize : _ctbSize / _sps.SubWidthC;
            var ctbSizeY = c == 0 ? _ctbSize : _ctbSize / _sps.SubHeightC;
            var bitDepth = c == 0 ? _sps.BitDepthLuma : _sps.BitDepthChroma;
            var maximum = (1 << bitDepth) - 1;
            var shiftW = c == 0 ? 0 : _sps.SubWidthC == 2 ? 1 : 0;
            var shiftH = c == 0 ? 0 : _sps.SubHeightC == 2 ? 1 : 0;

            for (var ctbY = 0; ctbY < _heightInCtbs; ctbY++)
            {
                for (var ctbX = 0; ctbX < _widthInCtbs; ctbX++)
                {
                    var ctbAddr = (ctbY * _widthInCtbs) + ctbX;
                    var slice = _ctbSlice[ctbAddr];
                    if (slice == null) continue;
                    if (c == 0 ? !slice.SaoLuma : !slice.SaoChroma) continue;

                    var component = _sao[ctbAddr].Component(c);
                    if (component.Type == 0) continue;

                    var x0 = ctbX * ctbSize;
                    var y0 = ctbY * ctbSizeY;
                    var x1 = Math.Min(x0 + ctbSize, width);
                    var y1 = Math.Min(y0 + ctbSizeY, height);

                    if (component.Type == 1) ApplySaoBand(source, plane, stride, x0, y0, x1, y1, component, bitDepth, shiftW, shiftH);
                    else ApplySaoEdge(source, plane, stride, width, height, x0, y0, x1, y1, component, bitDepth, shiftW, shiftH, maximum, ctbAddr);
                }
            }
        }
    }

    private void ApplySaoBand(UInt16[] source, UInt16[] plane, Int32 stride, Int32 x0, Int32 y0, Int32 x1, Int32 y1,
        HevcSaoComponent component, Int32 bitDepth, Int32 shiftW, Int32 shiftH)
    {
        Span<Int32> table = stackalloc Int32[32];
        table.Clear();
        for (var k = 0; k < 4; k++) table[(k + component.Band) & 31] = k + 1;
        var shift = bitDepth - 5;
        var maximum = (1 << bitDepth) - 1;
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                if (_noFilter[Block(x << shiftW, y << shiftH)] != 0) continue;
                var value = source[(y * stride) + x];
                var band = table[HevcMath.Clip(value, 0, maximum) >> shift];
                if (band != 0) plane[(y * stride) + x] = (UInt16)HevcMath.Clip(value + component.Offset(band - 1), 0, maximum);
            }
        }
    }

    private void ApplySaoEdge(UInt16[] source, UInt16[] plane, Int32 stride, Int32 width, Int32 height,
        Int32 x0, Int32 y0, Int32 x1, Int32 y1, HevcSaoComponent component, Int32 bitDepth, Int32 shiftW, Int32 shiftH,
        Int32 maximum, Int32 ctbAddr)
    {
        Int32 h0, v0, h1, v1;
        switch (component.Class)
        {
            case 0: h0 = -1; v0 = 0; h1 = 1; v1 = 0; break;
            case 1: h0 = 0; v0 = -1; h1 = 0; v1 = 1; break;
            case 2: h0 = -1; v0 = -1; h1 = 1; v1 = 1; break;
            default: h0 = 1; v0 = -1; h1 = -1; v1 = 1; break;
        }

        Span<Int32> offsets = stackalloc Int32[5];
        offsets[0] = component.O0;
        offsets[1] = component.O1;
        offsets[2] = 0;
        offsets[3] = component.O2;
        offsets[4] = component.O3;

        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                if (_noFilter[Block(x << shiftW, y << shiftH)] != 0) continue;

                var xa = x + h0;
                var ya = y + v0;
                var xb = x + h1;
                var yb = y + v1;
                if (xa < 0 || ya < 0 || xa >= width || ya >= height || xb < 0 || yb < 0 || xb >= width || yb >= height) continue;
                if (!SaoNeighbourUsable(xa << shiftW, ya << shiftH, ctbAddr) || !SaoNeighbourUsable(xb << shiftW, yb << shiftH, ctbAddr)) continue;

                var value = source[(y * stride) + x];
                var neighbourA = source[(ya * stride) + xa];
                var neighbourB = source[(yb * stride) + xb];
                var category = Math.Sign(value - neighbourA) + Math.Sign(value - neighbourB);
                var offset = offsets[category + 2];
                if (offset != 0) plane[(y * stride) + x] = (UInt16)HevcMath.Clip(value + offset, 0, maximum);
            }
        }
    }

    private Boolean SaoNeighbourUsable(Int32 x, Int32 y, Int32 ctbAddr)
    {
        var ctb = ((y >> _ctbLog2) * _widthInCtbs) + (x >> _ctbLog2);
        if (ctb == ctbAddr) return true;

        var neighbour = _ctbSlice[ctb];
        var current = _ctbSlice[ctbAddr];
        if (neighbour == null) return false;
        if (neighbour.SliceAddrRs < current.SliceAddrRs) return current.LoopFilterAcrossSlices;
        if (neighbour.SliceAddrRs > current.SliceAddrRs) return neighbour.LoopFilterAcrossSlices;

        return true;
    }
}
