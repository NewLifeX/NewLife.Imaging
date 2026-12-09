using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Fonts;

/// <summary>TrueType 字体解析器</summary>
/// <remarks>
/// 支持 sfnt 容器内的 TrueType 轮廓（glyf/loca），覆盖 cmap 格式 4/12、hmtx 宽度、复合字形与二次贝塞尔轮廓。
/// CFF/PostScript 轮廓（OTF 内的 CFF 表）不解析，加载后用 <see cref="HasOutlines"/> 判断。
/// 全部数据驻留内存，实例可跨线程共享。
/// </remarks>
public sealed class TrueTypeFont
{
    #region 属性
    /// <summary>每 em 的字体单位数</summary>
    public UInt16 UnitsPerEm { get; private set; } = 1000;

    /// <summary>字形数量</summary>
    public Int32 GlyphCount { get; private set; }

    /// <summary>升部，字体单位，通常为正值</summary>
    public Int16 Ascender { get; private set; }

    /// <summary>降部，字体单位，通常为负值</summary>
    public Int16 Descender { get; private set; }

    /// <summary>行间距，字体单位</summary>
    public Int16 LineGap { get; private set; }

    /// <summary>字体家族名称，取 name 表前四条记录中的首项，未提供时为空串</summary>
    public String FamilyName { get; private set; } = "";

    /// <summary>是否包含 TrueType 轮廓</summary>
    public Boolean HasOutlines { get; private set; }
    #endregion

    #region 字段
    private Byte[] _data;
    private Dictionary<String, TableRecord> _tables;
    private Int32[] _loca;
    private UInt16[] _advances;
    private Boolean _longLoca;
    private Int32 _numberOfHMetrics;

    // cmap 格式 4
    private Int32[] _segEnd;
    private Int32[] _segStart;
    private Int32[] _segDelta;
    private Int32[] _segRange;
    private Int32 _rangeArrayBase;

    // cmap 格式 12
    private Int32[] _groupStart;
    private Int32[] _groupEnd;
    private Int32[] _groupGlyph;

    // kern 字距表，键为左字形索引 << 16 | 右字形索引
    private Dictionary<Int32, Int32> _kerning;
    #endregion

    #region 加载
    /// <summary>从文件加载字体</summary>
    /// <param name="path">字体文件路径</param>
    /// <returns>字体实例</returns>
    public static TrueTypeFont LoadFromFile(String path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        return Load(File.ReadAllBytes(path));
    }

