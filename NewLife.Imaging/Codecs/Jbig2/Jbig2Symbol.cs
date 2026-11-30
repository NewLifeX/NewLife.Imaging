using System;
using System.Collections.Generic;
using System.IO;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>符号字典参数</summary>
internal sealed class Jbig2SymbolOptions
{
    /// <summary>新建符号数</summary>
    public Int32 NewCount { get; init; }

    /// <summary>导出符号数</summary>
    public Int32 ExportCount { get; init; }

    /// <summary>通用区域模板</summary>
    public Int32 Template { get; init; }

    /// <summary>是否允许细化/聚合</summary>
    public Boolean Aggregate { get; init; }

    /// <summary>细化模板</summary>
    public Int32 RefineTemplate { get; init; }

    /// <summary>实例化参数</summary>
    /// <param name="newCount">新建符号数</param>
    /// <param name="exportCount">导出符号数</param>
    /// <param name="template">通用区域模板</param>
    /// <param name="aggregate">是否允许细化/聚合</param>
    /// <param name="refineTemplate">细化模板</param>
    public Jbig2SymbolOptions(Int32 newCount, Int32 exportCount, Int32 template, Boolean aggregate, Int32 refineTemplate)
    {
        NewCount = newCount;
        ExportCount = exportCount;
        Template = template;
        Aggregate = aggregate;
        RefineTemplate = refineTemplate;
    }
}

/// <summary>符号字典 Huffman 字段表</summary>
internal sealed class Jbig2SymbolHuffmanTables
{
    /// <summary>高度类增量表</summary>
    public Jbig2HuffmanTable DeltaHeight { get; init; }

    /// <summary>符号宽度增量表</summary>
    public Jbig2HuffmanTable DeltaWidth { get; init; }

    /// <summary>位图字节数表</summary>
    public Jbig2HuffmanTable BitmapSize { get; init; }

    /// <summary>聚合实例数表</summary>
    public Jbig2HuffmanTable AggregateInstances { get; init; }
}

/// <summary>JBIG2 符号字典解码</summary>
internal static class Jbig2SymbolDecoder
{
    /// <summary>解码符号字典</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="options">字典参数</param>
    /// <param name="input">导入符号</param>
    /// <param name="at">通用区域 AT 像素</param>
    /// <param name="refineAt">细化 AT 像素</param>
    /// <param name="budget">像素预算</param>
    /// <returns>导出符号</returns>
    public static Jbig2BitMap[] Decode(
        ref Jbig2MqDecoder mq,
        Jbig2SymbolOptions options,
        Jbig2BitMap[] input,
        scoped ReadOnlySpan<sbyte> at,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget)
    {
        var deltaHeight = new Jbig2IntDecoder();
        var deltaWidth = new Jbig2IntDecoder();
        var exportRun = new Jbig2IntDecoder();
        var aggregateCount = new Jbig2IntDecoder();
        var fields = new Jbig2TextFieldDecoders();

        var genericContexts = new Byte[1 << Jbig2RegionDecoder.GenericContextBits(options.Template)];
        var refineContexts = options.Aggregate ? new Byte[1 << Jbig2RegionDecoder.RefineContextBits(options.RefineTemplate)] : [];
        var total = input.Length + options.NewCount;
        var codeLength = Jbig2TextDecoder.SymbolCodeLength(total);
        var idContexts = options.Aggregate ? new Byte[Jbig2IntDecoder.IdContextSize(codeLength)] : [];

        var created = new List<Jbig2BitMap>(Math.Min(options.NewCount, 1 << 16));
        var height = 0;

        while (created.Count < options.NewCount)
        {
            var dh = deltaHeight.Decode(ref mq);
            if (dh == Jbig2IntDecoder.OutOfBand)
                throw new InvalidDataException("JBIG2 符号字典高度类出现意外越界值。");

            height += dh;
            if (height <= 0) throw new InvalidDataException($"JBIG2 符号字典高度 {height} 非法。");

            var before = created.Count;
            var width = 0;
            while (true)
            {
                var dw = deltaWidth.Decode(ref mq);
                if (dw == Jbig2IntDecoder.OutOfBand) break;

                width += dw;
                if (width <= 0) throw new InvalidDataException($"JBIG2 符号宽度 {width} 非法。");
                if (created.Count >= options.NewCount) throw new InvalidDataException("JBIG2 符号字典编码的符号数超过声明值。");

                if (options.Aggregate)
                {
                    created.Add(DecodeAggregate(
                        ref mq, options, input, created, width, height, codeLength,
                        aggregateCount, fields, idContexts, refineContexts, refineAt, budget));
                }
                else
                {
                    created.Add(Jbig2RegionDecoder.DecodeGeneric(
                        ref mq, width, height, options.Template, false, at, budget, null, genericContexts));
                }
            }

            if (created.Count == before)
                throw new InvalidDataException($"JBIG2 符号字典高度类 {height} 没有编码任何符号。");
        }

        var exports = new ExportRuns(input, created, options.ExportCount);
        while (!exports.Done) exports.Take(exportRun.Decode(ref mq));

        return exports.Result();
    }

