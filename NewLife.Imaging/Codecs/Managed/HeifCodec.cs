#if NET10_0_OR_GREATER
using PictureSharp;

using Sdcb.SimdCodecs.Heif;
using SdcbImageInfo = Sdcb.SimdCodecs.Abstractions.ImageInfo;
using SdcbDecodedImage = Sdcb.SimdCodecs.Abstractions.IDecodedImage;
using SdcbPixelFormat = Sdcb.SimdCodecs.Abstractions.PixelFormat;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 HEIF/HEIC 解码器</summary>
/// <remarks>
/// 基于 Sdcb.SimdCodecs.Heif，按 ISO/IEC 23008-12 解码 HEVC Main、Main 10 与 Main Still Picture 静态图，
/// 支持 <c>grid</c> 分块并行解码、<c>clap</c> 裁剪、<c>irot</c> 旋转与 <c>imir</c> 镜像，输出按显示方向摆正。
/// 不解码 AVIF/AV1（AVIF 属于独立格式项），也不解码 Alpha、增益图与图像序列。
/// 主包在 net10.0 上自动注册，优先于系统 libheif/WIC，因此不依赖任何原生库。
/// </remarks>
public sealed class HeifDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "HEIF (HEIC)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同类型既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static HeifDecoder Register()
    {
        var decoder = new HeifDecoder();
        ImageCodecs.RegisterDecoder(decoder, 20, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 HEIC/HEIF 容器；AVIF 品牌交由 AVIF 解码器处理</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.IsEmpty || !HeifImageDecoder.CanDecode(data)) return false;

        format = "HEIC";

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
        // PictureSharp 保留 Alpha 与 Apple/ISO 增益图，优先使用；grid 等它解析不了的样本回退 Sdcb
        if (TryPictureSharp(data, out var picture))
            return ApplyOptions(picture, options ?? new ImageDecodeOptions());

        var target = options?.Format ?? PixelFormat.Rgba32;
        if (!SdcbManagedCodec.IsWide(target) &&
            SdcbManagedCodec.TryDecodeDirect(data, Name, ReadInfoCore, DecodeIntoCore, out var direct))
            return ApplyOptions(direct, options ?? new ImageDecodeOptions());

        var frame = SdcbManagedCodec.Decode(data, Name, target, DecodeCore);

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

        info = new ImageFileInfo(source.Width, source.Height, "HEIC", source.FrameCount, source.BitDepth);

        return true;
    }
    #endregion

    #region 辅助
    private static Boolean TryPictureSharp(ReadOnlyMemory<Byte> data, out ImageFrame frame)
    {
        frame = null;
        try
        {
            PictureSharpHeif.EnsureRegistered();
            using var source = PictureSharp.Image.Load(data.Span, new PictureSharp.DecoderOptions
            {
                PreserveBitDepth = true,
                ApplyExifOrientation = true,
            });
            if (source.Width <= 0 || source.Height <= 0) return false;

            var format = source.PixelType == PictureSharp.PixelType.Rgba64 ? PixelFormat.Rgba64 : PixelFormat.Rgba32;
            var result = new ImageFrame(source.Width, source.Height, format);
            source.CopyPixelDataTo(result.GetPixelSpan(), format == PixelFormat.Rgba64 ? PictureSharp.PixelFormat.Rgba64 : PictureSharp.PixelFormat.Rgba32, 0);
            frame = result;

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Boolean DecodeCore(ReadOnlySpan<Byte> data, out SdcbDecodedImage image)
        => HeifImageDecoder.TryDecode(data, out image, Sdcb.SimdCodecs.Abstractions.DecodeOptions.Default, CancellationToken.None);

    private static Boolean ReadInfoCore(ReadOnlySpan<Byte> data, out SdcbImageInfo info)
        => HeifImageDecoder.TryReadInfo(data, out info);

    private static Boolean DecodeIntoCore(ReadOnlySpan<Byte> data, Span<Byte> destination, Int32 stride)
        => HeifImageDecoder.TryDecodeInto(data, destination, stride, SdcbPixelFormat.Rgba32, Sdcb.SimdCodecs.Abstractions.DecodeOptions.Default, CancellationToken.None);
    #endregion
}
#endif