    /// <summary>从字节数组加载字体</summary>
    /// <param name="data">字体文件内容</param>
    /// <returns>字体实例</returns>
    public static TrueTypeFont Load(Byte[] data)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));

        var font = new TrueTypeFont { _data = data };
        font.Parse();

        return font;
    }

    private void Parse()
    {
        if (_data.Length < 12) throw new InvalidDataException("Font data is too short");

        var version = ReadUInt32(0);
        // 0x00010000 TrueType、'true'、'OTTO'（可含 CFF）、'ttcf'（集合）
        if (version == 0x74746366) throw new NotSupportedException("Font collections (ttcf) are not supported");

        var numTables = ReadUInt16(4);
        if (_data.Length < 12 + numTables * 16) throw new InvalidDataException("Font table directory is truncated");

        _tables = new Dictionary<String, TableRecord>(numTables, StringComparer.Ordinal);
        for (var i = 0; i < numTables; i++)
        {
            var p = 12 + i * 16;
            var tag = ReadTag(p);
            var offset = (Int32)ReadUInt32(p + 8);
            var length = (Int32)ReadUInt32(p + 12);
            if (offset < 0 || length < 0 || offset + length > _data.Length) continue;

            _tables[tag] = new TableRecord(offset, length);
        }

        ParseHead();
        ParseMaxp();
        ParseHhea();
        ParseHmtx();
        ParseCmap();
        ParseLoca();
        ParseName();

        HasOutlines = _loca != null && _tables.ContainsKey("glyf");
    }

    private void ParseHead()
    {
        if (!_tables.TryGetValue("head", out var table)) throw new InvalidDataException("Font head table is missing");

        UnitsPerEm = ReadUInt16(table.Offset + 18);
        if (UnitsPerEm == 0) UnitsPerEm = 1000;
        _longLoca = ReadInt16(table.Offset + 50) != 0;
    }

    private void ParseMaxp()
    {
        if (!_tables.TryGetValue("maxp", out var table)) throw new InvalidDataException("Font maxp table is missing");

        GlyphCount = ReadUInt16(table.Offset + 4);
    }

    private void ParseHhea()
    {
        if (!_tables.TryGetValue("hhea", out var table)) throw new InvalidDataException("Font hhea table is missing");

        Ascender = ReadInt16(table.Offset + 4);
        Descender = ReadInt16(table.Offset + 6);
        LineGap = ReadInt16(table.Offset + 8);
        _numberOfHMetrics = ReadUInt16(table.Offset + 34);
    }

    private void ParseHmtx()
    {
        if (!_tables.TryGetValue("hmtx", out var table)) return;

        var count = _numberOfHMetrics > 0 ? _numberOfHMetrics : GlyphCount;
        if (count > GlyphCount) count = GlyphCount;
        if (count <= 0) return;

        var available = table.Length / 4;
        if (count > available) count = available;
        if (count <= 0) return;

        _advances = new UInt16[GlyphCount];
        var last = (UInt16)0;
        for (var i = 0; i < count; i++)
        {
            last = ReadUInt16(table.Offset + i * 4);
            _advances[i] = last;
        }

        // 尾部字形共用最后一个 advance
        for (var i = count; i < GlyphCount; i++) _advances[i] = last;
    }

    private void ParseLoca()
    {
        if (!_tables.TryGetValue("loca", out var table)) return;

        var count = GlyphCount + 1;
        var size = _longLoca ? 4 : 2;
        if (table.Length < count * size) count = table.Length / size;
        if (count <= 1) return;

        _loca = new Int32[count];
        for (var i = 0; i < count; i++)
            _loca[i] = _longLoca ? (Int32)ReadUInt32(table.Offset + i * 4) : ReadUInt16(table.Offset + i * 2) * 2;
    }

    private void ParseName()
    {
        if (!_tables.TryGetValue("name", out var table)) return;
        if (table.Length < 6) return;

        var count = ReadUInt16(table.Offset + 2);
        var stringOffset = ReadUInt16(table.Offset + 4);

        // 族名优先取 Typographic Family（name ID 16），其默认字体不带 Bold/Italic 后缀；
        // 没有时再退回 Font Family（name ID 1）
        var family1 = String.Empty;
        var family16 = String.Empty;
        for (var i = 0; i < count; i++)
        {
            var p = table.Offset + 6 + i * 12;
            if (p + 12 > table.Offset + table.Length) break;

            var platformId = ReadUInt16(p);
            var nameId = ReadUInt16(p + 6);
            if (nameId != 1 && nameId != 16) continue;

            var length = ReadUInt16(p + 8);
            var offset = ReadUInt16(p + 10);
            var start = table.Offset + stringOffset + offset;
            if (start + length > _data.Length) continue;

            var name = platformId is 0 or 3
                ? System.Text.Encoding.BigEndianUnicode.GetString(_data, start, length)
                : System.Text.Encoding.ASCII.GetString(_data, start, length);

            if (nameId == 1)
            {
                if (family1.Length == 0) family1 = name;
            }
            else if (family16.Length == 0) family16 = name;
        }

        FamilyName = family16.Length > 0 ? family16 : family1;
    }

    private void ParseCmap()
    {
        if (!_tables.TryGetValue("cmap", out var table)) return;

        var count = ReadUInt16(table.Offset + 2);
        var best4 = -1;
        var best12 = -1;
        for (var i = 0; i < count; i++)
        {
            var p = table.Offset + 4 + i * 8;
            if (p + 8 > table.Offset + table.Length) break;

            var platformId = ReadUInt16(p);
            var encodingId = ReadUInt16(p + 2);
            var offset = table.Offset + (Int32)ReadUInt32(p + 4);
            if (offset + 2 > _data.Length) continue;

            var format = ReadUInt16(offset);
            if (format == 12)
            {
                if (best12 < 0 || platformId == 3) best12 = offset;
            }
            else if (format == 4)
            {
                if (best4 < 0 || platformId is 3 or 0) best4 = offset;
            }
        }

        if (best12 >= 0) ParseFormat12(best12);
        if (best4 >= 0) ParseFormat4(best4);
    }

    private void ParseFormat4(Int32 offset)
    {
        var segCountX2 = ReadUInt16(offset + 6);
        var segCount = segCountX2 / 2;
        if (segCount <= 0) return;

        var endBase = offset + 14;
        var startBase = endBase + segCountX2 + 2;
        var deltaBase = startBase + segCountX2;
        var rangeBase = deltaBase + segCountX2;
        if (rangeBase + segCountX2 > _data.Length) return;

        _segEnd = new Int32[segCount];
        _segStart = new Int32[segCount];
        _segDelta = new Int32[segCount];
        _segRange = new Int32[segCount];
        _rangeArrayBase = rangeBase;
        for (var i = 0; i < segCount; i++)
        {
            _segEnd[i] = ReadUInt16(endBase + i * 2);
            _segStart[i] = ReadUInt16(startBase + i * 2);
            _segDelta[i] = ReadInt16(deltaBase + i * 2);
            _segRange[i] = ReadUInt16(rangeBase + i * 2);
        }
    }

    private void ParseFormat12(Int32 offset)
    {
        var nGroups = (Int32)ReadUInt32(offset + 12);
        if (nGroups <= 0) return;
        if (offset + 16 + nGroups * 12 > _data.Length) return;

        _groupStart = new Int32[nGroups];
        _groupEnd = new Int32[nGroups];
        _groupGlyph = new Int32[nGroups];
        for (var i = 0; i < nGroups; i++)
        {
            var p = offset + 16 + i * 12;
            _groupStart[i] = (Int32)ReadUInt32(p);
            _groupEnd[i] = (Int32)ReadUInt32(p + 4);
            _groupGlyph[i] = (Int32)ReadUInt32(p + 8);
        }
    }
    #endregion

    #region 查询
    /// <summary>按 Unicode 码点查找字形索引</summary>
    /// <param name="codePoint">Unicode 码点</param>
    /// <returns>字形索引，未收录返回 0</returns>
    public Int32 GetGlyphIndex(Int32 codePoint)
    {
        if (codePoint < 0) return 0;

        if (_groupStart != null)
        {
            var low = 0;
            var high = _groupStart.Length - 1;
            while (low <= high)
            {
                var mid = (low + high) / 2;
                if (codePoint < _groupStart[mid])
                    high = mid - 1;
                else if (codePoint > _groupEnd[mid])
                    low = mid + 1;
                else
                    return _groupGlyph[mid] + (codePoint - _groupStart[mid]);
            }
        }

        if (_segStart != null && codePoint <= 0xFFFF)
        {
            for (var i = 0; i < _segEnd.Length; i++)
            {
                if (codePoint > _segEnd[i]) continue;
                if (codePoint < _segStart[i]) return 0;
                if (_segRange[i] == 0) return (codePoint + _segDelta[i]) & 0xFFFF;

                var index = _rangeArrayBase + i * 2 + _segRange[i] + (codePoint - _segStart[i]) * 2;
                if (index + 2 > _data.Length) return 0;

                var glyph = ReadUInt16(index);
                if (glyph == 0) return 0;

                return (glyph + _segDelta[i]) & 0xFFFF;
            }
        }

        return 0;
    }

    /// <summary>读取字形步进宽度</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <returns>步进宽度，字体单位</returns>
    public Int32 GetAdvanceWidth(Int32 glyphIndex)
    {
        if (_advances == null || glyphIndex < 0 || glyphIndex >= _advances.Length) return 0;

        return _advances[glyphIndex];
    }

    /// <summary>读取两个字形的字距调整值</summary>
    /// <param name="leftGlyphIndex">左侧字形索引</param>
    /// <param name="rightGlyphIndex">右侧字形索引</param>
    /// <returns>字距调整值，字体单位，正值表示拉大间距；没有 kern 表或没有该组合时返回 0</returns>
    public Int32 GetKerning(Int32 leftGlyphIndex, Int32 rightGlyphIndex)
    {
        var kerning = _kerning ??= ParseKerning();
        if (kerning.Count == 0) return 0;

        var key = leftGlyphIndex << 16 | (rightGlyphIndex & 0xFFFF);

        return kerning.TryGetValue(key, out var value) ? value : 0;
    }

    private Dictionary<Int32, Int32> ParseKerning()
    {
        var result = new Dictionary<Int32, Int32>();
        if (!_tables.TryGetValue("kern", out var table)) return result;

        var offset = table.Offset;
        var end = table.Offset + table.Length;
        if (offset + 4 > end) return result;

        var version = ReadUInt16(offset);
        if (version == 0)
        {
            // Microsoft 版本 0：nTables 为 UInt16，子表头 6 字节
            var count = ReadUInt16(offset + 2);
            var pos = offset + 4;
            for (var i = 0; i < count && pos + 6 <= end; i++)
            {
                var subLength = ReadUInt16(pos + 2);
                var coverage = ReadUInt16(pos + 4);
                var format = coverage >> 8;
                if (subLength < 6 || pos + subLength > end) break;

                // 只处理水平、格式 0 的子表
                if (format == 0 && (coverage & 0x0001) != 0)
                    ReadKerningPairs(pos + 6, pos + subLength, result);

                pos += subLength;
            }
        }
        else if (version == 1 && offset + 8 <= end)
        {
            // Apple 版本 1.0：nTables 为 UInt32，子表头 8 字节
            var count = (Int32)ReadUInt32(offset + 4);
            var pos = offset + 8;
            for (var i = 0; i < count && pos + 8 <= end; i++)
            {
                var subLength = (Int32)ReadUInt32(pos);
                var format = _data[pos + 5];
                if (subLength < 8 || pos + subLength > end) break;

                if (format == 0) ReadKerningPairs(pos + 8, pos + subLength, result);

                pos += subLength;
            }
        }

        return result;
    }

    private void ReadKerningPairs(Int32 start, Int32 end, Dictionary<Int32, Int32> result)
    {
        if (start + 2 > end) return;

        var count = ReadUInt16(start);
        var pos = start + 8;    // nPairs + searchRange + entrySelector + rangeShift
        for (var i = 0; i < count && pos + 6 <= end; i++, pos += 6)
        {
            var left = ReadUInt16(pos);
            var right = ReadUInt16(pos + 2);
            var value = ReadInt16(pos + 4);
            if (value == 0) continue;

            result[left << 16 | right] = value;
        }
    }

    /// <summary>尝试把字形转换为二次贝塞尔路径</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <param name="path">字形路径，字体单位，Y 轴向上</param>
    /// <returns>字体包含 TrueType 轮廓时返回 true；字形为空时输出空路径</returns>
    public Boolean TryGetPath(Int32 glyphIndex, out ImagePath path)
    {
        path = null;
        if (!HasOutlines) return false;
        if (glyphIndex < 0 || glyphIndex >= GlyphCount) return false;

        var contours = new List<List<GlyphPoint>>();
        CollectContours(glyphIndex, contours, 0);

        path = BuildPath(contours);

        return true;
    }

    /// <summary>读取字形包围盒</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <param name="minX">最小 X</param>
    /// <param name="minY">最小 Y</param>
    /// <param name="maxX">最大 X</param>
    /// <param name="maxY">最大 Y</param>
    /// <returns>字形存在且有轮廓时返回 true</returns>
    public Boolean TryGetBounds(Int32 glyphIndex, out Single minX, out Single minY, out Single maxX, out Single maxY)
    {
        minX = minY = maxX = maxY = 0;
        if (TryGetPath(glyphIndex, out var path) && path.CommandCount > 0)
        {
            var bounds = path.GetBounds();
            minX = bounds.X;
            minY = bounds.Y;
            maxX = bounds.X + bounds.Width;
            maxY = bounds.Y + bounds.Height;

            return bounds.Width > 0 && bounds.Height > 0;
        }

        return false;
    }
    #endregion

    #region 轮廓
    private void CollectContours(Int32 glyphIndex, List<List<GlyphPoint>> contours, Int32 depth)
    {
        if (depth > 5) return;
        if (_loca == null || glyphIndex + 1 >= _loca.Length) return;
        if (!_tables.TryGetValue("glyf", out var glyf)) return;

        var start = _loca[glyphIndex];
        var end = _loca[glyphIndex + 1];
        if (start >= end) return;

        var offset = glyf.Offset + start;
        if (offset + 10 > _data.Length || offset + 10 > glyf.Offset + glyf.Length) return;

        var numberOfContours = ReadInt16(offset);
        if (numberOfContours > 0)
            ReadSimpleGlyph(offset, numberOfContours, contours);
        else if (numberOfContours < 0)
            ReadCompositeGlyph(offset, contours, depth);
    }

    private void ReadSimpleGlyph(Int32 offset, Int32 numberOfContours, List<List<GlyphPoint>> contours)
    {
        var endPoints = new Int32[numberOfContours];
        for (var i = 0; i < numberOfContours; i++)
        {
            var p = offset + 10 + i * 2;
            if (p + 2 > _data.Length) return;

            endPoints[i] = ReadUInt16(p);
        }

        var pointCount = endPoints[numberOfContours - 1] + 1;
        if (pointCount <= 0 || pointCount > 100000) return;

        var pos = offset + 10 + numberOfContours * 2;
        if (pos + 2 > _data.Length) return;

        var instructionLength = ReadUInt16(pos);
        pos += 2 + instructionLength;

        var flags = new Byte[pointCount];
        for (var i = 0; i < pointCount;)
        {
            if (pos >= _data.Length) return;

            var flag = _data[pos++];
            flags[i++] = flag;
            if ((flag & 0x08) != 0)
            {
                if (pos >= _data.Length) return;

                var repeat = _data[pos++];
                for (var j = 0; j < repeat && i < pointCount; j++) flags[i++] = flag;
            }
        }

        var xs = new Int32[pointCount];
        var value = 0;
        for (var i = 0; i < pointCount; i++)
        {
            var flag = flags[i];
            if ((flag & 0x02) != 0)
            {
                if (pos >= _data.Length) return;

                var delta = _data[pos++];
                value += (flag & 0x10) != 0 ? delta : -delta;
            }
            else if ((flag & 0x10) == 0)
            {
                if (pos + 2 > _data.Length) return;

                value += ReadInt16(pos);
                pos += 2;
            }
            xs[i] = value;
        }

        var ys = new Int32[pointCount];
        value = 0;
        for (var i = 0; i < pointCount; i++)
        {
            var flag = flags[i];
            if ((flag & 0x04) != 0)
            {
                if (pos >= _data.Length) return;

                var delta = _data[pos++];
                value += (flag & 0x20) != 0 ? delta : -delta;
            }
            else if ((flag & 0x20) == 0)
            {
                if (pos + 2 > _data.Length) return;

                value += ReadInt16(pos);
                pos += 2;
            }
            ys[i] = value;
        }

        var index = 0;
        for (var i = 0; i < numberOfContours; i++)
        {
            var contour = new List<GlyphPoint>();
            var last = endPoints[i];
            for (; index <= last && index < pointCount; index++)
            {
                var onCurve = (flags[index] & 0x01) != 0;
                contour.Add(new GlyphPoint(xs[index], ys[index], onCurve));
            }
            if (contour.Count > 0) contours.Add(contour);
        }
    }

    private void ReadCompositeGlyph(Int32 offset, List<List<GlyphPoint>> contours, Int32 depth)
    {
        var pos = offset + 10;
        for (var guard = 0; guard < 32; guard++)
        {
            if (pos + 4 > _data.Length) return;

            var flags = ReadUInt16(pos);
            var component = ReadUInt16(pos + 2);
            pos += 4;

            Int32 arg1;
            Int32 arg2;
            if ((flags & 0x0001) != 0)
            {
                arg1 = ReadInt16(pos);
                arg2 = ReadInt16(pos + 2);
                pos += 4;
            }
            else
            {
                arg1 = (SByte)_data[pos];
                arg2 = (SByte)_data[pos + 1];
                pos += 2;
            }

            Single a = 1, b = 0, c = 0, d = 1;
            if ((flags & 0x0008) != 0)
            {
                a = d = ReadF2Dot14(pos);
                pos += 2;
            }
            else if ((flags & 0x0040) != 0)
            {
                a = ReadF2Dot14(pos);
                d = ReadF2Dot14(pos + 2);
                pos += 4;
            }
            else if ((flags & 0x0080) != 0)
            {
                a = ReadF2Dot14(pos);
                b = ReadF2Dot14(pos + 2);
                c = ReadF2Dot14(pos + 4);
                d = ReadF2Dot14(pos + 6);
                pos += 8;
            }

            // 点匹配（ARGS_ARE_XY_VALUES 未置位）极少见，按零偏移处理
            var dx = (flags & 0x0002) != 0 ? arg1 : 0;
            var dy = (flags & 0x0002) != 0 ? arg2 : 0;

            var start = contours.Count;
            CollectContours(component, contours, depth + 1);
            for (var i = start; i < contours.Count; i++)
            {
                var contour = contours[i];
                for (var j = 0; j < contour.Count; j++)
                {
                    var point = contour[j];
                    contour[j] = new GlyphPoint(
                        a * point.X + c * point.Y + dx,
                        b * point.X + d * point.Y + dy,
                        point.OnCurve);
                }
            }

            if ((flags & 0x0020) == 0) return;
        }
    }

    private Single ReadF2Dot14(Int32 offset)
    {
        if (offset + 2 > _data.Length) return 0;

        return ReadInt16(offset) / 16384f;
    }

    private static ImagePath BuildPath(List<List<GlyphPoint>> contours)
    {
        var path = new ImagePath();
        foreach (var contour in contours)
        {
            var count = contour.Count;
            if (count == 0) continue;

            var startIndex = -1;
            for (var i = 0; i < count; i++)
            {
                if (contour[i].OnCurve)
                {
                    startIndex = i;
                    break;
                }
            }

            Single startX;
            Single startY;
            if (startIndex >= 0)
            {
                startX = contour[startIndex].X;
                startY = contour[startIndex].Y;
            }
            else
            {
                // 全部是控制点：以首尾中点为起点
                startX = (contour[0].X + contour[count - 1].X) / 2;
                startY = (contour[0].Y + contour[count - 1].Y) / 2;
            }

            path.MoveTo(startX, startY);

            var index2 = startIndex >= 0 ? (startIndex + 1) % count : 0;
            var hasPending = false;
            var pendingX = 0f;
            var pendingY = 0f;
            for (var i = 0; i < count; i++)
            {
                var point = contour[index2];
                if (point.OnCurve)
                {
                    if (hasPending)
                    {
                        path.QuadTo(pendingX, pendingY, point.X, point.Y);
                        hasPending = false;
                    }
                    else
                    {
                        path.LineTo(point.X, point.Y);
                    }
                }
                else
                {
                    // 相邻两个控制点之间隐含一个曲线上的中点
                    if (hasPending) path.QuadTo(pendingX, pendingY, (pendingX + point.X) / 2, (pendingY + point.Y) / 2);

                    pendingX = point.X;
                    pendingY = point.Y;
                    hasPending = true;
                }

                index2 = (index2 + 1) % count;
            }

            if (hasPending) path.QuadTo(pendingX, pendingY, startX, startY);

            path.Close();
        }

        return path;
    }
    #endregion

    #region 读取
    private String ReadTag(Int32 offset)
    {
        var chars = new Char[4];
        for (var i = 0; i < 4; i++) chars[i] = (Char)_data[offset + i];

        return new String(chars);
    }

    private UInt16 ReadUInt16(Int32 offset)
    {
        if (offset < 0 || offset + 2 > _data.Length) return 0;

        return (UInt16)((_data[offset] << 8) | _data[offset + 1]);
    }

    private Int16 ReadInt16(Int32 offset)
    {
        if (offset < 0 || offset + 2 > _data.Length) return 0;

        return (Int16)((_data[offset] << 8) | _data[offset + 1]);
    }

    private UInt32 ReadUInt32(Int32 offset)
    {
        if (offset < 0 || offset + 4 > _data.Length) return 0;

        return ((UInt32)_data[offset] << 24) | ((UInt32)_data[offset + 1] << 16) | ((UInt32)_data[offset + 2] << 8) | _data[offset + 3];
    }

    private readonly struct TableRecord
    {
        public readonly Int32 Offset;
        public readonly Int32 Length;

        public TableRecord(Int32 offset, Int32 length)
        {
            Offset = offset;
            Length = length;
        }
    }

    private readonly struct GlyphPoint
    {
        public readonly Single X;
        public readonly Single Y;
        public readonly Boolean OnCurve;

        public GlyphPoint(Single x, Single y, Boolean onCurve)
        {
            X = x;
            Y = y;
            OnCurve = onCurve;
        }
    }
    #endregion
}