    /// <summary>解码 Huffman 符号字典</summary>
    /// <param name="data">段数据</param>
    /// <param name="options">字典参数</param>
    /// <param name="input">导入符号</param>
    /// <param name="tables">字段表</param>
    /// <param name="refineAt">细化 AT 像素</param>
    /// <param name="budget">像素预算</param>
    /// <returns>导出符号</returns>
    public static Jbig2BitMap[] DecodeHuffman(
        ReadOnlySpan<Byte> data,
        Jbig2SymbolOptions options,
        Jbig2BitMap[] input,
        Jbig2SymbolHuffmanTables tables,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (tables == null) throw new ArgumentNullException(nameof(tables));

        var bits = new Jbig2Bits(data);
        var total = input.Length + options.NewCount;
        var codeLength = 0;
        while (1 << codeLength < total) codeLength++;

        var refineContexts = options.Aggregate
            ? new Byte[1 << Jbig2RegionDecoder.RefineContextBits(options.RefineTemplate)]
            : [];
        var created = new List<Jbig2BitMap>(Math.Min(options.NewCount, 1 << 16));
        var widths = new List<Int32>();
        var height = 0;

        while (created.Count < options.NewCount)
        {
            var dh = RequireHuffman(tables.DeltaHeight.Decode(ref bits), "DH");
            height += dh;
            if (height <= 0) throw new InvalidDataException($"JBIG2 符号字典高度 {height} 非法。");

            var before = created.Count;
            var width = 0;
            var totalWidth = 0L;
            widths.Clear();

            while (true)
            {
                var dw = tables.DeltaWidth.Decode(ref bits);
                if (dw == Jbig2HuffmanTable.OutOfBand) break;

                width += dw;
                if (width <= 0) throw new InvalidDataException($"JBIG2 符号宽度 {width} 非法。");
                if (created.Count + widths.Count >= options.NewCount)
                    throw new InvalidDataException("JBIG2 符号字典编码的符号数超过声明值。");

                if (options.Aggregate)
                {
                    created.Add(DecodeAggregateHuffman(
                        ref bits, options, input, created, width, height, codeLength,
                        tables, refineContexts, refineAt, budget));
                }
                else
                {
                    widths.Add(width);
                    totalWidth += width;
                }
            }

            if (widths.Count > 0)
                DecodeCollective(ref bits, tables, widths, totalWidth, height, created, budget);

            if (created.Count == before)
                throw new InvalidDataException($"JBIG2 符号字典高度类 {height} 没有编码任何符号。");
        }

        var runTable = Jbig2HuffmanTable.Standard(1);
        var exports = new ExportRuns(input, created, options.ExportCount);
        while (!exports.Done) exports.Take(runTable.Decode(ref bits));

        return exports.Result();
    }

