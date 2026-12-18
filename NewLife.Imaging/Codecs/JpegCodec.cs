using System.Buffers;

using NewLife.Imaging.Codecs.Jpeg;

namespace NewLife.Imaging.Codecs;

/// <summary>JPEG 编解码器</summary>
/// <remarks>
/// 纯托管 JPEG：解码支持 baseline、渐进式与无损 SOF3，灰度/YCbCr/CMYK/YCCK，`ScaleDenominator` 为 2/4/8 时走 DCT 域缩放；编码支持 baseline 与渐进式，灰度、YCbCr 4:4:4/4:2:2/4:2:0 与 CMYK，质量 1~100。
/// </remarks>
public sealed class JpegCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "JPEG";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["jpg", "jpeg"];

    /// <inheritdoc />
    public override String MediaType => "image/jpeg";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 FF D8（SOI）标识开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 JPEG 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8;

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "JPEG";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 JPEG 数据解码为图像帧</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var scale = options?.ScaleDenominator ?? 1;
        var frame = JpegDecoder.Decode(data, options?.Format, options?.Progress, options?.UseGpu == true, scale);

        // DCT 域缩放已经直接输出目标尺寸；只有确实按分母缩小时才跳过二次缩放
        if (scale is 2 or 4 or 8 && options?.Region == null && TryReadInfo(data.Span, out var info) && frame.Width == (info.Width + scale - 1) / scale && frame.Height == (info.Height + scale - 1) / scale)
            return ApplyOptions(frame, CopyWithoutScale(options));

        return ApplyOptions(frame, options);
    }

    private static ImageDecodeOptions CopyWithoutScale(ImageDecodeOptions options) => new()
    {
        Format = options.Format,
        MaxPixels = options.MaxPixels,
        MaxFrames = options.MaxFrames,
        ApplyOrientation = options.ApplyOrientation,
        Pool = options.Pool,
        Progress = options.Progress,
        UseGpu = options.UseGpu,
    };

    /// <summary>读取 JPEG 文件头信息</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => JpegDecoder.TryReadInfo(data, out info);

    /// <summary>读取 JPEG 元数据</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => JpegDecoder.TryReadMetadata(data, out metadata);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 JPEG 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32/Cmyk32</param>
    /// <param name="quality">编码质量，取值 1 到 100，数值越大画质越好、体积越大</param>
    /// <returns>JPEG 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 85) => JpegEncoder.Encode(frame, quality);

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) =>
        JpegEncoder.Encode(frame, writer, options?.Quality ?? 85, ImageEncoder.ApplyPreservePolicy(options?.Metadata, options), options is JpegEncodeOptions jpeg && jpeg.Progressive, options is JpegEncodeOptions jpegOptions ? jpegOptions.Subsampling : null);
    #endregion
}
