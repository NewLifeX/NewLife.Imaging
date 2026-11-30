using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>JBIG2 解码器</summary>
/// <remarks>解析独立 .jb2 文件，按页重组双值位图。</remarks>
internal static class Jbig2Decoder
{
    /// <summary>文件签名</summary>
    public static ReadOnlySpan<Byte> Signature => Jbig2Stream.Signature;

    /// <summary>读取文件头信息</summary>
    /// <param name="file">文件数据</param>
    /// <param name="width">第 1 页宽度</param>
    /// <param name="height">第 1 页高度</param>
    /// <param name="pages">页数</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadFileInfo(ReadOnlySpan<Byte> file, out Int32 width, out Int32 height, out Int32 pages)
    {
        width = 0;
        height = 0;
        pages = 0;

        try
        {
            var segments = Jbig2Stream.ReadFile(file, out var body);
            foreach (var segment in segments)
            {
                if (segment.Type == Jbig2SegmentType.PageInformation) pages++;
            }

            return TryFindPageSize(body, segments, 1, out width, out height);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>解码指定页</summary>
    /// <param name="file">文件数据</param>
    /// <param name="pageNumber">页号，从 1 开始</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>页位图</returns>
    public static Jbig2BitMap DecodeFile(ReadOnlySpan<Byte> file, Int32 pageNumber = 1, CancellationToken cancellationToken = default)
    {
        if (pageNumber <= 0) throw new ArgumentOutOfRangeException(nameof(pageNumber));

        var segments = Jbig2Stream.ReadFile(file, out var body);
        if (!TryFindPageSize(body, segments, pageNumber, out var width, out var height))
            throw new InvalidDataException($"JBIG2 文件中没有第 {pageNumber} 页的页信息，或页面高度未确定。");

        cancellationToken.ThrowIfCancellationRequested();

        var page = new Jbig2BitMap(width, height);
        var decoder = new PageDecoder(page);
        decoder.Process(body, segments, (UInt32)pageNumber, cancellationToken);

        return decoder.Page;
    }

    private static Boolean TryFindPageSize(ReadOnlySpan<Byte> body, List<Jbig2Segment> segments, Int32 pageNumber, out Int32 width, out Int32 height)
    {
        width = 0;
        height = 0;

        foreach (var segment in segments)
        {
            if (segment.Type != Jbig2SegmentType.PageInformation || segment.DataLength < 19) continue;
            if (segment.Page != pageNumber && !(pageNumber == 1 && segment.Page == 0)) continue;

            var data = body.Slice(segment.DataStart, segment.DataLength);
            var w = BinaryPrimitives.ReadUInt32BigEndian(data);
            var h = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4));
            if (h == UInt32.MaxValue && !TryFindStripedHeight(body, segments, segment.Page, out h)) return false;

            if (w == 0 || h == 0 || w > Int32.MaxValue || h > Int32.MaxValue || (Int64)w * h > Jbig2Limits.MaxPixels) return false;

            width = (Int32)w;
            height = (Int32)h;
            return true;
        }

        return false;
    }

    private static Boolean TryFindStripedHeight(ReadOnlySpan<Byte> body, List<Jbig2Segment> segments, UInt32 page, out UInt32 height)
    {
        Int64 last = -1;
        foreach (var segment in segments)
        {
            if (segment.Type != Jbig2SegmentType.EndOfStripe || segment.Page != page || segment.DataLength < 4) continue;

            last = Math.Max(last, BinaryPrimitives.ReadUInt32BigEndian(body.Slice(segment.DataStart, 4)));
        }

        height = (UInt32)(last + 1);
        return last >= 0;
    }

    private sealed class PageDecoder
    {
        private readonly Dictionary<UInt32, Jbig2BitMap> _regions = [];
        private readonly Dictionary<UInt32, Jbig2BitMap[]> _symbols = [];
        private readonly Dictionary<UInt32, Jbig2BitMap[]> _patterns = [];
        private readonly Dictionary<UInt32, Jbig2HuffmanTable> _tables = [];
        private readonly Jbig2Budget _budget;

