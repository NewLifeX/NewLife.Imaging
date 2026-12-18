using System.Buffers;
using NewLife.Imaging.Codecs.Bmp;

namespace NewLife.Imaging.Codecs;

/// <summary>BMP 编解码器</summary>
/// <remarks>
/// 纯托管实现：解码支持 1/2/4/8/16/24/32 位、BI_RGB/BI_BITFIELDS/BI_ALPHABITFIELDS/RLE4/RLE8/BI_PNG；
/// 编码支持 1/2/4/8 位调色板、16 位、24/32 位、RLE4/RLE8、OS/2 头与嵌入 PNG。
/// </remarks>
public sealed class BmpCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "BMP";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["bmp"];

    /// <inheritdoc />
    public override String MediaType => "image/bmp";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 BM 标识开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 BMP 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => data.Length >= 2 && data[0] == (Byte)'B' && data[1] == (Byte)'M';

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "BMP";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 BMP 数据解码为图像帧</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(BmpDecoder.Decode(data, options?.Format, options?.OutputBuffer ?? default), options);

    /// <summary>读取 BMP 文件头信息</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => BmpDecoder.TryReadInfo(data, out info);

    /// <summary>读取 BMP 元数据</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => BmpDecoder.TryReadMetadata(data, out metadata);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    /// <returns>BMP 文件字节数组</returns>
    /// <remarks>32 位输出使用 BI_RGB，行内存放 BGRA，Alpha 放在第 4 字节。</remarks>
    public Byte[] Encode(ImageFrame frame, Boolean keepAlpha) => BmpEncoder.Encode(frame, keepAlpha);

    /// <summary>按 BMP 选项编码图像帧</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>BMP 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, BmpEncodeOptions options) => BmpEncoder.Encode(frame, options);

    /// <summary>将图像帧编码写入目标缓冲，可选保留 Alpha</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="quality">编码质量，BMP 为无损格式，忽略该参数</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP</param>
    public void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Int32 quality, Boolean keepAlpha) => BmpEncoder.Encode(frame, writer, keepAlpha);

    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，BMP 为无损格式，忽略该参数</param>
    /// <returns>BMP 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => BmpEncoder.Encode(frame, false);

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) =>
        BmpEncoder.Encode(frame, writer, options as BmpEncodeOptions);
    #endregion
}

