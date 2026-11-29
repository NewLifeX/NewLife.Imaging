using System.Buffers;

using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Ico;

/// <summary>ICO/CUR 编码器</summary>
/// <remarks>
/// ICO 条目使用 PNG 载荷；CUR 条目使用 32 位 DIB 并写 AND 透明掩码，以获得更好的系统兼容性。
/// 宽高不超过 256，多条目时按调用顺序写入目录。
/// </remarks>
internal static class IcoEncoder
{
    /// <summary>编码单条目 ICO 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer) => Encode(frame, writer, false, 0, 0);

    /// <summary>编码单条目 ICO 或 CUR 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="cursor">是否输出 CUR</param>
    /// <param name="hotspotX">光标热点 X 坐标</param>
    /// <param name="hotspotY">光标热点 Y 坐标</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Boolean cursor, Int32 hotspotX, Int32 hotspotY)
    {
        if (frame.Width > 256 || frame.Height > 256) throw new ArgumentOutOfRangeException(nameof(frame), "ICO/CUR image cannot exceed 256x256");
        if (cursor && (hotspotX < 0 || hotspotX >= frame.Width || hotspotY < 0 || hotspotY >= frame.Height))
            throw new ArgumentOutOfRangeException(nameof(hotspotX), "The cursor hotspot must be inside the image.");

        var payload = cursor ? EncodeCursorDib(frame) : PngEncoder.Encode(frame);
        var header = new Byte[22];
        header[2] = (Byte)(cursor ? 2 : 1);
        WriteLE16(header, 4, 1);
        header[6] = (Byte)(frame.Width == 256 ? 0 : frame.Width);
        header[7] = (Byte)(frame.Height == 256 ? 0 : frame.Height);
        if (cursor)
        {
            WriteLE16(header, 10, hotspotX);
            WriteLE16(header, 12, hotspotY);
        }
        else
        {
            WriteLE16(header, 10, 1);
            WriteLE16(header, 12, 32);
        }
        WriteLE32(header, 14, payload.Length);
        WriteLE32(header, 18, 22);

        writer.WriteBytes(header);
        writer.WriteBytes(payload);
    }

    /// <summary>编码多条目 ICO 数据</summary>
    /// <param name="frames">图像帧列表，按顺序写入</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> writer) => Encode(frames, writer, false, 0, 0);

    /// <summary>编码多条目 ICO 或 CUR 数据</summary>
    /// <param name="frames">图像帧列表，按顺序写入</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="cursor">是否输出 CUR</param>
    /// <param name="hotspotX">光标热点 X 坐标</param>
    /// <param name="hotspotY">光标热点 Y 坐标</param>
    public static void Encode(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> writer, Boolean cursor, Int32 hotspotX, Int32 hotspotY)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (frames.Count == 0) throw new ArgumentException("At least one entry is required.", nameof(frames));
        if (frames.Count > 256) throw new ArgumentOutOfRangeException(nameof(frames), "ICO/CUR cannot contain more than 256 entries.");

        var images = new Byte[frames.Count][];
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i] ?? throw new ArgumentException("Frames cannot contain null.", nameof(frames));
            if (frame.Width > 256 || frame.Height > 256) throw new ArgumentOutOfRangeException(nameof(frames), "ICO/CUR images cannot exceed 256x256");
            if (cursor && (hotspotX < 0 || hotspotX >= frame.Width || hotspotY < 0 || hotspotY >= frame.Height))
                throw new ArgumentOutOfRangeException(nameof(hotspotX), "The cursor hotspot must be inside the image.");
            images[i] = cursor ? EncodeCursorDib(frame) : PngEncoder.Encode(frame);
        }

        var header = new Byte[6 + frames.Count * 16];
        header[2] = (Byte)(cursor ? 2 : 1);
        WriteLE16(header, 4, frames.Count);

        var offset = header.Length;
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var entry = 6 + i * 16;
            header[entry] = (Byte)(frame.Width == 256 ? 0 : frame.Width);
            header[entry + 1] = (Byte)(frame.Height == 256 ? 0 : frame.Height);
            if (cursor)
            {
                WriteLE16(header, entry + 4, hotspotX);
                WriteLE16(header, entry + 6, hotspotY);
            }
            else
            {
                WriteLE16(header, entry + 4, 1);
                WriteLE16(header, entry + 6, 32);
            }
            WriteLE32(header, entry + 8, images[i].Length);
            WriteLE32(header, entry + 12, offset);
            offset += images[i].Length;
        }

        writer.WriteBytes(header);
        foreach (var image in images) writer.WriteBytes(image);
    }

    private static Byte[] EncodeCursorDib(ImageFrame frame)
    {
        var rgba = frame.Format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgba32);
        var width = rgba.Width;
        var height = rgba.Height;
        var xorStride = width * 4;
        var andStride = (width + 31) / 32 * 4;
        var length = 40 + xorStride * height + andStride * height;
        var data = new Byte[length];

        WriteLE32(data, 0, 40);
        WriteLE32(data, 4, width);
        WriteLE32(data, 8, height * 2);
        WriteLE16(data, 12, 1);
        WriteLE16(data, 14, 32);
        WriteLE32(data, 16, 0);
        WriteLE32(data, 20, xorStride * height);

        var xorOffset = 40;
        for (var y = height - 1; y >= 0; y--)
        {
            var row = rgba.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var source = x * 4;
                var destination = xorOffset + x * 4;
                data[destination] = row[source + 2];
                data[destination + 1] = row[source + 1];
                data[destination + 2] = row[source];
                data[destination + 3] = row[source + 3];
            }
            xorOffset += xorStride;
        }

        var maskOffset = 40 + xorStride * height;
        for (var y = height - 1; y >= 0; y--)
        {
            var row = rgba.GetRowSpan(y);
            var destination = maskOffset + (height - 1 - y) * andStride;
            for (var x = 0; x < width; x++)
            {
                if (row[x * 4 + 3] == 0) data[destination + x / 8] |= (Byte)(0x80 >> (x % 8));
            }
        }

        return data;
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