        public Jbig2BitMap Page { get; }
        public Boolean Composited { get; private set; }

        public PageDecoder(Jbig2BitMap page)
        {
            Page = page;
            _budget = new Jbig2Budget(Jbig2Limits.BudgetFor(page.Width, page.Height));
        }

        public void Process(ReadOnlySpan<Byte> body, List<Jbig2Segment> segments, UInt32 targetPage, CancellationToken cancellationToken)
        {
            foreach (var segment in segments)
            {
                if (targetPage != 0 && segment.Page != 0 && segment.Page != targetPage) continue;
                if (segment.Type == Jbig2SegmentType.PageInformation || IsRegion(segment.Type))
                    cancellationToken.ThrowIfCancellationRequested();

                var data = body.Slice(segment.DataStart, segment.DataLength);
                ProcessSegment(segment, data);
            }
        }

        private static Boolean IsRegion(Jbig2SegmentType type) => type is
            Jbig2SegmentType.IntermediateText or Jbig2SegmentType.ImmediateText or Jbig2SegmentType.ImmediateLosslessText or
            Jbig2SegmentType.IntermediateHalftone or Jbig2SegmentType.ImmediateHalftone or Jbig2SegmentType.ImmediateLosslessHalftone or
            Jbig2SegmentType.IntermediateGeneric or Jbig2SegmentType.ImmediateGeneric or Jbig2SegmentType.ImmediateLosslessGeneric or
            Jbig2SegmentType.IntermediateRefinement or Jbig2SegmentType.ImmediateRefinement or Jbig2SegmentType.ImmediateLosslessRefinement;

        private void ProcessSegment(Jbig2Segment segment, ReadOnlySpan<Byte> data)
        {
            switch (segment.Type)
            {
                case Jbig2SegmentType.PageInformation:
                    ApplyPageInformation(data);
                    break;

                case Jbig2SegmentType.ImmediateGeneric:
                case Jbig2SegmentType.ImmediateLosslessGeneric:
                    {
                        var bitmap = DecodeGeneric(data, segment.RowCount, out var info);
                        Compose(bitmap, info);
                        break;
                    }
                case Jbig2SegmentType.IntermediateGeneric:
                    _regions[segment.Number] = DecodeGeneric(data, segment.RowCount, out _);
                    break;

                case Jbig2SegmentType.ImmediateRefinement:
                case Jbig2SegmentType.ImmediateLosslessRefinement:
                    {
                        var bitmap = DecodeRefinement(data, segment, out var info);
                        Compose(bitmap, info);
                        break;
                    }
                case Jbig2SegmentType.IntermediateRefinement:
                    _regions[segment.Number] = DecodeRefinement(data, segment, out _);
                    break;

                case Jbig2SegmentType.SymbolDictionary:
                    _symbols[segment.Number] = DecodeSymbols(data, segment);
                    break;

                case Jbig2SegmentType.ImmediateText:
                case Jbig2SegmentType.ImmediateLosslessText:
                    {
                        var bitmap = DecodeText(data, segment, out var info);
                        Compose(bitmap, info);
                        break;
                    }
                case Jbig2SegmentType.IntermediateText:
                    _regions[segment.Number] = DecodeText(data, segment, out _);
                    break;

                case Jbig2SegmentType.PatternDictionary:
                    _patterns[segment.Number] = DecodePatterns(data);
                    break;

                case Jbig2SegmentType.Tables:
                    _tables[segment.Number] = Jbig2HuffmanTable.ReadSegment(data);
                    break;

                case Jbig2SegmentType.ImmediateHalftone:
                case Jbig2SegmentType.ImmediateLosslessHalftone:
                    {
                        var bitmap = DecodeHalftone(data, segment, out var info);
                        Compose(bitmap, info);
                        break;
                    }
                case Jbig2SegmentType.IntermediateHalftone:
                    _regions[segment.Number] = DecodeHalftone(data, segment, out _);
                    break;

                case Jbig2SegmentType.EndOfPage:
                case Jbig2SegmentType.EndOfStripe:
                case Jbig2SegmentType.EndOfFile:
                case Jbig2SegmentType.Profiles:
                case Jbig2SegmentType.Extension:
                    break;

                default:
                    break;
            }
        }

