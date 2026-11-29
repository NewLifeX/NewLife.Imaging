using System.Buffers;

using NewLife.Imaging.Codecs.WebP;

namespace NewLife.Imaging.Codecs;

/// <summary>WebP 编解码器</summary>
/// <remarks>
/// 纯托管 VP8L 无损编解码：编码含 Subtract-Green、预测变换、LZ77 与二维距离码，解码支持标准 VP8L 变换、LZ77、颜色缓存与多组 Huffman。
/// 同时支持 VP8 有损关键帧解码（帧内预测、WHT/DCT、环路滤波）、有损关键帧编码（16×16 DC 预测、4:2:0、默认系数概率表、不做环路滤波）、ALPH Alpha 与 VP8X/ANIM/ANMF 动画容器。
/// </remarks>
public sealed partial class WebPCodec : ImageCodec, IImageFrameDecoder, IImageFrameEncoder
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "WebP";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 识别
    /// <summary>检查数据是否为可解码的 WebP</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 VP8/VP8L WebP 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => WebPDecoder.IsLossless(data) || WebPDecoder.IsLossy(data) || WebPDecoder.IsAnimation(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (WebPDecoder.IsLossless(data) || WebPDecoder.IsLossy(data) || WebPDecoder.IsAnimation(data))
        {
            format = "WEBP";
            return true;
        }

        format = null;
        return false;
    }
    #endregion

    #region 解码
    /// <summary>将 WebP 数据解码为图像帧</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (WebPDecoder.IsAnimation(data.Span))
        {
            var animation = WebPAnimation.Decode(data);
            return ApplyOptions(animation.Frames[0], options);
        }

        return ApplyOptions(WebPDecoder.Decode(data), options);
    }

    /// <summary>读取 WebP 文件头信息</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        if (WebPDecoder.IsAnimation(data)) return WebPAnimation.TryReadInfo(data, out info);

        return WebPDecoder.TryReadInfo(data, out info);
    }

    /// <summary>读取 WebP 元数据</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>是 WebP 数据时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        if (!WebPDecoder.IsLossless(data) && !WebPDecoder.IsLossy(data) && !WebPDecoder.IsAnimation(data)) return false;

        if (WebPDecoder.IsAnimation(data))
        {
            WebPAnimation.TryReadMetadata(data, out metadata);
        }
        metadata ??= new ImageMetadata();

        if (WebPDecoder.TryGetChunk(data, "ICCP", out var iccp)) metadata.IccProfile = iccp.ToArray();
        if (WebPDecoder.TryGetChunk(data, "EXIF", out var exif))
        {
            if (exif.Length >= 6 && exif[0] == 'E' && exif[1] == 'x' && exif[2] == 'i' && exif[3] == 'f' && exif[4] == 0 && exif[5] == 0) exif = exif.Slice(6);
            metadata.Exif = exif.ToArray();
        }
        if (WebPDecoder.TryGetChunk(data, "XMP ", out var xmp)) metadata.Xmp = xmp.ToArray();

        return true;
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 WebP Lossless 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，无损模式下无效</param>
    /// <returns>WebP 文件字节数组</returns>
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

        // 有损请求走 VP8 关键帧编码；无损仍走 VP8L
        if (options is WebpEncodeOptions { Lossless: false } lossy)
        {
            writer.WriteBytes(Vp8Encoder.Encode(frame, lossy.Quality));

            return;
        }

        WebPEncoder.Encode(frame, writer, ImageEncoder.ApplyPreservePolicy(options?.Metadata, options), GetEffort(options));
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height * 2 + 1024;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    /// <summary>取压缩投入程度，限制在 0~9</summary>
    private static Int32 GetEffort(ImageEncodeOptions options)
    {
        var effort = options is WebpEncodeOptions webp ? (Int32)Math.Round(webp.Effort) : 4;

        return effort < 0 ? 0 : effort > 9 ? 9 : effort;
    }

    #endregion
}