    private static void DecodeCollective(
        ref Jbig2Bits bits,
        Jbig2SymbolHuffmanTables tables,
        List<Int32> widths,
        Int64 totalWidth,
        Int32 height,
        List<Jbig2BitMap> created,
        Jbig2Budget budget)
    {
        var size = tables.BitmapSize.Decode(ref bits);
        if (size == Jbig2HuffmanTable.OutOfBand || size < 0)
            throw new InvalidDataException("JBIG2 符号字典集合位图长度不是非负整数。");
        if (totalWidth > Int32.MaxValue || totalWidth * height > Jbig2Limits.MaxPixels)
            throw new InvalidDataException($"JBIG2 符号字典高度类 {totalWidth}x{height} 超过位图上限。");

        bits.AlignToByte();
        var start = bits.BytePosition;
        var width = (Int32)totalWidth;
        Jbig2BitMap collective;
        Int64 length;

        if (size == 0)
        {
            var stride = (width + 7) / 8;
            length = (Int64)stride * height;
            if (start + length > bits.Data.Length)
                throw new InvalidDataException("JBIG2 符号字典未压缩集合位图提前结束。");

            budget.Charge(width, height);
            collective = new Jbig2BitMap(width, height);
            var source = bits.Data;
            for (var y = 0; y < height; y++)
            {
                var row = start + y * stride;
                for (var x = 0; x < width; x++)
                    collective.Data[y * width + x] = (Byte)((source[row + (x >> 3)] >> (7 - (x & 7))) & 1);
            }
        }
        else
        {
            length = size;
            if (start + length > bits.Data.Length)
                throw new InvalidDataException("JBIG2 符号字典 MMR 集合位图提前结束。");

            collective = Jbig2FaxDecoder.Decode(bits.Data.Slice(start, size), width, height, budget, out _);
        }

        bits.SeekToByte(start + length);

        var x0 = 0;
        foreach (var item in widths)
        {
            created.Add(collective.Crop(x0, 0, item, height));
            x0 += item;
        }
    }

    private static Jbig2BitMap DecodeAggregateHuffman(
        ref Jbig2Bits bits,
        Jbig2SymbolOptions options,
        Jbig2BitMap[] input,
        List<Jbig2BitMap> created,
        Int32 width,
        Int32 height,
        Int32 codeLength,
        Jbig2SymbolHuffmanTables tables,
        Byte[] refineContexts,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget)
    {
        var instances = tables.AggregateInstances.Decode(ref bits);
        if (instances == Jbig2HuffmanTable.OutOfBand || instances < 1)
            throw new InvalidDataException("JBIG2 符号聚合实例数不是正整数。");

        var alphabet = new Jbig2BitMap[input.Length + options.NewCount];
        input.CopyTo(alphabet, 0);
        created.CopyTo(alphabet, input.Length);
        for (var i = input.Length + created.Count; i < alphabet.Length; i++) alphabet[i] = Jbig2BitMap.Empty;

        if (instances == 1)
        {
            var id = (Int32)bits.ReadBits(codeLength);
            if ((UInt32)id >= (UInt32)alphabet.Length)
                throw new InvalidDataException($"JBIG2 聚合符号引用了符号 {id}，字典只有 {alphabet.Length} 个。");

            var dx = RequireHuffman(Jbig2HuffmanTable.Standard(15).Decode(ref bits), "RDX");
            var dy = RequireHuffman(Jbig2HuffmanTable.Standard(15).Decode(ref bits), "RDY");
            var size = RequireHuffman(Jbig2HuffmanTable.Standard(1).Decode(ref bits), "BMSIZE");

            return Jbig2TextDecoder.DecodeRefinementHuffman(
                ref bits, size, width, height, options.RefineTemplate, alphabet[id],
                dx, dy, refineAt, budget, refineContexts);
        }

        var region = new Jbig2TextOptions
        {
            Width = width,
            Height = height,
            Instances = instances,
            Stripes = 1,
            DefaultPixel = 0,
            Combine = Jbig2Combine.Or,
            Corner = Jbig2ReferenceCorner.TopLeft,
            Transposed = false,
            DsOffset = 0,
            Refine = true,
            RefineTemplate = options.RefineTemplate,
        };

        return Jbig2TextDecoder.DecodeHuffman(
            ref bits, region, alphabet, Jbig2TextHuffmanTables.DictionaryAggregate,
            null, codeLength, refineAt, budget, refineContexts);
    }

