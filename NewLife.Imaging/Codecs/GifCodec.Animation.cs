using System.Buffers;

using NewLife.Imaging.Codecs.Gif;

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

        GifEncoder.EncodeAnimation(frames, delays, loopCount, writer);
    }

    #endregion
}
