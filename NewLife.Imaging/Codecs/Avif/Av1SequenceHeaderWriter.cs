using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 序列头写出器，与 <see cref="Av1FrameParser.ParseSequence"/> 对称</summary>
/// <remarks>
/// 只写 reduced_still_picture_header 的静态图形式（AVIF 主图即此形态）：
/// 序列级工具全关、无 film grain，色彩配置按调用方给定的位深/子采样写出。
/// </remarks>
internal static class Av1SequenceHeaderWriter
{
    /// <summary>写出序列头负载（不含 OBU 头）</summary>
    /// <param name="sequence">序列参数</param>
    /// <returns>序列头负载字节</returns>
    public static Byte[] Write(Av1SequenceInfo sequence)
    {
        if (sequence == null) throw new ArgumentNullException(nameof(sequence));

        var writer = new Av1BitWriter(32);

        writer.WriteBits((UInt32)sequence.SeqProfile, 3);
        writer.WriteBit(true);      // still_picture
        writer.WriteBit(true);      // reduced_still_picture_header
        // 最小级别（still picture 无需高等级）；仅用于实验
        writer.WriteBits(0, 5);    // seq_level_idx[0]

        // max_frame_width_minus_1 / max_frame_height_minus_1
        var widthBits = BitLength((UInt32)(sequence.MaxFrameWidth - 1));
        var heightBits = BitLength((UInt32)(sequence.MaxFrameHeight - 1));
        writer.WriteBits((UInt32)(widthBits - 1), 4);
        writer.WriteBits((UInt32)(heightBits - 1), 4);
        writer.WriteBits((UInt32)(sequence.MaxFrameWidth - 1), widthBits);
        writer.WriteBits((UInt32)(sequence.MaxFrameHeight - 1), heightBits);

        // 序列级工具：全部关闭，保持最小编码路径
        writer.WriteBit(false);     // use_128x128_superblock
        writer.WriteBit(false);     // enable_filter_intra
        writer.WriteBit(false);     // enable_intra_edge_filter
        writer.WriteBit(false);     // enable_superres
        writer.WriteBit(false);     // enable_cdef
        writer.WriteBit(false);     // enable_restoration

        WriteColorConfig(writer, sequence);

        writer.WriteBit(false);     // film_grain_params_present
        writer.WriteBit(true);      // trailing_bits 终止位
        writer.ByteAlign();

        return writer.ToArray();
    }

    private static void WriteColorConfig(Av1BitWriter writer, Av1SequenceInfo sequence)
    {
        var highBitDepth = sequence.BitDepth > 8;
        writer.WriteBit(highBitDepth);
        if (sequence.SeqProfile == 2 && highBitDepth) writer.WriteBit(sequence.BitDepth == 12);

        if (sequence.SeqProfile != 1) writer.WriteBit(sequence.Monochrome);

        // 不写色彩描述三要素，解码侧按未描述处理（由容器 nclx 提供）
        writer.WriteBit(false);     // color_description_present_flag

        if (sequence.Monochrome)
        {
            writer.WriteBit(false);     // color_range = studio

            return;
        }

        // 规范未描述色彩时，子采样由档次隐含：profile 0 固定 4:2:0，profile 1 固定 4:4:4，
        // profile 2 才显式写出（12 位时可再细分 4:2:2 / 4:4:0）。这与解析器的分支一一对应。
        writer.WriteBit(false);     // color_range = studio
        var subX = sequence.SubsamplingX;
        var subY = sequence.SubsamplingY;
        if (sequence.SeqProfile == 0)
        {
            subX = 1;
            subY = 1;
        }
        else if (sequence.SeqProfile == 1)
        {
            subX = 0;
            subY = 0;
        }
        else if (sequence.BitDepth == 12 && (sequence.SubsamplingX != 1 || sequence.SubsamplingY != 1))
        {
            writer.WriteBit(sequence.SubsamplingX != 0);
            writer.WriteBit(sequence.SubsamplingX != 0 && sequence.SubsamplingY != 0);
        }

        // 与解析器对齐：子采样同时存在时写 chroma_sample_position(2)，随后写 separate_uv_delta_q(1)
        if (subX != 0 && subY != 0) writer.WriteBits((UInt32)(sequence.ChromaSamplePosition & 3), 2);
        writer.WriteBit(sequence.SeparateUvDeltaQ);
    }

    private static Int32 BitLength(UInt32 value)
    {
        var bits = 1;
        while (value >> bits != 0) bits++;

        return bits;
    }
}
