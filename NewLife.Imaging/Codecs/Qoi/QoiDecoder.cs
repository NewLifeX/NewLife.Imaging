using System.Runtime.InteropServices;

namespace NewLife.Imaging.Codecs.Qoi;

/// <summary>QOI 解码器</summary>
/// <remarks>支持 QOI 规范：RGB/RGBA、INDEX、DIFF、LUMA 与 RUN 操作。</remarks>
internal static class QoiDecoder
{
    /// <summary>解码 QOI 数据</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, Memory<Byte> outputBuffer = default) => Decode(data.Span, outputBuffer);

    private static ImageFrame Decode(ReadOnlySpan<Byte> data, Memory<Byte> outputBuffer)
    {
        if (data.Length < 14 || data[0] != 'q' || data[1] != 'o' || data[2] != 'i' || data[3] != 'f')
            throw new InvalidDataException("Not a QOI file.");

        var width = ReadBE32(data, 4);
        var height = ReadBE32(data, 8);
        var channels = data[12];
        if (width <= 0 || height <= 0) throw new InvalidDataException("The QOI dimensions are invalid.");
        if (channels is not (3 or 4)) throw new InvalidDataException("The QOI channel count is invalid.");
        if ((Int64)width * height * 4 > Int32.MaxValue) throw new InvalidDataException("The QOI image is too large.");

        var frame = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgba32, outputBuffer);
        var pixels = MemoryMarshal.Cast<Byte, UInt32>(frame.GetPixelSpan());
        Span<UInt32> index = stackalloc UInt32[64];
        index.Clear();
        var px = 0xFF000000u;   // R=G=B=0，A=255，按字节序 R,G,B,A 打包
        var position = 14;
        var count = width * height;
        var i = 0;

        while (i < count)
        {
            var run = 0;
            if (position >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
            var op = data[position++];

            if (op == 0xFE)
            {
                if (position + 2 >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                px = (px & 0xFF000000u) | (UInt32)data[position] | (UInt32)data[position + 1] << 8 | (UInt32)data[position + 2] << 16;
                position += 3;
            }
            else if (op == 0xFF)
            {
                if (position + 3 >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                px = (UInt32)data[position] | (UInt32)data[position + 1] << 8 | (UInt32)data[position + 2] << 16 | (UInt32)data[position + 3] << 24;
                position += 4;
            }
            else if ((op & 0xC0) == 0x00)
            {
                px = index[op & 0x3F];
            }
            else if ((op & 0xC0) == 0x40)
            {
                var r = (Byte)((px & 0xFF) + (((op >> 4) & 0x03) - 2));
                var g = (Byte)(((px >> 8) & 0xFF) + (((op >> 2) & 0x03) - 2));
                var b = (Byte)(((px >> 16) & 0xFF) + ((op & 0x03) - 2));
                px = (px & 0xFF000000u) | r | (UInt32)g << 8 | (UInt32)b << 16;
            }
            else if ((op & 0xC0) == 0x80)
            {
                if (position >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                var b2 = data[position++];
                var dg = (op & 0x3F) - 32;
                var dr = dg + ((b2 >> 4) & 0x0F) - 8;
                var db = dg + (b2 & 0x0F) - 8;
                var r = (Byte)((px & 0xFF) + dr);
                var g = (Byte)(((px >> 8) & 0xFF) + dg);
                var b = (Byte)(((px >> 16) & 0xFF) + db);
                px = (px & 0xFF000000u) | r | (UInt32)g << 8 | (UInt32)b << 16;
            }
            else
            {
                run = op & 0x3F;
            }

            var hash = (Int32)(px & 0xFF) * 3 + (Int32)((px >> 8) & 0xFF) * 5 + (Int32)((px >> 16) & 0xFF) * 7 + (Int32)(px >> 24) * 11;
            index[hash & 63] = px;

            // RUN 是把当前像素连续写 run+1 次；单像素直接写，长串才走整段填充
            if (run == 0)
            {
                pixels[i++] = px;
            }
            else
            {
                var take = Math.Min(run + 1, count - i);
                pixels.Slice(i, take).Fill(px);
                i += take;
            }
        }

        return frame;
    }

    /// <summary>读取 QOI 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 14 || span[0] != 'q' || span[1] != 'o' || span[2] != 'i' || span[3] != 'f') return false;

        var width = ReadBE32(span, 4);
        var height = ReadBE32(span, 8);
        var channels = span[12];
        if (width <= 0 || height <= 0 || channels is not (3 or 4)) return false;

        info = new ImageFileInfo(width, height, "QOI", 1, 8, 1);
        return true;
    }

    private static Int32 ReadBE32(ReadOnlySpan<Byte> data, Int32 offset) =>
        data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];
}


