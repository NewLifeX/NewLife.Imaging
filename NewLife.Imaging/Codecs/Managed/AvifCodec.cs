#if NET10_0_OR_GREATER
using System.Buffers;
using System.IO;

using PeachEncoderOptions = PeachImage.Formats.Avif.AvifEncoderOptions;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 AVIF 编解码器</summary>
/// <remarks>
/// 基于 PeachImage（MIT）的纯 .NET AV1/AVIF 实现，解码覆盖基线静态图、8/10/12 位、Alpha、
/// 屏幕内容工具与色度子采样；编码支持有损/无损 AV1 静态图。
/// net10.0 默认注册并优先于系统 libheif/WIC，因此不依赖任何原生库。
/// </remarks>
public sealed class AvifCodec : ImageCodec
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "AVIF";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".avif", ".avifs"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info;
    #endregion

    #region 静态注册
    /// <summary>把编解码器注册到全局编解码器表，替换同类型既有实现</summary>
    /// <returns>注册后的编解码器实例</returns>
    public static AvifCodec Register()
    {
        var codec = new AvifCodec();
        ImageCodecs.Register(codec, 20, true);

        return codec;
    }
    #endregion

    #region 识别
    /// <summary>识别 AVIF 容器品牌</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12) return false;
        if (data[4] != (Byte)'f' || data[5] != (Byte)'t' || data[6] != (Byte)'y' || data[7] != (Byte)'p') return false;

        for (var offset = 8; offset + 4 <= Math.Min(data.Length, 64); offset += 4)
        {
            var brand = data.Slice(offset, 4);
            if (brand[0] == (Byte)'a' && brand[1] == (Byte)'v' && brand[2] == (Byte)'i' &&
                (brand[3] == (Byte)'f' || brand[3] == (Byte)'s'))
            {
                format = "AVIF";
                return true;
            }
        }

        return false;
    }
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    /// <exception cref="ArgumentException">数据为空</exception>
    /// <exception cref="InvalidDataException">数据无法解码</exception>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        var target = options?.Format ?? PixelFormat.Rgba32;
        PeachImage.Image source;
        try
        {
            source = Load(data, target, options);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Failed to decode AVIF image.", ex);
        }

        using (source)
        {
            var frameFormat = FromPeachFormat(source.PixelFormat);
            var frame = new ImageFrame(source.Width, source.Height, frameFormat);
            source.CopyPixelsTo(frame.GetPixelSpan(), 0);

            return ApplyOptions(frame, options ?? new ImageDecodeOptions());
        }
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (data.IsEmpty) return false;

        try
        {
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            var source = PeachImage.Image.Identify(stream);
            if (source.Width <= 0 || source.Height <= 0) return false;

            info = new ImageFileInfo(source.Width, source.Height, "AVIF", source.IsAnimated ? 2 : 1, source.BitsPerSample);

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 AVIF</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var format = ToPeachFormat(frame.Format);
        if (format == PeachImage.PixelFormat.Rgba32 && frame.Format != PixelFormat.Rgba32)
            frame = Processing.ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        using var source = PeachImage.Image.FromPixels(frame.GetPixelSpan(), frame.Width, frame.Height, format, frame.Stride);
        var avif = options as AvifEncodeOptions;
        var encodeOptions = new PeachEncoderOptions
        {
            Quality = options?.Quality ?? 80,
            Lossless = avif?.Lossless ?? false,
            Effort = avif?.Effort ?? 6,
            BitDepth = avif?.BitDepth ?? 0,
        };

        using var stream = new MemoryStream();
        source.Save(stream, "avif", encodeOptions);
        writer.Write(stream.ToArray());
    }
    #endregion

    #region 辅助
    private static PeachImage.Image Load(ReadOnlyMemory<Byte> data, PixelFormat target, ImageDecodeOptions options)
    {
        var format = ToPeachFormat(target);
        try
        {
            return PeachImage.Image.Load(data.Span, new PeachImage.DecoderOptions
            {
                TargetPixelFormat = format,
                MaxPixels = options?.MaxPixels > 0 ? options.MaxPixels : null,
            });
        }
        catch (Exception) when (target is PixelFormat.Rgba64 or PixelFormat.RgbaFloat32)
        {
            // 无 Alpha 源无法直接转 RGBA64/浮点，先解到 RGB 宽格式，再由 ApplyOptions 补 Alpha
            return PeachImage.Image.Load(data.Span, new PeachImage.DecoderOptions
            {
                TargetPixelFormat = target is PixelFormat.RgbaFloat32 ? PeachImage.PixelFormat.RgbF32 : PeachImage.PixelFormat.Rgb48,
                MaxPixels = options?.MaxPixels > 0 ? options.MaxPixels : null,
            });
        }
    }

    private static PeachImage.PixelFormat ToPeachFormat(PixelFormat format) => format switch
    {
        PixelFormat.Gray8 => PeachImage.PixelFormat.Gray8,
        PixelFormat.Gray16 => PeachImage.PixelFormat.Gray16,
        PixelFormat.Rgb24 => PeachImage.PixelFormat.Rgb24,
        PixelFormat.Rgb48 => PeachImage.PixelFormat.Rgb48,
        PixelFormat.Rgba32 => PeachImage.PixelFormat.Rgba32,
        PixelFormat.Rgba64 => PeachImage.PixelFormat.Rgba64,
        PixelFormat.GrayFloat32 => PeachImage.PixelFormat.GrayF32,
        PixelFormat.RgbFloat32 => PeachImage.PixelFormat.RgbF32,
        PixelFormat.RgbaFloat32 => PeachImage.PixelFormat.RgbaF32,
        _ => PeachImage.PixelFormat.Rgba32,
    };

    private static PixelFormat FromPeachFormat(PeachImage.PixelFormat format) => format switch
    {
        PeachImage.PixelFormat.Gray8 => PixelFormat.Gray8,
        PeachImage.PixelFormat.Gray16 => PixelFormat.Gray16,
        PeachImage.PixelFormat.Rgb24 => PixelFormat.Rgb24,
        PeachImage.PixelFormat.Rgb48 => PixelFormat.Rgb48,
        PeachImage.PixelFormat.Rgba64 => PixelFormat.Rgba64,
        PeachImage.PixelFormat.GrayF32 => PixelFormat.GrayFloat32,
        PeachImage.PixelFormat.RgbF32 => PixelFormat.RgbFloat32,
        PeachImage.PixelFormat.RgbaF32 => PixelFormat.RgbaFloat32,
        _ => PixelFormat.Rgba32,
    };
    #endregion
}
#endif
