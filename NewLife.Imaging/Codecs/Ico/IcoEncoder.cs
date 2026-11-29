using System.Buffers;

using NewLife.Imaging.Codecs.Png;

namespace NewLife.Imaging.Codecs.Ico;

/// <summary>ICO 编码器</summary>
/// <remarks>条目统一使用 PNG 载荷，宽高不超过 256；多尺寸时按调用顺序写入 ICONDIR 与各条目。</remarks>
internal static class IcoEncoder
{
    /// <summary>编码单条目 ICO 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer)
    {
        if (frame.Width > 256 || frame.Height > 256) throw new ArgumentOutOfRangeException(nameof(frame), "ICO image cannot exceed 256x256");

        var png = PngEncoder.Encode(frame);

        // ICONDIR：保留 0、类型 1（图标）、数量 1
        Span<Byte> header = stackalloc Byte[22];
        header.Clear();
        header[2] = 1;
        header[4] = 1;

        // ICONDIRENTRY：宽高为 0 表示 256，planes=1、bpp=32
        header[6] = (Byte)(frame.Width == 256 ? 0 : frame.Width);
        header[7] = (Byte)(frame.Height == 256 ? 0 : frame.Height);
        header[10] = 1;
        header[12] = 32;
        header[14] = (Byte)png.Length;
        header[15] = (Byte)(png.Length >> 8);
        header[16] = (Byte)(png.Length >> 16);
        header[17] = (Byte)(png.Length >> 24);
        header[18] = 22;

        writer.WriteBytes(header);
        writer.WriteBytes(png);
    }

    /// <summary>编码多条目 ICO 数据</summary>
    /// <param name="frames">图像帧列表，按顺序写入</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> writer)
    {
        var images = new Byte[frames.Count][];
        for (var i = 0; i < frames.Count; i++)
        {
            images[i] = PngEncoder.Encode(frames[i]);
        }

        var header = new Byte[6 + frames.Count * 16];
        header[2] = 1;
        WriteLE16(header, 4, frames.Count);

        var offset = header.Length;
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var entry = 6 + i * 16;
            header[entry] = (Byte)(frame.Width == 256 ? 0 : frame.Width);
            header[entry + 1] = (Byte)(frame.Height == 256 ? 0 : frame.Height);
            header[entry + 6] = 1;
            header[entry + 8] = (Byte)images[i].Length;
            header[entry + 9] = (Byte)(images[i].Length >> 8);
            header[entry + 10] = (Byte)(images[i].Length >> 16);
            header[entry + 11] = (Byte)(images[i].Length >> 24);
            WriteLE32(header, entry + 12, offset);
            offset += images[i].Length;
        }

        writer.WriteBytes(header);
        foreach (var image in images) writer.WriteBytes(image);
    }

    private static void WriteLE16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteLE32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }
}
