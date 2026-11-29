using System.Buffers;

using NewLife.Imaging.Codecs.Tga;

namespace NewLife.Imaging.Codecs;

/// <summary>TGA 编解码器</summary>
/// <remarks>纯托管 TGA 实现：未压缩与 RLE、8 位灰度、8 位调色板、15/16/24/32 位真彩色，支持上下原点与左右扫描方向。</remarks>
public sealed class TgaCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "TGA";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["tga", "targa", "icb", "vda", "vst"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info;
    #endregion

    #region 解码
    /// <summary>按头部字段判断是否为 TGA 数据</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>符合 TGA 头部特征时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => TgaDecoder.CanDecode(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (TgaDecoder.CanDecode(data))
        {
            format = "TGA";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 TGA 数据解码为图像帧</summary>
    /// <param name="data">TGA 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(TgaDecoder.Decode(data), options);

    /// <summary>读取 TGA 文件头信息</summary>
    /// <param name="data">TGA 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => TgaDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 TGA 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量，TGA 为无损格式，忽略该参数</param>
    /// <returns>TGA 文件字节数组</returns>
    /// <remarks>默认输出 RLE 编码；需要未压缩或左下原点时使用 <see cref="Encode(ImageFrame, TgaEncodeOptions)"/>。</remarks>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => Encode(frame, (TgaEncodeOptions)null);

    /// <summary>将图像帧编码为 TGA 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项，为 null 时使用默认值</param>
    /// <returns>TGA 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, TgaEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(18 + frame.Width * frame.Height * 4);
        TgaEncoder.Encode(frame, writer, options);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => TgaEncoder.Encode(frame, writer, options as TgaEncodeOptions);
    #endregion
}
