using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 HEIC/HEVC 解码器</summary>
/// <remarks>
/// 主包内置的纯托管 HEVC 帧内解码器，不依赖任何第三方编解码库或原生库：
/// CABAC 熵解码、CTU 四叉树、35 种亮度帧内预测、4 种色度预测、逆变换、去块滤波与 SAO 全部自研。
/// 支持单图与 grid 网格、Alpha 辅助项、clap/irot/imir 变换、nclx 色彩转换与 EXIF/XMP/ICC 元数据；
/// 位深 8/10。无法解码时自动回退到已注册的其他 HEIC 解码器（系统 libheif 或 WIC 路径）。
/// </remarks>
public sealed class HeicDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "HEIC (HEVC)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表</summary>
    /// <returns>注册后的解码器实例</returns>
    public static HeicDecoder Register()
    {
        var decoder = new HeicDecoder();
        ImageCodecs.RegisterDecoder(decoder, 20, true);

        return decoder;
    }
    #endregion

    #region 解码
    /// <summary>检查数据是否为 HEIF/HEIC 容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 HEIF 容器时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 12) return false;
        if (data[4] != 'f' || data[5] != 't' || data[6] != 'y' || data[7] != 'p') return false;

        var major = ReadBrand(data, 8);
        if (IsHeicBrand(major)) return true;

        // 兼容品牌列表
        var size = (Int32)ReadBrand(data, 0);
        if (size > data.Length) size = data.Length;
        for (var offset = 16; offset + 4 <= size; offset += 4)
        {
            if (IsHeicBrand(ReadBrand(data, offset))) return true;
        }

        return false;
    }

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (!CanDecode(data)) return false;

        format = "HEIC";

        return true;
    }

    /// <summary>将 HEIC 数据解码为图像帧</summary>
    /// <param name="data">HEIC 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        RgbaImage image;
        try
        {
            if (!HeifImageReader.TryDecode(data.Span, out image, out _)) throw new InvalidDataException("The HEIC container has no decodable image.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 纯托管路径只覆盖帧内编码的 HEVC，无法解码时交给系统解码器兜底
            var fallback = DecodeFallback(data, options);
            if (fallback != null) return fallback;

            throw new InvalidDataException("Failed to decode HEIC image: " + ex.Message, ex);
        }

        return ApplyOptions(CreateFrame(image), options);
    }

    /// <summary>读取 HEIC 文件头信息</summary>
    /// <param name="data">HEIC 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => HeifImageReader.TryReadInfo(data, out info);

    /// <summary>读取 HEIC 元数据</summary>
    /// <param name="data">HEIC 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => HeifImageReader.TryReadMetadata(data, out metadata);
    #endregion

    #region 辅助
    private static ImageFrame CreateFrame(RgbaImage image)
    {
        if (image.Depth <= 8)
        {
            var frame = ImageFrame.Create(image.Width, image.Height, PixelFormat.Rgba32);
            var span = frame.GetPixelSpan();
            for (var i = 0; i < image.Pixels.Length; i++) span[i] = (Byte)image.Pixels[i];

            return frame;
        }

        var wide = ImageFrame.Create(image.Width, image.Height, PixelFormat.Rgba64);
        var wideSpan = wide.GetPixelSpan();
        var maximum = (1 << image.Depth) - 1;
        for (var i = 0; i < image.Pixels.Length; i++)
        {
            var value = (UInt16)((((Int64)image.Pixels[i] * 65535) + (maximum >> 1)) / maximum);
            wideSpan[i * 2] = (Byte)value;
            wideSpan[(i * 2) + 1] = (Byte)(value >> 8);
        }

        return wide;
    }

    private static ImageFrame DecodeFallback(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
    {
        foreach (var decoder in ImageCodecs.Decoders)
        {
            if (decoder is HeicDecoder) continue;
            if (!decoder.Capabilities.HasFlag(ImageCodecCapabilities.Decode)) continue;
            if (!decoder.TryDetectFormat(data.Span, out _)) continue;

            try
            {
                return decoder.Decode(data, options);
            }
            catch
            {
                // 系统解码器同样失败时继续尝试下一个，最终由调用方抛出原始错误
            }
        }

        return null;
    }

    private static Boolean IsHeicBrand(UInt32 brand) => brand is
        0x68656963 or // heic
        0x68656978 or // heix
        0x68657663 or // hevc
        0x68657678 or // hevx
        0x6865696d or // heim
        0x68656973 or // heis
        0x6865766d or // hevm
        0x68657673 or // hevs
        0x6d696631 or // mif1
        0x6d736631;   // msf1

    private static UInt32 ReadBrand(ReadOnlySpan<Byte> data, Int32 offset) =>
        ((UInt32)data[offset] << 24) | ((UInt32)data[offset + 1] << 16) | ((UInt32)data[offset + 2] << 8) | data[offset + 3];
    #endregion
}

