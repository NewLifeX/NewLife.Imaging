using System.Buffers;

using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 HEIC/HEVC 编码器</summary>
/// <remarks>
/// 主包内置的纯托管 HEVC 编码器，不依赖任何第三方编解码库或原生库。
/// 当前实现为 HEVC 帧内编码：CTU/CU 四叉树、35 种亮度帧内预测、4 种色度预测、整数 DCT/DST、CABAC 残差编码，
/// 支持 Main/Main 10、4:2:0/单色、Alpha、grid、缩略图、ICC/EXIF/XMP 与 ISO 21496-1 增益图。
/// 未实现 4:4:4/4:2:2、SAO、去块滤波与 RDOQ；解码由同目录的纯托管 <see cref="HeicDecoder"/> 承接。
/// </remarks>
public sealed class HeicEncoder : ImageEncoder
{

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

        HeifEncoderCore.Encode(frame, writer, options as HeicEncodeOptions);
    }
    #endregion
}
