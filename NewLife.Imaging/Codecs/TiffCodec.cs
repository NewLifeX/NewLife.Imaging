using System.Buffers;

using NewLife.Imaging.Codecs.Tiff;

namespace NewLife.Imaging.Codecs;

/// <summary>TIFF 编解码器</summary>
/// <remarks>
/// 纯托管实现：编码输出小端 TIFF，支持 8/16 位灰度/RGB/RGBA、8 位 CMYK、32 位浮点灰度/RGB，可选 BigTIFF、无压缩/Deflate/LZW/PackBits 与多页；
/// 解码支持 BigTIFF、无压缩/Deflate/LZW/PackBits/JPEG、条带与瓦片、Planar、1/2/4 位调色板与灰度、8/16 位灰度/RGB/RGBA、32 位浮点、8 位 CMYK 与多页 IFD。
/// </remarks>
public sealed partial class TiffCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "TIFF";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["tif", "tiff"];

    /// <inheritdoc />
    public override String MediaType => "image/tiff";

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 识别
    /// <summary>检查数据是否为小端（II*\0）或大端（MM\0*）TIFF 头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 TIFF 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 4) return false;

        if (data[0] == 0x49 && data[1] == 0x49 && data[2] is 42 or 43 && data[3] == 0) return true;

        return data[0] == 0x4D && data[1] == 0x4D && data[2] == 0 && data[3] is 42 or 43;
    }

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "TIFF";
            return true;
        }

        format = null;
        return false;
    }
    #endregion

    #region 解码
    /// <summary>将 TIFF 数据解码为图像帧</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(TiffDecoder.Decode(data, options?.Format), options);

    /// <summary>读取 TIFF 文件头信息</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => TiffDecoder.TryReadInfo(data, out info);

    /// <summary>读取 TIFF 元数据</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => TiffDecoder.TryReadMetadata(data, out metadata);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 TIFF 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Gray16/Rgb24/Rgb48/Rgba64 等格式</param>
    /// <param name="quality">编码质量，TIFF 为无损格式，忽略该参数</param>
    /// <returns>TIFF 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(GetTotalSize(frame.Width, frame.Height));
        TiffEncoder.Encode([frame], writer);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        // 通用选项（只设置了元数据/质量）也要写进 TIFF，不能因为不是 TiffEncodeOptions 就整块丢掉
        var tiffOptions = options as TiffEncodeOptions;
        if (tiffOptions == null && options != null)
        {
            tiffOptions = new TiffEncodeOptions
            {
                Quality = options.Quality,
                Metadata = options.Metadata,
                PreserveMetadata = options.PreserveMetadata,
            };
        }

        TiffEncoder.Encode([frame], writer, tiffOptions);
    }

    private static Int32 GetTotalSize(Int32 width, Int32 height) => Math.Min(Int32.MaxValue - 64, width * height * 4 + 4096);
    #endregion
}

