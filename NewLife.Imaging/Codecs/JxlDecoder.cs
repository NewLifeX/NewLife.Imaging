using NewLife.Imaging.Codecs.Jxl;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>JPEG XL 解码器（纯托管模块化无损，未覆盖的组合回退系统 libjxl）</summary>
/// <remarks>
/// 纯托管解码覆盖模块化无损码流（LZ77、加权预测器、MA 树全属性、调色板、RCT、Squeeze、多组与局部树、前缀码）；
/// 遇到 VarDCT、浮点样本、动画等尚未实现的组合时，若系统装有 libjxl（见 <see cref="LibJxlDecoder"/>）则自动回退，
/// 否则抛出 <see cref="NotSupportedException"/> 并给出原因。
/// </remarks>
public sealed class JxlDecoder : ImageDecoder
{
    /// <summary>编解码器名称</summary>
    public override String Name => "JPEG XL";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["jxl"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode;

    /// <summary>识别 JXL 裸码流与带完整签名的容器，不检验图像载荷</summary>
    /// <param name="data">输入字节</param>
    /// <param name="format">识别出的格式名</param>
    /// <returns>是 JPEG XL 时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;

        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0x0A)
        {
            format = "JXL";

            return true;
        }

        if (data.Length >= 12 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
            data[4] == (Byte)'J' && data[5] == (Byte)'X' && data[6] == (Byte)'L' && data[7] == (Byte)' ' &&
            data[8] == 0x0D && data[9] == 0x0A && data[10] == 0x87 && data[11] == 0x0A)
        {
            format = "JXL";

            return true;
        }

        return false;
    }

    /// <summary>解码 JPEG XL 图像</summary>
    /// <param name="data">码流字节</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var maxPixels = ImageDecodeLimits.GetMaxPixels(options);
#if NETCOREAPP3_0_OR_GREATER
        try
        {
            return Convert(JxlDecoderCore.Decode(data.Span, maxPixels), options);
        }
        catch (NotSupportedException) when (LibJxlDecoder.IsAvailable)
        {
            return new LibJxlDecoder().Decode(data, options);
        }
#else
        return Convert(JxlDecoderCore.Decode(data.Span, maxPixels), options);
#endif
    }

    private static ImageFrame Convert(ImageFrame frame, ImageDecodeOptions options)
    {
        var format = options?.Format;
        if (format == null || format == frame.Format) return frame;

        return ImageProcessor.Convert(frame, format.Value);
    }
}
