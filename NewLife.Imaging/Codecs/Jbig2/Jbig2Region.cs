using System;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>JBIG2 通用区域与细化区域解码</summary>
/// <remarks>
/// 用“邻域抽头”描述模板：每个抽头给出源位图中的偏移和写入上下文的位号，
/// 自适应像素用 AT 偏移替换同位置的固定抽头。模板坐标来自 ITU-T T.88
/// 图 4~7 与图 12~15。
/// </remarks>
internal static class Jbig2RegionDecoder
{
    private readonly struct Tap
    {
        public readonly sbyte X;
        public readonly sbyte Y;
        public readonly Byte Bit;
        public readonly Byte At;
        public readonly Byte Source;

        public Tap(Int32 x, Int32 y, Int32 bit, Int32 at = -1, Int32 source = 0)
        {
            X = (sbyte)x;
            Y = (sbyte)y;
            Bit = (Byte)bit;
            At = at < 0 ? (Byte)0xFF : (Byte)at;
            Source = (Byte)source;
        }
    }

    private static readonly Tap[] Template0 =
    [
        new(-2, -2, 15, 3), new(-1, -2, 14), new(0, -2, 13), new(1, -2, 12), new(2, -2, 11, 2), new(-3, -1, 10, 1),
        new(-2, -1, 9), new(-1, -1, 8), new(0, -1, 7), new(1, -1, 6), new(2, -1, 5), new(3, -1, 4, 0),
        new(-4, 0, 3), new(-3, 0, 2), new(-2, 0, 1), new(-1, 0, 0),
    ];

    private static readonly Tap[] Template1 =
    [
        new(-1, -2, 12), new(0, -2, 11), new(1, -2, 10), new(2, -2, 9), new(-2, -1, 8), new(-1, -1, 7),
        new(0, -1, 6), new(1, -1, 5), new(2, -1, 4), new(3, -1, 3, 0), new(-3, 0, 2), new(-2, 0, 1), new(-1, 0, 0),
    ];

    private static readonly Tap[] Template2 =
    [
        new(-1, -2, 9), new(0, -2, 8), new(1, -2, 7), new(-2, -1, 6), new(-1, -1, 5), new(0, -1, 4),
        new(1, -1, 3), new(2, -1, 2, 0), new(-2, 0, 1), new(-1, 0, 0),
    ];

    private static readonly Tap[] Template3 =
    [
        new(-3, -1, 9), new(-2, -1, 8), new(-1, -1, 7), new(0, -1, 6), new(1, -1, 5), new(2, -1, 4, 0),
        new(-4, 0, 3), new(-3, 0, 2), new(-2, 0, 1), new(-1, 0, 0),
    ];

    private static readonly Tap[] RefineTemplate0 =
    [
        new(-1, -1, 12, 0), new(0, -1, 11), new(1, -1, 10), new(-1, 0, 9),
        new(-1, -1, 8, 1, 1), new(0, -1, 7, -1, 1), new(1, -1, 6, -1, 1), new(-1, 0, 5, -1, 1),
        new(0, 0, 4, -1, 1), new(1, 0, 3, -1, 1), new(-1, 1, 2, -1, 1), new(0, 1, 1, -1, 1), new(1, 1, 0, -1, 1),
    ];

    private static readonly Tap[] RefineTemplate1 =
    [
        new(-1, -1, 9), new(0, -1, 8), new(1, -1, 7), new(-1, 0, 6),
        new(0, -1, 5, -1, 1), new(-1, 0, 4, -1, 1), new(0, 0, 3, -1, 1), new(1, 0, 2, -1, 1),
        new(0, 1, 1, -1, 1), new(1, 1, 0, -1, 1),
    ];

    private static readonly Int32[] TypicalContexts = [0x9B25, 0x0795, 0x00E5, 0x0195];
    private static readonly Int32[] RefineTypicalContexts = [0x0010, 0x0004];

    /// <summary>获取通用区域模板的上下文位数</summary>
    /// <param name="template">模板号 0~3</param>
    /// <returns>上下文位数</returns>
    public static Int32 GenericContextBits(Int32 template) => template switch
    {
        0 => 16,
        1 => 13,
        2 or 3 => 10,
        _ => throw new ArgumentOutOfRangeException(nameof(template)),
    };

    /// <summary>获取细化区域模板的上下文位数</summary>
    /// <param name="template">模板号 0~1</param>
    /// <returns>上下文位数</returns>
    public static Int32 RefineContextBits(Int32 template) => template switch
    {
        0 => 13,
        1 => 10,
        _ => throw new ArgumentOutOfRangeException(nameof(template)),
    };

