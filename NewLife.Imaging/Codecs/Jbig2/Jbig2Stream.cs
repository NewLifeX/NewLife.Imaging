using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

using NewLife.Buffers;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>JBIG2 段类型</summary>
internal enum Jbig2SegmentType : byte
{
    /// <summary>符号字典</summary>
    SymbolDictionary = 0,

    /// <summary>中间文本区域</summary>
    IntermediateText = 4,

    /// <summary>立即文本区域</summary>
    ImmediateText = 6,

    /// <summary>立即无损文本区域</summary>
    ImmediateLosslessText = 7,

    /// <summary>图案字典</summary>
    PatternDictionary = 16,

    /// <summary>中间半色调区域</summary>
    IntermediateHalftone = 20,

    /// <summary>立即半色调区域</summary>
    ImmediateHalftone = 22,

    /// <summary>立即无损半色调区域</summary>
    ImmediateLosslessHalftone = 23,

    /// <summary>中间通用区域</summary>
    IntermediateGeneric = 36,

    /// <summary>立即通用区域</summary>
    ImmediateGeneric = 38,

    /// <summary>立即无损通用区域</summary>
    ImmediateLosslessGeneric = 39,

    /// <summary>中间细化区域</summary>
    IntermediateRefinement = 40,

    /// <summary>立即细化区域</summary>
    ImmediateRefinement = 42,

    /// <summary>立即无损细化区域</summary>
    ImmediateLosslessRefinement = 43,

    /// <summary>页信息</summary>
    PageInformation = 48,

    /// <summary>页结束</summary>
    EndOfPage = 49,

    /// <summary>条带结束</summary>
    EndOfStripe = 50,

    /// <summary>文件结束</summary>
    EndOfFile = 51,

    /// <summary>配置文件</summary>
    Profiles = 52,

    /// <summary>自定义表</summary>
    Tables = 53,

    /// <summary>扩展段</summary>
    Extension = 62,
}

/// <summary>JBIG2 段头</summary>
internal sealed class Jbig2Segment
{
    /// <summary>段号</summary>
    public UInt32 Number { get; init; }

    /// <summary>段类型</summary>
    public Jbig2SegmentType Type { get; init; }

    /// <summary>页关联号</summary>
    public UInt32 Page { get; init; }

    /// <summary>引用的段号</summary>
    public UInt32[] ReferredTo { get; init; } = [];

    /// <summary>数据起始偏移</summary>
    public Int32 DataStart { get; set; }

    /// <summary>数据长度</summary>
    public Int32 DataLength { get; set; }

    /// <summary>未知长度段的行数</summary>
    public UInt32? RowCount { get; set; }

    /// <summary>数据长度是否未知</summary>
    public Boolean LengthUnknown => DataLength < 0;
}

/// <summary>JBIG2 区域信息</summary>
internal readonly struct Jbig2RegionInfo
{
    /// <summary>区域宽度</summary>
    public readonly Int32 Width;

    /// <summary>区域高度</summary>
    public readonly Int32 Height;

    /// <summary>左上角 X 坐标</summary>
    public readonly Int32 X;

    /// <summary>左上角 Y 坐标</summary>
    public readonly Int32 Y;

    /// <summary>合成方式</summary>
    public readonly Jbig2Combine Combine;

    /// <summary>实例化区域信息</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <param name="combine">合成方式</param>
    public Jbig2RegionInfo(Int32 width, Int32 height, Int32 x, Int32 y, Jbig2Combine combine)
    {
        Width = width;
        Height = height;
        X = x;
        Y = y;
        Combine = combine;
    }
}

