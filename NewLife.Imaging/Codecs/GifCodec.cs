using System.Buffers;

using NewLife.Imaging.Codecs.Gif;

namespace NewLife.Imaging.Codecs;

/// <summary>GIF 编解码器</summary>
/// <remarks>
/// 纯托管实现：解码支持 GIF87a/89a、透明色、隔行与动画帧；
/// 编码使用中位切割量化到 256 色 + 自研 LZW 压缩，支持单帧与多帧动画。
/// </remarks>
public sealed partial class GifCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "GIF";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["gif"];

    /// <inheritdoc />
    public override String MediaType => "image/gif";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 GIF87a 或 GIF89a 标识开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 GIF 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 6) return false;

        return data[0] == 'G' && data[1] == 'I' && data[2] == 'F' && data[3] == '8' &&
            (data[4] == '7' || data[4] == '9') && data[5] == 'a';
    }

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "GIF";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 GIF 数据解码为图像帧</summary>
    /// <param name="data">GIF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(GifDecoder.Decode(data, options?.OutputBuffer ?? default), options);

    /// <summary>读取 GIF 文件头信息</summary>
    /// <param name="data">GIF 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => GifDecoder.TryReadInfo(data, out info);

    /// <summary>不解码 GIF，仅根据有界文件头返回屏幕信息；需要全片帧数时用 TryReadInfo 读取完整数据</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>逻辑屏幕宽高有效时返回信息，FrameCount 为 1；宽高无效或文件头不足时为空</returns>
    public override async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var header = ArrayPool<Byte>.Shared.Rent(13);
        try
        {
            var read = 0;
            while (read < 13)
            {
                var count = await stream.ReadAsync(header, read, 13 - read, cancellationToken).ConfigureAwait(false);
                if (count <= 0) break;

                read += count;
            }

            if (read < 13 || header[0] != (Byte)'G' || header[1] != (Byte)'I' || header[2] != (Byte)'F' || header[3] != (Byte)'8' ||
                header[4] is not ((Byte)'7' or (Byte)'9') || header[5] != (Byte)'a') return null;

            var width = header[6] | header[7] << 8;
            var height = header[8] | header[9] << 8;
            if (width <= 0 || height <= 0) return null;

            return new ImageFileInfo(width, height, "GIF", 1, (header[10] & 7) + 1);
        }
        finally
        {
            ArrayPool<Byte>.Shared.Return(header);
        }
    }

    /// <summary>读取 GIF 动画元数据</summary>
    /// <param name="data">GIF 数据</param>
    /// <param name="metadata">解析得到的元数据（帧数、各帧延时、循环次数）</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => GifDecoder.TryReadMetadata(data, out metadata);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为单帧 GIF 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，GIF 为索引色格式，忽略该参数</param>
    /// <returns>GIF 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        GifEncoder.Encode(frame, writer, options, GetMaxColors(options));
    }

    /// <summary>计算调色板颜色上限：显式 Colors 优先，否则由质量映射</summary>
    private static Int32 GetMaxColors(ImageEncodeOptions options)
    {
        if (options is GifEncodeOptions { Colors: > 0 } explicitColors) return Math.Min(explicitColors.Colors, 256);

        // 质量 1~100 映射到 4~256 色，90 及以上保持 256 色（与旧行为一致）
        var quality = options?.Quality ?? 90;
        return quality >= 90 ? 256 : Math.Max(4, quality * 256 / 100);
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height + 1024;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }
    #endregion
}

