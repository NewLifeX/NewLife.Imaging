using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>GIF 动画编码</summary>
/// <remarks>
/// 每帧使用独立局部调色板（最多 256 色），所有帧必须是相同尺寸。
/// 输出包含 NETSCAPE2.0 循环扩展与逐帧图形控制扩展，延时单位为毫秒（内部换算成 GIF 的 1/100 秒）。
/// </remarks>
public sealed partial class GifCodec
{
    #region 动画编码
    /// <summary>把多帧图像编码为 GIF 动画</summary>
    /// <param name="frames">帧序列，至少一帧，尺寸必须一致</param>
    /// <param name="delayMilliseconds">每帧延时（毫秒），内部按 10 毫秒取整</param>
    /// <param name="loopCount">循环次数，0 表示无限循环</param>
    /// <returns>GIF 动画字节数组</returns>
    public Byte[] EncodeAnimation(IReadOnlyList<ImageFrame> frames, Int32 delayMilliseconds = 100, Int32 loopCount = 0)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));

        var first = frames.Count > 0 ? frames[0] : null;
        var capacity = first == null ? 1024 : Math.Min(Int32.MaxValue - 64, (Int64)first.Width * first.Height * frames.Count + 1024);
        using var writer = new CodecBufferWriter((Int32)capacity);
        EncodeAnimation(frames, writer, delayMilliseconds, loopCount);

        return writer.ToArray();
    }

    /// <summary>把多帧图像编码为 GIF 动画并写入目标缓冲</summary>
    /// <param name="frames">帧序列，至少一帧，尺寸必须一致</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="delayMilliseconds">每帧延时（毫秒），内部按 10 毫秒取整</param>
    /// <param name="loopCount">循环次数，0 表示无限循环</param>
    public void EncodeAnimation(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> writer, Int32 delayMilliseconds = 100, Int32 loopCount = 0)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (delayMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(delayMilliseconds), delayMilliseconds, "Delay must not be negative");

        var delays = new Int32[frames.Count];
        for (var i = 0; i < delays.Length; i++) delays[i] = delayMilliseconds;

        WriteAnimation(frames, delays, loopCount, writer);
    }

    /// <summary>按逐帧延时写入 GIF 动画</summary>
    /// <param name="frames">帧序列</param>
    /// <param name="delays">每帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="interlaced">是否输出隔行帧</param>
    /// <param name="maxColors">调色板颜色上限</param>
    /// <param name="dither">是否启用误差扩散抖动</param>
    internal void WriteAnimation(IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, Boolean interlaced = false, Int32 maxColors = 256, Boolean dither = false)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (delays == null) throw new ArgumentNullException(nameof(delays));
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (frames.Count == 0) throw new ArgumentException("At least one frame is required", nameof(frames));
        if (delays.Count != frames.Count) throw new ArgumentException("Delays must match frames", nameof(delays));
        if (loopCount < 0) throw new ArgumentOutOfRangeException(nameof(loopCount), loopCount, "Loop count must not be negative");

        var width = frames[0].Width;
        var height = frames[0].Height;
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (frame == null) throw new ArgumentException("Frame must not be null", nameof(frames));
            if (frame.Width != width || frame.Height != height) throw new ArgumentException("All frames must have the same size", nameof(frames));
            if (delays[i] < 0) throw new ArgumentOutOfRangeException(nameof(delays), delays[i], "Delay must not be negative");
        }

        WriteAnimatedHeader(writer, width, height);
        WriteLoopExtension(writer, loopCount);

        var pixelCount = width * height;

        var pool = ArrayPool<Byte>.Shared;
        var indices = pool.Rent(pixelCount);
        var row = pool.Rent(width * 3);
        try
        {
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = dither ? ImageProcessor.Quantize(frames[i], maxColors, true) : frames[i];
                var (palette, colorCount) = Quantize(frame, row, indices, pixelCount, maxColors);
                WriteControlExtension(writer, Math.Max(0, delays[i] / 10));
                WriteFrameWithPalette(writer, new ReadOnlySpan<Byte>(indices, 0, pixelCount), width, height, colorCount, palette, interlaced);
            }
        }
        finally
        {
            pool.Return(row);
            pool.Return(indices);
        }

        writer.WriteByteValue(0x3B); // 文件结束符
    }

    /// <summary>写入逻辑屏幕描述符，动画不设全局调色板</summary>
    private static void WriteAnimatedHeader(IBufferWriter<Byte> writer, Int32 width, Int32 height)
    {
        var span = writer.GetSpan(13);
        span[0] = (Byte)'G'; span[1] = (Byte)'I'; span[2] = (Byte)'F';
        span[3] = (Byte)'8'; span[4] = (Byte)'7'; span[5] = (Byte)'a';
        span[6] = (Byte)(width & 0xFF);
        span[7] = (Byte)((width >> 8) & 0xFF);
        span[8] = (Byte)(height & 0xFF);
        span[9] = (Byte)((height >> 8) & 0xFF);
        span[10] = 0x70;    // 无全局调色板，颜色分辨率 8 位
        span[11] = 0;       // 背景色索引
        span[12] = 0;       // 像素宽高比
        writer.Advance(13);
    }

    /// <summary>写入 NETSCAPE2.0 循环扩展</summary>
    private static void WriteLoopExtension(IBufferWriter<Byte> writer, Int32 loopCount)
    {
        var span = writer.GetSpan(19);
        span[0] = 0x21;
        span[1] = 0xFF;
        span[2] = 11;
        span[3] = (Byte)'N'; span[4] = (Byte)'E'; span[5] = (Byte)'T'; span[6] = (Byte)'S';
        span[7] = (Byte)'C'; span[8] = (Byte)'A'; span[9] = (Byte)'P'; span[10] = (Byte)'E';
        span[11] = (Byte)'2'; span[12] = (Byte)'.'; span[13] = (Byte)'0';
        span[14] = 3;
        span[15] = 1;
        span[16] = (Byte)(loopCount & 0xFF);
        span[17] = (Byte)((loopCount >> 8) & 0xFF);
        span[18] = 0;
        writer.Advance(19);
    }

    /// <summary>写入图形控制扩展（处置方式 1，无透明色）</summary>
    private static void WriteControlExtension(IBufferWriter<Byte> writer, Int32 delay)
    {
        var span = writer.GetSpan(8);
        span[0] = 0x21;
        span[1] = 0xF9;
        span[2] = 4;
        span[3] = 0x04;     // 处置方式 1：保留当前帧
        span[4] = (Byte)(delay & 0xFF);
        span[5] = (Byte)((delay >> 8) & 0xFF);
        span[6] = 0;        // 透明色索引
        span[7] = 0;        // 块结束
        writer.Advance(8);
    }

    /// <summary>写入带局部调色板的图像帧</summary>
    private static void WriteFrameWithPalette(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> indices, Int32 width, Int32 height, Int32 colorCount, Byte[] palette, Boolean interlaced)
    {
        var bits = 1;
        while ((1 << bits) < colorCount) bits++;

        var span = writer.GetSpan(10 + palette.Length);
        span[0] = 0x2C;     // 图像描述符
        span[1] = 0; span[2] = 0;
        span[3] = 0; span[4] = 0;
        span[5] = (Byte)(width & 0xFF);
        span[6] = (Byte)((width >> 8) & 0xFF);
        span[7] = (Byte)(height & 0xFF);
        span[8] = (Byte)((height >> 8) & 0xFF);
        span[9] = (Byte)(0x80 | (interlaced ? 0x40 : 0) | (bits - 1));   // 局部调色板 + 可选隔行
        palette.AsSpan().CopyTo(span[10..]);
        writer.Advance(10 + palette.Length);

        WriteLzw(writer, indices, width, height, colorCount, interlaced);
    }
    #endregion
}
