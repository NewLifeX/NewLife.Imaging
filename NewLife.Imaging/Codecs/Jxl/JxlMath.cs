namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 编解码用整数工具</summary>
/// <remarks>主包需兼容 net45，不能依赖 .NET 7 才有的 <c>BitOperations</c>，这里用移位分支实现。</remarks>
internal static class JxlMath
{
    /// <summary>取以 2 为底的对数并向下取整</summary>
    /// <param name="value">正整数</param>
    /// <returns>对数值，0 返回 0</returns>
    public static Int32 FloorLog2(UInt32 value)
    {
        var result = 0;
        if (value >= 1u << 16)
        {
            value >>= 16;
            result += 16;
        }
        if (value >= 1u << 8)
        {
            value >>= 8;
            result += 8;
        }
        if (value >= 1u << 4)
        {
            value >>= 4;
            result += 4;
        }
        if (value >= 1u << 2)
        {
            value >>= 2;
            result += 2;
        }
        if (value >= 1u << 1) result += 1;

        return result;
    }

    /// <summary>取以 2 为底的对数并向上取整</summary>
    /// <param name="value">非负整数</param>
    /// <returns>对数值，不超过 1 时返回 0</returns>
    public static Int32 CeilLog2(Int32 value) => value <= 1 ? 0 : FloorLog2((UInt32)value - 1) + 1;

    /// <summary>把有符号整数折叠为无符号（非负按 2x，负数按 -2x-1）</summary>
    /// <param name="value">有符号值</param>
    /// <returns>折叠后的无符号值</returns>
    public static UInt32 PackSigned(Int32 value) => (UInt32)((value << 1) ^ (value >> 31));

    /// <summary>还原 <see cref="PackSigned"/> 的折叠</summary>
    /// <param name="value">折叠后的无符号值</param>
    /// <returns>有符号值</returns>
    public static Int32 UnpackSigned(UInt32 value) => (Int32)((value >> 1) ^ (UInt32)(-(Int32)(value & 1)));
}
