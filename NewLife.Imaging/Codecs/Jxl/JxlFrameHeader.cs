namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 帧头写入</summary>
/// <remarks>
/// 字段顺序对齐 libjxl <c>FrameHeader::VisitFields</c>，只覆盖本编码器实际使用的组合：
/// 模块化编码、常规帧、单 pass、无裁剪、无混合、无动画、末帧。
/// 环路滤波显式写成「关闭 Gaborish、EPF 迭代 0」，避免解码端对无损像素做平滑。
/// </remarks>
internal static class JxlFrameHeader
{
    /// <summary>写出帧头</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="groupSizeShift">组尺寸位移，组边长为 128 &lt;&lt; 位移</param>
    /// <param name="xybEncoded">图像元数据是否 XYB 编码；非 XYB 时帧头要写 color_transform 位</param>
    /// <param name="extraChannels">附加通道数量，用于补齐通道上采样与混合字段</param>
    public static void Write(JxlBitWriter writer, Int32 groupSizeShift, Boolean xybEncoded, Int32 extraChannels = 0)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (groupSizeShift is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(groupSizeShift));
        if (extraChannels is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(extraChannels));

        writer.WriteBit(false);                             // all_default
        writer.WriteBits(0, 2);                             // frame_type = 常规帧
        writer.WriteBit(true);                              // encoding = 模块化
        writer.WriteBits(0, 2);                             // flags = 0（U64 的 0 编码）
        if (!xybEncoded) writer.WriteBit(false);            // color_transform = 无
        writer.WriteBits(0, 2);                             // upsampling = 1
        for (var i = 0; i < extraChannels; i++) writer.WriteBits(0, 2);  // 附加通道上采样 = 1
        writer.WriteBits((UInt32)groupSizeShift, 2);        // group_size_shift
        writer.WriteBits(0, 2);                             // passes.num_passes = 1
        writer.WriteBit(false);                             // custom_size_or_origin
        writer.WriteBits(0, 2);                             // blending mode = replace
        for (var i = 0; i < extraChannels; i++) writer.WriteBits(0, 2);  // 附加通道混合 = replace
        writer.WriteBit(true);                              // is_last
        writer.WriteBits(0, 2);                             // name 长度 0

        // 环路滤波：关闭 Gaborish，EPF 迭代 0，无扩展字段
        writer.WriteBit(false);                             // all_default = false
        writer.WriteBit(false);                             // gab = false
        writer.WriteBits(0, 2);                             // epf_iters = 0

        writer.WriteBits(0, 2);                             // 帧头扩展段 = 0
    }
}
