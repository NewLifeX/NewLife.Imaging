using System.Buffers;

using NewLife.Imaging.Codecs;

namespace NewLife.Imaging.Psd;

/// <summary>PSD 编码选项</summary>
public sealed class PsdEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否使用 PackBits RLE 压缩，默认 true</summary>
    public Boolean Rle { get; init; } = true;
}

/// <summary>扁平化 PSD 编解码器</summary>
/// <remarks>
/// 读取 PSD/PSB 的合并图像数据（8 位 RGB、灰度、CMYK、索引色，未压缩或 RLE），不解析图层与蒙版；
/// 编码输出扁平 RGB/灰度 PSD，默认 RLE，不带图层、Alpha 与图像资源。
/// 灰度图带 Alpha 通道时只保留灰度值，需要保留透明度请使用 PNG。
/// 需要图层编辑请使用专用 PSD 库。
/// </remarks>
/// <example>
/// <code>
/// var frame = ImageCodecs.Decode(File.ReadAllBytes("design.psd"), PixelFormat.Rgb24);
/// var psd = ImageCodecs.Encode(frame, "psd", new PsdEncodeOptions { Rle = true });
/// </code>
/// </example>
public sealed class PsdCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "PSD";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["psd", "psb"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info;
    #endregion

    #region 注册
    /// <summary>注册到默认编解码器注册表</summary>
    /// <remarks>主包已默认注册，通常无需调用；自定义注册表或重复注册时使用。</remarks>
    /// <returns>注册后的实例</returns>
    public static PsdCodec Register()
    {
        var codec = new PsdCodec();
        ImageCodecs.Register(codec);

        return codec;
    }
    #endregion

    #region 解码
    /// <summary>检查数据是否为 PSD/PSB</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>是 PSD 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => PsdDecoder.CanDecode(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的数据</param>
    /// <param name="format">识别出的格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "PSD";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 PSD 数据解码为图像帧</summary>
    /// <param name="data">PSD 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(PsdDecoder.Decode(data), options);

    /// <summary>读取 PSD 文件头信息</summary>
    /// <param name="data">PSD 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => PsdDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为扁平 PSD 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>PSD 字节数组</returns>
    public Byte[] Encode(ImageFrame frame, PsdEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        return ImageCodecExtensions.Encode(this, frame, options);
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => PsdEncoder.Encode(frame, writer, options as PsdEncodeOptions);
    #endregion
}
