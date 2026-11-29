using System.Buffers;

using NewLife.Imaging.Codecs.Hdr;

namespace NewLife.Imaging.Codecs;

/// <summary>Radiance HDR 编解码器</summary>
/// <remarks>纯托管 RGBE 实现：解码支持新式逐通道 RLE 与旧式平坦/RLE 编码；编码输出 RGBA 浮点像素的 RGBE 数据。</remarks>
public sealed class HdrCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "HDR";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["hdr", "pic"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info;
    #endregion

    #region 解码
    /// <summary>按文件头判断是否为 Radiance HDR 数据</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>是 HDR 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => HdrDecoder.CanDecode(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (HdrDecoder.CanDecode(data))
        {
            format = "HDR";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 HDR 数据解码为图像帧</summary>
    /// <param name="data">HDR 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧；默认目标格式会把浮点值裁剪到 0~1</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(HdrDecoder.Decode(data), options);

    /// <summary>读取 HDR 文件头信息</summary>
    /// <param name="data">HDR 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => HdrDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 HDR 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量，HDR 为无损格式，忽略该参数</param>
    /// <returns>HDR 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => Encode(frame, (HdrEncodeOptions)null);

    /// <summary>将图像帧编码为 HDR 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项，为 null 时启用 RLE</param>
    /// <returns>HDR 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, HdrEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(64 + frame.Width * frame.Height * 4);
        HdrEncoder.Encode(frame, writer, options?.Rle ?? true);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) =>
        HdrEncoder.Encode(frame, writer, (options as HdrEncodeOptions)?.Rle ?? true);
    #endregion
}
