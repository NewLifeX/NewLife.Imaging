using System.Buffers;

using NewLife.Imaging.Codecs.Pnm;

namespace NewLife.Imaging.Codecs;

/// <summary>Netpbm 编解码器</summary>
/// <remarks>
/// 解码支持 PBM/PGM/PPM/PAM 的 ASCII 与二进制形式，以及 Pf/PF 浮点 PFM；
/// 编码默认输出 P5/P6（浮点帧输出 PFM），可通过 <see cref="PnmEncodeOptions"/> 选择
/// PBM、ASCII PGM/PPM、PAM 或 PFM。
/// </remarks>
public sealed class PnmCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "PNM";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["pbm", "pgm", "ppm", "pam", "pnm", "pfm"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>检查数据是否为 Netpbm 文件</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 Netpbm 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 2 || data[0] != 'P') return false;

        var code = data[1];
        if (code is not ((Byte)'f' or (Byte)'F') && (code < (Byte)'1' || code > (Byte)'7')) return false;
        if (data.Length == 2) return true;

        return data[2] is (Byte)' ' or (Byte)'\t' or (Byte)'\r' or (Byte)'\n' or (Byte)'\f' or (Byte)'#';
    }

    /// <summary>识别实际格式，区分 PBM/PGM/PPM/PAM</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (!CanDecode(data))
        {
            format = null;
            return false;
        }

        format = data.Length < 2 ? "PNM" : data[1] switch
        {
            (Byte)'1' or (Byte)'4' => "PBM",
            (Byte)'2' or (Byte)'5' => "PGM",
            (Byte)'3' or (Byte)'6' => "PPM",
            (Byte)'7' => "PAM",
            (Byte)'f' or (Byte)'F' => "PFM",
            _ => "PNM",
        };

        return true;
    }

    /// <summary>将 Netpbm 数据解码为图像帧</summary>
    /// <param name="data">Netpbm 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) =>
        ApplyOptions(PfmDecoder.CanDecode(data.Span)
            ? PfmDecoder.Decode(data.Span)
            : PnmDecoder.Decode(data, options?.Format, options?.OutputBuffer ?? default), options);

    /// <summary>读取 Netpbm 文件头信息</summary>
    /// <param name="data">Netpbm 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) =>
        PfmDecoder.CanDecode(data) ? PfmDecoder.TryReadInfo(data, out info) : PnmDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 Netpbm 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量，Netpbm 为无损格式，忽略该参数</param>
    /// <returns>Netpbm 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90) => PnmEncoder.Encode(frame);

    /// <summary>按 Netpbm 选项编码图像帧</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>Netpbm 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, PnmEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(Math.Max(128, frame.Width * frame.Height * 4 + 128));
        PnmEncoder.Encode(frame, writer, options);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) =>
        PnmEncoder.Encode(frame, writer, options as PnmEncodeOptions);
    #endregion
}

