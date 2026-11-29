#if NET10_0_OR_GREATER
using System.Buffers;
using System.IO;

using PictureSharp;
using PictureSharp.Formats.Heif;

using PictureFormat = PictureSharp.PixelFormat;
using PictureImage = PictureSharp.Image;
using PicturePixelType = PictureSharp.PixelType;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 HEIC/HEVC 编码器</summary>
/// <remarks>
/// 基于 PictureSharp.Heif（MIT）的纯 C# HEVC 编码，输出 HEIF 容器中的 Main（8 位）或 Main 10（10 位）静态图，
/// 支持 4:2:0、Alpha、ICC/EXIF/XMP 与缩略图。仅编码；解码由 <see cref="HeifDecoder"/> 承接。
/// net10.0 默认注册，不依赖系统 libheif/x265。
/// </remarks>
public sealed class HeicEncoder : ImageEncoder
{
    static HeicEncoder() => PictureSharpHeif.EnsureRegistered();

    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "HEIC (HEVC)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;
    #endregion

    #region 静态注册
    /// <summary>把编码器注册到全局编解码器表，替换同类型既有实现</summary>
    /// <returns>注册后的编码器实例</returns>
    public static HeicEncoder Register()
    {
        var encoder = new HeicEncoder();
        ImageCodecs.RegisterEncoder(encoder, 20, true);

        return encoder;
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 HEIC</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var (format, pixelType) = MapFormat(frame.Format);
        var source = frame;
        if (format == PictureFormat.Rgba32 && frame.Format != PixelFormat.Rgba32)
            source = Processing.ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        using var image = PictureImage.LoadPixelData(source.GetPixelSpan(), source.Width, source.Height, format, source.Stride, pixelType);
        var heic = options as HeicEncodeOptions;
        var encodeOptions = new PictureSharp.Formats.Heif.HeifEncoderOptions
        {
            Quality = options?.Quality ?? 90,
            AlphaQuality = heic?.AlphaQuality,
            BitDepth = heic?.BitDepth switch
            {
                null or 0 => PictureSharp.Formats.Heif.HeifBitDepth.Auto,
                <= 8 => PictureSharp.Formats.Heif.HeifBitDepth.UpTo8,
                _ => PictureSharp.Formats.Heif.HeifBitDepth.Ten,
            },
        };

        using var stream = new MemoryStream();
        image.SaveAsHeic(stream, encodeOptions);
        writer.Write(stream.ToArray());
    }
    #endregion

    #region 辅助
    private static (PictureFormat Format, PicturePixelType PixelType) MapFormat(PixelFormat format) => format switch
    {
        PixelFormat.Gray8 => (PictureFormat.Gray8, PicturePixelType.Rgba32),
        PixelFormat.Rgb24 => (PictureFormat.Rgb24, PicturePixelType.Rgba32),
        PixelFormat.Bgr24 => (PictureFormat.Bgr24, PicturePixelType.Rgba32),
        PixelFormat.Rgba32 => (PictureFormat.Rgba32, PicturePixelType.Rgba32),
        PixelFormat.Bgra32 => (PictureFormat.Bgra32, PicturePixelType.Rgba32),
        PixelFormat.Gray16 => (PictureFormat.Gray16, PicturePixelType.Rgba64),
        PixelFormat.Rgb48 => (PictureFormat.Rgb48, PicturePixelType.Rgba64),
        PixelFormat.Rgba64 => (PictureFormat.Rgba64, PicturePixelType.Rgba64),
        _ => (PictureFormat.Rgba32, PicturePixelType.Rgba32),
    };
    #endregion
}
#endif