/// <summary>JBIG2 文件与段解析</summary>
internal static class Jbig2Stream
{
    /// <summary>JBIG2 文件签名</summary>
    public static ReadOnlySpan<Byte> Signature => [0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>读取文件头并解析段列表</summary>
    /// <param name="file">文件数据</param>
    /// <param name="body">段数据区</param>
    /// <returns>段列表</returns>
    public static List<Jbig2Segment> ReadFile(ReadOnlySpan<Byte> file, out ReadOnlySpan<Byte> body)
    {
        if (file.Length < 9 || !file.Slice(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException("JBIG2 文件缺少签名。");

        // §7.2.2：第 0 位为 1 表示顺序组织（每个段的数据紧跟段头），为 0 表示随机访问（段头集中在前）。
        var flags = file[8];
        var sequential = (flags & 0x01) != 0;
        var pageCountKnown = (flags & 0x02) == 0;

        var offset = 9;
        if (pageCountKnown)
        {
            if (file.Length < 13) throw new InvalidDataException("JBIG2 文件头被截断。");
            offset += 4;
        }

        body = file.Slice(offset);
        return sequential ? ReadSequential(body) : ReadRandomAccess(body);
    }

    /// <summary>读取一个段头</summary>
    /// <param name="data">数据</param>
    /// <param name="position">当前位置</param>
    /// <returns>段头</returns>
    public static Jbig2Segment ReadHeader(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        var reader = new SpanReader(data) { IsLittleEndian = false, Position = position };
        var number = reader.ReadUInt32();
        var flags = reader.ReadByte();

        var type = (Jbig2SegmentType)(flags & 0x3F);
        var pageIsFourBytes = (flags & 0x40) != 0;

        // §7.2.4：引用段数量与保留位。首字节高 3 位内联 0~4，取 7 表示后跟 4 字节数量与保留位图。
        var countByte = reader.PeekByte();
        Int32 referredCount;
        if ((countByte >> 5) == 7)
        {
            referredCount = (Int32)(reader.ReadUInt32() & 0x1FFFFFFF);
            reader.Advance((referredCount + 8) / 8);
        }
        else
        {
            referredCount = countByte >> 5;
            reader.Advance(1);
        }

        if (referredCount < 0 || reader.Position + (Int64)referredCount * 4 > data.Length)
            throw new InvalidDataException($"JBIG2 段 {number} 的引用段数量 {referredCount} 超出数据范围。");

        // §7.2.5：引用段号宽度由当前段号决定。
        var numberSize = number <= 256 ? 1 : number <= 65536 ? 2 : 4;
        var referred = referredCount == 0 ? [] : new UInt32[referredCount];
        for (var i = 0; i < referredCount; i++)
        {
            referred[i] = numberSize switch
            {
                1 => reader.ReadByte(),
                2 => reader.ReadUInt16(),
                _ => reader.ReadUInt32(),
            };
        }

        var page = pageIsFourBytes ? reader.ReadUInt32() : reader.ReadByte();
        var length = reader.ReadUInt32();
        var dataStart = reader.Position;
        position = dataStart;

        return new Jbig2Segment
        {
            Number = number,
            Type = type,
            Page = page,
            ReferredTo = referred,
            DataStart = dataStart,
            DataLength = length == UInt32.MaxValue ? -1 : (Int32)length,
        };
    }

    /// <summary>解析区域信息字段</summary>
    /// <param name="data">段数据</param>
    /// <param name="position">当前位置</param>
    /// <param name="rowCount">未知高度时的行数</param>
    /// <returns>区域信息</returns>
    public static Jbig2RegionInfo ReadRegionInfo(ReadOnlySpan<Byte> data, ref Int32 position, UInt32? rowCount = null)
    {
        if (position + 17 > data.Length) throw new InvalidDataException("JBIG2 区域信息字段被截断。");

        var width = (Int32)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position));
        var height = (Int32)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 4));
        var x = (Int32)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 8));
        var y = (Int32)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 12));
        var flags = data[position + 16];
        position += 17;

        var combine = (Jbig2Combine)(flags & 0x07);
        if (combine > Jbig2Combine.Replace)
            throw new InvalidDataException($"JBIG2 区域合成方式 {(Int32)combine} 非法。");

        if (height == -1 && rowCount.HasValue) height = (Int32)rowCount.Value;
        if (width <= 0 || height <= 0) throw new InvalidDataException($"JBIG2 区域尺寸 {width}x{height} 非法。");

        return new Jbig2RegionInfo(width, height, x, y, combine);
    }

    private static List<Jbig2Segment> ReadSequential(ReadOnlySpan<Byte> stream)
    {
        var segments = new List<Jbig2Segment>();
        var position = 0;

        while (position < stream.Length)
        {
            var segment = ReadHeader(stream, ref position);
            if (segment.LengthUnknown) ResolveUnknownLength(stream, segment);
            segments.Add(segment);
            if (segment.DataLength < 0) throw new InvalidDataException($"JBIG2 段 {segment.Number} 的数据长度无效。");
            position = segment.DataStart + segment.DataLength;
        }

        return segments;
    }

    private static List<Jbig2Segment> ReadRandomAccess(ReadOnlySpan<Byte> stream)
    {
        var headers = new List<Jbig2Segment>();
        var position = 0;
        Int64 declared = 0;

        while (position + declared < stream.Length)
        {
            var segment = ReadHeader(stream, ref position);
            if (segment.LengthUnknown)
                throw new InvalidDataException("JBIG2 随机访问组织不允许未知长度的段。");
            headers.Add(segment);
            declared += segment.DataLength;
        }

        if (position + declared != stream.Length)
            throw new InvalidDataException("JBIG2 随机访问段头与数据长度不匹配。");

        var dataStart = position;
        foreach (var segment in headers)
        {
            segment.DataStart = dataStart;
            dataStart += segment.DataLength;
        }

        return headers;
    }

    private static void ResolveUnknownLength(ReadOnlySpan<Byte> stream, Jbig2Segment segment)
    {
        var start = segment.DataStart;
        if (start + 18 > stream.Length) throw new InvalidDataException("JBIG2 未知长度区域字段被截断。");

        var flags = stream[start + 17];
        var mmr = (flags & 0x01) != 0;
        var marker = mmr ? new Byte[] { 0x00, 0x00 } : new Byte[] { 0xFF, 0xAC };
        var index = stream.Slice(start).IndexOf(marker);
        if (index < 0) throw new InvalidDataException("JBIG2 未知长度区域缺少结束标记。");

        var end = start + index;
        if (end + 6 > stream.Length) throw new InvalidDataException("JBIG2 未知长度区域缺少行数。");

        segment.DataLength = end + 6 - start;
        segment.RowCount = BinaryPrimitives.ReadUInt32BigEndian(stream.Slice(end + 2));
    }
}
