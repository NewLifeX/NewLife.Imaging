using System.Buffers;
using NewLife.Imaging.Codecs.Bmp;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>BMP 编解码器</summary>
/// <remarks>
/// 纯托管实现：解码支持 1/4/8/16/24/32 位、BI_RGB/BI_BITFIELDS 与 RLE4/RLE8；
/// 编码输出 24 位未压缩 BMP（BI_RGB），像素行按 4 字节对齐且自底向上存放。
/// </remarks>
public sealed class BmpCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "BMP";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["bmp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer;
    #endregion

    #region 解码
    /// <summary>检查数据是否以 BM 标识开头</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 BMP 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => data.Length >= 2 && data[0] == (Byte)'B' && data[1] == (Byte)'M';

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (CanDecode(data))
        {
            format = "BMP";
            return true;
        }

        format = null;
        return false;
    }

    /// <summary>将 BMP 数据解码为图像帧</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(BmpDecoder.Decode(data, options?.Format, options?.OutputBuffer ?? default), options);

    /// <summary>读取 BMP 文件头信息</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => BmpDecoder.TryReadInfo(data, out info);

    /// <summary>读取 BMP 元数据</summary>
    /// <param name="data">BMP 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata) => BmpDecoder.TryReadMetadata(data, out metadata);
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    /// <returns>BMP 文件字节数组</returns>
    /// <remarks>32 位输出使用 BI_RGB，行内存放 BGRA，Alpha 放在第 4 字节。</remarks>
    public Byte[] Encode(ImageFrame frame, Boolean keepAlpha)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var bytesPerPixel = keepAlpha ? 4 : 3;
        var rowSize = (frame.Width * bytesPerPixel + 3) & ~3;
        using var writer = new CodecBufferWriter(54 + rowSize * frame.Height);
        Encode(frame, writer, 90, keepAlpha);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲，可选保留 Alpha</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="quality">编码质量，BMP 为无损格式，忽略该参数</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP</param>
    public void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Int32 quality, Boolean keepAlpha)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        if (!keepAlpha)
        {
            EncodeCore(frame, writer, false);
            return;
        }

        EncodeCore(frame, writer, true);
    }

    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，BMP 为无损格式，忽略该参数</param>
    /// <returns>BMP 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var rowSize = (frame.Width * 3 + 3) & ~3;
        using var writer = new CodecBufferWriter(54 + rowSize * frame.Height);
        Encode(frame, writer);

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

        EncodeCore(frame, writer, false);
    }

    private static void EncodeCore(ImageFrame frame, IBufferWriter<Byte> writer, Boolean keepAlpha)
    {
        const Int32 headerSize = 54;

        var width = frame.Width;
        var height = frame.Height;
        var bytesPerPixel = keepAlpha ? 4 : 3;
        var rowSize = (width * bytesPerPixel + 3) & ~3; // 4 字节对齐
        var pixelDataSize = rowSize * height;
        var fileSize = headerSize + pixelDataSize;

        // 文件头与 DIB 头
        var header = writer.GetSpan(headerSize);
        header[..headerSize].Clear();
        header[0] = (Byte)'B';
        header[1] = (Byte)'M';
        WriteLE32(header, 2, fileSize);
        WriteLE32(header, 10, headerSize);
        WriteLE32(header, 14, 40); // 头大小
        WriteLE32(header, 18, width);
        WriteLE32(header, 22, height);
        WriteLE16(header, 26, 1);                        // 平面数
        WriteLE16(header, 28, bytesPerPixel * 8);        // 每像素位数
        WriteLE32(header, 34, pixelDataSize);
        writer.Advance(headerSize);

        // 像素数据：BGRA 或 BGR 顺序，自底向上
        var pool = ArrayPool<Byte>.Shared;
        var row = pool.Rent(width * 4);
        try
        {
            for (var y = height - 1; y >= 0; y--)
            {
                var span = writer.GetSpan(rowSize);
                if (!keepAlpha && frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32)
                {
                    // 四通道帧直接压成 BGR，省掉整行 RGBA 复制与逐像素拆分
                    ImageProcessor.NarrowToThreeChannels(frame.GetRowSpan(y), span, frame.Format == PixelFormat.Rgba32);
                    span.Slice(width * 3, rowSize - width * 3).Clear();
                    writer.Advance(rowSize);
                    continue;
                }

                ImageFrameRgb.ReadRowRgba(frame, y, row);

                span[..rowSize].Clear();
                for (var x = 0; x < width; x++)
                {
                    var src = x * 4;
                    var dst = x * bytesPerPixel;
                    span[dst] = row[src + 2];
                    span[dst + 1] = row[src + 1];
                    span[dst + 2] = row[src];
                    if (keepAlpha) span[dst + 3] = row[src + 3];
                }
                writer.Advance(rowSize);
            }
        }
        finally
        {
            pool.Return(row);
        }
    }
    #endregion

    #region 辅助
    private static void WriteLE16(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
    }

    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (Byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (Byte)((value >> 24) & 0xFF);
    }
    #endregion
}

