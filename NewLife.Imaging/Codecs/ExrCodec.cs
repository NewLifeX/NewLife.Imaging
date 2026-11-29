using NewLife.Imaging.Codecs.Exr;

namespace NewLife.Imaging.Codecs;

/// <summary>OpenEXR 解码器</summary>
/// <remarks>支持扫描线单部件 EXR：NONE/RLE/ZIPS/ZIP 压缩、HALF/FLOAT/UINT 通道；输出 RGBA 浮点帧。</remarks>
public sealed class ExrCodec : ImageDecoder
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "EXR";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["exr"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;
    #endregion

    #region 解码
    /// <summary>判断数据是否为 EXR</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>是 EXR 时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => ExrDecoder.CanDecode(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (ExrDecoder.CanDecode(data))
        {
            format = "EXR";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 EXR 数据解码为图像帧</summary>
    /// <param name="data">EXR 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(ExrDecoder.Decode(data), options);

    /// <summary>读取 EXR 文件头信息</summary>
    /// <param name="data">EXR 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => ExrDecoder.TryReadInfo(data, out info);
    #endregion
}