    /// <summary>解码通用区域</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="template">模板号</param>
    /// <param name="typicalPrediction">是否启用典型预测</param>
    /// <param name="at">自适应像素偏移</param>
    /// <param name="budget">像素预算</param>
    /// <param name="skip">跳过位图，可为空</param>
    /// <param name="contexts">可复用的上下文数组，可为空</param>
    /// <returns>位图</returns>
    public static Jbig2BitMap DecodeGeneric(
        ref Jbig2MqDecoder mq,
        Int32 width,
        Int32 height,
        Int32 template,
        Boolean typicalPrediction,
        scoped ReadOnlySpan<sbyte> at,
        Jbig2Budget budget,
        Jbig2BitMap skip = null,
        Byte[] contexts = null)
    {
        var taps = template switch
        {
            0 => Template0,
            1 => Template1,
            2 => Template2,
            3 => Template3,
            _ => throw new ArgumentOutOfRangeException(nameof(template)),
        };
        if (template == 0 && at.Length < 8) throw new ArgumentException("模板 0 需要 4 个自适应像素。", nameof(at));
        if (template is 1 or 2 or 3 && at.Length < 2) throw new ArgumentException("该模板需要 1 个自适应像素。", nameof(at));
        if (skip != null && (skip.Width != width || skip.Height != height))
            throw new ArgumentException("跳过位图必须与区域尺寸一致。", nameof(skip));

        budget.Charge(width, height);
        var states = contexts ?? new Byte[1 << GenericContextBits(template)];
        if (states.Length < 1 << GenericContextBits(template))
            throw new ArgumentException("通用区域上下文数组过小。", nameof(contexts));

        var bitmap = new Jbig2BitMap(width, height);
        var sltp = TypicalContexts[template];
        var ltp = 0;

        for (var y = 0; y < height; y++)
        {
            if (typicalPrediction && mq.Decode(states, sltp) != 0) ltp ^= 1;

            if (ltp == 1)
            {
                if (y > 0) Array.Copy(bitmap.Data, (y - 1) * width, bitmap.Data, y * width, width);
                continue;
            }

            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                if (skip != null && skip.Data[row + x] != 0) continue;
                bitmap.Data[row + x] = (Byte)mq.Decode(states, Context(bitmap, x, y, taps, at));
            }
        }

        return bitmap;
    }

    /// <summary>解码细化区域</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="template">模板号</param>
    /// <param name="reference">参考位图</param>
    /// <param name="dx">参考图水平偏移</param>
    /// <param name="dy">参考图垂直偏移</param>
    /// <param name="typicalPrediction">是否启用典型预测</param>
    /// <param name="at">自适应像素偏移</param>
    /// <param name="budget">像素预算</param>
    /// <param name="contexts">可复用的上下文数组，可为空</param>
    /// <returns>位图</returns>
    public static Jbig2BitMap DecodeRefine(
        ref Jbig2MqDecoder mq,
        Int32 width,
        Int32 height,
        Int32 template,
        Jbig2BitMap reference,
        Int32 dx,
        Int32 dy,
        Boolean typicalPrediction,
        scoped ReadOnlySpan<sbyte> at,
        Jbig2Budget budget,
        Byte[] contexts = null)
    {
        if (reference == null) throw new ArgumentNullException(nameof(reference));

        var taps = template switch
        {
            0 => RefineTemplate0,
            1 => RefineTemplate1,
            _ => throw new ArgumentOutOfRangeException(nameof(template)),
        };
        if (template == 0 && at.Length < 4) throw new ArgumentException("细化模板 0 需要 2 个自适应像素。", nameof(at));

        budget.Charge(width, height);
        var states = contexts ?? new Byte[1 << RefineContextBits(template)];
        if (states.Length < 1 << RefineContextBits(template))
            throw new ArgumentException("细化区域上下文数组过小。", nameof(contexts));

        var bitmap = new Jbig2BitMap(width, height);
        var sltp = RefineTypicalContexts[template];
        var ltp = 0;

        for (var y = 0; y < height; y++)
        {
            if (typicalPrediction && mq.Decode(states, sltp) != 0) ltp ^= 1;

            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var rx = x - dx;
                var ry = y - dy;

                if (ltp == 1 && TryUniform(reference, rx, ry, out var value))
                {
                    bitmap.Data[row + x] = value;
                    continue;
                }

                bitmap.Data[row + x] = (Byte)mq.Decode(states, RefineContext(bitmap, x, y, reference, rx, ry, taps, at));
            }
        }

        return bitmap;
    }

    private static Boolean TryUniform(Jbig2BitMap reference, Int32 x, Int32 y, out Byte value)
    {
        var sum = reference.Get(x - 1, y - 1) + reference.Get(x, y - 1) + reference.Get(x + 1, y - 1)
                + reference.Get(x - 1, y) + reference.Get(x, y) + reference.Get(x + 1, y)
                + reference.Get(x - 1, y + 1) + reference.Get(x, y + 1) + reference.Get(x + 1, y + 1);

        value = (Byte)(sum == 9 ? 1 : 0);
        return sum is 0 or 9;
    }

    private static Int32 Context(Jbig2BitMap bitmap, Int32 x, Int32 y, Tap[] taps, ReadOnlySpan<sbyte> at)
    {
        var context = 0;
        foreach (var tap in taps)
        {
            var dx = tap.At != 0xFF ? at[tap.At * 2] : tap.X;
            var dy = tap.At != 0xFF ? at[tap.At * 2 + 1] : tap.Y;
            context |= bitmap.Get(x + dx, y + dy) << tap.Bit;
        }

        return context;
    }

    private static Int32 RefineContext(Jbig2BitMap bitmap, Int32 x, Int32 y, Jbig2BitMap reference, Int32 rx, Int32 ry, Tap[] taps, ReadOnlySpan<sbyte> at)
    {
        var context = 0;
        foreach (var tap in taps)
        {
            var dx = tap.At != 0xFF ? at[tap.At * 2] : tap.X;
            var dy = tap.At != 0xFF ? at[tap.At * 2 + 1] : tap.Y;
            var value = tap.Source == 0 ? bitmap.Get(x + dx, y + dy) : reference.Get(rx + dx, ry + dy);
            context |= value << tap.Bit;
        }

        return context;
    }
}
