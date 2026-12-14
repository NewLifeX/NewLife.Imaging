using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧头写出器，与 <see cref="Av1FrameParser.ParseFrame"/> 对称</summary>
/// <remarks>
/// 只写 reduced_still_picture_header 的静态图关键帧，且限定为最简单的合法组合：
/// 单 tile、无分段、无 delta Q/loop filter、base_q_idx 由调用方给定（0 为无损）。
/// 序列级工具全关时，帧头只需表达尺寸、量化与 tile 布局。
/// </remarks>
internal static class Av1FrameHeaderWriter
{
    /// <summary>写出帧头（不含 tile 数据负载）</summary>
    /// <param name="sequence">序列头参数（决定位深、子采样与超块尺寸）</param>
    /// <param name="baseQIndex">基础量化索引，0 表示无损</param>
    /// <param name="disableCdfUpdate">是否禁用 CDF 自适应</param>
    /// <returns>帧头比特流（已字节对齐）</returns>
    public static Byte[] Write(Av1SequenceInfo sequence, Int32 baseQIndex = 0, Boolean disableCdfUpdate = false)
    {
        if (sequence == null) throw new ArgumentNullException(nameof(sequence));
        if (baseQIndex is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(baseQIndex));

        var writer = new Av1BitWriter(32);

        // ---- uncompressed_header ----
        writer.WriteBit(disableCdfUpdate);
        // seq_force_screen_content_tools == 2 时帧头写 allow_screen_content_tools
        writer.WriteBit(false);

        // 无超分辨率：尺寸取序列头
        // render_size：不写
        writer.WriteBit(false);

        // ---- tile_info ----
        WriteTileInfo(writer, sequence);

        // ---- quantization_params ----
        writer.WriteBits((UInt32)baseQIndex, 8);
        writer.WriteBit(false);     // delta_q_y_dc (ReadDeltaQ：首比特 0 表示 0)

        if (!sequence.Monochrome)
        {
            if (sequence.SeparateUvDeltaQ) writer.WriteBit(false);  // diff_uv_delta
            writer.WriteBit(false);     // delta_q_u_dc
            writer.WriteBit(false);     // delta_q_u_ac
            // diffUv=0 时 V 复制自 U，无需再写
        }

        writer.WriteBit(false);     // using_qmatrix

        // ---- segmentation_params ----
        writer.WriteBit(false);     // segmentation_enabled

        // base_q_idx > 0 时写 delta_q_present（本编码器不启用块级增量 Q）
        if (baseQIndex > 0) writer.WriteBit(false);

        // ---- loop_filter_params / cdef / restoration ----
        // 序列级 CDEF 与环路恢复关闭，仅按解析器的 CodedLossless 判定决定是否写环路滤波字段
        var codedLossless = baseQIndex == 0;
        if (!codedLossless) WriteLoopFilter(writer, sequence, baseQIndex);

        // ---- tx_mode：无损时隐含 ONLY_4X4，不写；否则写 1 位（0=LARGEST）----
        if (!codedLossless) writer.WriteBit(false);

        writer.WriteBit(false);     // reduced_tx_set

        writer.ByteAlign();

        return writer.ToArray();
    }

    private static void WriteTileInfo(Av1BitWriter writer, Av1SequenceInfo sequence)
    {
        // 单 tile：uniform=1，行列 log2 都停在最小值（各写一个 0 位表示不再递增）
        writer.WriteBit(true);

        var sbCols = TileSuperBlockCount(sequence.MaxFrameWidth, sequence.Use128SuperBlock);
        var sbRows = TileSuperBlockCount(sequence.MaxFrameHeight, sequence.Use128SuperBlock);
        var sbShift = sequence.Use128SuperBlock ? 5 : 4;
        var sbSize = sbShift + 2;

        var minLog2TileCols = TileLog2(4096 >> sbSize, sbCols);
        var maxLog2TileCols = TileLog2(1, Math.Min(sbCols, 64));
        var maxLog2TileRows = TileLog2(1, Math.Min(sbRows, 64));
        var maxTileAreaSb = 4096 * 2304 >> (2 * sbSize);
        var minLog2Tiles = Math.Max(minLog2TileCols, TileLog2(maxTileAreaSb, sbRows * sbCols));

        for (var log2 = minLog2TileCols; log2 < maxLog2TileCols; log2++) writer.WriteBit(false);

        var minLog2TileRows = Math.Max(minLog2Tiles - minLog2TileCols, 0);
        for (var log2 = minLog2TileRows; log2 < maxLog2TileRows; log2++) writer.WriteBit(false);

        // 单 tile 无 tile_start_and_end_present 与 tile_size 字段
    }

    private static void WriteLoopFilter(Av1BitWriter writer, Av1SequenceInfo sequence, Int32 baseQIndex)
    {
        // level_y：无损时取 0
        var level = baseQIndex == 0 ? 0 : 1;

        // 字段布局与 Av1FrameParser.ReadLoopFilter 对称：始终写 level_y / level_u；
        // 非单色且 y/u 任一非零时再写 level_v / level_uv
        writer.WriteBits((UInt32)level, 6);     // level_y
        writer.WriteBits((UInt32)level, 6);     // level_u
        if (!sequence.Monochrome && level != 0)
        {
            writer.WriteBits((UInt32)level, 6);     // level_v
            writer.WriteBits((UInt32)level, 6);     // level_uv
        }

        writer.WriteBits(0, 3);     // sharpness
        writer.WriteBit(false);     // loop_filter_delta_enabled
    }

    private static Int32 TileSuperBlockCount(Int32 pixels, Boolean use128)
    {
        var mi = 2 * ((pixels + 7) >> 3);

        return use128 ? (mi + 31) >> 5 : (mi + 15) >> 4;
    }

    private static Int32 TileLog2(Int32 baseValue, Int32 count)
    {
        var log2 = 0;
        while (baseValue * (1 << (log2 + 1)) <= count) log2++;

        return log2;
    }
}
