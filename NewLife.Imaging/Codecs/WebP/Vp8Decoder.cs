namespace NewLife.Imaging.Codecs.WebP;

/// <summary>VP8 有损关键帧解码器</summary>
/// <remarks>
/// 按 RFC 6386 实现 WebP 中 VP8 关键帧的完整解码：布尔熵解码、分段与量化参数、
/// 宏块帧内预测、WHT/DCT 反变换、环路滤波，最后将 YUV 4:2:0 转为 RGBA32。
/// 仅支持关键帧（WebP 静态图与动画帧均为关键帧），不支持参考帧与分层编码。
/// </remarks>
internal static class Vp8Decoder
{
    #region 常量
    private const Int32 MbSize = 16;

    private const Int32 SubDcPred = 0;
    private const Int32 SubTmPred = 1;
    private const Int32 SubVePred = 2;
    private const Int32 SubHePred = 3;
    private const Int32 SubLdPred = 4;
    private const Int32 SubRdPred = 5;
    private const Int32 SubVrPred = 6;
    private const Int32 SubVlPred = 7;
    private const Int32 SubHdPred = 8;
    private const Int32 SubHuPred = 9;

    private const Int32 IntraDc = 0;
    private const Int32 IntraV = 1;
    private const Int32 IntraH = 2;
    private const Int32 IntraTm = 3;
    private const Int32 IntraB = 4;
    #endregion

    #region 识别
    /// <summary>检查数据是否为 VP8 关键帧位流</summary>
    /// <param name="data">VP8 位流</param>
    /// <returns>是 VP8 关键帧时返回 true</returns>
    public static Boolean IsVp8(ReadOnlySpan<Byte> data) =>
        data.Length >= 10 &&
        (data[0] & 1) == 0 &&
        data[3] == 0x9d && data[4] == 0x01 && data[5] == 0x2a;

    /// <summary>读取 VP8 关键帧尺寸</summary>
    /// <param name="data">VP8 位流</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out Int32 width, out Int32 height)
    {
        width = 0;
        height = 0;
        if (!IsVp8(data)) return false;

        width = (data[6] | data[7] << 8) & 0x3fff;
        height = (data[8] | data[9] << 8) & 0x3fff;

        return width > 0 && height > 0;
    }
    #endregion

