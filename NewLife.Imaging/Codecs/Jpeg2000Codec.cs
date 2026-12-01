using System.Buffers;

using NewLife.Imaging.Codecs.Jpeg2000;

namespace NewLife.Imaging.Codecs;

/// <summary>JPEG 2000 编解码器</summary>
/// <remarks>
/// 纯托管实现：解码支持 JP2/J2K、可逆 5/3 与不可逆 9/7 小波、LRCP/RLCP 进程顺序、多瓦片与 8/16 位灰度/RGB/RGBA；
/// 编码输出可逆无损 JP2 或裸 J2K，也可按质量输出 9/7 有损码流。
/// </remarks>
public sealed class Jpeg2000Codec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "JPEG 2000";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["jp2", "j2k", "j2c", "jpc", "jpf"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>识别 JP2 容器与 J2K 裸码流</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (J2kDecoderCore.Detect(data))
        {
            format = J2kDecoderCore.IsJp2Container(data) ? "JP2" : "J2K";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 JPEG 2000 数据解码为图像帧</summary>
    /// <param name="data">JP2 或 J2K 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var result = J2kDecoderCore.Decode(data, options);

        return ApplyOptions(result.Frame, options);
    }

    /// <summary>读取 JPEG 2000 文件头信息</summary>
    /// <param name="data">JP2 或 J2K 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => J2kDecoderCore.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 JPEG 2000 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量 0~100；100 输出无损 5/3，其余按 9/7 有损压缩</param>
    /// <returns>JP2 数据</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        var q = quality < 1 ? 1 : quality > 100 ? 100 : quality;
        var ratio = 100 - q;
        if (ratio < 1) ratio = 1;
        if (ratio > 50) ratio = 50;

        return J2kEncoderCore.Encode(frame, new J2kEncoderCore.Options
        {
            Reversible = q >= 100,
            CompressionRatio = ratio,
        });
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        var jp2 = options as Jpeg2000EncodeOptions;
        var data = J2kEncoderCore.Encode(frame, new J2kEncoderCore.Options
        {
            Reversible = jp2?.Lossless ?? true,
            RawCodestream = jp2 != null && !jp2.UseContainer,
            CompressionRatio = jp2?.CompressionRatio ?? 10,
            NumResolution = jp2?.NumResolution ?? 6,
        });

        writer.WriteBytes(data);
    }
    #endregion
}
