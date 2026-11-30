namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>标量裁剪与位深换算辅助</summary>
/// <remarks>net45/netstandard2.0 没有 Math.Clamp，全部集中到这里，避免条件编译。</remarks>
internal static class HevcMath
{
    /// <summary>把值裁剪到 [minimum, maximum]</summary>
    /// <param name="value">输入值</param>
    /// <param name="minimum">下限</param>
    /// <param name="maximum">上限</param>
    /// <returns>裁剪结果</returns>
    public static Int32 Clip(Int32 value, Int32 minimum, Int32 maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;

    /// <summary>把 16 位样本换算到指定位深</summary>
    /// <param name="value">0~65535 的样本</param>
    /// <param name="bitDepth">目标位深</param>
    /// <returns>目标位深的样本</returns>
    public static Int32 FromU16(UInt16 value, Int32 bitDepth) => ((Int32)value * ((1 << bitDepth) - 1) + 32767) / 65535;

    /// <summary>把 8 位样本换算到指定位深</summary>
    /// <param name="value">0~255 的样本</param>
    /// <param name="bitDepth">目标位深</param>
    /// <returns>目标位深的样本</returns>
    public static Int32 FromU8(Int32 value, Int32 bitDepth) => bitDepth == 8 ? value : (value * ((1 << bitDepth) - 1) + 127) / 255;
}