    #region 解码入口
    /// <summary>将 VP8 关键帧位流解码为图像帧</summary>
    /// <param name="data">以帧标签开头的 VP8 位流</param>
    /// <returns>解码得到的 RGBA32 帧</returns>
    public static ImageFrame Decode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 10) throw new InvalidDataException("The VP8 frame is truncated.");
        if (data[3] != 0x9d || data[4] != 0x01 || data[5] != 0x2a) throw new InvalidDataException("The VP8 start code is invalid.");

        var tag = data[0] | data[1] << 8 | data[2] << 16;
        if ((tag & 1) != 0) throw new NotSupportedException("Only VP8 key frames are supported.");

        var firstPartitionSize = tag >> 5;
        if (firstPartitionSize <= 0 || 10L + firstPartitionSize > data.Length) throw new InvalidDataException("The VP8 first partition is truncated.");

        var width = (data[6] | data[7] << 8) & 0x3fff;
        var height = (data[8] | data[9] << 8) & 0x3fff;
        if (width <= 0 || height <= 0) throw new InvalidDataException("The VP8 frame size is invalid.");

        var bytes = data.ToArray();
        var header = new Header();
        var mbReader = new BoolDecoder(bytes, 10, firstPartitionSize);
        header.Read(ref mbReader);

        var count = 1 << header.Log2Partitions;
        var partitions = new BoolDecoder[count];
        var position = 10 + firstPartitionSize;
        var remain = bytes.Length - position;
        if (remain < 3 * (count - 1)) throw new InvalidDataException("The VP8 partition table is truncated.");

        var sizes = new Int32[count];
        for (var i = 0; i < count - 1; i++)
        {
            sizes[i] = bytes[position] | bytes[position + 1] << 8 | bytes[position + 2] << 16;
            position += 3;
            remain -= 3;
        }
        var used = 0;
        for (var i = 0; i < count - 1; i++)
        {
            if (sizes[i] < 0 || sizes[i] > remain - used) throw new InvalidDataException("The VP8 partition is truncated.");
            used += sizes[i];
        }
        sizes[count - 1] = remain - used;

        position = 10 + firstPartitionSize + 3 * (count - 1);
        for (var i = 0; i < count; i++)
        {
            partitions[i] = new BoolDecoder(bytes, position, sizes[i]);
            position += sizes[i];
        }

        return new Decoder(header, partitions, mbReader, width, height).Run();
    }
    #endregion

    #region 布尔解码器
    private struct BoolDecoder
    {
        private readonly Byte[] _data;
        private readonly Int32 _end;
        private Int32 _position;
        private UInt32 _value;
        private Int32 _range;
        private Int32 _bitCount;

        public BoolDecoder(Byte[] data, Int32 offset, Int32 length)
        {
            _data = data;
            _position = offset;
            _end = offset + length;
            _bitCount = 0;
            _range = 255;
            _value = (UInt32)(ReadByte() << 8 | ReadByte());
        }

        private Int32 ReadByte() => _position < _end ? _data[_position++] : 0;

        public Int32 ReadBit(Int32 probability)
        {
            var split = 1 + ((_range - 1) * probability >> 8);
            Int32 bit;
            var s = (UInt32)(split << 8);
            if (_value >= s)
            {
                bit = 1;
                _range -= split;
                _value -= s;
            }
            else
            {
                bit = 0;
                _range = split;
            }

            while (_range < 128)
            {
                _value <<= 1;
                _range <<= 1;
                if (++_bitCount == 8)
                {
                    _bitCount = 0;
                    _value |= (UInt32)ReadByte();
                }
            }

            return bit;
        }

        public UInt32 ReadLiteral(Int32 bits)
        {
            var value = 0U;
            for (var i = 0; i < bits; i++) value = value << 1 | (UInt32)ReadBit(128);

            return value;
        }

        public Int32 ReadOptionalSigned(Int32 bits)
        {
            if (ReadBit(128) == 0) return 0;

            var value = (Int32)ReadLiteral(bits);

            return ReadBit(128) != 0 ? -value : value;
        }
    }
    #endregion

    #region 帧头
    private sealed class Header
    {
        public Boolean SegmentationEnabled;
        public Boolean UpdateSegmentMap;
        public Boolean SegmentAbsolute;
        public readonly Int32[] SegmentQuant = new Int32[4];
        public readonly Int32[] SegmentLf = new Int32[4];
        public readonly Byte[] SegmentProbs = [255, 255, 255];

        public Boolean SimpleFilter;
        public Int32 FilterLevel;
        public Int32 Sharpness;
        public Boolean FilterDeltaEnabled;
        public readonly Int32[] RefLfDelta = new Int32[4];
        public readonly Int32[] ModeLfDelta = new Int32[4];

        public Int32 Log2Partitions;
        public Int32 QIndex;
        public Int32 Y1DcDelta;
        public Int32 Y2DcDelta;
        public Int32 Y2AcDelta;
        public Int32 UvDcDelta;
        public Int32 UvAcDelta;

        public Boolean SkipEnabled;
        public Int32 SkipProb;
        public Byte[] CoeffProbs;

        public void Read(ref BoolDecoder br)
        {
            // 关键帧的色彩空间与像素钳制标志：保留位必须为 0
            if (br.ReadBit(128) != 0) throw new NotSupportedException("Reserved VP8 color space is not supported.");
            br.ReadBit(128);

            SegmentationEnabled = br.ReadBit(128) != 0;
            if (SegmentationEnabled)
            {
                UpdateSegmentMap = br.ReadBit(128) != 0;
                if (br.ReadBit(128) != 0)
                {
                    SegmentAbsolute = br.ReadBit(128) != 0;
                    for (var i = 0; i < 4; i++) SegmentQuant[i] = br.ReadOptionalSigned(7);
                    for (var i = 0; i < 4; i++) SegmentLf[i] = br.ReadOptionalSigned(6);
                }
                if (UpdateSegmentMap)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        if (br.ReadBit(128) != 0) SegmentProbs[i] = (Byte)br.ReadLiteral(8);
                    }
                }
            }

            SimpleFilter = br.ReadBit(128) != 0;
            FilterLevel = (Int32)br.ReadLiteral(6);
            Sharpness = (Int32)br.ReadLiteral(3);
            FilterDeltaEnabled = br.ReadBit(128) != 0;
            if (FilterDeltaEnabled && br.ReadBit(128) != 0)
            {
                for (var i = 0; i < 4; i++) RefLfDelta[i] = br.ReadOptionalSigned(6);
                for (var i = 0; i < 4; i++) ModeLfDelta[i] = br.ReadOptionalSigned(6);
            }

            Log2Partitions = (Int32)br.ReadLiteral(2);

            QIndex = (Int32)br.ReadLiteral(7);
            Y1DcDelta = br.ReadOptionalSigned(4);
            Y2DcDelta = br.ReadOptionalSigned(4);
            Y2AcDelta = br.ReadOptionalSigned(4);
            UvDcDelta = br.ReadOptionalSigned(4);
            UvAcDelta = br.ReadOptionalSigned(4);

            // refresh_entropy_probs：关键帧只有这一个参考帧标志
            br.ReadBit(128);

            CoeffProbs = (Byte[])Vp8Tables.DefaultCoeffProbs.Clone();
            var updates = Vp8Tables.CoeffUpdateProbs;
            for (var i = 0; i < updates.Length; i++)
            {
                if (br.ReadBit(updates[i]) != 0) CoeffProbs[i] = (Byte)br.ReadLiteral(8);
            }

            SkipEnabled = br.ReadBit(128) != 0;
            if (SkipEnabled) SkipProb = (Int32)br.ReadLiteral(8);
        }
    }
    #endregion

    #region 解码器
    private sealed class Decoder
    {
        private readonly Header _header;
        private readonly BoolDecoder[] _partitions;
        private BoolDecoder _mbReader;
        private readonly Int32 _width;
        private readonly Int32 _height;
        private readonly Int32 _mbCols;
        private readonly Int32 _mbRows;
        private readonly Plane _y;
        private readonly Plane _u;
        private readonly Plane _v;
        private readonly Byte[] _aboveNz;
        private readonly Byte[] _leftNz = new Byte[9];
        private readonly Byte[] _aboveB;
        private readonly Byte[] _leftB = new Byte[4];
        private readonly Int32[] _modes = new Int32[16];
        private readonly Int32[] _block = new Int32[16];
        private readonly Int32[] _coeff = new Int32[16];
        private readonly Int32[] _tmp = new Int32[16];
        private readonly Int32[] _wht = new Int32[16];
        private readonly Int32[] _a = new Int32[8];
        private readonly Int32[] _l = new Int32[4];
        private readonly Byte[] _nzY = new Byte[16];
        private readonly Byte[] _nzU = new Byte[4];
        private readonly Byte[] _nzV = new Byte[4];
        private readonly Byte[] _mbData;
        private readonly Byte[] _mbModes;
        private readonly Byte[] _mbSegments;
        private Int32 _nzY2;
        private Boolean _anyData;

        public Decoder(Header header, BoolDecoder[] partitions, BoolDecoder mbReader, Int32 width, Int32 height)
        {
            _header = header;
            _partitions = partitions;
            _mbReader = mbReader;
            _width = width;
            _height = height;
            _mbCols = (width + MbSize - 1) / MbSize;
            _mbRows = (height + MbSize - 1) / MbSize;
            _y = new Plane(_mbCols * MbSize, _mbRows * MbSize);
            _u = new Plane(_mbCols * 8, _mbRows * 8);
            _v = new Plane(_mbCols * 8, _mbRows * 8);
            _aboveNz = new Byte[_mbCols * 9];
            _aboveB = new Byte[_mbCols * 4];
            _mbData = new Byte[_mbCols * _mbRows];
            _mbModes = new Byte[_mbCols * _mbRows];
            _mbSegments = new Byte[_mbCols * _mbRows];
        }

        public ImageFrame Run()
        {
            for (var mbY = 0; mbY < _mbRows; mbY++)
            {
                Array.Clear(_leftNz, 0, _leftNz.Length);
                Array.Clear(_leftB, 0, _leftB.Length);
                var partition = mbY & (_partitions.Length - 1);

                for (var mbX = 0; mbX < _mbCols; mbX++)
                {
                    var segment = 0;
                    if (_header.SegmentationEnabled && _header.UpdateSegmentMap) segment = ReadSegmentId(ref _mbReader);
                    var skip = _header.SkipEnabled && _mbReader.ReadBit(_header.SkipProb) != 0;
                    var yMode = ReadYMode(ref _mbReader);
                    if (yMode == IntraB) ReadBModes(mbX);
                    var uvMode = ReadUvMode(ref _mbReader);

                    var index = mbY * _mbCols + mbX;
                    _mbSegments[index] = (Byte)segment;
                    _mbModes[index] = (Byte)yMode;
                    _anyData = false;

                    DecodeMacroblock(ref _partitions[partition], mbX, mbY, yMode, uvMode, skip, segment);

                    _mbData[index] = _anyData ? (Byte)1 : (Byte)0;
                    UpdateContexts(mbX, yMode);
                }
            }

            FilterFrame();

            return ToFrame();
        }

        private Int32 ReadSegmentId(ref BoolDecoder br)
        {
            var probs = _header.SegmentProbs;
            if (br.ReadBit(probs[0]) != 0) return 2 + br.ReadBit(probs[2]);

            return br.ReadBit(probs[1]);
        }

        private static Int32 ReadYMode(ref BoolDecoder br)
        {
            var probs = Vp8Tables.KfYModeProb;
            if (br.ReadBit(probs[0]) == 0) return IntraB;
            if (br.ReadBit(probs[1]) == 0) return br.ReadBit(probs[2]) == 0 ? IntraDc : IntraV;

            return br.ReadBit(probs[3]) == 0 ? IntraH : IntraTm;
        }

        private static Int32 ReadUvMode(ref BoolDecoder br)
        {
            var probs = Vp8Tables.KfUvModeProb;
            if (br.ReadBit(probs[0]) == 0) return IntraDc;
            if (br.ReadBit(probs[1]) == 0) return IntraV;

            return br.ReadBit(probs[2]) == 0 ? IntraH : IntraTm;
        }

        private static Int32 ReadBMode(ref BoolDecoder br, Int32 offset)
        {
            var probs = Vp8Tables.KfBModeProbs;
            if (br.ReadBit(probs[offset]) == 0) return SubDcPred;
            if (br.ReadBit(probs[offset + 1]) == 0) return SubTmPred;
            if (br.ReadBit(probs[offset + 2]) == 0) return SubVePred;
            if (br.ReadBit(probs[offset + 3]) == 0)
            {
                if (br.ReadBit(probs[offset + 4]) == 0) return SubHePred;

                return br.ReadBit(probs[offset + 5]) == 0 ? SubRdPred : SubVrPred;
            }
            if (br.ReadBit(probs[offset + 6]) == 0) return SubLdPred;
            if (br.ReadBit(probs[offset + 7]) == 0) return SubVlPred;

            return br.ReadBit(probs[offset + 8]) == 0 ? SubHdPred : SubHuPred;
        }

        private void ReadBModes(Int32 mbX)
        {
            for (var i = 0; i < 16; i++)
            {
                var row = i >> 2;
                var col = i & 3;
                var above = row == 0 ? _aboveB[mbX * 4 + col] : (Byte)_modes[(row - 1) * 4 + col];
                var left = col == 0 ? _leftB[row] : (Byte)_modes[row * 4 + col - 1];
                _modes[i] = ReadBMode(ref _mbReader, (above * 10 + left) * 9);
            }
        }

        private static Int32 ToBMode(Int32 yMode) => yMode switch
        {
            IntraV => SubVePred,
            IntraH => SubHePred,
            IntraTm => SubTmPred,
            _ => SubDcPred,
        };

        private void UpdateContexts(Int32 mbX, Int32 yMode)
        {
            for (var i = 0; i < 4; i++)
            {
                _aboveNz[mbX * 9 + i] = _nzY[12 + i];
                _leftNz[i] = _nzY[i * 4 + 3];
                _aboveB[mbX * 4 + i] = yMode == IntraB ? (Byte)_modes[12 + i] : (Byte)ToBMode(yMode);
                _leftB[i] = yMode == IntraB ? (Byte)_modes[i * 4 + 3] : (Byte)ToBMode(yMode);
            }
            for (var i = 0; i < 2; i++)
            {
                _aboveNz[mbX * 9 + 4 + i] = _nzU[2 + i];
                _leftNz[4 + i] = _nzU[i * 2 + 1];
                _aboveNz[mbX * 9 + 6 + i] = _nzV[2 + i];
                _leftNz[6 + i] = _nzV[i * 2 + 1];
            }
            if (yMode != IntraB)
            {
                _aboveNz[mbX * 9 + 8] = (Byte)_nzY2;
                _leftNz[8] = (Byte)_nzY2;
            }
        }

        private void DecodeMacroblock(ref BoolDecoder br, Int32 mbX, Int32 mbY, Int32 yMode, Int32 uvMode, Boolean skip, Int32 segment)
        {
            var q = GetFactors(segment);
            var x = mbX * MbSize;
            var y = mbY * MbSize;
            var ux = mbX * 8;
            var uy = mbY * 8;
            var bPred = yMode == IntraB;

            Array.Clear(_nzY, 0, _nzY.Length);
            Array.Clear(_nzU, 0, _nzU.Length);
            Array.Clear(_nzV, 0, _nzV.Length);

            if (!bPred) Predict16x16(_y, x, y, yMode);
            PredictChroma(_u, ux, uy, uvMode);
            PredictChroma(_v, ux, uy, uvMode);

            if (skip)
            {
                if (!bPred) _nzY2 = 0;
                else
                {
                    for (var i = 0; i < 16; i++)
                    {
                        var row = i >> 2;
                        var col = i & 3;
                        Predict4x4(_y, x + col * 4, y + row * 4, x, y, _modes[i]);
                    }
                }

                return;
            }

            if (!bPred)
            {
                _nzY2 = DecodeBlock(ref br, 1, 0, _aboveNz[mbX * 9 + 8], _leftNz[8]) ? 1 : 0;
                DequantizeY2(q);
            }

            for (var i = 0; i < 16; i++)
            {
                var row = i >> 2;
                var col = i & 3;
                var above = row == 0 ? _aboveNz[mbX * 9 + col] : _nzY[(row - 1) * 4 + col];
                var left = col == 0 ? _leftNz[row] : _nzY[row * 4 + col - 1];
                var nz = DecodeBlock(ref br, bPred ? 3 : 0, bPred ? 0 : 1, above, left);
                _nzY[i] = nz ? (Byte)1 : (Byte)0;

                if (bPred) Predict4x4(_y, x + col * 4, y + row * 4, x, y, _modes[i]);
                BuildY1Coefficients(q, i, !bPred);
                IdctAdd(_y, x + col * 4, y + row * 4, _coeff);
            }

            for (var plane = 0; plane < 2; plane++)
            {
                var dst = plane == 0 ? _u : _v;
                var nz = plane == 0 ? _nzU : _nzV;
                for (var i = 0; i < 4; i++)
                {
                    var row = i >> 1;
                    var col = i & 1;
                    var above = row == 0 ? _aboveNz[mbX * 9 + (plane == 0 ? 4 : 6) + col] : nz[(row - 1) * 2 + col];
                    var left = col == 0 ? _leftNz[(plane == 0 ? 4 : 6) + row] : nz[row * 2 + col - 1];
                    var has = DecodeBlock(ref br, 2, 0, above, left);
                    nz[i] = has ? (Byte)1 : (Byte)0;

                    BuildChromaCoefficients(q);
                    IdctAdd(dst, ux + col * 4, uy + row * 4, _coeff);
                }
            }
        }

        private Boolean DecodeBlock(ref BoolDecoder br, Int32 type, Int32 first, Int32 above, Int32 left)
        {
            Array.Clear(_block, 0, _block.Length);

            var probs = _header.CoeffProbs;
            var ctx = above + left;
            var hasValue = false;
            var lastZero = false;
            var c = first;

            while (c < 16)
            {
                var band = Vp8Tables.CoeffBands[c];
                var p = ((type * 8 + band) * 3 + ctx) * 11;
                Int32 token;
                if (lastZero)
                {
                    token = ReadToken(ref br, probs, p);
                }
                else
                {
                    if (br.ReadBit(probs[p]) == 0) break;
                    token = ReadToken(ref br, probs, p);
                }
                _anyData = true;

                if (token == 1)
                {
                    ctx = 0;
                    lastZero = true;
                    c++;
                    continue;
                }

                var value = ReadTokenValue(ref br, token);
                if (br.ReadBit(128) != 0) value = -value;
                _block[Vp8Tables.Zigzag[c]] = value;

                hasValue = true;
                lastZero = false;
                ctx = value == 1 || value == -1 ? 1 : 2;
                c++;
            }

            return hasValue;
        }

        private static Int32 ReadToken(ref BoolDecoder br, Byte[] probs, Int32 p)
        {
            if (br.ReadBit(probs[p + 1]) == 0) return 1;
            if (br.ReadBit(probs[p + 2]) == 0) return 2;
            if (br.ReadBit(probs[p + 3]) == 0)
            {
                if (br.ReadBit(probs[p + 4]) == 0) return 3;

                return 4 + br.ReadBit(probs[p + 5]);
            }
            if (br.ReadBit(probs[p + 6]) == 0) return br.ReadBit(probs[p + 7]) == 0 ? 6 : 7;
            if (br.ReadBit(probs[p + 8]) == 0) return br.ReadBit(probs[p + 9]) == 0 ? 8 : 9;

            return br.ReadBit(probs[p + 10]) == 0 ? 10 : 11;
        }

        private static Int32 ReadTokenValue(ref BoolDecoder br, Int32 token) => token switch
        {
            2 => 1,
            3 => 2,
            4 => 3,
            5 => 4,
            6 => 5 + br.ReadBit(159),
            7 => 7 + (br.ReadBit(165) << 1) + br.ReadBit(145),
            8 => 11 + ReadExtra(ref br, Vp8Tables.CatProbs[2]),
            9 => 19 + ReadExtra(ref br, Vp8Tables.CatProbs[3]),
            10 => 35 + ReadExtra(ref br, Vp8Tables.CatProbs[4]),
            _ => 67 + ReadExtra(ref br, Vp8Tables.CatProbs[5]),
        };

        private static Int32 ReadExtra(ref BoolDecoder br, Byte[] probs)
        {
            var value = 0;
            foreach (var prob in probs) value = value << 1 | br.ReadBit(prob);

            return value;
        }

        private void DequantizeY2(DequantFactors q)
        {
            for (var i = 0; i < 16; i++) _coeff[i] = _block[i] * (i == 0 ? q.Y2Dc : q.Y2Ac);

            InverseWht(_coeff, _wht);
        }

        private void BuildY1Coefficients(DequantFactors q, Int32 index, Boolean hasY2)
        {
            Array.Clear(_coeff, 0, _coeff.Length);

            if (hasY2) _coeff[0] = _wht[index];
            for (var i = hasY2 ? 1 : 0; i < 16; i++) _coeff[i] = _block[i] * (i == 0 ? q.Y1Dc : q.Y1Ac);
        }

        private void BuildChromaCoefficients(DequantFactors q)
        {
            for (var i = 0; i < 16; i++) _coeff[i] = _block[i] * (i == 0 ? q.UvDc : q.UvAc);
        }

        private DequantFactors GetFactors(Int32 segment)
        {
            var q = _header.QIndex;
            if (_header.SegmentationEnabled)
                q = _header.SegmentAbsolute ? _header.SegmentQuant[segment] : q + _header.SegmentQuant[segment];

            return new DequantFactors
            {
                Y1Dc = DcQ(q + _header.Y1DcDelta),
                Y1Ac = AcQ(q),
                Y2Dc = DcQ(q + _header.Y2DcDelta) * 2,
                Y2Ac = Math.Max(8, AcQ(q + _header.Y2AcDelta) * 155 / 100),
                UvDc = Math.Min(132, DcQ(q + _header.UvDcDelta)),
                UvAc = AcQ(q + _header.UvAcDelta),
            };
        }

        private static Int32 DcQ(Int32 q) => Vp8Tables.DcQLookup[q < 0 ? 0 : q > 127 ? 127 : q];

        private static Int32 AcQ(Int32 q) => Vp8Tables.AcQLookup[q < 0 ? 0 : q > 127 ? 127 : q];

        #region 帧内预测
        private static void Fill(Plane p, Int32 x, Int32 y, Int32 width, Int32 height, Int32 value)
        {
            for (var row = 0; row < height; row++)
            {
                var offset = (y + row) * p.Stride + x;
                for (var col = 0; col < width; col++) p.Data[offset + col] = (Byte)value;
            }
        }

        private static Int32 Clamp255(Int32 value) => value < 0 ? 0 : value > 255 ? 255 : value;

        private static void Predict16x16(Plane p, Int32 x, Int32 y, Int32 mode)
        {
            if (mode == IntraDc)
            {
                if (x == 0 && y == 0)
                {
                    Fill(p, x, y, 16, 16, 128);
                    return;
                }

                var sum = 0;
                var shift = 4;
                if (y == 0)
                {
                    for (var i = 0; i < 16; i++) sum += p.Get(x - 1, y + i);
                }
                else if (x == 0)
                {
                    for (var i = 0; i < 16; i++) sum += p.Get(x + i, y - 1);
                }
                else
                {
                    for (var i = 0; i < 16; i++) sum += p.Get(x - 1, y + i) + p.Get(x + i, y - 1);
                    shift = 5;
                }

                Fill(p, x, y, 16, 16, (sum + (1 << (shift - 1))) >> shift);
                return;
            }

            if (mode == IntraV)
            {
                for (var row = 0; row < 16; row++)
                {
                    for (var col = 0; col < 16; col++) p.Set(x + col, y + row, p.Get(x + col, y - 1));
                }
                return;
            }

            if (mode == IntraH)
            {
                for (var row = 0; row < 16; row++)
                {
                    var value = p.Get(x - 1, y + row);
                    for (var col = 0; col < 16; col++) p.Set(x + col, y + row, value);
                }
                return;
            }

            var topLeft = p.Get(x - 1, y - 1);
            for (var row = 0; row < 16; row++)
            {
                var left = p.Get(x - 1, y + row);
                for (var col = 0; col < 16; col++) p.Set(x + col, y + row, Clamp255(left + p.Get(x + col, y - 1) - topLeft));
            }
        }

        private static void PredictChroma(Plane p, Int32 x, Int32 y, Int32 mode)
        {
            if (mode == IntraDc)
            {
                if (x == 0 && y == 0)
                {
                    Fill(p, x, y, 8, 8, 128);
                    return;
                }

                var sum = 0;
                var shift = 3;
                if (y == 0)
                {
                    for (var i = 0; i < 8; i++) sum += p.Get(x - 1, y + i);
                }
                else if (x == 0)
                {
                    for (var i = 0; i < 8; i++) sum += p.Get(x + i, y - 1);
                }
                else
                {
                    for (var i = 0; i < 8; i++) sum += p.Get(x - 1, y + i) + p.Get(x + i, y - 1);
                    shift = 4;
                }

                Fill(p, x, y, 8, 8, (sum + (1 << (shift - 1))) >> shift);
                return;
            }

            if (mode == IntraV)
            {
                for (var row = 0; row < 8; row++)
                {
                    for (var col = 0; col < 8; col++) p.Set(x + col, y + row, p.Get(x + col, y - 1));
                }
                return;
            }

            if (mode == IntraH)
            {
                for (var row = 0; row < 8; row++)
                {
                    var value = p.Get(x - 1, y + row);
                    for (var col = 0; col < 8; col++) p.Set(x + col, y + row, value);
                }
                return;
            }

            var topLeft = p.Get(x - 1, y - 1);
            for (var row = 0; row < 8; row++)
            {
                var left = p.Get(x - 1, y + row);
                for (var col = 0; col < 8; col++) p.Set(x + col, y + row, Clamp255(left + p.Get(x + col, y - 1) - topLeft));
            }
        }

        private static Int32 Avg3(Int32 x, Int32 y, Int32 z) => (x + y * 2 + z + 2) >> 2;

        private static Int32 Avg2(Int32 x, Int32 y) => (x + y + 1) >> 1;

        private void Predict4x4(Plane p, Int32 x, Int32 y, Int32 mbX, Int32 mbY, Int32 mode)
        {
            var a = _a;
            var l = _l;
            for (var i = 0; i < 4; i++) a[i] = p.Get(x + i, y - 1);
            // 右边缘子块的上右像素固定取宏块上方一行，避免使用尚未重建的右侧宏块
            if (x == mbX + 12)
            {
                for (var i = 4; i < 8; i++) a[i] = p.Get(mbX + 16 + i - 4, mbY - 1);
            }
            else
            {
                for (var i = 4; i < 8; i++) a[i] = p.Get(x + i, y - 1);
            }
            for (var i = 0; i < 4; i++) l[i] = p.Get(x - 1, y + i);
            var pl = p.Get(x - 1, y - 1);

            switch (mode)
            {
                case SubDcPred:
                    {
                        var sum = 4;
                        for (var i = 0; i < 4; i++) sum += a[i] + l[i];
                        Fill(p, x, y, 4, 4, sum >> 3);
                        break;
                    }
                case SubTmPred:
                    for (var row = 0; row < 4; row++)
                    {
                        for (var col = 0; col < 4; col++) p.Set(x + col, y + row, Clamp255(l[row] + a[col] - pl));
                    }
                    break;
                case SubVePred:
                    for (var col = 0; col < 4; col++)
                    {
                        var value = Avg3(col == 0 ? pl : a[col - 1], a[col], a[col + 1]);
                        for (var row = 0; row < 4; row++) p.Set(x + col, y + row, value);
                    }
                    break;
                case SubHePred:
                    for (var row = 0; row < 4; row++)
                    {
                        var value = row == 3 ? Avg3(l[2], l[3], l[3]) : Avg3(row == 0 ? pl : l[row - 1], l[row], l[row + 1]);
                        for (var col = 0; col < 4; col++) p.Set(x + col, y + row, value);
                    }
                    break;
                case SubLdPred:
                    p.Set(x, y, Avg3(a[0], a[1], a[2]));
                    p.Set(x + 1, y, Avg3(a[1], a[2], a[3]));
                    p.Set(x, y + 1, p.Get(x + 1, y));
                    p.Set(x + 2, y, Avg3(a[2], a[3], a[4]));
                    p.Set(x + 1, y + 1, p.Get(x + 2, y));
                    p.Set(x, y + 2, p.Get(x + 2, y));
                    p.Set(x + 3, y, Avg3(a[3], a[4], a[5]));
                    p.Set(x + 2, y + 1, p.Get(x + 3, y));
                    p.Set(x + 1, y + 2, p.Get(x + 3, y));
                    p.Set(x, y + 3, p.Get(x + 3, y));
                    p.Set(x + 3, y + 1, Avg3(a[4], a[5], a[6]));
                    p.Set(x + 2, y + 2, p.Get(x + 3, y + 1));
                    p.Set(x + 1, y + 3, p.Get(x + 3, y + 1));
                    p.Set(x + 3, y + 2, Avg3(a[5], a[6], a[7]));
                    p.Set(x + 2, y + 3, p.Get(x + 3, y + 2));
                    p.Set(x + 3, y + 3, Avg3(a[6], a[7], a[7]));
                    break;
                case SubRdPred:
                    {
                        var e0 = l[3];
                        var e1 = l[2];
                        var e2 = l[1];
                        var e3 = l[0];
                        p.Set(x, y + 3, Avg3(e0, e1, e2));
                        p.Set(x + 1, y + 3, Avg3(e1, e2, e3));
                        p.Set(x, y + 2, p.Get(x + 1, y + 3));
                        p.Set(x + 2, y + 3, Avg3(e2, e3, pl));
                        p.Set(x + 1, y + 2, p.Get(x + 2, y + 3));
                        p.Set(x, y + 1, p.Get(x + 2, y + 3));
                        p.Set(x + 3, y + 3, Avg3(e3, pl, a[0]));
                        p.Set(x + 2, y + 2, p.Get(x + 3, y + 3));
                        p.Set(x + 1, y + 1, p.Get(x + 3, y + 3));
                        p.Set(x, y, p.Get(x + 3, y + 3));
                        p.Set(x + 3, y + 2, Avg3(pl, a[0], a[1]));
                        p.Set(x + 2, y + 1, p.Get(x + 3, y + 2));
                        p.Set(x + 1, y, p.Get(x + 3, y + 2));
                        p.Set(x + 3, y + 1, Avg3(a[0], a[1], a[2]));
                        p.Set(x + 2, y, p.Get(x + 3, y + 1));
                        p.Set(x + 3, y, Avg3(a[1], a[2], a[3]));
                        break;
                    }
                case SubVrPred:
                    {
                        var e0 = l[3];
                        var e1 = l[2];
                        var e2 = l[1];
                        var e3 = l[0];
                        p.Set(x, y + 3, Avg3(e1, e2, e3));
                        p.Set(x, y + 2, Avg3(e2, e3, pl));
                        p.Set(x + 1, y + 3, Avg3(e3, pl, a[0]));
                        p.Set(x, y + 1, p.Get(x + 1, y + 3));
                        p.Set(x + 1, y + 2, Avg2(pl, a[0]));
                        p.Set(x, y, p.Get(x + 1, y + 2));
                        p.Set(x + 2, y + 3, Avg3(pl, a[0], a[1]));
                        p.Set(x + 1, y + 1, p.Get(x + 2, y + 3));
                        p.Set(x + 2, y + 2, Avg2(a[0], a[1]));
                        p.Set(x + 1, y, p.Get(x + 2, y + 2));
                        p.Set(x + 3, y + 3, Avg3(a[0], a[1], a[2]));
                        p.Set(x + 2, y + 1, p.Get(x + 3, y + 3));
                        p.Set(x + 3, y + 2, Avg2(a[1], a[2]));
                        p.Set(x + 2, y, p.Get(x + 3, y + 2));
                        p.Set(x + 3, y + 1, Avg3(a[1], a[2], a[3]));
                        p.Set(x + 3, y, Avg2(a[2], a[3]));
                        break;
                    }
                case SubVlPred:
                    p.Set(x, y, Avg2(a[0], a[1]));
                    p.Set(x, y + 1, Avg3(a[0], a[1], a[2]));
                    p.Set(x + 1, y, Avg2(a[1], a[2]));
                    p.Set(x, y + 2, p.Get(x + 1, y));
                    p.Set(x + 1, y + 1, Avg3(a[1], a[2], a[3]));
                    p.Set(x, y + 3, p.Get(x + 1, y + 1));
                    p.Set(x + 2, y, Avg2(a[2], a[3]));
                    p.Set(x + 1, y + 2, p.Get(x + 2, y));
                    p.Set(x + 2, y + 1, Avg3(a[2], a[3], a[4]));
                    p.Set(x + 1, y + 3, p.Get(x + 2, y + 1));
                    p.Set(x + 3, y, Avg2(a[3], a[4]));
                    p.Set(x + 2, y + 2, p.Get(x + 3, y));
                    p.Set(x + 3, y + 1, Avg3(a[3], a[4], a[5]));
                    p.Set(x + 2, y + 3, p.Get(x + 3, y + 1));
                    p.Set(x + 3, y + 2, Avg3(a[4], a[5], a[6]));
                    p.Set(x + 3, y + 3, Avg3(a[5], a[6], a[7]));
                    break;
                case SubHdPred:
                    {
                        var e0 = l[3];
                        var e1 = l[2];
                        var e2 = l[1];
                        var e3 = l[0];
                        p.Set(x, y + 3, Avg2(e0, e1));
                        p.Set(x + 1, y + 3, Avg3(e0, e1, e2));
                        p.Set(x, y + 2, Avg2(e1, e2));
                        p.Set(x + 2, y + 3, p.Get(x, y + 2));
                        p.Set(x + 1, y + 2, Avg3(e1, e2, e3));
                        p.Set(x + 3, y + 3, p.Get(x + 1, y + 2));
                        p.Set(x + 2, y + 2, Avg2(e2, e3));
                        p.Set(x, y + 1, p.Get(x + 2, y + 2));
                        p.Set(x + 3, y + 2, Avg3(e2, e3, pl));
                        p.Set(x + 1, y + 1, p.Get(x + 3, y + 2));
                        p.Set(x + 2, y + 1, Avg2(e3, pl));
                        p.Set(x, y, p.Get(x + 2, y + 1));
                        p.Set(x + 3, y + 1, Avg3(e3, pl, a[0]));
                        p.Set(x + 1, y, p.Get(x + 3, y + 1));
                        p.Set(x + 2, y, Avg3(pl, a[0], a[1]));
                        p.Set(x + 3, y, Avg3(a[0], a[1], a[2]));
                        break;
                    }
                case SubHuPred:
                    p.Set(x, y, Avg2(l[0], l[1]));
                    p.Set(x + 1, y, Avg3(l[0], l[1], l[2]));
                    p.Set(x + 2, y, Avg2(l[1], l[2]));
                    p.Set(x, y + 1, p.Get(x + 2, y));
                    p.Set(x + 3, y, Avg3(l[1], l[2], l[3]));
                    p.Set(x + 1, y + 1, p.Get(x + 3, y));
                    p.Set(x + 2, y + 1, Avg2(l[2], l[3]));
                    p.Set(x, y + 2, p.Get(x + 2, y + 1));
                    p.Set(x + 3, y + 1, Avg3(l[2], l[3], l[3]));
                    p.Set(x + 1, y + 2, p.Get(x + 3, y + 1));
                    p.Set(x + 2, y + 2, l[3]);
                    p.Set(x + 3, y + 2, l[3]);
                    p.Set(x, y + 3, l[3]);
                    p.Set(x + 1, y + 3, l[3]);
                    p.Set(x + 2, y + 3, l[3]);
                    p.Set(x + 3, y + 3, l[3]);
                    break;
                default:
                    Fill(p, x, y, 4, 4, 128);
                    break;
            }
        }

        #endregion

        #region 反变换
        private static void InverseWht(Int32[] input, Int32[] output)
        {
            for (var i = 0; i < 4; i++)
            {
                var a1 = input[i] + input[i + 12];
                var b1 = input[i + 4] + input[i + 8];
                var c1 = input[i + 4] - input[i + 8];
                var d1 = input[i] - input[i + 12];

                output[i] = a1 + b1;
                output[i + 4] = c1 + d1;
                output[i + 8] = a1 - b1;
                output[i + 12] = d1 - c1;
            }

            for (var i = 0; i < 4; i++)
            {
                var o = i * 4;
                var a1 = output[o] + output[o + 3];
                var b1 = output[o + 1] + output[o + 2];
                var c1 = output[o + 1] - output[o + 2];
                var d1 = output[o] - output[o + 3];

                var a2 = a1 + b1;
                var b2 = c1 + d1;
                var c2 = a1 - b1;
                var d2 = d1 - c1;

                output[o] = (a2 + 3) >> 3;
                output[o + 1] = (b2 + 3) >> 3;
                output[o + 2] = (c2 + 3) >> 3;
                output[o + 3] = (d2 + 3) >> 3;
            }
        }

        private void IdctAdd(Plane p, Int32 x, Int32 y, Int32[] input)
        {
            var onlyDc = true;
            for (var i = 1; i < 16; i++)
            {
                if (input[i] != 0)
                {
                    onlyDc = false;
                    break;
                }
            }

            if (onlyDc)
            {
                var dc = (input[0] + 4) >> 3;
                for (var row = 0; row < 4; row++)
                {
                    for (var col = 0; col < 4; col++) p.Set(x + col, y + row, Clamp255(p.Get(x + col, y + row) + dc));
                }

                return;
            }

            for (var i = 0; i < 4; i++)
            {
                var a1 = input[i] + input[i + 8];
                var b1 = input[i] - input[i + 8];
                var temp1 = input[i + 4] * 35468 >> 16;
                var temp2 = input[i + 12] + (input[i + 12] * 20091 >> 16);
                var c1 = temp1 - temp2;
                temp1 = input[i + 4] + (input[i + 4] * 20091 >> 16);
                temp2 = input[i + 12] * 35468 >> 16;
                var d1 = temp1 + temp2;

                _tmp[i] = a1 + d1;
                _tmp[i + 4] = b1 + c1;
                _tmp[i + 8] = b1 - c1;
                _tmp[i + 12] = a1 - d1;
            }

            for (var i = 0; i < 4; i++)
            {
                var o = i * 4;
                var a1 = _tmp[o] + _tmp[o + 2];
                var b1 = _tmp[o] - _tmp[o + 2];
                var temp1 = _tmp[o + 1] * 35468 >> 16;
                var temp2 = _tmp[o + 3] + (_tmp[o + 3] * 20091 >> 16);
                var c1 = temp1 - temp2;
                temp1 = _tmp[o + 1] + (_tmp[o + 1] * 20091 >> 16);
                temp2 = _tmp[o + 3] * 35468 >> 16;
                var d1 = temp1 + temp2;

                var v0 = Clamp255(p.Get(x, y + i) + ((a1 + d1 + 4) >> 3));
                var v1 = Clamp255(p.Get(x + 1, y + i) + ((b1 + c1 + 4) >> 3));
                var v2 = Clamp255(p.Get(x + 2, y + i) + ((b1 - c1 + 4) >> 3));
                var v3 = Clamp255(p.Get(x + 3, y + i) + ((a1 - d1 + 4) >> 3));
                p.Set(x, y + i, v0);
                p.Set(x + 1, y + i, v1);
                p.Set(x + 2, y + i, v2);
                p.Set(x + 3, y + i, v3);
            }
        }
        #endregion

        #region 环路滤波
        private Int32 ComputeFilterLevel(Int32 index)
        {
            var level = _header.FilterLevel;
            if (_header.SegmentationEnabled)
                level = _header.SegmentAbsolute ? _header.SegmentLf[_mbSegments[index]] : level + _header.SegmentLf[_mbSegments[index]];

            if (_header.FilterDeltaEnabled)
            {
                level += _header.RefLfDelta[0];
                if (_mbModes[index] == IntraB) level += _header.ModeLfDelta[0];
            }

            return level < 0 ? 0 : level > 63 ? 63 : level;
        }

        private void FilterFrame()
        {
            for (var mbY = 0; mbY < _mbRows; mbY++)
            {
                for (var mbX = 0; mbX < _mbCols; mbX++)
                {
                    var index = mbY * _mbCols + mbX;
                    var level = ComputeFilterLevel(index);
                    if (level <= 0) continue;

                    var interior = level;
                    var sharpness = _header.Sharpness;
                    if (sharpness != 0)
                    {
                        interior >>= sharpness > 4 ? 2 : 1;
                        if (interior > 9 - sharpness) interior = 9 - sharpness;
                    }
                    if (interior < 1) interior = 1;

                    var hev = level >= 40 ? 2 : level >= 15 ? 1 : 0;
                    var filterSub = _mbData[index] != 0 || _mbModes[index] == IntraB;
                    var x = mbX * 16;
                    var y = mbY * 16;
                    var ux = mbX * 8;
                    var uy = mbY * 8;

                    if (_header.SimpleFilter)
                    {
                        if (mbX > 0) FilterSimpleVertical(_y, x, y, level + 2, interior, 16);
                        if (filterSub)
                        {
                            FilterSimpleVertical(_y, x + 4, y, level, interior, 16);
                            FilterSimpleVertical(_y, x + 8, y, level, interior, 16);
                            FilterSimpleVertical(_y, x + 12, y, level, interior, 16);
                        }
                        if (mbY > 0) FilterSimpleHorizontal(_y, x, y, level + 2, interior, 16);
                        if (filterSub)
                        {
                            FilterSimpleHorizontal(_y, x, y + 4, level, interior, 16);
                            FilterSimpleHorizontal(_y, x, y + 8, level, interior, 16);
                            FilterSimpleHorizontal(_y, x, y + 12, level, interior, 16);
                        }
                        continue;
                    }

                    if (mbX > 0)
                    {
                        FilterMbVertical(_y, x, y, level + 2, interior, hev, 16);
                        FilterMbVertical(_u, ux, uy, level + 2, interior, hev, 8);
                        FilterMbVertical(_v, ux, uy, level + 2, interior, hev, 8);
                    }
                    if (filterSub)
                    {
                        FilterSubVertical(_y, x + 4, y, level, interior, hev, 16);
                        FilterSubVertical(_y, x + 8, y, level, interior, hev, 16);
                        FilterSubVertical(_y, x + 12, y, level, interior, hev, 16);
                        FilterSubVertical(_u, ux + 4, uy, level, interior, hev, 8);
                        FilterSubVertical(_v, ux + 4, uy, level, interior, hev, 8);
                    }
                    if (mbY > 0)
                    {
                        FilterMbHorizontal(_y, x, y, level + 2, interior, hev, 16);
                        FilterMbHorizontal(_u, ux, uy, level + 2, interior, hev, 8);
                        FilterMbHorizontal(_v, ux, uy, level + 2, interior, hev, 8);
                    }
                    if (filterSub)
                    {
                        FilterSubHorizontal(_y, x, y + 4, level, interior, hev, 16);
                        FilterSubHorizontal(_y, x, y + 8, level, interior, hev, 16);
                        FilterSubHorizontal(_y, x, y + 12, level, interior, hev, 16);
                        FilterSubHorizontal(_u, ux, uy + 4, level, interior, hev, 8);
                        FilterSubHorizontal(_v, ux, uy + 4, level, interior, hev, 8);
                    }
                }
            }
        }

        private static Int32 ClampI8(Int32 value) => value < -128 ? -128 : value < 128 ? value : 127;

        private static Byte ToUnsigned(Int32 value) => (Byte)(ClampI8(value) + 128);

        private static Boolean NormalThreshold(Int32 p3, Int32 p2, Int32 p1, Int32 p0, Int32 q0, Int32 q1, Int32 q2, Int32 q3, Int32 edge, Int32 interior)
        {
            if (Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > edge) return false;

            return Math.Abs(p3 - p2) <= interior && Math.Abs(p2 - p1) <= interior && Math.Abs(p1 - p0) <= interior &&
                   Math.Abs(q3 - q2) <= interior && Math.Abs(q2 - q1) <= interior && Math.Abs(q1 - q0) <= interior;
        }

        private static Boolean HighEdgeVariance(Int32 p1, Int32 p0, Int32 q0, Int32 q1, Int32 threshold) =>
            Math.Abs(p1 - p0) > threshold || Math.Abs(q1 - q0) > threshold;

        private static void CommonAdjust(Int32 useOuter, ref Int32 p1, ref Int32 p0, ref Int32 q0, ref Int32 q1)
        {
            var sp1 = p1 - 128;
            var sp0 = p0 - 128;
            var sq0 = q0 - 128;
            var sq1 = q1 - 128;

            var a = ClampI8((useOuter != 0 ? ClampI8(sp1 - sq1) : 0) + 3 * (sq0 - sp0));
            var b = ClampI8(a + 3) >> 3;
            var f1 = ClampI8(a + 4) >> 3;

            q0 = ToUnsigned(sq0 - f1);
            p0 = ToUnsigned(sp0 + b);

            if (useOuter == 0)
            {
                var c = (f1 + 1) >> 1;
                p1 = ToUnsigned(sp1 + c);
                q1 = ToUnsigned(sq1 - c);
            }
        }

        private static void MbAdjust(ref Int32 p2, ref Int32 p1, ref Int32 p0, ref Int32 q0, ref Int32 q1, ref Int32 q2)
        {
            var sp2 = p2 - 128;
            var sp1 = p1 - 128;
            var sp0 = p0 - 128;
            var sq0 = q0 - 128;
            var sq1 = q1 - 128;
            var sq2 = q2 - 128;

            var w = ClampI8(ClampI8(sp1 - sq1) + 3 * (sq0 - sp0));

            var a = 27 * w + 63 >> 7;
            p0 = ToUnsigned(sp0 + a);
            q0 = ToUnsigned(sq0 - a);

            a = 18 * w + 63 >> 7;
            p1 = ToUnsigned(sp1 + a);
            q1 = ToUnsigned(sq1 - a);

            a = 9 * w + 63 >> 7;
            p2 = ToUnsigned(sp2 + a);
            q2 = ToUnsigned(sq2 - a);
        }

        private static void FilterMbVertical(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 hev, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = (y + i) * stride + x;
                var p3 = p.Data[offset - 4];
                var p2 = p.Data[offset - 3];
                var p1 = p.Data[offset - 2];
                var p0 = p.Data[offset - 1];
                var q0 = p.Data[offset];
                var q1 = p.Data[offset + 1];
                var q2 = p.Data[offset + 2];
                var q3 = p.Data[offset + 3];

                if (!NormalThreshold(p3, p2, p1, p0, q0, q1, q2, q3, threshold, interior)) continue;

                var ip2 = (Int32)p2;
                var ip1 = (Int32)p1;
                var ip0 = (Int32)p0;
                var iq0 = (Int32)q0;
                var iq1 = (Int32)q1;
                var iq2 = (Int32)q2;
                if (HighEdgeVariance(p1, p0, q0, q1, hev))
                    CommonAdjust(1, ref ip1, ref ip0, ref iq0, ref iq1);
                else
                    MbAdjust(ref ip2, ref ip1, ref ip0, ref iq0, ref iq1, ref iq2);

                p.Data[offset - 3] = (Byte)ip2;
                p.Data[offset - 2] = (Byte)ip1;
                p.Data[offset - 1] = (Byte)ip0;
                p.Data[offset] = (Byte)iq0;
                p.Data[offset + 1] = (Byte)iq1;
                p.Data[offset + 2] = (Byte)iq2;
            }
        }

        private static void FilterSubVertical(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 hev, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = (y + i) * stride + x;
                var p3 = p.Data[offset - 4];
                var p2 = p.Data[offset - 3];
                var p1 = p.Data[offset - 2];
                var p0 = p.Data[offset - 1];
                var q0 = p.Data[offset];
                var q1 = p.Data[offset + 1];
                var q2 = p.Data[offset + 2];
                var q3 = p.Data[offset + 3];

                if (!NormalThreshold(p3, p2, p1, p0, q0, q1, q2, q3, threshold, interior)) continue;

                var ip1 = (Int32)p1;
                var ip0 = (Int32)p0;
                var iq0 = (Int32)q0;
                var iq1 = (Int32)q1;
                CommonAdjust(HighEdgeVariance(p1, p0, q0, q1, hev) ? 1 : 0, ref ip1, ref ip0, ref iq0, ref iq1);

                p.Data[offset - 2] = (Byte)ip1;
                p.Data[offset - 1] = (Byte)ip0;
                p.Data[offset] = (Byte)iq0;
                p.Data[offset + 1] = (Byte)iq1;
            }
        }

        private static void FilterSimpleVertical(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = (y + i) * stride + x;
                var p1 = (Int32)p.Data[offset - 2];
                var p0 = (Int32)p.Data[offset - 1];
                var q0 = (Int32)p.Data[offset];
                var q1 = (Int32)p.Data[offset + 1];

                if (Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > threshold) continue;

                CommonAdjust(1, ref p1, ref p0, ref q0, ref q1);
                p.Data[offset - 1] = (Byte)p0;
                p.Data[offset] = (Byte)q0;
            }
        }

        private static void FilterMbHorizontal(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 hev, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = y * stride + x + i;
                var p3 = p.Data[offset - 4 * stride];
                var p2 = p.Data[offset - 3 * stride];
                var p1 = p.Data[offset - 2 * stride];
                var p0 = p.Data[offset - stride];
                var q0 = p.Data[offset];
                var q1 = p.Data[offset + stride];
                var q2 = p.Data[offset + 2 * stride];
                var q3 = p.Data[offset + 3 * stride];

                if (!NormalThreshold(p3, p2, p1, p0, q0, q1, q2, q3, threshold, interior)) continue;

                var ip2 = (Int32)p2;
                var ip1 = (Int32)p1;
                var ip0 = (Int32)p0;
                var iq0 = (Int32)q0;
                var iq1 = (Int32)q1;
                var iq2 = (Int32)q2;
                if (HighEdgeVariance(p1, p0, q0, q1, hev))
                    CommonAdjust(1, ref ip1, ref ip0, ref iq0, ref iq1);
                else
                    MbAdjust(ref ip2, ref ip1, ref ip0, ref iq0, ref iq1, ref iq2);

                p.Data[offset - 3 * stride] = (Byte)ip2;
                p.Data[offset - 2 * stride] = (Byte)ip1;
                p.Data[offset - stride] = (Byte)ip0;
                p.Data[offset] = (Byte)iq0;
                p.Data[offset + stride] = (Byte)iq1;
                p.Data[offset + 2 * stride] = (Byte)iq2;
            }
        }

        private static void FilterSubHorizontal(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 hev, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = y * stride + x + i;
                var p3 = p.Data[offset - 4 * stride];
                var p2 = p.Data[offset - 3 * stride];
                var p1 = p.Data[offset - 2 * stride];
                var p0 = p.Data[offset - stride];
                var q0 = p.Data[offset];
                var q1 = p.Data[offset + stride];
                var q2 = p.Data[offset + 2 * stride];
                var q3 = p.Data[offset + 3 * stride];

                if (!NormalThreshold(p3, p2, p1, p0, q0, q1, q2, q3, threshold, interior)) continue;

                var ip1 = (Int32)p1;
                var ip0 = (Int32)p0;
                var iq0 = (Int32)q0;
                var iq1 = (Int32)q1;
                CommonAdjust(HighEdgeVariance(p1, p0, q0, q1, hev) ? 1 : 0, ref ip1, ref ip0, ref iq0, ref iq1);

                p.Data[offset - 2 * stride] = (Byte)ip1;
                p.Data[offset - stride] = (Byte)ip0;
                p.Data[offset] = (Byte)iq0;
                p.Data[offset + stride] = (Byte)iq1;
            }
        }

        private static void FilterSimpleHorizontal(Plane p, Int32 x, Int32 y, Int32 edge, Int32 interior, Int32 count)
        {
            var threshold = edge * 2 + interior;
            var stride = p.Stride;
            for (var i = 0; i < count; i++)
            {
                var offset = y * stride + x + i;
                var p1 = (Int32)p.Data[offset - 2 * stride];
                var p0 = (Int32)p.Data[offset - stride];
                var q0 = (Int32)p.Data[offset];
                var q1 = (Int32)p.Data[offset + stride];

                if (Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > threshold) continue;

                CommonAdjust(1, ref p1, ref p0, ref q0, ref q1);
                p.Data[offset - stride] = (Byte)p0;
                p.Data[offset] = (Byte)q0;
            }
        }
        #endregion

        #region 像素输出
        private ImageFrame ToFrame()
        {
            var frame = new ImageFrame(_width, _height, PixelFormat.Rgba32);
            var chromaWidth = (_width + 1) >> 1;
            var chromaHeight = (_height + 1) >> 1;
            for (var y = 0; y < _height; y++)
            {
                var row = frame.GetRowSpan(y);
                var lumaRow = y * _y.Stride;
                for (var x = 0; x < _width; x++)
                {
                    var luma = _y.Data[lumaRow + x];
                    var cx = x >> 1;
                    var cy = y >> 1;
                    var dx = (x & 1) == 0 ? -1 : 1;
                    var dy = (y & 1) == 0 ? -1 : 1;
                    var u = Sample(_u, cx, cy, chromaWidth, chromaHeight, dx, dy);
                    var v = Sample(_v, cx, cy, chromaWidth, chromaHeight, dx, dy);

                    var offset = x * 4;
                    row[offset] = Clip8((luma * 19077 >> 8) + (v * 26149 >> 8) - 14234);
                    row[offset + 1] = Clip8((luma * 19077 >> 8) - (u * 6419 >> 8) - (v * 13320 >> 8) + 8708);
                    row[offset + 2] = Clip8((luma * 19077 >> 8) + (u * 33050 >> 8) - 17685);
                    row[offset + 3] = 255;
                }
            }

            return frame;
        }

        private static Int32 Sample(Plane p, Int32 x, Int32 y, Int32 width, Int32 height, Int32 dx, Int32 dy)
        {
            var x0 = x;
            var y0 = y;
            var x1 = Clamp(x + dx, width);
            var y1 = Clamp(y + dy, height);

            return (p.Data[y0 * p.Stride + x0] * 9 + p.Data[y0 * p.Stride + x1] * 3 +
                    p.Data[y1 * p.Stride + x0] * 3 + p.Data[y1 * p.Stride + x1] + 8) >> 4;
        }

        private static Int32 Clamp(Int32 value, Int32 max) => value < 0 ? 0 : value >= max ? max - 1 : value;

        private static Byte Clip8(Int32 value) => value < 0 ? (Byte)0 : value > 16383 ? (Byte)255 : (Byte)(value >> 6);
        #endregion

        #region 内部类型
        private sealed class Plane
        {
            public readonly Byte[] Data;
            public readonly Int32 Stride;
            public readonly Int32 Width;

            public Plane(Int32 width, Int32 height)
            {
                Width = width;
                Stride = width;
                Data = new Byte[width * height];
            }

            public Byte Get(Int32 x, Int32 y)
            {
                if (y < 0) return 127;
                if (x < 0) return 129;
                if (x >= Width) x = Width - 1;

                return Data[y * Stride + x];
            }

            public void Set(Int32 x, Int32 y, Int32 value) => Data[y * Stride + x] = (Byte)value;
        }

        private struct DequantFactors
        {
            public Int32 Y1Dc;
            public Int32 Y1Ac;
            public Int32 Y2Dc;
            public Int32 Y2Ac;
            public Int32 UvDc;
            public Int32 UvAc;
        }
        #endregion
    }
    #endregion
}