        private void ApplyPageInformation(ReadOnlySpan<Byte> data)
        {
            if (data.Length < 19) throw new InvalidDataException("JBIG2 页信息段被截断。");

            var flags = data[16];
            var defaultPixel = (flags >> 2) & 1;
            if (defaultPixel != 0 && !Composited)
            {
                for (var i = 0; i < Page.Data.Length; i++) Page.Data[i] = 1;
            }
        }

        private void Compose(Jbig2BitMap bitmap, Jbig2RegionInfo info)
        {
            Page.Blend(bitmap, info.X, info.Y, info.Combine);
            Composited = true;
        }

        private Jbig2BitMap DecodeGeneric(ReadOnlySpan<Byte> data, UInt32? rowCount, out Jbig2RegionInfo info)
        {
            var position = 0;
            info = Jbig2Stream.ReadRegionInfo(data, ref position, rowCount);
            if (position >= data.Length) throw new InvalidDataException("JBIG2 通用区域标志被截断。");

            var flags = data[position++];
            var mmr = (flags & 0x01) != 0;
            var template = (flags >> 1) & 0x03;
            var typicalPrediction = (flags & 0x08) != 0;
            var extended = (flags & 0x10) != 0;

            if (mmr) return Jbig2FaxDecoder.Decode(data.Slice(position), info.Width, info.Height, _budget, out _);
            if (extended) throw new NotSupportedException("JBIG2 扩展通用区域模板尚未实现。");

            Span<sbyte> at = stackalloc sbyte[8];
            var count = template == 0 ? 4 : 1;
            if (position + count * 2 > data.Length) throw new InvalidDataException("JBIG2 通用区域 AT 像素被截断。");
            for (var i = 0; i < count * 2; i++) at[i] = (sbyte)data[position++];

            var mq = new Jbig2MqDecoder(data.Slice(position));
            return Jbig2RegionDecoder.DecodeGeneric(ref mq, info.Width, info.Height, template, typicalPrediction, at, _budget);
        }

        private Jbig2BitMap DecodeRefinement(ReadOnlySpan<Byte> data, Jbig2Segment segment, out Jbig2RegionInfo info)
        {
            var position = 0;
            info = Jbig2Stream.ReadRegionInfo(data, ref position);
            if (position >= data.Length) throw new InvalidDataException("JBIG2 细化区域标志被截断。");

            var flags = data[position++];
            var template = flags & 0x01;
            var typicalPrediction = (flags & 0x02) != 0;

            Span<sbyte> at = stackalloc sbyte[4];
            at[0] = -1;
            at[1] = -1;
            at[2] = -1;
            at[3] = -1;
            if (template == 0)
            {
                if (position + 4 > data.Length) throw new InvalidDataException("JBIG2 细化区域 AT 像素被截断。");
                for (var i = 0; i < 4; i++) at[i] = (sbyte)data[position++];
            }

            var reference = FindFirst(_regions, segment) ?? Page.Crop(info.X, info.Y, info.Width, info.Height);
            var mq = new Jbig2MqDecoder(data.Slice(position));
            return Jbig2RegionDecoder.DecodeRefine(ref mq, info.Width, info.Height, template, reference, 0, 0, typicalPrediction, at, _budget);
        }

