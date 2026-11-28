using System.Buffers;

using NewLife.Imaging.Codecs.Qoi;

namespace NewLife.Imaging.Codecs;

/// <summary>QOI 编解码器</summary>
/// <remarks>纯托管 QOI 实现，支持 RGB/RGBA 解码与编码。</remarks>
public sealed class QoiCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "QOI";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["qoi"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 qoif 标识开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 QOI 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 4 && data[0] == 'q' && data[1] == 'o' && data[2] == 'i' && data[3] == 'f';

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "QOI";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 QOI 数据解码为图像帧</summary>
    /// <param name="data">QOI 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(QoiDecoder.Decode(data, options?.OutputBuffer ?? default), options);

    /// <summary>读取 QOI 文件头信息</summary>
    /// <param name="data">QOI 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => QoiDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 QOI 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量，QOI 为无损格式，忽略该参数</param>
    /// <returns>QOI 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => QoiEncoder.Encode(frame);

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => QoiEncoder.Encode(frame, writer);
    #endregion
}

