using System;
using System.IO;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>半色调区域参数</summary>
internal sealed class Jbig2HalftoneOptions
{
    /// <summary>区域宽度</summary>
    public Int32 Width { get; init; }

    /// <summary>区域高度</summary>
    public Int32 Height { get; init; }

    /// <summary>网格列数</summary>
    public Int32 GridWidth { get; init; }

    /// <summary>网格行数</summary>
    public Int32 GridHeight { get; init; }

    /// <summary>网格原点 X</summary>
    public Int32 GridX { get; init; }

    /// <summary>网格原点 Y</summary>
    public Int32 GridY { get; init; }

    /// <summary>网格步进向量 X</summary>
    public Int32 VectorX { get; init; }

    /// <summary>网格步进向量 Y</summary>
    public Int32 VectorY { get; init; }

    /// <summary>通用区域模板</summary>
    public Int32 Template { get; init; }

    /// <summary>默认像素</summary>
    public Byte DefaultPixel { get; init; }

    /// <summary>合成方式</summary>
    public Jbig2Combine Combine { get; init; }

    /// <summary>灰度位平面是否 MMR 编码</summary>
    public Boolean Mmr { get; init; }

    /// <summary>是否启用网格跳过</summary>
    public Boolean EnableSkip { get; init; }
}

/// <summary>JBIG2 图案字典与半色调区域解码</summary>
internal static class Jbig2HalftoneDecoder
{
    /// <summary>图案字典集合位图的自适应像素</summary>
    /// <param name="patternWidth">图案宽度</param>
    /// <returns>AT 像素数组</returns>
    public static sbyte[] CollectiveAt(Int32 patternWidth) => [(sbyte)-patternWidth, 0, -3, -1, 2, -2, -2, -2];

    /// <summary>灰度位平面的自适应像素</summary>
    /// <param name="template">模板</param>
    /// <returns>AT 像素数组</returns>
    public static sbyte[] GrayscaleAt(Int32 template) => [(sbyte)(template <= 1 ? 3 : 2), -1, -3, -1, 2, -2, -2, -2];

    /// <summary>解码图案字典</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="patternWidth">图案宽度</param>
    /// <param name="patternHeight">图案高度</param>
    /// <param name="maxIndex">最大灰度索引</param>
    /// <param name="template">模板</param>
    /// <param name="budget">像素预算</param>
    /// <returns>图案数组</returns>
    public static Jbig2BitMap[] DecodePatterns(
        ref Jbig2MqDecoder mq,
        Int32 patternWidth,
        Int32 patternHeight,
        Int32 maxIndex,
        Int32 template,
        Jbig2Budget budget)
    {
        var count = maxIndex + 1;
        var contexts = new Byte[1 << Jbig2RegionDecoder.GenericContextBits(template)];
        var collective = Jbig2RegionDecoder.DecodeGeneric(
            ref mq, count * patternWidth, patternHeight, template, false, CollectiveAt(patternWidth), budget, null, contexts);

        return Slice(collective, count, patternWidth, patternHeight);
    }

    /// <summary>解码 MMR 图案字典</summary>
    /// <param name="data">MMR 数据</param>
    /// <param name="patternWidth">图案宽度</param>
    /// <param name="patternHeight">图案高度</param>
    /// <param name="maxIndex">最大灰度索引</param>
    /// <param name="budget">像素预算</param>
    /// <returns>图案数组</returns>
    public static Jbig2BitMap[] DecodePatternsMmr(
        ReadOnlySpan<Byte> data,
        Int32 patternWidth,
        Int32 patternHeight,
        Int32 maxIndex,
        Jbig2Budget budget)
    {
        var count = maxIndex + 1;
        var collective = Jbig2FaxDecoder.Decode(data, count * patternWidth, patternHeight, budget, out _);
        return Slice(collective, count, patternWidth, patternHeight);
    }

