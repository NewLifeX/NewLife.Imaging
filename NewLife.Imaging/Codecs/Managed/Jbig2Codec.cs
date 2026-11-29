#if NET10_0_OR_GREATER
using Sdcb.SimdCodecs.Jbig2;
using SdcbImageInfo = Sdcb.SimdCodecs.Abstractions.ImageInfo;
using SdcbDecodedImage = Sdcb.SimdCodecs.Abstractions.IDecodedImage;
using SdcbPixelFormat = Sdcb.SimdCodecs.Abstractions.PixelFormat;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 JBIG2 解码器</summary>
/// <remarks>
/// 基于 Sdcb.SimdCodecs.Jbig2，实现 T.88 通用区域、细化区域、文本区域、半色调区域以及模式/符号字典，
/// 同时支持独立 <c>.jb2</c> 文件与 PDF <c>/JBIG2Decode</c> 嵌入码流。仅解码，不提供编码。
/// 主包在 net10.0 上自动注册，优先于系统原生实现，因此不依赖任何原生库。
/// </remarks>
public sealed class Jbig2Decoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "JBIG2";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jb2", ".jbig2", ".jbig"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同类型既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static Jbig2Decoder Register()
    {
        var decoder = new Jbig2Decoder();
        ImageCodecs.RegisterDecoder(decoder, 20, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 JBIG2 独立文件或嵌入码流</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.IsEmpty || !Jbig2ImageDecoder.CanDecode(data)) return false;

        format = "JBIG2";

        return true;
    }
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (SdcbManagedCodec.TryDecodeDirect(data, Name, ReadInfoCore, DecodeIntoCore, out var direct))
            return ApplyOptions(direct, options ?? new ImageDecodeOptions());

        var frame = SdcbManagedCodec.Decode(data, Name, PixelFormat.Rgba32, DecodeCore);

        return ApplyOptions(frame, options ?? new ImageDecodeOptions());
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!SdcbManagedCodec.TryReadInfo(data, ReadInfoCore, out var source)) return false;

        info = new ImageFileInfo(source.Width, source.Height, "JBIG2", source.FrameCount, source.BitDepth);

        return true;
    }
    #endregion

    #region 辅助
    private static Boolean DecodeCore(ReadOnlySpan<Byte> data, out SdcbDecodedImage image)
        => Jbig2ImageDecoder.TryDecode(data, out image, Sdcb.SimdCodecs.Abstractions.DecodeOptions.Default, CancellationToken.None);

    private static Boolean ReadInfoCore(ReadOnlySpan<Byte> data, out SdcbImageInfo info)
        => Jbig2ImageDecoder.TryReadInfo(data, out info);

    private static Boolean DecodeIntoCore(ReadOnlySpan<Byte> data, Span<Byte> destination, Int32 stride)
        => Jbig2ImageDecoder.TryDecodeInto(data, destination, stride, SdcbPixelFormat.Rgba32, Sdcb.SimdCodecs.Abstractions.DecodeOptions.Default, CancellationToken.None);
    #endregion
}
#endif
