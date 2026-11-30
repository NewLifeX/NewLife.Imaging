using System;
using System.Buffers;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>JBIG2 区域合成方式</summary>
internal enum Jbig2Combine
{
    /// <summary>按位或</summary>
    Or = 0,

    /// <summary>按位与</summary>
    And = 1,

    /// <summary>按位异或</summary>
    Xor = 2,

    /// <summary>按位同或</summary>
    Xnor = 3,

    /// <summary>直接覆盖</summary>
    Replace = 4,
}

/// <summary>JBIG2 双值位图</summary>
/// <remarks>每像素一个字节，1 表示黑、0 表示白，行跨度等于宽度。</remarks>
internal sealed class Jbig2BitMap
{
    /// <summary>1x1 空白位图，用作未解码符号的占位</summary>
    public static Jbig2BitMap Empty { get; } = new(1, 1);

    #region 属性
    /// <summary>像素宽度</summary>
    public Int32 Width { get; }

    /// <summary>像素高度</summary>
    public Int32 Height { get; }

    /// <summary>像素数据，按行优先排列</summary>
    public Byte[] Data { get; }
    #endregion

    #region 构造
    /// <summary>实例化位图</summary>
    /// <param name="width">像素宽度</param>
    /// <param name="height">像素高度</param>
    /// <param name="fill">初始像素值，0 白、1 黑</param>
    public Jbig2BitMap(Int32 width, Int32 height, Byte fill = 0)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "JBIG2 位图尺寸必须为正。");
        if ((Int64)width * height > Jbig2Limits.MaxPixels)
            throw new InvalidDataException($"JBIG2 位图 {width}x{height} 超过单张位图上限 {Jbig2Limits.MaxPixels} 像素。");

        Width = width;
        Height = height;
        Data = new Byte[width * height];
        if (fill != 0)
        {
            for (var i = 0; i < Data.Length; i++) Data[i] = fill;
        }
    }
    #endregion

    #region 方法
    /// <summary>读取指定像素，越界按白色处理</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <returns>像素值，0 或 1</returns>
    public Byte Get(Int32 x, Int32 y)
    {
        if ((UInt32)x >= (UInt32)Width || (UInt32)y >= (UInt32)Height) return 0;

        return Data[y * Width + x];
    }

    /// <summary>把另一个位图按合成方式叠加到当前位图</summary>
    /// <param name="source">源位图</param>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="combine">合成方式</param>
    public void Blend(Jbig2BitMap source, Int32 x, Int32 y, Jbig2Combine combine)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var left = Math.Max(0, x);
        var top = Math.Max(0, y);
        var right = Math.Min(Width, x + source.Width);
        var bottom = Math.Min(Height, y + source.Height);
        if (left >= right || top >= bottom) return;

        for (var row = top; row < bottom; row++)
        {
            var src = (row - y) * source.Width - x;
            var dst = row * Width;
            for (var col = left; col < right; col++)
            {
                var value = source.Data[src + col];
                ref var current = ref Data[dst + col];
                current = combine switch
                {
                    Jbig2Combine.Or => (Byte)(current | value),
                    Jbig2Combine.And => (Byte)(current & value),
                    Jbig2Combine.Xor => (Byte)(current ^ value),
                    Jbig2Combine.Xnor => (Byte)(current ^ value ^ 1),
                    _ => value,
                };
            }
        }
    }

    /// <summary>展开为 8 位灰度，黑 0、白 255</summary>
    /// <param name="destination">目标缓冲，长度至少为 Width*Height</param>
    public void ExpandGray8(Span<Byte> destination)
    {
        if (destination.Length < Data.Length) throw new ArgumentException("目标缓冲不足以容纳灰度位图。", nameof(destination));

        var data = Data;
        for (var i = 0; i < data.Length; i++) destination[i] = data[i] == 0 ? (Byte)255 : (Byte)0;
    }

    /// <summary>复制指定区域到新位图</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <returns>新位图</returns>
    public Jbig2BitMap Crop(Int32 x, Int32 y, Int32 width, Int32 height)
    {
        var result = new Jbig2BitMap(width, height);
        for (var row = 0; row < height; row++)
        {
            for (var col = 0; col < width; col++) result.Data[row * width + col] = Get(x + col, y + row);
        }

        return result;
    }
    #endregion
}

/// <summary>JBIG2 资源上限</summary>
internal static class Jbig2Limits
{
    /// <summary>单张位图最大像素数</summary>
    public const Int32 MaxPixels = 1 << 28;

    /// <summary>半色调网格最大单元数</summary>
    public const Int32 MaxHalftoneCells = 1 << 24;

    /// <summary>一次解码的最小像素预算</summary>
    public const Int64 MinBudget = 1L << 26;

    /// <summary>按页面尺寸计算一次解码的像素预算</summary>
    /// <param name="width">页面宽度</param>
    /// <param name="height">页面高度</param>
    /// <returns>像素预算</returns>
    public static Int64 BudgetFor(Int32 width, Int32 height) => Math.Max(MinBudget, (Int64)width * height * 4);
}

/// <summary>JBIG2 解码像素预算</summary>
internal sealed class Jbig2Budget
{
    private readonly Int64 _total;
    private Int64 _remaining;

    /// <summary>实例化预算</summary>
    /// <param name="total">总像素数</param>
    public Jbig2Budget(Int64 total)
    {
        _total = total;
        _remaining = total;
    }

    /// <summary>不受限预算，供单元测试单步调用</summary>
    /// <returns>预算实例</returns>
    public static Jbig2Budget Unlimited() => new(Int64.MaxValue);

    /// <summary>预扣一次解码的像素数</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    public void Charge(Int32 width, Int32 height)
    {
        var pixels = (Int64)width * height;
        if (pixels > _remaining)
            throw new InvalidDataException($"JBIG2 流请求解码 {pixels} 像素，超过剩余预算 {_remaining}（总计 {_total}）。");

        _remaining -= pixels;
    }
}
