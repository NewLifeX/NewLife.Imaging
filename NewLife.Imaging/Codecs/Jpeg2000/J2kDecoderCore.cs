namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>JPEG 2000 码流解码器</summary>
/// <remarks>
/// 支持 JP2 容器与裸 J2K 码流，可逆 5/3 与不可逆 9/7 小波，LRCP/RLCP 进程顺序，
/// 单层与多层、多瓦片、8/16 位灰度与 RGB/RGBA。不支持的进程顺序给出明确异常。
/// </remarks>
internal static class J2kDecoderCore
{
    /// <summary>解码结果</summary>
    public sealed class Result
    {
        /// <summary>图像帧</summary>
        public ImageFrame Frame;

        /// <summary>图像头信息</summary>
        public J2kImageInfo Info;

        /// <summary>JP2 注释</summary>
        public String Comment;
    }

    /// <summary>判断是否为 JP2 容器</summary>
    public static Boolean IsJp2Container(ReadOnlySpan<Byte> data) => IsJp2(data);

    /// <summary>判断是否为 JP2 容器或 J2K 裸码流</summary>
    public static Boolean Detect(ReadOnlySpan<Byte> data)
    {
        if (data.Length >= 12 &&
            data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
            data[4] == (Byte)'j' && data[5] == (Byte)'P' && data[6] == (Byte)' ' && data[7] == (Byte)' ' &&
            data[8] == 0x0D && data[9] == 0x0A && data[10] == 0x87 && data[11] == 0x0A)
            return true;

        return data.Length >= 4 && data[0] == 0xFF && data[1] == 0x4F && data[2] == 0xFF && data[3] == 0x51;
    }

    /// <summary>读取文件头尺寸</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        var span = data;
        var offset = FindCodestream(span);
        if (offset < 0 || span.Length < offset + 4 || span[offset] != 0xFF || span[offset + 1] != 0x4F) return false;

        var pos = offset + 2;
        while (pos + 4 <= span.Length)
        {
            if (span[pos] != 0xFF)
            {
                pos++;
                continue;
            }

            var marker = span[pos + 1];
            if (marker == 0x51)
            {
                var length = span[pos + 2] << 8 | span[pos + 3];
                if (pos + 2 + length > span.Length || length < 38) return false;

                var xsiz = ReadI32(span, pos + 6);
                var ysiz = ReadI32(span, pos + 10);
                var xosiz = ReadI32(span, pos + 14);
                var yosiz = ReadI32(span, pos + 18);
                var count = span[pos + 38] << 8 | span[pos + 39];
                var prec = (span[pos + 40] & 0x7F) + 1;

                info = new ImageFileInfo(xsiz - xosiz, ysiz - yosiz, IsJp2(span) ? "JP2" : "J2K", 1, prec);

                return count >= 1 && xsiz > xosiz && ysiz > yosiz;
            }

            pos += 2;
        }

