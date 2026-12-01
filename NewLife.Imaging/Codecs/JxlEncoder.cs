using System.Buffers;

using NewLife.Imaging.Codecs.Jxl;

namespace NewLife.Imaging.Codecs;

/// <summary>JPEG XL 编码器（纯托管模块化无损）</summary>
/// <remarks>
/// 只实现编码：单帧模块化无损，支持灰度/RGB/带 Alpha 的 8 位与 16 位整型像素；
/// 解码仍依赖系统 libjxl（见 <see cref="LibJxlDecoder"/>）。
/// </remarks>
public sealed class JxlEncoder : ImageEncoder
{
    /// <summary>编解码器名称</summary>
    public override String Name => "JPEG XL";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["jxl"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;

    /// <summary>将图像帧编码为 JPEG XL 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>JPEG XL 字节数组</returns>
    public Byte[] Encode(ImageFrame frame)
    {
        using var writer = new CodecBufferWriter();
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => JxlEncoderCore.Encode(frame, writer);
}
