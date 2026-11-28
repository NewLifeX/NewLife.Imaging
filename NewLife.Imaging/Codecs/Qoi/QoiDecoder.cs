namespace NewLife.Imaging.Codecs.Qoi;

/// <summary>QOI 解码器</summary>
/// <remarks>支持 QOI 规范：RGB/RGBA、INDEX、DIFF、LUMA 与 RUN 操作。</remarks>
internal static class QoiDecoder
{
    /// <summary>解码 QOI 数据</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data) => Decode(data.Span);

    private static ImageFrame Decode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 14 || data[0] != 'q' || data[1] != 'o' || data[2] != 'i' || data[3] != 'f')
            throw new InvalidDataException("Not a QOI file.");

        var width = ReadBE32(data, 4);
        var height = ReadBE32(data, 8);
        var channels = data[12];
        if (width <= 0 || height <= 0) throw new InvalidDataException("The QOI dimensions are invalid.");
        if (channels is not (3 or 4)) throw new InvalidDataException("The QOI channel count is invalid.");
        if ((Int64)width * height * 4 > Int32.MaxValue) throw new InvalidDataException("The QOI image is too large.");

        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        var index = new (Byte r, Byte g, Byte b, Byte a)[64];
        (Byte r, Byte g, Byte b, Byte a) px = (0, 0, 0, 255);
        var run = 0;
        var position = 14;
        var count = width * height;

        for (var i = 0; i < count; i++)
        {
            if (run > 0)
            {
                run--;
            }
            else
            {
                if (position >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                var op = data[position++];

                if (op == 0xFE)
                {
                    if (position + 2 >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                    px = (data[position++], data[position++], data[position++], px.a);
                }
                else if (op == 0xFF)
                {
                    if (position + 3 >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                    px = (data[position++], data[position++], data[position++], data[position++]);
                }
                else if ((op & 0xC0) == 0x00)
                {
                    px = index[op & 0x3F];
                }
                else if ((op & 0xC0) == 0x40)
                {
                    var dr = ((op >> 4) & 0x03) - 2;
                    var dg = ((op >> 2) & 0x03) - 2;
                    var db = (op & 0x03) - 2;
                    px = ((Byte)(px.r + dr), (Byte)(px.g + dg), (Byte)(px.b + db), px.a);
                }
                else if ((op & 0xC0) == 0x80)
                {
                    if (position >= data.Length) throw new InvalidDataException("The QOI pixel data is truncated.");
                    var b2 = data[position++];
                    var dg = (op & 0x3F) - 32;
                    var dr = dg + ((b2 >> 4) & 0x0F) - 8;
                    var db = dg + (b2 & 0x0F) - 8;
                    px = ((Byte)(px.r + dr), (Byte)(px.g + dg), (Byte)(px.b + db), px.a);
                }
                else
                {
                    run = op & 0x3F;
                }
            }

            index[(px.r * 3 + px.g * 5 + px.b * 7 + px.a * 11) % 64] = px;

            var offset = i * 4;
            pixels[offset] = px.r;
            pixels[offset + 1] = px.g;
            pixels[offset + 2] = px.b;
            pixels[offset + 3] = px.a;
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


