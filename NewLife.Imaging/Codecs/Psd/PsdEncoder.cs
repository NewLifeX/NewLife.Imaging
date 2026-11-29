using System.Buffers;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Psd;

/// <summary>扁平 PSD 编码器</summary>
/// <remarks>输出 8 位灰度或 RGB 的合并图像；默认 PackBits RLE，不带图层、Alpha 与图像资源。</remarks>
internal static class PsdEncoder
{
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, PsdEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var rle = options?.Rle ?? true;
        var gray = frame.Format == PixelFormat.Gray8;
        var channels = gray ? 1 : 3;
        var source = gray ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        var width = frame.Width;
        var height = frame.Height;

        WriteBytes(writer, [(Byte)'8', (Byte)'B', (Byte)'P', (Byte)'S']);
        WriteUInt16(writer, 1);
        WriteBytes(writer, new Byte[6]);
        WriteUInt16(writer, (UInt16)channels);
        WriteUInt32(writer, (UInt32)height);
        WriteUInt32(writer, (UInt32)width);
        WriteUInt16(writer, 8);
        WriteUInt16(writer, (UInt16)(gray ? 1 : 3));
        WriteUInt32(writer, 0);
        WriteUInt32(writer, 0);
        WriteUInt32(writer, 0);
        WriteUInt16(writer, (UInt16)(rle ? 1 : 0));

        var rows = new Byte[channels * height][];
        for (var c = 0; c < channels; c++)
        {
            for (var y = 0; y < height; y++)
            {
                var row = new Byte[width];
                var sourceRow = source.GetRowSpan(y);
                if (gray)
                {
                    sourceRow.Slice(0, width).CopyTo(row);
                }
                else
                {
                    for (var x = 0; x < width; x++) row[x] = sourceRow[x * 3 + c];
                }

                rows[c * height + y] = rle ? PackBitsEncode(row) : row;
            }
        }

        if (rle)
        {
            foreach (var row in rows)
            {
                if (row.Length > UInt16.MaxValue) throw new InvalidOperationException("PSD row is too long for RLE.");

                WriteUInt16(writer, (UInt16)row.Length);
            }
        }

        foreach (var row in rows) WriteBytes(writer, row);
    }

    private static Byte[] PackBitsEncode(ReadOnlySpan<Byte> row)
    {
        var output = new List<Byte>(row.Length + row.Length / 128 + 1);
        var index = 0;
        while (index < row.Length)
        {
            var run = 1;
            while (index + run < row.Length && row[index + run] == row[index] && run < 128) run++;

            if (run >= 3)
            {
                output.Add((Byte)(1 - run));
                output.Add(row[index]);
                index += run;
                continue;
            }

            var start = index;
            index += run;
            while (index < row.Length && index - start < 128)
            {
                if (index + 2 < row.Length && row[index] == row[index + 1] && row[index] == row[index + 2]) break;
                index++;
            }

            var count = index - start;
            output.Add((Byte)(count - 1));
            for (var i = 0; i < count; i++) output.Add(row[start + i]);
        }

        return output.ToArray();
    }

    private static void WriteBytes(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> data)
    {
        var span = writer.GetSpan(data.Length);
        data.CopyTo(span);
        writer.Advance(data.Length);
    }

    private static void WriteUInt16(IBufferWriter<Byte> writer, UInt16 value)
    {
        var span = writer.GetSpan(2);
        span[0] = (Byte)(value >> 8);
        span[1] = (Byte)value;
        writer.Advance(2);
    }

    private static void WriteUInt32(IBufferWriter<Byte> writer, UInt32 value)
    {
        var span = writer.GetSpan(4);
        span[0] = (Byte)(value >> 24);
        span[1] = (Byte)(value >> 16);
        span[2] = (Byte)(value >> 8);
        span[3] = (Byte)value;
        writer.Advance(4);
    }
}
