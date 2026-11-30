using System;
using System.IO;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>文本区域符号定位角</summary>
internal enum Jbig2ReferenceCorner
{
    /// <summary>左下</summary>
    BottomLeft = 0,

    /// <summary>左上</summary>
    TopLeft = 1,

    /// <summary>右下</summary>
    BottomRight = 2,

    /// <summary>右上</summary>
    TopRight = 3,
}

/// <summary>文本区域参数</summary>
internal sealed class Jbig2TextOptions
{
    /// <summary>区域宽度</summary>
    public Int32 Width { get; init; }

    /// <summary>区域高度</summary>
    public Int32 Height { get; init; }

    /// <summary>符号实例数</summary>
    public Int32 Instances { get; init; }

    /// <summary>条带数</summary>
    public Int32 Stripes { get; init; } = 1;

    /// <summary>默认像素</summary>
    public Byte DefaultPixel { get; init; }

    /// <summary>合成方式</summary>
    public Jbig2Combine Combine { get; init; }

    /// <summary>定位角</summary>
    public Jbig2ReferenceCorner Corner { get; init; }

    /// <summary>是否转置</summary>
    public Boolean Transposed { get; init; }

    /// <summary>符号间距偏移</summary>
    public Int32 DsOffset { get; init; }

    /// <summary>是否允许逐实例细化</summary>
    public Boolean Refine { get; init; }

    /// <summary>细化模板</summary>
    public Int32 RefineTemplate { get; init; }
}

/// <summary>文本区域整数字段解码器</summary>
internal sealed class Jbig2TextFieldDecoders
{
    /// <summary>条带间距</summary>
    public Jbig2IntDecoder Dt { get; } = new();

    /// <summary>条带首符号偏移</summary>
    public Jbig2IntDecoder Fs { get; } = new();

    /// <summary>符号间距</summary>
    public Jbig2IntDecoder Ds { get; } = new();

    /// <summary>条带内偏移</summary>
    public Jbig2IntDecoder It { get; } = new();

    /// <summary>逐实例细化标志</summary>
    public Jbig2IntDecoder Ri { get; } = new();

    /// <summary>细化宽度增量</summary>
    public Jbig2IntDecoder Rdw { get; } = new();

    /// <summary>细化高度增量</summary>
    public Jbig2IntDecoder Rdh { get; } = new();

    /// <summary>细化 X 偏移</summary>
    public Jbig2IntDecoder Rdx { get; } = new();

    /// <summary>细化 Y 偏移</summary>
    public Jbig2IntDecoder Rdy { get; } = new();
}

/// <summary>文本区域 Huffman 字段表</summary>
internal sealed class Jbig2TextHuffmanTables
{
    /// <summary>条带首符号偏移表</summary>
    public Jbig2HuffmanTable Fs { get; init; }

    /// <summary>符号间距表</summary>
    public Jbig2HuffmanTable Ds { get; init; }

    /// <summary>条带间距表</summary>
    public Jbig2HuffmanTable Dt { get; init; }

    /// <summary>细化宽度增量表</summary>
    public Jbig2HuffmanTable Rdw { get; init; }

    /// <summary>细化高度增量表</summary>
    public Jbig2HuffmanTable Rdh { get; init; }

    /// <summary>细化 X 偏移表</summary>
    public Jbig2HuffmanTable Rdx { get; init; }

    /// <summary>细化 Y 偏移表</summary>
    public Jbig2HuffmanTable Rdy { get; init; }

    /// <summary>细化数据长度表</summary>
    public Jbig2HuffmanTable RefineSize { get; init; }

    /// <summary>符号字典聚合符号用的固定表组合</summary>
    public static Jbig2TextHuffmanTables DictionaryAggregate => new()
    {
        Fs = Jbig2HuffmanTable.Standard(6),
        Ds = Jbig2HuffmanTable.Standard(8),
        Dt = Jbig2HuffmanTable.Standard(11),
        Rdw = Jbig2HuffmanTable.Standard(15),
        Rdh = Jbig2HuffmanTable.Standard(15),
        Rdx = Jbig2HuffmanTable.Standard(15),
        Rdy = Jbig2HuffmanTable.Standard(15),
        RefineSize = Jbig2HuffmanTable.Standard(1),
    };
}

/// <summary>JBIG2 文本区域解码</summary>
internal static class Jbig2TextDecoder
{
    /// <summary>计算符号编号位宽</summary>
    /// <param name="symbolCount">符号数量</param>
    /// <returns>位宽，至少为 1</returns>
    public static Int32 SymbolCodeLength(Int32 symbolCount)
    {
        var bits = 0;
        while (1 << bits < symbolCount) bits++;
        return Math.Max(bits, 1);
    }

