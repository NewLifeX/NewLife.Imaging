using System.Buffers;

using NewLife.Imaging.Codecs.WebP;
using NewLife.Imaging.Processing;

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

    /// <inheritdoc />
    public override String MediaType => "image/webp";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 识别
    /// <summary>检查数据是否带有可解码的 WebP 帧或动画块</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 VP8/VP8L WebP 数据时返回 true；仅有 RIFF/WEBP 文件头时返回 false</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => WebPDecoder.IsLossless(data) || WebPDecoder.IsLossy(data) || WebPDecoder.IsAnimation(data);

    /// <summary>检查 RIFF/WEBP 数据签名，不解码图像帧</summary>
    /// <param name="data">图像数据，至少包含 RIFF/WEBP 文件头</param>
    /// <returns>具有文件头特征时返回 true；不保证图像载荷完整或可解码</returns>
    public static Boolean HasSignature(ReadOnlySpan<Byte> data) => WebPDecoder.HasSignature(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>具有 RIFF/WEBP 文件头时返回 true，不解码图像帧</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (WebPDecoder.HasSignature(data))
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
            var metadata = ImageEncoder.ApplyPreservePolicy(options?.Metadata, options);
            var hasAlpha = TryGetAlpha(frame, out var alpha);
            using var extra = WebPEncoder.BuildMetadataChunks(metadata);
            if (!hasAlpha && (extra == null || extra.Length == 0))
            {
                writer.WriteBytes(Vp8Encoder.Encode(frame, lossy.Quality));

                return;
            }

            using var body = new CodecBufferWriter(frame.Width * frame.Height + 1024);
            WriteExtendedHeader(body, frame.Width, frame.Height, hasAlpha, metadata);
            if (hasAlpha) WebPEncoder.WriteChunk(body, "ALPH", BuildAlphaPayload(alpha));
            WebPEncoder.WriteChunk(body, "VP8 ", Vp8Encoder.EncodeFrame(frame, lossy.Quality));
            if (extra != null) body.Write(extra.WrittenSpan);
            WriteRiff(writer, body.WrittenSpan);

            return;
        }

        WebPEncoder.Encode(frame, writer, ImageEncoder.ApplyPreservePolicy(options?.Metadata, options), GetEffort(options));
    }

    internal Byte[] EncodeLossyChunks(ImageFrame frame, Int32 quality)
    {
        var hasAlpha = TryGetAlpha(frame, out var alpha);
        using var chunks = new CodecBufferWriter(frame.Width * frame.Height + 1024);
        if (hasAlpha) WebPEncoder.WriteChunk(chunks, "ALPH", BuildAlphaPayload(alpha));
        WebPEncoder.WriteChunk(chunks, "VP8 ", Vp8Encoder.EncodeFrame(frame, quality));

        return chunks.ToArray();
    }

    private static Boolean TryGetAlpha(ImageFrame frame, out Byte[] alpha)
    {
        alpha = null;
        if (frame.Format is not (PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 or PixelFormat.RgbaFloat32)) return false;

        var rgba = frame.Format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgba32);
        var pixels = rgba.GetPixelSpan();
        var data = new Byte[rgba.Width * rgba.Height];
        var any = false;
        for (var y = 0; y < rgba.Height; y++)
        {
            var row = pixels.Slice(y * rgba.Stride, rgba.Width * 4);
            for (var x = 0; x < rgba.Width; x++)
            {
                var value = row[x * 4 + 3];
                data[y * rgba.Width + x] = value;
                if (value != 255) any = true;
            }
        }

        if (!any) return false;

        alpha = data;
        return true;
    }

    private static Byte[] BuildAlphaPayload(Byte[] alpha)
    {
        var payload = new Byte[alpha.Length + 1];
        alpha.CopyTo(payload, 1);

        return payload;
    }

    private static void WriteExtendedHeader(CodecBufferWriter writer, Int32 width, Int32 height, Boolean alpha, ImageMetadata metadata)
    {
        var payload = new Byte[10];
        payload[0] = (Byte)((alpha ? 0x10 : 0)
            | (metadata?.IccProfile is { Length: > 0 } ? 0x20 : 0)
            | (metadata?.Exif is { Length: > 0 } ? 0x08 : 0)
            | (metadata?.Xmp is { Length: > 0 } ? 0x04 : 0));
        WriteU24(payload, 4, width - 1);
        WriteU24(payload, 7, height - 1);
        WebPEncoder.WriteChunk(writer, "VP8X", payload);
    }

    private static void WriteRiff(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> body)
    {
        var header = writer.GetSpan(12);
        header[0] = (Byte)'R'; header[1] = (Byte)'I'; header[2] = (Byte)'F'; header[3] = (Byte)'F';
        WriteLE32(header, 4, 4 + body.Length);
        header[8] = (Byte)'W'; header[9] = (Byte)'E'; header[10] = (Byte)'B'; header[11] = (Byte)'P';
        writer.Advance(12);
        writer.WriteBytes(body);
    }

    private static void WriteU24(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
        buffer[offset + 2] = (Byte)(value >> 16);
    }

    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
        buffer[offset + 2] = (Byte)(value >> 16);
        buffer[offset + 3] = (Byte)(value >> 24);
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