    /// <summary>解码半色调区域</summary>
    /// <param name="data">灰度位平面数据</param>
    /// <param name="options">区域参数</param>
    /// <param name="patterns">图案数组</param>
    /// <param name="budget">像素预算</param>
    /// <returns>区域位图</returns>
    public static Jbig2BitMap Decode(ReadOnlySpan<Byte> data, Jbig2HalftoneOptions options, Jbig2BitMap[] patterns, Jbig2Budget budget)
    {
        if (patterns == null || patterns.Length == 0) throw new InvalidDataException("JBIG2 半色调区域引用了空图案字典。");

        budget.Charge(options.Width, options.Height);
        var region = new Jbig2BitMap(options.Width, options.Height, options.DefaultPixel);

        Jbig2BitMap skip = null;
        if (options.EnableSkip)
        {
            budget.Charge(options.GridWidth, options.GridHeight);
            skip = new Jbig2BitMap(options.GridWidth, options.GridHeight);
            var patternWidth = patterns[0].Width;
            var patternHeight = patterns[0].Height;
            for (var row = 0; row < options.GridHeight; row++)
            {
                for (var col = 0; col < options.GridWidth; col++)
                {
                    var x = (options.GridX + (Int64)row * options.VectorY + (Int64)col * options.VectorX) >> 8;
                    var y = (options.GridY + (Int64)row * options.VectorX - (Int64)col * options.VectorY) >> 8;
                    if (x + patternWidth <= 0 || x >= options.Width || y + patternHeight <= 0 || y >= options.Height)
                        skip.Data[row * options.GridWidth + col] = 1;
                }
            }
        }

        var levels = DecodeGray(data, options, patterns.Length, skip, budget);

        for (var row = 0; row < options.GridHeight; row++)
        {
            for (var col = 0; col < options.GridWidth; col++)
            {
                var x = options.GridX + (Int64)row * options.VectorY + (Int64)col * options.VectorX;
                var y = options.GridY + (Int64)row * options.VectorX - (Int64)col * options.VectorY;
                var level = levels[row * options.GridWidth + col];
                if ((UInt32)level >= (UInt32)patterns.Length)
                    throw new InvalidDataException($"JBIG2 半色调灰度 {level} 超出 {patterns.Length} 个图案。");

                var px = x >> 8;
                var py = y >> 8;
                if (px >= options.Width || py >= options.Height || px + patterns[level].Width <= 0 || py + patterns[level].Height <= 0)
                    continue;

                region.Blend(patterns[level], (Int32)px, (Int32)py, options.Combine);
            }
        }

        return region;
    }

    private static Jbig2BitMap[] Slice(Jbig2BitMap collective, Int32 count, Int32 width, Int32 height)
    {
        var patterns = new Jbig2BitMap[count];
        for (var i = 0; i < count; i++) patterns[i] = collective.Crop(i * width, 0, width, height);
        return patterns;
    }

    private static Int32[] DecodeGray(ReadOnlySpan<Byte> data, Jbig2HalftoneOptions options, Int32 levels, Jbig2BitMap skip, Jbig2Budget budget)
    {
        var width = options.GridWidth;
        var height = options.GridHeight;
        var planes = 0;
        while (planes < 32 && 1L << planes < levels) planes++;
        planes = Math.Max(planes, 1);

        var contexts = new Byte[1 << Jbig2RegionDecoder.GenericContextBits(options.Template)];
        var at = GrayscaleAt(options.Template);
        var mq = new Jbig2MqDecoder(data);
        var mmrOffset = 0;

        var values = new Int32[checked(width * height)];
        var previous = new Byte[width * height];

        for (var bit = planes - 1; bit >= 0; bit--)
        {
            Jbig2BitMap plane;
            if (options.Mmr)
            {
                plane = Jbig2FaxDecoder.Decode(data.Slice(Math.Min(mmrOffset, data.Length)), width, height, budget, out var used);
                mmrOffset += used;
            }
            else
            {
                plane = Jbig2RegionDecoder.DecodeGeneric(
                    ref mq, width, height, options.Template, false, at, budget, skip, contexts);
            }

            if (bit < planes - 1)
            {
                for (var i = 0; i < plane.Data.Length; i++) plane.Data[i] ^= previous[i];
            }

            for (var i = 0; i < values.Length; i++) values[i] |= plane.Data[i] << bit;
            previous = plane.Data;
        }

        return values;
    }
}