        return false;
    }

    /// <summary>解码为图像帧</summary>
    public static Result Decode(ReadOnlyMemory<Byte> memory, ImageDecodeOptions options)
    {
        var data = memory.ToArray();
        var codestream = FindCodestream(data);
        if (codestream < 0) throw new InvalidDataException("Not a JPEG 2000 codestream.");

        var colorSpace = 0;
        String comment = null;
        if (codestream > 0)
        {
            ReadJp2Header(data, out var space, out comment);
            colorSpace = space;
        }

        var codestreamData = new Byte[data.Length - codestream];
        Buffer.BlockCopy(data, codestream, codestreamData, 0, codestreamData.Length);

        var stream = new J2kCodestream(codestreamData, colorSpace, comment);
        var result = stream.Decode(options);

        return result;
    }

    /// <summary>在数据中定位码流起点</summary>
    private static Int32 FindCodestream(ReadOnlySpan<Byte> data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0x4F) return 0;
        if (data.Length < 12 || !IsJp2(data)) return -1;

        var pos = 0;
        while (pos + 8 <= data.Length)
        {
            var length = (Int64)(data[pos] << 24 | data[pos + 1] << 16 | data[pos + 2] << 8 | data[pos + 3]);
            var type = (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
            var header = 8;
            if (length == 1)
            {
                if (pos + 16 > data.Length) return -1;
                length = 0;
                for (var i = 0; i < 8; i++) length = (length << 8) | data[pos + 8 + i];
                header = 16;
            }
            else if (length == 0)
            {
                length = data.Length - pos;
            }

            if (length < header || pos + length > data.Length) return -1;

            if (type == 0x6A703263)
            {
                // jp2c：码流从盒头之后开始
                return pos + header;
            }

            pos += (Int32)length;
        }

        return -1;
    }

    private static Boolean IsJp2(ReadOnlySpan<Byte> data) =>
        data.Length >= 12 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
        data[4] == (Byte)'j' && data[5] == (Byte)'P' && data[6] == (Byte)' ' && data[7] == (Byte)' ' &&
        data[8] == 0x0D && data[9] == 0x0A && data[10] == 0x87 && data[11] == 0x0A;

    private static void ReadJp2Header(Byte[] data, out Int32 colorSpace, out String comment)
    {
        colorSpace = 0;
        comment = null;

        var pos = 0;
        while (pos + 8 <= data.Length)
        {
            var length = (Int64)(data[pos] << 24 | data[pos + 1] << 16 | data[pos + 2] << 8 | data[pos + 3]);
            var type = (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
            var header = 8;
            if (length == 1)
            {
                if (pos + 16 > data.Length) return;
                length = 0;
                for (var i = 0; i < 8; i++) length = (length << 8) | data[pos + 8 + i];
                header = 16;
            }
            else if (length == 0)
            {
                length = data.Length - pos;
            }

            if (length < header || pos + length > data.Length) return;

            if (type == 0x6A703268) ParseJp2HeaderBox(data, pos + header, pos + (Int32)length, ref colorSpace);
            else if (type == 0x636F6D20 && comment == null) comment = ReadUtf8(data, pos + header, (Int32)length - header);

            pos += (Int32)length;
        }
    }

    private static void ParseJp2HeaderBox(Byte[] data, Int32 start, Int32 end, ref Int32 colorSpace)
    {
        var pos = start;
        while (pos + 8 <= end)
        {
            var length = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
            var type = (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
            if (length < 8 || pos + length > end) return;

            if (type == 0x636F6C72 && length >= 15 && data[pos + 8] == 1)
                colorSpace = data[pos + 11] << 24 | data[pos + 12] << 16 | data[pos + 13] << 8 | data[pos + 14];

            pos += length;
        }
    }

    private static String ReadUtf8(Byte[] data, Int32 start, Int32 length)
    {
        if (length <= 0) return null;

        try
        {
            return System.Text.Encoding.UTF8.GetString(data, start, Math.Min(length, data.Length - start)).TrimEnd('\0');
        }
        catch
        {
            return null;
        }
    }

    private static Int32 ReadI32(ReadOnlySpan<Byte> data, Int32 offset) =>
        data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];

    private static Int32 ReadI32(Byte[] data, Int32 offset) =>
        data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];

    #region 码流
    /// <summary>单个瓦片的码流数据与头部覆盖</summary>
    private sealed class TileStream
    {
        public Int32 Index;
        public List<Byte> Data = [];
        public J2kCodingStyle Style;
        public J2kQuantization Quantization;
    }

    /// <summary>J2K 码流</summary>
    private sealed class J2kCodestream
    {
        private readonly Byte[] _data;
        private readonly Int32 _colorSpace;
        private String _comment;
        private readonly J2kImageInfo _info = new();
        private J2kCodingStyle _cod = new();
        private J2kQuantization _qcd = new() { GuardBits = 2, Style = 0 };
        private readonly J2kCodingStyle[] _coc = [];
        private readonly J2kQuantization[] _qcc = [];
        private readonly List<TileStream> _tiles = [];

        public J2kCodestream(Byte[] data, Int32 colorSpace, String comment)
        {
            _data = data;
            _colorSpace = colorSpace;
            _comment = comment;
        }

        public Result Decode(ImageDecodeOptions options)
        {
            ParseMainHeader();

            var width = _info.Xsiz - _info.XOsiz;
            var height = _info.Ysiz - _info.YOsiz;
            if (width <= 0 || height <= 0) throw new InvalidDataException("The JPEG 2000 image dimensions are invalid.");
            if (options != null && options.MaxPixels > 0 && (Int64)width * height > options.MaxPixels)
                throw new InvalidDataException($"Image exceeds MaxPixels ({options.MaxPixels}).");

            var components = _info.Components.Length;
            if (components < 1 || components > 4) throw new NotSupportedException($"JPEG 2000 with {components} components is not supported.");

            var tileComponents = new List<(TileStream Tile, J2kTileComponent[] Components)>();
            foreach (var tile in _tiles)
            {
                var parts = BuildTileComponents(tile);
                ParsePackets(tile, parts);
                tileComponents.Add((tile, parts));
            }

            var reversible = true;
            foreach (var (_, comps) in tileComponents)
            {
                foreach (var comp in comps)
                {
                    if (comp.Style.Transform != 1) reversible = false;
                }
            }

            ImageFrame frame;
            if (reversible)
                frame = AssembleInt(tileComponents, width, height, components);
            else
                frame = AssembleFloat(tileComponents, width, height, components);

            return new Result { Frame = frame, Info = _info, Comment = _comment };
        }

        private void ParseMainHeader()
        {
            var pos = 0;
            if (_data.Length < 4 || _data[pos] != 0xFF || _data[pos + 1] != 0x4F) throw new InvalidDataException("Missing JPEG 2000 SOC marker.");
            pos = 2;

            while (pos + 2 <= _data.Length)
            {
                if (_data[pos] != 0xFF)
                {
                    pos++;
                    continue;
                }

                var marker = _data[pos + 1];
                if (marker == 0xD9) break; // EOC

                if (marker == 0x90)
                {
                    // SOT：转入瓦片部分解析
                    pos = ParseTilePart(pos);
                    continue;
                }

                if (marker == 0xFF || marker == 0x4F)
                {
                    pos += 2;
                    continue;
                }

                if (pos + 4 > _data.Length) break;
                var length = _data[pos + 2] << 8 | _data[pos + 3];
                if (length < 2 || pos + 2 + length > _data.Length) throw new InvalidDataException("Truncated JPEG 2000 marker segment.");

                ParseMarker(marker, pos + 4, pos + 2 + length, null);
                pos += 2 + length;
            }

            if (_info.Components.Length == 0) throw new InvalidDataException("Missing JPEG 2000 SIZ marker.");
        }

        private void ParseMarker(Int32 marker, Int32 start, Int32 end, TileStream tile)
        {
            switch (marker)
            {
                case 0x51: ParseSiz(start, end); break;
                case 0x52:
                {
                    var style = ParseCod(start, end);
                    if (tile != null)
                        tile.Style = style;
                    else
                        _cod = style;
                    break;
                }
                case 0x53:
                {
                    var (comp, style) = ParseCoc(start, end);
                    if (comp < _coc.Length) _coc[comp] = style;
                    break;
                }
                case 0x5C:
                {
                    var quant = ParseQcd(start, end, tile?.Style ?? _cod);
                    if (tile != null)
                        tile.Quantization = quant;
                    else
                        _qcd = quant;
                    break;
                }
                case 0x5D:
                {
                    var wide = _info.Components.Length > 256;
                    var comp = wide ? _data[start] << 8 | _data[start + 1] : _data[start];
                    var offset = wide ? 2 : 1;
                    var quant = ParseQcd(start + offset, end, tile?.Style ?? _cod);
                    if (comp < _qcc.Length) _qcc[comp] = quant;
                    break;
                }
                case 0x64:
                    // COM：注册文本
                    if (_comment == null && end - start >= 2)
                    {
                        var rcom = _data[start] << 8 | _data[start + 1];
                        if (rcom == 1) _comment = ReadUtf8(_data, start + 2, end - start - 2);
                    }
                    break;
            }
        }

        private void ParseSiz(Int32 start, Int32 end)
        {
            if (end - start < 36) throw new InvalidDataException("Truncated JPEG 2000 SIZ marker.");
            _info.Xsiz = ReadI32(_data, start + 2);
            _info.Ysiz = ReadI32(_data, start + 6);
            _info.XOsiz = ReadI32(_data, start + 10);
            _info.YOsiz = ReadI32(_data, start + 14);
            _info.XTsiz = ReadI32(_data, start + 18);
            _info.YTsiz = ReadI32(_data, start + 22);
            _info.XTOsiz = ReadI32(_data, start + 26);
            _info.YTOsiz = ReadI32(_data, start + 30);
            var count = _data[start + 34] << 8 | _data[start + 35];
            if (count <= 0 || end - start < 36 + count * 3) throw new InvalidDataException("The JPEG 2000 component count is invalid.");

            var comps = new J2kComponentInfo[count];
            for (var i = 0; i < count; i++)
            {
                var ssiz = _data[start + 36 + i * 3];
                comps[i] = new J2kComponentInfo
                {
                    Precision = (ssiz & 0x7F) + 1,
                    Signed = (ssiz & 0x80) != 0,
                    XStep = _data[start + 37 + i * 3],
                    YStep = _data[start + 38 + i * 3],
                };
            }

            _info.Components = comps;
        }

        private J2kCodingStyle ParseCod(Int32 start, Int32 end)
        {
            if (end - start < 10) throw new InvalidDataException("Truncated JPEG 2000 COD marker.");
            var style = new J2kCodingStyle
            {
                Progression = _data[start + 1],
                Layers = _data[start + 2] << 8 | _data[start + 3],
                MultipleComponentTransform = _data[start + 4],
                DecompositionLevels = _data[start + 5],
                CodeBlockWidthExp = _data[start + 6] + 2,
                CodeBlockHeightExp = _data[start + 7] + 2,
                CodeBlockStyle = _data[start + 8],
                Transform = _data[start + 9],
            };
            style.PrecinctPartition = (_data[start] & 1) != 0;
            style.StartOfPacketMarker = (_data[start] & 2) != 0;
            style.EndOfPacketHeaderMarker = (_data[start] & 4) != 0;

            var resolutions = style.ResolutionCount;
            style.PrecinctWidthExp = new Int32[resolutions];
            style.PrecinctHeightExp = new Int32[resolutions];
            for (var i = 0; i < resolutions; i++)
            {
                var value = style.PrecinctPartition && start + 10 + i < end ? _data[start + 10 + i] : (Byte)0xFF;
                style.PrecinctWidthExp[i] = value >> 4;
                style.PrecinctHeightExp[i] = value & 0x0F;
            }

            return style;
        }

        private (Int32 Component, J2kCodingStyle Style) ParseCoc(Int32 start, Int32 end)
        {
            var wide = _info.Components.Length > 256;
            var comp = wide ? _data[start] << 8 | _data[start + 1] : _data[start];
            var scodPos = start + (wide ? 2 : 1);
            var pos = scodPos + 1;
            var style = new J2kCodingStyle
            {
                DecompositionLevels = _data[pos],
                CodeBlockWidthExp = _data[pos + 1] + 2,
                CodeBlockHeightExp = _data[pos + 2] + 2,
                CodeBlockStyle = _data[pos + 3],
                Transform = _data[pos + 4],
            };
            var scod = _data[scodPos];
            style.PrecinctPartition = (scod & 1) != 0;
            var resolutions = style.ResolutionCount;
            style.PrecinctWidthExp = new Int32[resolutions];
            style.PrecinctHeightExp = new Int32[resolutions];
            for (var i = 0; i < resolutions; i++)
            {
                var value = style.PrecinctPartition && pos + 5 + i < end ? _data[pos + 5 + i] : (Byte)0xFF;
                style.PrecinctWidthExp[i] = value >> 4;
                style.PrecinctHeightExp[i] = value & 0x0F;
            }

            return (comp, style);
        }

        private J2kQuantization ParseQcd(Int32 start, Int32 end, J2kCodingStyle style)
        {
            if (end <= start) throw new InvalidDataException("Truncated JPEG 2000 QCD marker.");
            var sqcd = _data[start];
            var quant = new J2kQuantization { GuardBits = sqcd >> 5, Style = sqcd & 0x1F };
            var count = 3 * style.ResolutionCount - 2;
            quant.Exponent = new Int32[count];
            quant.Mantissa = new Int32[count];

            var pos = start + 1;
            for (var i = 0; i < count && pos < end; i++)
            {
                if (quant.Style == 0)
                {
                    quant.Exponent[i] = _data[pos] >> 3;
                    quant.Mantissa[i] = 0;
                    pos++;
                }
                else
                {
                    if (pos + 1 >= end) break;
                    var value = _data[pos] << 8 | _data[pos + 1];
                    quant.Exponent[i] = value >> 11;
                    quant.Mantissa[i] = value & 0x7FF;
                    pos += 2;
                }
            }

            return quant;
        }

        private Int32 ParseTilePart(Int32 sotPos)
        {
            if (sotPos + 12 > _data.Length) throw new InvalidDataException("Truncated JPEG 2000 SOT marker.");
            var lsot = _data[sotPos + 2] << 8 | _data[sotPos + 3];
            var index = _data[sotPos + 4] << 8 | _data[sotPos + 5];
            var psot = (Int32)((UInt32)_data[sotPos + 6] << 24 | (UInt32)_data[sotPos + 7] << 16 | (UInt32)_data[sotPos + 8] << 8 | _data[sotPos + 9]);
            var pos = sotPos + 2 + lsot;

            var tile = _tiles.Find(t => t.Index == index);
            if (tile == null)
            {
                tile = new TileStream { Index = index };
                _tiles.Add(tile);
            }

            var dataStart = -1;
            while (pos + 2 <= _data.Length)
            {
                if (_data[pos] != 0xFF)
                {
                    pos++;
                    continue;
                }

                var marker = _data[pos + 1];
                if (marker == 0x93)
                {
                    dataStart = pos + 2;
                    break;
                }

                if (marker == 0xFF)
                {
                    pos++;
                    continue;
                }

                if (pos + 4 > _data.Length) break;
                var length = _data[pos + 2] << 8 | _data[pos + 3];
                if (length < 2 || pos + 2 + length > _data.Length) throw new InvalidDataException("Truncated JPEG 2000 tile-part header.");
                ParseMarker(marker, pos + 4, pos + 2 + length, tile);
                pos += 2 + length;
            }

            if (dataStart < 0) throw new InvalidDataException("Missing JPEG 2000 SOD marker.");

            var end = psot > 0 ? sotPos + psot : _data.Length;
            if (end > _data.Length) end = _data.Length;
            for (var i = dataStart; i < end; i++) tile.Data.Add(_data[i]);

            return Math.Max(end, dataStart);
        }

        private J2kTileComponent[] BuildTileComponents(TileStream tile)
        {
            var tw = _info.TileCountX;
            var p = tile.Index % tw;
            var q = tile.Index / tw;

            var tx0 = Math.Max(_info.XTOsiz + p * _info.XTsiz, _info.XOsiz);
            var ty0 = Math.Max(_info.YTOsiz + q * _info.YTsiz, _info.YOsiz);
            var tx1 = Math.Min(_info.XTOsiz + (p + 1) * _info.XTsiz, _info.Xsiz);
            var ty1 = Math.Min(_info.YTOsiz + (q + 1) * _info.YTsiz, _info.Ysiz);

            var count = _info.Components.Length;
            var comps = new J2kTileComponent[count];
            for (var i = 0; i < count; i++)
            {
                var style = tile.Style ?? _cod;
                if (i < _coc.Length && _coc[i] != null) style = _coc[i];

                var quant = tile.Quantization ?? _qcd;
                if (i < _qcc.Length && _qcc[i] != null) quant = _qcc[i];

                comps[i] = J2kGeometry.BuildTileComponent(_info, tx0, ty0, tx1, ty1, i, style, quant);
            }

            return comps;
        }

        private void ParsePackets(TileStream tile, J2kTileComponent[] comps)
        {
            var data = tile.Data.ToArray();
            var cursor = 0;
            var style = comps[0].Style;
            var layers = style.Layers;
            var resolutions = style.ResolutionCount;

            if (style.Progression != 0 && style.Progression != 1)
                throw new NotSupportedException($"JPEG 2000 progression order {style.Progression} is not supported.");

            if (style.Progression == 0)
            {
                for (var layno = 0; layno < layers; layno++)
                    for (var resno = 0; resno < resolutions; resno++)
                        for (var compno = 0; compno < comps.Length; compno++)
                        {
                            var res = comps[compno].Resolutions[resno];
                            for (var precno = 0; precno < res.PrecinctCountX * res.PrecinctCountY; precno++)
                                cursor = ParsePacket(data, cursor, comps[compno], res, precno, layno, style);
                        }
            }
            else
            {
                for (var resno = 0; resno < resolutions; resno++)
                    for (var layno = 0; layno < layers; layno++)
                        for (var compno = 0; compno < comps.Length; compno++)
                        {
                            var res = comps[compno].Resolutions[resno];
                            for (var precno = 0; precno < res.PrecinctCountX * res.PrecinctCountY; precno++)
                                cursor = ParsePacket(data, cursor, comps[compno], res, precno, layno, style);
                        }
            }
        }

        private Int32 ParsePacket(Byte[] data, Int32 cursor, J2kTileComponent comp, J2kResolution res, Int32 precno, Int32 layno, J2kCodingStyle style)
        {
            if (layno == 0)
            {
                foreach (var band in res.Bands)
                {
                    if (band.IsEmpty || precno >= band.Precincts.Length) continue;
                    var prc = band.Precincts[precno];
                    prc.InclusionTree.Reset();
                    prc.ZeroBitplaneTree.Reset();
                }
            }

            if (style.StartOfPacketMarker)
            {
                if (cursor + 6 <= data.Length && data[cursor] == 0xFF && data[cursor + 1] == 0x91) cursor += 6;
            }

            var reader = new J2kBitReader(data, cursor, data.Length);
            var present = reader.ReadBit();

            if (present == 0)
            {
                reader.Align();
                cursor = reader.BytePosition;
                if (style.EndOfPacketHeaderMarker)
                {
                    if (cursor + 2 <= data.Length && data[cursor] == 0xFF && data[cursor + 1] == 0x92) cursor += 2;
                }

                return cursor;
            }

            foreach (var band in res.Bands)
            {
                if (band.IsEmpty || precno >= band.Precincts.Length) continue;
                var prc = band.Precincts[precno];
                var count = prc.CodeBlocks.Length;

                for (var cblkno = 0; cblkno < count; cblkno++)
                {
                    var cblk = prc.CodeBlocks[cblkno];
                    var first = cblk.Segments.Count == 0;

                    var included = first ? prc.InclusionTree.Decode(reader, cblkno, layno + 1) : reader.ReadBit();
                    if (included == 0)
                    {
                        cblk.NewPasses = 0;
                        cblk.Pending.Clear();
                        continue;
                    }

                    if (first)
                    {
                        var i = 0;
                        while (prc.ZeroBitplaneTree.Decode(reader, cblkno, i) == 0) i++;
                        var numimsbs = i - 1;
                        cblk.NumBps = band.NumBps - numimsbs;
                        cblk.Lblock = 3;
                    }

                    var numPasses = ReadNumPasses(reader);
                    var increment = reader.ReadCommaCode();
                    cblk.Lblock += increment;
                    cblk.NewPasses = numPasses;
                    cblk.Pending.Clear();

                    var segIndex = cblk.Segments.Count - 1;
                    if (segIndex < 0)
                    {
                        segIndex = 0;
                        cblk.Segments.Add(new J2kSegment { MaxPasses = MaxPasses(style.CodeBlockStyle, true) });
                    }
                    else if (cblk.Segments[segIndex].Passes >= cblk.Segments[segIndex].MaxPasses)
                    {
                        segIndex++;
                        cblk.Segments.Add(new J2kSegment { MaxPasses = MaxPasses(style.CodeBlockStyle, false) });
                    }

                    var remaining = numPasses;
                    do
                    {
                        var seg = cblk.Segments[segIndex];
                        var fit = Math.Min(seg.MaxPasses - seg.Passes, remaining);
                        var length = reader.ReadBits(cblk.Lblock + FloorLog2(fit));
                        cblk.Pending.Add((segIndex, fit, length));
                        remaining -= fit;
                        if (remaining > 0)
                        {
                            segIndex++;
                            cblk.Segments.Add(new J2kSegment { MaxPasses = MaxPasses(style.CodeBlockStyle, false) });
                        }
                    } while (remaining > 0);
                }
            }

            reader.Align();
            cursor = reader.BytePosition;
            if (style.EndOfPacketHeaderMarker)
            {
                if (cursor + 2 <= data.Length && data[cursor] == 0xFF && data[cursor + 1] == 0x92) cursor += 2;
            }

            foreach (var band in res.Bands)
            {
                if (band.IsEmpty || precno >= band.Precincts.Length) continue;
                var prc = band.Precincts[precno];

                foreach (var cblk in prc.CodeBlocks)
                {
                    if (cblk.NewPasses <= 0) continue;

                    foreach (var pending in cblk.Pending)
                    {
                        var seg = cblk.Segments[pending.Segment];
                        if (pending.Length > 0)
                        {
                            seg.Pieces.Add((cursor, pending.Length));
                            seg.Length += pending.Length;
                            cursor += pending.Length;
                        }

                        seg.Passes += pending.Passes;
                    }

                    cblk.NewPasses = 0;
                    cblk.Pending.Clear();
                }
            }

            return cursor;
        }

        private static Int32 MaxPasses(Int32 cblkStyle, Boolean first)
        {
            if ((cblkStyle & 0x04) != 0) return 1;
            if ((cblkStyle & 0x01) != 0) return first ? 10 : 2;

            return 109;
        }

        private static Int32 ReadNumPasses(J2kBitReader reader)
        {
            if (reader.ReadBit() == 0) return 1;
            if (reader.ReadBit() == 0) return 2;

            var value = reader.ReadBits(2);
            if (value != 3) return 3 + value;

            value = reader.ReadBits(5);
            if (value != 31) return 6 + value;

            return 37 + reader.ReadBits(7);
        }

        private static Int32 FloorLog2(Int32 value)
        {
            var n = 0;
            while (value > 1)
            {
                value >>= 1;
                n++;
            }

            return n;
        }

        #region 反小波与组装
        private ImageFrame AssembleInt(List<(TileStream Tile, J2kTileComponent[] Components)> tiles, Int32 width, Int32 height, Int32 components)
        {
            var compPlanes = new Int32[components][];
            var compWidths = new Int32[components];
            var compHeights = new Int32[components];
            var origins = new Int32[components][];

            for (var c = 0; c < components; c++)
            {
                var info = _info.Components[c];
                var x0 = J2kGeometry.CeilDiv(_info.XOsiz, info.XStep);
                var y0 = J2kGeometry.CeilDiv(_info.YOsiz, info.YStep);
                var x1 = J2kGeometry.CeilDiv(_info.Xsiz, info.XStep);
                var y1 = J2kGeometry.CeilDiv(_info.Ysiz, info.YStep);
                compWidths[c] = Math.Max(1, x1 - x0);
                compHeights[c] = Math.Max(1, y1 - y0);
                compPlanes[c] = new Int32[compWidths[c] * compHeights[c]];
                origins[c] = [x0, y0];
            }

            foreach (var (tile, comps) in tiles)
            {
                var tileData = tile.Data.ToArray();
                for (var c = 0; c < comps.Length; c++)
                {
                    var comp = comps[c];
                    var plane = DecodeTileInt(comp, tileData);
                    var offsetX = comp.X0 - origins[c][0];
                    var offsetY = comp.Y0 - origins[c][1];
                    var compWidth = compWidths[c];

                    for (var y = 0; y < comp.Height; y++)
                    {
                        var dst = (offsetY + y) * compWidth + offsetX;
                        var src = y * comp.Width;
                        for (var x = 0; x < comp.Width; x++)
                        {
                            compPlanes[c][dst + x] = plane[src + x];
                        }
                    }
                }
            }

            return BuildFrameInt(compPlanes, compWidths, compHeights, origins, width, height, components);
        }

        private Int32[] DecodeTileInt(J2kTileComponent comp, Byte[] tileData)
        {
            var w = comp.Width;
            var h = comp.Height;
            var plane = new Int32[w * h];
            var infos = _info.Components;
            var info = infos[comp.Index];

            for (var resno = 0; resno < comp.Resolutions.Length; resno++)
            {
                var res = comp.Resolutions[resno];
                var prevW = resno == 0 ? 0 : comp.Resolutions[resno - 1].Width;
                var prevH = resno == 0 ? 0 : comp.Resolutions[resno - 1].Height;

                foreach (var band in res.Bands)
                {
                    if (band.IsEmpty) continue;

                    var offsetX = resno == 0 ? 0 : (band.BandNo & 1) != 0 ? prevW : 0;
                    var offsetY = resno == 0 ? 0 : (band.BandNo & 2) != 0 ? prevH : 0;

                    foreach (var prc in band.Precincts)
                    {
                        if (prc.IsEmpty) continue;

                        foreach (var cblk in prc.CodeBlocks)
                        {
                            if (cblk.Width <= 0 || cblk.Height <= 0) continue;

                            var coef = J2kTier1.Decode(cblk, tileData, band.BandNo, comp.Style.CodeBlockStyle);
                            var cbX = offsetX + (cblk.X0 - band.X0);
                            var cbY = offsetY + (cblk.Y0 - band.Y0);

                            for (var y = 0; y < cblk.Height; y++)
                            {
                                var dst = (cbY + y) * w + cbX;
                                var src = y * cblk.Width;
                                for (var x = 0; x < cblk.Width; x++)
                                {
                                    plane[dst + x] = coef[src + x] / 2;
                                }
                            }
                        }
                    }
                }
            }

            // 反小波
            for (var resno = 1; resno < comp.Resolutions.Length; resno++)
            {
                var res = comp.Resolutions[resno];
                var prevW = comp.Resolutions[resno - 1].Width;
                var prevH = comp.Resolutions[resno - 1].Height;
                var rw = res.Width;
                var rh = res.Height;

                var row = new Int32[rw];
                for (var y = 0; y < rh; y++)
                {
                    Array.Copy(plane, y * w, row, 0, rw);
                    J2kWavelet.Inverse53(row, prevW, rw - prevW, res.X0 & 1);
                    Array.Copy(row, 0, plane, y * w, rw);
                }

                var col = new Int32[rh];
                for (var x = 0; x < rw; x++)
                {
                    for (var y = 0; y < rh; y++) col[y] = plane[y * w + x];
                    J2kWavelet.Inverse53(col, prevH, rh - prevH, res.Y0 & 1);
                    for (var y = 0; y < rh; y++) plane[y * w + x] = col[y];
                }
            }

            // 反小波后的取样值保持电平搬移前的中心值，等分量变换之后再搬移与钳位
            return plane;
        }

        private ImageFrame AssembleFloat(List<(TileStream Tile, J2kTileComponent[] Components)> tiles, Int32 width, Int32 height, Int32 components)
        {
            var compPlanes = new Double[components][];
            var compWidths = new Int32[components];
            var compHeights = new Int32[components];
            var origins = new Int32[components][];

            for (var c = 0; c < components; c++)
            {
                var info = _info.Components[c];
                var x0 = J2kGeometry.CeilDiv(_info.XOsiz, info.XStep);
                var y0 = J2kGeometry.CeilDiv(_info.YOsiz, info.YStep);
                var x1 = J2kGeometry.CeilDiv(_info.Xsiz, info.XStep);
                var y1 = J2kGeometry.CeilDiv(_info.Ysiz, info.YStep);
                compWidths[c] = Math.Max(1, x1 - x0);
                compHeights[c] = Math.Max(1, y1 - y0);
                compPlanes[c] = new Double[compWidths[c] * compHeights[c]];
                origins[c] = [x0, y0];
            }

            foreach (var (tile, comps) in tiles)
            {
                var tileData = tile.Data.ToArray();
                for (var c = 0; c < comps.Length; c++)
                {
                    var comp = comps[c];
                    var plane = DecodeTileFloat(comp, tileData);
                    var offsetX = comp.X0 - origins[c][0];
                    var offsetY = comp.Y0 - origins[c][1];
                    var compWidth = compWidths[c];

                    for (var y = 0; y < comp.Height; y++)
                    {
                        var dst = (offsetY + y) * compWidth + offsetX;
                        var src = y * comp.Width;
                        for (var x = 0; x < comp.Width; x++) compPlanes[c][dst + x] = plane[src + x];
                    }
                }
            }

            return BuildFrameFloat(compPlanes, compWidths, compHeights, origins, width, height, components);
        }

        private Double[] DecodeTileFloat(J2kTileComponent comp, Byte[] tileData)
        {
            var w = comp.Width;
            var h = comp.Height;
            var plane = new Double[w * h];
            var info = _info.Components[comp.Index];

            for (var resno = 0; resno < comp.Resolutions.Length; resno++)
            {
                var res = comp.Resolutions[resno];
                var prevW = resno == 0 ? 0 : comp.Resolutions[resno - 1].Width;
                var prevH = resno == 0 ? 0 : comp.Resolutions[resno - 1].Height;

                foreach (var band in res.Bands)
                {
                    if (band.IsEmpty) continue;

                    var offsetX = resno == 0 ? 0 : (band.BandNo & 1) != 0 ? prevW : 0;
                    var offsetY = resno == 0 ? 0 : (band.BandNo & 2) != 0 ? prevH : 0;

                    foreach (var prc in band.Precincts)
                    {
                        if (prc.IsEmpty) continue;

                        foreach (var cblk in prc.CodeBlocks)
                        {
                            if (cblk.Width <= 0 || cblk.Height <= 0) continue;

                            var coef = J2kTier1.Decode(cblk, tileData, band.BandNo, comp.Style.CodeBlockStyle);
                            var cbX = offsetX + (cblk.X0 - band.X0);
                            var cbY = offsetY + (cblk.Y0 - band.Y0);

                            for (var y = 0; y < cblk.Height; y++)
                            {
                                var dst = (cbY + y) * w + cbX;
                                var src = y * cblk.Width;
                                for (var x = 0; x < cblk.Width; x++) plane[dst + x] = coef[src + x] * band.StepSize * 0.5;
                            }
                        }
                    }
                }
            }

            for (var resno = 1; resno < comp.Resolutions.Length; resno++)
            {
                var res = comp.Resolutions[resno];
                var prevW = comp.Resolutions[resno - 1].Width;
                var prevH = comp.Resolutions[resno - 1].Height;
                var rw = res.Width;
                var rh = res.Height;

                var row = new Double[rw];
                for (var y = 0; y < rh; y++)
                {
                    Array.Copy(plane, y * w, row, 0, rw);
                    J2kWavelet.Inverse97(row, prevW, rw - prevW, res.X0 & 1);
                    Array.Copy(row, 0, plane, y * w, rw);
                }

                var col = new Double[rh];
                for (var x = 0; x < rw; x++)
                {
                    for (var y = 0; y < rh; y++) col[y] = plane[y * w + x];
                    J2kWavelet.Inverse97(col, prevH, rh - prevH, res.Y0 & 1);
                    for (var y = 0; y < rh; y++) plane[y * w + x] = col[y];
                }
            }

            for (var i = 0; i < plane.Length; i++) plane[i] = Math.Round(plane[i]);

            return plane;
        }

        private ImageFrame BuildFrameInt(Int32[][] planes, Int32[] widths, Int32[] heights, Int32[][] origins, Int32 width, Int32 height, Int32 components)
        {
            var precision = _info.Components[0].Precision;
            var maxIn = (1 << precision) - 1;

            if (components >= 3)
            {
                var inverseMct = false;
                var first = _tiles.Count > 0 ? _tiles[0].Style ?? _cod : _cod;
                if (first.MultipleComponentTransform != 0 && components >= 3) inverseMct = true;
                else if (_colorSpace is 17 or 18) inverseMct = true;

                if (inverseMct)
                {
                    var count = Math.Min(Math.Min(planes[0].Length, planes[1].Length), planes[2].Length);
                    for (var i = 0; i < count; i++)
                    {
                        var y = planes[0][i];
                        var u = planes[1][i];
                        var v = planes[2][i];
                        planes[0][i] = y + v - ((u + v) >> 2);
                        planes[1][i] = y - ((u + v) >> 2);
                        planes[2][i] = y + u - ((u + v) >> 2);
                    }
                }
            }

            // 反变换后再做电平搬移与范围钳位
            for (var c = 0; c < planes.Length; c++)
            {
                var component = _info.Components[c];
                var offset = component.Signed ? 0 : 1 << (component.Precision - 1);
                var maxC = (1 << component.Precision) - 1;
                var plane = planes[c];
                for (var i = 0; i < plane.Length; i++)
                {
                    var value = plane[i] + offset;
                    plane[i] = value < 0 ? 0 : value > maxC ? maxC : value;
                }
            }

            if (components == 1)
            {
                var format = precision <= 8 ? PixelFormat.Gray8 : PixelFormat.Gray16;
                var frame = ImageFrame.CreateDecoded(width, height, format, default);
                for (var y = 0; y < height; y++)
                {
                    var row = frame.GetRowSpan(y);
                    for (var x = 0; x < width; x++)
                    {
                        var value = SampleInt(planes[0], widths[0], heights[0], origins[0], 0, x, y, maxIn);
                        if (format == PixelFormat.Gray8)
                            row[x] = (Byte)value;
                        else
                        {
                            row[x * 2] = (Byte)value;
                            row[x * 2 + 1] = (Byte)(value >> 8);
                        }
                    }
                }

                return frame;
            }

            var withAlpha = components == 4;
            var outFormat = precision <= 8
                ? (withAlpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24)
                : (withAlpha ? PixelFormat.Rgba64 : PixelFormat.Rgb48);
            var result = ImageFrame.CreateDecoded(width, height, outFormat, default);
            var bpp = outFormat.GetBytesPerPixel();
            var maxOut = precision <= 8 ? 255 : 65535;

            for (var y = 0; y < height; y++)
            {
                var row = result.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    for (var c = 0; c < (withAlpha ? 4 : 3); c++)
                    {
                        var plane = c < planes.Length ? planes[c] : null;
                        var maxInC = c < planes.Length ? (1 << _info.Components[c].Precision) - 1 : maxIn;
                        var value = plane == null
                            ? maxOut
                            : Scale(SampleInt(plane, widths[c], heights[c], origins[c], c, x, y, maxInC), maxInC, maxOut);

                        var offset = x * bpp + c * (bpp / (withAlpha ? 4 : 3));
                        if (precision <= 8)
                            row[offset] = (Byte)value;
                        else
                        {
                            row[offset] = (Byte)value;
                            row[offset + 1] = (Byte)(value >> 8);
                        }
                    }
                }
            }

            return result;
        }

        private ImageFrame BuildFrameFloat(Double[][] planes, Int32[] widths, Int32[] heights, Int32[][] origins, Int32 width, Int32 height, Int32 components)
        {
            var precision = _info.Components[0].Precision;
            var maxIn = (1 << precision) - 1;

            if (components >= 3)
            {
                var first = _tiles.Count > 0 ? _tiles[0].Style ?? _cod : _cod;
                var inverseMct = first.MultipleComponentTransform != 0 || _colorSpace is 17 or 18;

                if (inverseMct)
                {
                    var count = Math.Min(Math.Min(planes[0].Length, planes[1].Length), planes[2].Length);
                    for (var i = 0; i < count; i++)
                    {
                        var y = planes[0][i];
                        var u = planes[1][i];
                        var v = planes[2][i];
                        planes[0][i] = y + 1.402 * v;
                        planes[1][i] = y - 0.34413 * u - 0.71414 * v;
                        planes[2][i] = y + 1.772 * u;
                    }
                }
            }

            for (var c = 0; c < planes.Length; c++)
            {
                var component = _info.Components[c];
                var offset = component.Signed ? 0 : 1 << (component.Precision - 1);
                var plane = planes[c];
                for (var i = 0; i < plane.Length; i++) plane[i] += offset;
            }

            if (components == 1)
            {
                var format = precision <= 8 ? PixelFormat.Gray8 : PixelFormat.Gray16;
                var frame = ImageFrame.CreateDecoded(width, height, format, default);
                for (var y = 0; y < height; y++)
                {
                    var row = frame.GetRowSpan(y);
                    for (var x = 0; x < width; x++)
                    {
                        var value = Clamp(SampleDouble(planes[0], widths[0], heights[0], origins[0], 0, x, y), 0, maxIn);
                        value = Scale(value, maxIn, format == PixelFormat.Gray8 ? 255 : 65535);
                        if (format == PixelFormat.Gray8)
                            row[x] = (Byte)value;
                        else
                        {
                            row[x * 2] = (Byte)value;
                            row[x * 2 + 1] = (Byte)(value >> 8);
                        }
                    }
                }

                return frame;
            }

            var withAlpha = components == 4;
            var outFormat = precision <= 8
                ? (withAlpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24)
                : (withAlpha ? PixelFormat.Rgba64 : PixelFormat.Rgb48);
            var result = ImageFrame.CreateDecoded(width, height, outFormat, default);
            var bpp = outFormat.GetBytesPerPixel();
            var maxOut = precision <= 8 ? 255 : 65535;

            for (var y = 0; y < height; y++)
            {
                var row = result.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    for (var c = 0; c < (withAlpha ? 4 : 3); c++)
                    {
                        var plane = c < planes.Length ? planes[c] : null;
                        var maxInC = c < planes.Length ? (1 << _info.Components[c].Precision) - 1 : maxIn;
                        var value = plane == null
                            ? maxOut
                            : Scale(Clamp(SampleDouble(plane, widths[c], heights[c], origins[c], c, x, y), 0, maxInC), maxInC, maxOut);

                        var offset = x * bpp + c * (bpp / (withAlpha ? 4 : 3));
                        if (precision <= 8)
                            row[offset] = (Byte)value;
                        else
                        {
                            row[offset] = (Byte)value;
                            row[offset + 1] = (Byte)(value >> 8);
                        }
                    }
                }
            }

            return result;
        }

        private Int32 SampleInt(Int32[] plane, Int32 compWidth, Int32 compHeight, Int32[] origin, Int32 component, Int32 x, Int32 y, Int32 maxIn)
        {
            var info = _info.Components[component];
            var cx = J2kGeometry.CeilDiv(_info.XOsiz + x, Math.Max(1, info.XStep)) - origin[0];
            var cy = J2kGeometry.CeilDiv(_info.YOsiz + y, Math.Max(1, info.YStep)) - origin[1];

            return GetInt(plane, compWidth, compHeight, cx, cy, info.Precision, maxIn);
        }

        private Double SampleDouble(Double[] plane, Int32 compWidth, Int32 compHeight, Int32[] origin, Int32 component, Int32 x, Int32 y)
        {
            var info = _info.Components[component];
            var cx = J2kGeometry.CeilDiv(_info.XOsiz + x, Math.Max(1, info.XStep)) - origin[0];
            var cy = J2kGeometry.CeilDiv(_info.YOsiz + y, Math.Max(1, info.YStep)) - origin[1];

            return GetDouble(plane, compWidth, compHeight, cx, cy);
        }

        private static Int32 GetInt(Int32[] plane, Int32 width, Int32 height, Int32 x, Int32 y, Int32 precision, Int32 maxIn)
        {
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x >= width) x = width - 1;
            if (y >= height) y = height - 1;

            var value = plane[y * width + x];

            return value < 0 ? 0 : value > maxIn ? maxIn : value;
        }

        private static Double GetDouble(Double[] plane, Int32 width, Int32 height, Int32 x, Int32 y)
        {
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x >= width) x = width - 1;
            if (y >= height) y = height - 1;

            return plane[y * width + x];
        }

        private static Int32 Clamp(Double value, Int32 min, Int32 max)
        {
            var v = (Int32)Math.Round(value);

            return v < min ? min : v > max ? max : v;
        }

        private static Int32 Scale(Int32 value, Int32 maxIn, Int32 maxOut) =>
            maxIn == maxOut ? value : (Int32)((Int64)value * maxOut / maxIn);
        #endregion
    }
    #endregion
}



