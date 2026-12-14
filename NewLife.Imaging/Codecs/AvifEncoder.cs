using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>AVIF 编码器（纯托管 AV1 帧内）</summary>
/// <remarks>
/// 主包内置的纯托管 AVIF 编码器：AV1 帧内瓦片编码（DC 预测、DCT 量化）+ AVIF 容器封装，
/// 不依赖第三方编解码库。解码由同目录的纯托管 <see cref="AvifDecoder"/> 承接，或由系统 libheif 承接。
/// 当前仅覆盖最小合法码流（单瓦片、无分段/CDEF）；Alpha 与超大图由系统编码线承接。
/// </remarks>
public sealed class AvifEncoder : ImageEncoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "AVIF";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".avif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 AVIF 字节</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>AVIF 字节数组</returns>
    public Byte[] Encode(ImageFrame frame, ImageEncodeOptions options = null)
    {
        using var buffer = new CodecBufferWriter();
        Encode(frame, buffer, options);

        return buffer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        AvifEncoderCore.Encode(frame, writer, options?.Quality ?? 90);
    }
    #endregion
}