    /// <summary>解码文本区域</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="options">区域参数</param>
    /// <param name="symbols">符号字典</param>
    /// <param name="refineAt">细化 AT 像素</param>
    /// <param name="budget">像素预算</param>
    /// <param name="fields">整数字段解码器，可为空</param>
    /// <param name="idContexts">符号编号上下文，可为空</param>
    /// <param name="refineContexts">细化上下文，可为空</param>
    /// <returns>文本区域位图</returns>
    public static Jbig2BitMap Decode(
        ref Jbig2MqDecoder mq,
        Jbig2TextOptions options,
        Jbig2BitMap[] symbols,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget,
        Jbig2TextFieldDecoders fields = null,
        Byte[] idContexts = null,
        Byte[] refineContexts = null)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (symbols == null || symbols.Length == 0) throw new ArgumentException("文本区域至少需要一个符号。", nameof(symbols));

        budget.Charge(options.Width, options.Height);

        fields ??= new Jbig2TextFieldDecoders();
        var codeLength = SymbolCodeLength(symbols.Length);
        idContexts ??= new Byte[Jbig2IntDecoder.IdContextSize(codeLength)];
        if (refineContexts == null && options.Refine) refineContexts = new Byte[1 << Jbig2RegionDecoder.RefineContextBits(options.RefineTemplate)];

        var region = new Jbig2BitMap(options.Width, options.Height, options.DefaultPixel);
        var stripeT = -Require(fields.Dt.Decode(ref mq), "IADT") * options.Stripes;
        var firstS = 0;
        var instances = 0;

        while (instances < options.Instances)
        {
            stripeT += Require(fields.Dt.Decode(ref mq), "IADT") * options.Stripes;
            firstS += Require(fields.Fs.Decode(ref mq), "IAFS");

            var cursorS = firstS;
            while (true)
            {
                if (instances >= options.Instances)
                    throw new InvalidDataException("JBIG2 文本区域编码的实例数超过声明值。");

                var withinT = options.Stripes == 1 ? 0 : Require(fields.It.Decode(ref mq), "IAIT");
                var t = stripeT + withinT;

                var id = Jbig2IntDecoder.DecodeId(ref mq, idContexts, codeLength);
                if ((UInt32)id >= (UInt32)symbols.Length)
                    throw new InvalidDataException($"JBIG2 文本区域引用了符号 {id}，字典只有 {symbols.Length} 个。");

                var symbol = symbols[id];
                if (options.Refine)
                {
                    var flag = fields.Ri.Decode(ref mq);
                    if (flag == Jbig2IntDecoder.OutOfBand)
                        throw new InvalidDataException("JBIG2 文本区域细化标志出现意外越界值。");
                    if (flag != 0) symbol = RefineInstance(ref mq, options, fields, symbol, refineAt, refineContexts, budget);
                }

                cursorS = Place(region, symbol, options, cursorS, t);
                instances++;

                var gap = fields.Ds.Decode(ref mq);
                if (gap == Jbig2IntDecoder.OutOfBand) break;

                cursorS += gap + options.DsOffset;
            }
        }

