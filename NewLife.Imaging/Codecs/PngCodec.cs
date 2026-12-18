using System.Buffers;
using System.IO.Compression;

using NewLife.Imaging.Codecs.Png;

namespace NewLife.Imaging.Codecs;

/// <summary>PNG 编解码器</summary>
/// <remarks>
/// 纯托管实现：解码支持 1/2/4/8/16 位、灰度/RGB/调色板/Alpha、tRNS 与 Adam7；
/// 编码输出 8/16 位灰度、真彩色或带 Alpha PNG（可选 Adam7 隔行）与 1/2/4/8 位索引 PNG，逐行选择最优滤波；APNG 支持多帧读写。
/// </remarks>
public sealed partial class PngCodec : ImageCodec, IImageFrameDecoder, IImageFrameEncoder
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "PNG";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["png"];

    /// <inheritdoc />
    public override String MediaType => "image/png";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 PNG 签名开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 PNG 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => PngShared.HasSignature(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "PNG";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 PNG 数据解码为图像帧</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (PngAnimation.IsAnimation(data.Span))
        {
            var animation = PngAnimation.Decode(data, options?.Pool);
            return ApplyOptions(animation.Frames[0], options);
        }

        return ApplyOptions(PngDecoder.Decode(data.Span, options?.Format, options?.Progress, options?.Pool, options?.OutputBuffer ?? default), options);
    }

    /// <summary>读取 PNG 文件头信息</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        if (PngAnimation.IsAnimation(data)) return PngAnimation.TryReadInfo(data, out info);

        return PngDecoder.TryReadInfo(data, out info);
    }

    /// <summary>读取 PNG 元数据</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        if (PngAnimation.IsAnimation(data)) return PngAnimation.TryReadMetadata(data, out metadata);

        return PngDecoder.TryReadMetadata(data, out metadata);
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 PNG 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，PNG 为无损格式，忽略该参数</param>
    /// <returns>PNG 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => PngEncoder.Encode(frame);

    /// <summary>将图像帧编码为 PNG 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项，可启用索引调色板输出</param>
    /// <returns>PNG 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, PngEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (options == null) return PngEncoder.Encode(frame);

        using var writer = new CodecBufferWriter((Int32)Math.Min(Int32.MaxValue - 64L, (Int64)frame.Width * frame.Height * 4 + 4096));
        Encode(frame, writer, options);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        var png = options as PngEncodeOptions;
        var metadata = ImageEncoder.ApplyPreservePolicy(options?.Metadata, options);
        if (png is { Indexed: true })
        {
            if (png.Interlaced) throw new NotSupportedException("Indexed PNG cannot be interlaced.");

            PngEncoder.EncodeIndexed(frame, writer, metadata, png.Colors, GetCompressionLevel(options), png.Dither);

            return;
        }

        PngEncoder.Encode(frame, writer, metadata, png?.Interlaced == true, GetCompressionLevel(options));
    }

    /// <summary>把 0~9 的压缩级别映射到 Deflate 压缩级别</summary>
    private static CompressionLevel GetCompressionLevel(ImageEncodeOptions options)
    {
        var level = (options as PngEncodeOptions)?.CompressionLevel ?? 6;

        return level switch
        {
            <= 0 => CompressionLevel.NoCompression,
            <= 4 => CompressionLevel.Fastest,
            _ => CompressionLevel.Optimal,
        };
    }

    /// <summary>按指定 Deflate 级别编码单帧 PNG，供 APNG 逐帧编码复用</summary>
    internal Byte[] EncodePng(ImageFrame frame, CompressionLevel compressionLevel)
    {
        using var output = new CodecBufferWriter();
        PngEncoder.Encode(frame, output, null, false, compressionLevel);

        return output.ToArray();
    }
    #endregion
}