    private static Int32 RequireHuffman(Int32 value, String field) =>
        value != Jbig2HuffmanTable.OutOfBand ? value : throw new InvalidDataException($"JBIG2 {field} 出现意外越界值。");

    private static Jbig2BitMap DecodeAggregate(
        ref Jbig2MqDecoder mq,
        Jbig2SymbolOptions options,
        Jbig2BitMap[] input,
        List<Jbig2BitMap> created,
        Int32 width,
        Int32 height,
        Int32 codeLength,
        Jbig2IntDecoder aggregateCount,
        Jbig2TextFieldDecoders fields,
        Byte[] idContexts,
        Byte[] refineContexts,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget)
    {
        var instances = aggregateCount.Decode(ref mq);
        if (instances == Jbig2IntDecoder.OutOfBand || instances < 1)
            throw new InvalidDataException("JBIG2 符号聚合实例数不是正整数。");

        var alphabet = new Jbig2BitMap[input.Length + options.NewCount];
        input.CopyTo(alphabet, 0);
        created.CopyTo(alphabet, input.Length);
        for (var i = input.Length + created.Count; i < alphabet.Length; i++) alphabet[i] = Jbig2BitMap.Empty;

        if (instances == 1)
        {
            var id = Jbig2IntDecoder.DecodeId(ref mq, idContexts, codeLength);
            if ((UInt32)id >= (UInt32)alphabet.Length)
                throw new InvalidDataException($"JBIG2 聚合符号引用了符号 {id}，字典只有 {alphabet.Length} 个。");

            var dx = Require(fields.Rdx.Decode(ref mq), "IARDX");
            var dy = Require(fields.Rdy.Decode(ref mq), "IARDY");

            return Jbig2RegionDecoder.DecodeRefine(
                ref mq, width, height, options.RefineTemplate, alphabet[id], dx, dy, false, refineAt, budget, refineContexts);
        }

        var region = new Jbig2TextOptions
        {
            Width = width,
            Height = height,
            Instances = instances,
            Stripes = 1,
            DefaultPixel = 0,
            Combine = Jbig2Combine.Or,
            Corner = Jbig2ReferenceCorner.TopLeft,
            Transposed = false,
            DsOffset = 0,
            Refine = true,
            RefineTemplate = options.RefineTemplate,
        };

        return Jbig2TextDecoder.Decode(
            ref mq, region, alphabet, refineAt, budget, fields, idContexts, refineContexts);
    }

    private static Int32 Require(Int32 value, String field) =>
        value != Jbig2IntDecoder.OutOfBand ? value : throw new InvalidDataException($"JBIG2 {field} 出现意外越界值。");

    private sealed class ExportRuns
    {
        private readonly Jbig2BitMap[] _input;
        private readonly List<Jbig2BitMap> _created;
        private readonly Int32 _expected;
        private readonly List<Jbig2BitMap> _exported = [];
        private Int32 _index;
        private Boolean _exporting;
        private Int32 _runs;

        public ExportRuns(Jbig2BitMap[] input, List<Jbig2BitMap> created, Int32 expected)
        {
            _input = input;
            _created = created;
            _expected = expected;
        }

        public Boolean Done => _index >= _input.Length + _created.Count;

        public void Take(Int32 run)
        {
            var total = _input.Length + _created.Count;
            if (++_runs > 2 * total + 8)
                throw new InvalidDataException("JBIG2 符号字典导出游程不收敛。");
            if (run == Jbig2IntDecoder.OutOfBand || run < 0)
                throw new InvalidDataException("JBIG2 符号字典导出游程不是非负整数。");
            if (_index + run > total)
                throw new InvalidDataException("JBIG2 符号字典导出游程越过符号列表末尾。");

            if (_exporting)
            {
                for (var i = 0; i < run; i++)
                {
                    var index = _index + i;
                    _exported.Add(index < _input.Length ? _input[index] : _created[index - _input.Length]);
                }
            }

            _index += run;
            _exporting = !_exporting;
        }

        public Jbig2BitMap[] Result() => _exported.Count == _expected
            ? [.. _exported]
            : throw new InvalidDataException($"JBIG2 符号字典导出 {_exported.Count} 个符号，声明为 {_expected} 个。");
    }
}