        return region;
    }

    /// <summary>读取文本区域的符号编号 Huffman 表</summary>
    /// <param name="bits">位读取器</param>
    /// <param name="symbolCount">符号数量</param>
    /// <returns>符号编号表</returns>
    public static Jbig2HuffmanTable ReadSymbolCodes(ref Jbig2Bits bits, Int32 symbolCount)
    {
        if (symbolCount <= 0) throw new InvalidDataException("JBIG2 文本区域没有可编码的符号。");

        Span<Int32> runLengths = stackalloc Int32[35];
        for (var i = 0; i < runLengths.Length; i++) runLengths[i] = (Int32)bits.ReadBits(4);
        var runCodes = Jbig2HuffmanTable.FromLengths(runLengths);

        var lengths = new Int32[symbolCount];
        var count = 0;
        while (count < symbolCount)
        {
            var code = runCodes.Decode(ref bits);
            Int32 repeat;
            Int32 value;
            if (code is >= 0 and < 32)
            {
                lengths[count++] = code;
                continue;
            }

            switch (code)
            {
                case 32:
                    if (count == 0) throw new InvalidDataException("JBIG2 符号编号表在首个码长前出现重复码。");
                    value = lengths[count - 1];
                    repeat = 3 + (Int32)bits.ReadBits(2);
                    break;

                case 33:
                    value = 0;
                    repeat = 3 + (Int32)bits.ReadBits(3);
                    break;

                case 34:
                    value = 0;
                    repeat = 11 + (Int32)bits.ReadBits(7);
                    break;

                default:
                    throw new InvalidDataException($"JBIG2 符号编号表出现游程码 {code}。");
            }

            if (count + repeat > symbolCount) throw new InvalidDataException("JBIG2 符号编号表游程超过符号数量。");
            for (var i = 0; i < repeat; i++) lengths[count + i] = value;
            count += repeat;
        }

        bits.AlignToByte();
        return Jbig2HuffmanTable.FromLengths(lengths);
    }

    /// <summary>解码 Huffman 文本区域</summary>
    /// <param name="bits">位读取器</param>
    /// <param name="options">区域参数</param>
    /// <param name="symbols">符号字典</param>
    /// <param name="tables">字段表</param>
    /// <param name="symbolCodes">符号编号表，可为空表示使用等宽编号</param>
    /// <param name="codeLength">等宽编号位数</param>
    /// <param name="refineAt">细化 AT 像素</param>
    /// <param name="budget">像素预算</param>
    /// <param name="refineContexts">细化上下文，可为空</param>
    /// <returns>文本区域位图</returns>
    public static Jbig2BitMap DecodeHuffman(
        ref Jbig2Bits bits,
        Jbig2TextOptions options,
        Jbig2BitMap[] symbols,
        Jbig2TextHuffmanTables tables,
        Jbig2HuffmanTable symbolCodes,
        Int32 codeLength,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget,
        Byte[] refineContexts = null)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (symbols == null || symbols.Length == 0) throw new ArgumentException("文本区域至少需要一个符号。", nameof(symbols));
        if (tables == null) throw new ArgumentNullException(nameof(tables));

        budget.Charge(options.Width, options.Height);
        if (refineContexts == null && options.Refine) refineContexts = new Byte[1 << Jbig2RegionDecoder.RefineContextBits(options.RefineTemplate)];

        var logStrips = 0;
        while ((1 << logStrips) < options.Stripes) logStrips++;

        var region = new Jbig2BitMap(options.Width, options.Height, options.DefaultPixel);
        var firstDt = RequireHuffman(tables.Dt.Decode(ref bits), "DT");
        var stripeT = -(Int64)firstDt * options.Stripes;
        var firstS = 0L;
        var instances = 0;

        while (instances < options.Instances)
        {
            stripeT += (Int64)RequireHuffman(tables.Dt.Decode(ref bits), "DT") * options.Stripes;
            firstS += RequireHuffman(tables.Fs.Decode(ref bits), "FS");

            var cursorS = firstS;
            while (true)
            {
                if (instances >= options.Instances)
                    throw new InvalidDataException("JBIG2 文本区域编码的实例数超过声明值。");

                var withinT = (Int32)bits.ReadBits(logStrips);
                var t = Clamp(stripeT + withinT);

                var id = symbolCodes == null ? (Int32)bits.ReadBits(codeLength) : symbolCodes.Decode(ref bits);
                if ((UInt32)id >= (UInt32)symbols.Length)
                    throw new InvalidDataException($"JBIG2 文本区域引用了符号 {id}，字典只有 {symbols.Length} 个。");

                var symbol = symbols[id];
                if (options.Refine && bits.ReadBit() != 0)
                {
                    var dw = RequireHuffman(tables.Rdw.Decode(ref bits), "RDW");
                    var dh = RequireHuffman(tables.Rdh.Decode(ref bits), "RDH");
                    var dx = RequireHuffman(tables.Rdx.Decode(ref bits), "RDX");
                    var dy = RequireHuffman(tables.Rdy.Decode(ref bits), "RDY");
                    var size = RequireHuffman(tables.RefineSize.Decode(ref bits), "RSIZE");

                    var width = symbol.Width + dw;
                    var height = symbol.Height + dh;
                    if (width <= 0 || height <= 0)
                        throw new InvalidDataException($"JBIG2 细化文本实例尺寸 {width}x{height} 非法。");

                    symbol = DecodeRefinementHuffman(
                        ref bits, size, width, height, options.RefineTemplate, symbol,
                        (dw >> 1) + dx, (dh >> 1) + dy, refineAt, budget, refineContexts);
                }

                cursorS = Place(region, symbol, options, Clamp(cursorS), t);
                instances++;

                var gap = tables.Ds.Decode(ref bits);
                if (gap == Jbig2HuffmanTable.OutOfBand) break;

                cursorS += (Int64)gap + options.DsOffset;
            }
        }

        return region;
    }

    /// <summary>解码 Huffman 流中的细化实例</summary>
    /// <param name="bits">位读取器</param>
    /// <param name="size">细化数据字节数</param>
    /// <param name="width">目标宽度</param>
    /// <param name="height">目标高度</param>
    /// <param name="template">细化模板</param>
    /// <param name="reference">参考符号</param>
    /// <param name="dx">水平偏移</param>
    /// <param name="dy">垂直偏移</param>
    /// <param name="refineAt">细化 AT 像素</param>
    /// <param name="budget">像素预算</param>
    /// <param name="refineContexts">细化上下文</param>
    /// <returns>细化后的位图</returns>
    public static Jbig2BitMap DecodeRefinementHuffman(
        ref Jbig2Bits bits,
        Int32 size,
        Int32 width,
        Int32 height,
        Int32 template,
        Jbig2BitMap reference,
        Int32 dx,
        Int32 dy,
        scoped ReadOnlySpan<sbyte> refineAt,
        Jbig2Budget budget,
        Byte[] refineContexts)
    {
        if (size < 0) throw new InvalidDataException($"JBIG2 细化数据长度 {size} 非法。");

        bits.AlignToByte();
        var start = bits.BytePosition;
        if ((Int64)start + size > bits.Data.Length) throw new InvalidDataException("JBIG2 细化数据超出段末尾。");

        var contexts = refineContexts ?? new Byte[1 << Jbig2RegionDecoder.RefineContextBits(template)];
        for (var i = 0; i < contexts.Length; i++) contexts[i] = 0;

        var mq = new Jbig2MqDecoder(bits.Data.Slice(start, size));
        var bitmap = Jbig2RegionDecoder.DecodeRefine(
            ref mq, width, height, template, reference, dx, dy, false, refineAt, budget, contexts);

        bits.SeekToByte(start + size);
        return bitmap;
    }

    private static Int32 RequireHuffman(Int32 value, String field) =>
        value != Jbig2HuffmanTable.OutOfBand ? value : throw new InvalidDataException($"JBIG2 {field} 出现意外越界值。");

    private static Int32 Clamp(Int64 value) => (Int32)Math.Max(Int32.MinValue / 2, Math.Min(Int32.MaxValue / 2, value));

    private static Jbig2BitMap RefineInstance(
        ref Jbig2MqDecoder mq,
        Jbig2TextOptions options,
        Jbig2TextFieldDecoders fields,
        Jbig2BitMap symbol,
        scoped ReadOnlySpan<sbyte> refineAt,
        Byte[] refineContexts,
        Jbig2Budget budget)
    {
        var dw = Require(fields.Rdw.Decode(ref mq), "IARDW");
        var dh = Require(fields.Rdh.Decode(ref mq), "IARDH");
        var dx = Require(fields.Rdx.Decode(ref mq), "IARDX");
        var dy = Require(fields.Rdy.Decode(ref mq), "IARDY");

        var width = symbol.Width + dw;
        var height = symbol.Height + dh;
        if (width <= 0 || height <= 0)
            throw new InvalidDataException($"JBIG2 细化文本实例尺寸 {width}x{height} 非法。");

        return Jbig2RegionDecoder.DecodeRefine(
            ref mq, width, height, options.RefineTemplate, symbol,
            (dw >> 1) + dx, (dh >> 1) + dy, false, refineAt, budget, refineContexts);
    }

    private static Int32 Place(Jbig2BitMap region, Jbig2BitMap symbol, Jbig2TextOptions options, Int32 cursorS, Int32 t)
    {
        var width = symbol.Width;
        var height = symbol.Height;
        var extent = options.Transposed ? height : width;
        var advanceFirst = options.Transposed
            ? options.Corner is Jbig2ReferenceCorner.BottomLeft or Jbig2ReferenceCorner.BottomRight
            : options.Corner is Jbig2ReferenceCorner.TopRight or Jbig2ReferenceCorner.BottomRight;

        if (advanceFirst) cursorS += extent - 1;

        var s = cursorS;
        var x = 0;
        var y = 0;
        if (options.Transposed)
        {
            x = options.Corner is Jbig2ReferenceCorner.TopRight or Jbig2ReferenceCorner.BottomRight ? t - width + 1 : t;
            y = options.Corner is Jbig2ReferenceCorner.BottomLeft or Jbig2ReferenceCorner.BottomRight ? s - height + 1 : s;
        }
        else
        {
            x = options.Corner is Jbig2ReferenceCorner.TopRight or Jbig2ReferenceCorner.BottomRight ? s - width + 1 : s;
            y = options.Corner is Jbig2ReferenceCorner.BottomLeft or Jbig2ReferenceCorner.BottomRight ? t - height + 1 : t;
        }

        region.Blend(symbol, x, y, options.Combine);

        return advanceFirst ? cursorS : cursorS + extent - 1;
    }

    private static Int32 Require(Int32 value, String field) =>
        value != Jbig2IntDecoder.OutOfBand ? value : throw new InvalidDataException($"JBIG2 {field} 出现意外越界值。");
}
