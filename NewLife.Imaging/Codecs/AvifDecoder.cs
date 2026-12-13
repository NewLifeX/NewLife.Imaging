using NewLife.Imaging.Codecs.Avif;
using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 AVIF/AV1 解码器</summary>
/// <remarks>
/// 主包内置的纯托管 AV1 帧内解码器：算术解码、分区、帧内预测、反量化、逆变换、重建、
/// 去块滤波与 CDEF 全部自研，按 nclx 色彩信息转换到 RGBA；支持 Alpha 辅助项与单色码流。
/// 覆盖帧内编码（静态图）码流；暂不支持帧间编码、环路恢复与超分辨率码流。
/// </remarks>
public sealed class AvifDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "AVIF (AV1)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".avif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表</summary>
    /// <returns>注册后的解码器实例</returns>
    public static AvifDecoder Register()
    {
        var decoder = new AvifDecoder();
        ImageCodecs.RegisterDecoder(decoder, 20, true);

        return decoder;
    }
    #endregion

    #region 解码
    /// <summary>检查数据是否为 AVIF 容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 AVIF 容器时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 12) return false;
        if (data[4] != 'f' || data[5] != 't' || data[6] != 'y' || data[7] != 'p') return false;

        var major = ReadBrand(data, 8);
        if (IsAvifBrand(major)) return true;

        var size = (Int32)ReadBrand(data, 0);
        if (size > data.Length) size = data.Length;
        for (var offset = 16; offset + 4 <= size; offset += 4)
        {
            if (IsAvifBrand(ReadBrand(data, offset))) return true;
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

        format = "AVIF";

        return true;
    }

    /// <summary>将 AVIF 数据解码为图像帧</summary>
    /// <param name="data">AVIF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (!AvifImageDecoder.TryDecode(data.Span, out var image, out _))
            throw new InvalidDataException("The AVIF container has no decodable intra frame, or uses AV1 tools that the managed decoder does not implement (loop restoration, super-resolution).");

        return ApplyOptions(CreateFrame(image), options);
    }

    /// <summary>读取 AVIF 文件头信息</summary>
    /// <param name="data">AVIF 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = default;
        try
        {
            var avif = AvifReader.Read(data);
            info = new ImageFileInfo(avif.Width, avif.Height, "AVIF", 1, avif.BitDepth);

            return avif.Width > 0 && avif.Height > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
    #endregion

    #region 辅助
    private static Boolean IsAvifBrand(UInt32 brand) => brand is BrandAvif or BrandAvis;

    private const UInt32 BrandAvif = 0x61766966; // avif
    private const UInt32 BrandAvis = 0x61766973; // avis

    private static UInt32 ReadBrand(ReadOnlySpan<Byte> data, Int32 offset) =>
        offset + 4 > data.Length ? 0u : (UInt32)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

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
    #endregion
}