        private Jbig2BitMap[] DecodeSymbols(ReadOnlySpan<Byte> data, Jbig2Segment segment)
        {
            if (data.Length < 2) throw new InvalidDataException("JBIG2 符号字典标志被截断。");

            var position = 0;
            var flags = BinaryPrimitives.ReadUInt16BigEndian(data);
            position += 2;

            var huffman = (flags & 0x0001) != 0;
            var refinementAggregate = (flags & 0x0002) != 0;
            var template = (flags >> 10) & 0x03;
            var refinementTemplate = (flags >> 12) & 0x01;
            var contextUsed = (flags & 0x0100) != 0;
            var contextRetained = (flags & 0x0200) != 0;

            if (contextUsed || contextRetained) throw new NotSupportedException("JBIG2 符号字典的上下文导入/保留尚未实现。");

            Span<sbyte> at = stackalloc sbyte[8];
            if (!huffman)
            {
                var atCount = template == 0 ? 8 : 2;
                if (position + atCount > data.Length) throw new InvalidDataException("JBIG2 符号字典 AT 像素被截断。");
                for (var i = 0; i < atCount; i++) at[i] = (sbyte)data[position++];
            }

            Span<sbyte> refineAt = stackalloc sbyte[4];
            refineAt[0] = -1;
            refineAt[1] = -1;
            refineAt[2] = -1;
            refineAt[3] = -1;
            if (refinementAggregate && refinementTemplate == 0)
            {
                if (position + 4 > data.Length) throw new InvalidDataException("JBIG2 符号字典细化 AT 像素被截断。");
                for (var i = 0; i < 4; i++) refineAt[i] = (sbyte)data[position++];
            }

            if (position + 8 > data.Length) throw new InvalidDataException("JBIG2 符号字典计数被截断。");
            var exported = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position));
            var created = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 4));
            position += 8;

            if (created > 1 << 20 || exported > 1 << 20)
                throw new InvalidDataException($"JBIG2 符号字典计数 {created}/{exported} 不合理。");

            var input = GatherSymbols(segment);
            if (exported > input.Length + created)
                throw new InvalidDataException($"JBIG2 符号字典只提供 {input.Length + created} 个符号，却要导出 {exported} 个。");

            var options = new Jbig2SymbolOptions((Int32)created, (Int32)exported, template, refinementAggregate, refinementTemplate);
            if (huffman)
            {
                var custom = GatherTables(segment);
                var tables = new Jbig2SymbolHuffmanTables
                {
                    DeltaHeight = SelectTable((flags >> 2) & 0x03, [4, 5, 0], custom, "SDHUFFDH"),
                    DeltaWidth = SelectTable((flags >> 4) & 0x03, [2, 3, 0], custom, "SDHUFFDW"),
                    BitmapSize = SelectTable((flags >> 6) & 0x01, [1], custom, "SDHUFFBMSIZE"),
                    AggregateInstances = SelectTable((flags >> 7) & 0x01, [1], custom, "SDHUFFAGGINST"),
                };

                return Jbig2SymbolDecoder.DecodeHuffman(data.Slice(position), options, input, tables, refineAt, _budget);
            }

            var mq = new Jbig2MqDecoder(data.Slice(position));
            return Jbig2SymbolDecoder.Decode(ref mq, options, input, at, refineAt, _budget);
        }

        private Jbig2BitMap DecodeText(ReadOnlySpan<Byte> data, Jbig2Segment segment, out Jbig2RegionInfo info)
        {
            var position = 0;
            info = Jbig2Stream.ReadRegionInfo(data, ref position);
            if (position + 2 > data.Length) throw new InvalidDataException("JBIG2 文本区域标志被截断。");

            var flags = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position));
            position += 2;

            var huffman = (flags & 0x0001) != 0;
            var huffmanFlags = 0;
            if (huffman)
            {
                if (position + 2 > data.Length) throw new InvalidDataException("JBIG2 文本区域 Huffman 标志被截断。");
                huffmanFlags = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position));
                position += 2;
            }

            var refine = (flags & 0x0002) != 0;
            var logStrips = (flags >> 2) & 0x03;
            var corner = (flags >> 4) & 0x03;
            var transposed = (flags & 0x0040) != 0;
            var combine = (flags >> 7) & 0x03;
            var defaultPixel = (flags >> 9) & 0x01;
            var refineTemplate = (flags >> 15) & 0x01;
            var dsOffset = ((flags >> 10) & 0x1F) is var raw && raw > 15 ? raw - 32 : raw;

            Span<sbyte> refineAt = stackalloc sbyte[4];
            refineAt[0] = -1;
            refineAt[1] = -1;
            refineAt[2] = -1;
            refineAt[3] = -1;
            if (refine && refineTemplate == 0)
            {
                if (position + 4 > data.Length) throw new InvalidDataException("JBIG2 文本区域细化 AT 像素被截断。");
                for (var i = 0; i < 4; i++) refineAt[i] = (sbyte)data[position++];
            }

            if (position + 4 > data.Length) throw new InvalidDataException("JBIG2 文本区域实例数被截断。");
            var instances = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position));
            position += 4;

            var symbols = GatherSymbols(segment);
            if (symbols.Length == 0) throw new InvalidDataException("JBIG2 文本区域没有引用任何符号字典。");
            if (instances > (UInt32)(data.Length - position) * 8 + 64)
                throw new InvalidDataException($"JBIG2 文本区域声明 {instances} 个实例，超出数据承载能力。");

            var options = new Jbig2TextOptions
            {
                Width = info.Width,
                Height = info.Height,
                Instances = (Int32)instances,
                Stripes = 1 << logStrips,
                DefaultPixel = (Byte)defaultPixel,
                Combine = (Jbig2Combine)combine,
                Corner = (Jbig2ReferenceCorner)corner,
                Transposed = transposed,
                DsOffset = dsOffset,
                Refine = refine,
                RefineTemplate = refineTemplate,
            };

            if (huffman)
            {
                var custom = GatherTables(segment);
                var tables = new Jbig2TextHuffmanTables
                {
                    Fs = SelectTable(huffmanFlags & 0x03, [6, 7, 0], custom, "SBHUFFFS"),
                    Ds = SelectTable((huffmanFlags >> 2) & 0x03, [8, 9, 10], custom, "SBHUFFDS"),
                    Dt = SelectTable((huffmanFlags >> 4) & 0x03, [11, 12, 13], custom, "SBHUFFDT"),
                    Rdw = SelectTable((huffmanFlags >> 6) & 0x03, [14, 15, 0], custom, "SBHUFFRDW"),
                    Rdh = SelectTable((huffmanFlags >> 8) & 0x03, [14, 15, 0], custom, "SBHUFFRDH"),
                    Rdx = SelectTable((huffmanFlags >> 10) & 0x03, [14, 15, 0], custom, "SBHUFFRDX"),
                    Rdy = SelectTable((huffmanFlags >> 12) & 0x03, [14, 15, 0], custom, "SBHUFFRDY"),
                    RefineSize = SelectTable((huffmanFlags >> 14) & 0x01, [1], custom, "SBHUFFRSIZE"),
                };

                var bits = new Jbig2Bits(data.Slice(position));
                var symbolCodes = Jbig2TextDecoder.ReadSymbolCodes(ref bits, symbols.Length);
                return Jbig2TextDecoder.DecodeHuffman(ref bits, options, symbols, tables, symbolCodes, 0, refineAt, _budget);
            }

            var mq = new Jbig2MqDecoder(data.Slice(position));
            return Jbig2TextDecoder.Decode(ref mq, options, symbols, refineAt, _budget);
        }

        private Jbig2BitMap[] DecodePatterns(ReadOnlySpan<Byte> data)
        {
            if (data.Length < 7) throw new InvalidDataException("JBIG2 图案字典段被截断。");

            var flags = data[0];
            var mmr = (flags & 0x01) != 0;
            var template = (flags >> 1) & 0x03;
            var patternWidth = data[1];
            var patternHeight = data[2];
            var maxIndex = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(3));

            if (patternWidth == 0 || patternHeight == 0)
                throw new InvalidDataException($"JBIG2 图案尺寸 {patternWidth}x{patternHeight} 非法。");

            var collectiveWidth = (maxIndex + 1L) * patternWidth;
            if (collectiveWidth > Int32.MaxValue || collectiveWidth * patternHeight > Jbig2Limits.MaxPixels)
                throw new InvalidDataException($"JBIG2 图案字典集合位图 {collectiveWidth}x{patternHeight} 过大。");

            if (mmr) return Jbig2HalftoneDecoder.DecodePatternsMmr(data.Slice(7), patternWidth, patternHeight, (Int32)maxIndex, _budget);

            var mq = new Jbig2MqDecoder(data.Slice(7));
            return Jbig2HalftoneDecoder.DecodePatterns(ref mq, patternWidth, patternHeight, (Int32)maxIndex, template, _budget);
        }

        private Jbig2BitMap DecodeHalftone(ReadOnlySpan<Byte> data, Jbig2Segment segment, out Jbig2RegionInfo info)
        {
            var position = 0;
            info = Jbig2Stream.ReadRegionInfo(data, ref position);
            if (position + 21 > data.Length) throw new InvalidDataException("JBIG2 半色调区域字段被截断。");

            var flags = data[position++];
            var mmr = (flags & 0x01) != 0;
            var template = (flags >> 1) & 0x03;
            var enableSkip = (flags & 0x08) != 0;
            var combine = (flags >> 4) & 0x07;
            var defaultPixel = (flags >> 7) & 0x01;

            if (combine > (Int32)Jbig2Combine.Replace)
                throw new InvalidDataException($"JBIG2 半色调合成方式 {combine} 非法。");

            var gridWidth = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position));
            var gridHeight = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 4));
            var gridX = BinaryPrimitives.ReadInt32BigEndian(data.Slice(position + 8));
            var gridY = BinaryPrimitives.ReadInt32BigEndian(data.Slice(position + 12));
            var vectorX = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position + 16));
            var vectorY = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position + 18));
            position += 20;

            if (gridWidth == 0 || gridHeight == 0 || (Int64)gridWidth * gridHeight > Jbig2Limits.MaxHalftoneCells)
                throw new InvalidDataException($"JBIG2 半色调网格 {gridWidth}x{gridHeight} 过大。");

            var patterns = FindFirst(_patterns, segment)
                ?? throw new InvalidDataException("JBIG2 半色调区域没有引用图案字典。");

            var options = new Jbig2HalftoneOptions
            {
                Width = info.Width,
                Height = info.Height,
                GridWidth = (Int32)gridWidth,
                GridHeight = (Int32)gridHeight,
                GridX = gridX,
                GridY = gridY,
                VectorX = vectorX,
                VectorY = vectorY,
                Template = template,
                DefaultPixel = (Byte)defaultPixel,
                Combine = (Jbig2Combine)combine,
                Mmr = mmr,
                EnableSkip = enableSkip,
            };

            return Jbig2HalftoneDecoder.Decode(data.Slice(position), options, patterns, _budget);
        }

        private Jbig2BitMap[] GatherSymbols(Jbig2Segment segment)
        {
            var list = new List<Jbig2BitMap>();
            foreach (var number in segment.ReferredTo)
            {
                if (_symbols.TryGetValue(number, out var symbols)) list.AddRange(symbols);
            }

            return [.. list];
        }

        private Queue<Jbig2HuffmanTable> GatherTables(Jbig2Segment segment)
        {
            var tables = new Queue<Jbig2HuffmanTable>();
            foreach (var number in segment.ReferredTo)
            {
                if (_tables.TryGetValue(number, out var table)) tables.Enqueue(table);
            }

            return tables;
        }

        private static Jbig2HuffmanTable SelectTable(Int32 selection, Int32[] standard, Queue<Jbig2HuffmanTable> custom, String field)
        {
            var customValue = standard.Length == 1 ? 1 : 3;
            if (selection == customValue)
            {
                return custom.Count > 0
                    ? custom.Dequeue()
                    : throw new InvalidDataException($"JBIG2 {field} 引用了未提供的自定义 Huffman 表。");
            }

            var number = selection < standard.Length ? standard[selection] : 0;
            return number != 0
                ? Jbig2HuffmanTable.Standard(number)
                : throw new InvalidDataException($"JBIG2 {field} 的取值 {selection} 是保留值。");
        }

        private static T FindFirst<T>(Dictionary<UInt32, T> store, Jbig2Segment segment) where T : class
        {
            foreach (var number in segment.ReferredTo)
            {
                if (store.TryGetValue(number, out var value)) return value;
            }

            return null;
        }
    }
}
