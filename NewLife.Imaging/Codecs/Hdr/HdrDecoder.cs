using System.Runtime.InteropServices;
using System.Text;

namespace NewLife.Imaging.Codecs.Hdr;

/// <summary>Radiance HDR（RGBE）解码器</summary>
/// <remarks>
/// 支持 `#?RADIANCE` / `#?RGBE` 头、`FORMAT=32-bit_rle_rgbe` 与 `-Y height +X width` 分辨率行；
/// 像素支持新式逐通道 RLE 与旧式平坦/RLE 编码。输出 RGBA 浮点帧，Alpha 恒为 1。
/// </remarks>
internal static class HdrDecoder
{
    /// <summary>判断数据是否以 HDR 标识开头</summary>
    /// <param name="data">待检测数据</param>
    /// <returns>是 Radiance HDR 时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 10 && data[0] == '#' && data[1] == '?' && (StartsWith(data, "#?RADIANCE") || StartsWith(data, "#?RGBE"));

    /// <summary>读取 HDR 文件头信息</summary>
    /// <param name="data">HDR 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!CanDecode(data)) return false;

        try
        {
            if (!TryReadSize(data, out var width, out var height)) return false;

            info = new ImageFileInfo(width, height, "HDR", 1, 32);

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>把 HDR 数据解码为 RGBA 浮点帧</summary>
    /// <param name="data">HDR 数据</param>
    /// <returns>RGBA 浮点帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        if (!CanDecode(span)) throw new InvalidDataException("The HDR header is invalid.");

        var position = 0;
        String format = null;
        while (true)
        {
            var line = ReadLine(span, ref position);
            if (line == null) throw new InvalidDataException("The HDR header is truncated.");
            if (line.Length == 0) break;
            if (line.StartsWith("FORMAT=", StringComparison.Ordinal)) format = line.Substring(7).Trim();
        }

        if (format != null && format != "32-bit_rle_rgbe") throw new NotSupportedException($"HDR format {format} is not supported.");
        if (!TryReadSize(span, out var width, out var height, out position)) throw new InvalidDataException("The HDR resolution line is invalid.");

        var rgbe = new Byte[width * height * 4];
        if (width is >= 8 and <= 32767)
            DecodeScanlines(span, ref position, width, height, rgbe);
        else
            DecodeFlat(span, ref position, width * height, rgbe);

        var frame = new ImageFrame(width, height, PixelFormat.RgbaFloat32);
        var floats = MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        var source = 0;
        for (var i = 0; i < width * height; i++)
        {
            var exponent = rgbe[source + 3];
            if (exponent == 0)
            {
                floats[i * 4] = 0;
                floats[i * 4 + 1] = 0;
                floats[i * 4 + 2] = 0;
            }
            else
            {
                // RGBE 的指数以 2^(E-136) 为比例因子
                var scale = (Single)Math.Pow(2, exponent - 136);
                floats[i * 4] = rgbe[source] * scale;
                floats[i * 4 + 1] = rgbe[source + 1] * scale;
                floats[i * 4 + 2] = rgbe[source + 2] * scale;
            }
            // HDR 无 Alpha 通道，解码结果恒为不透明
            floats[i * 4 + 3] = 1f;
            source += 4;
        }

        return frame;
    }

    private static Boolean StartsWith(ReadOnlySpan<Byte> data, String text)
    {
        if (data.Length < text.Length) return false;
        for (var i = 0; i < text.Length; i++)
        {
            if (data[i] != (Byte)text[i]) return false;
        }

        return true;
    }

    private static String ReadLine(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        if (position >= data.Length) return null;

        var start = position;
        while (position < data.Length && data[position] != (Byte)'\n') position++;
        var line = Encoding.ASCII.GetString(data.Slice(start, position - start).ToArray()).TrimEnd('\r');
        if (position < data.Length) position++;

        return line;
    }

    private static Boolean TryReadSize(ReadOnlySpan<Byte> data, out Int32 width, out Int32 height) => TryReadSize(data, out width, out height, out _);

    private static Boolean TryReadSize(ReadOnlySpan<Byte> data, out Int32 width, out Int32 height, out Int32 position)
    {
        width = 0;
        height = 0;
        position = 0;

        // 跳过头部，直到空行之后的尺寸行
        while (position < data.Length)
        {
            var start = position;
            while (position < data.Length && data[position] != (Byte)'\n') position++;
            var line = Encoding.ASCII.GetString(data.Slice(start, position - start).ToArray()).Trim();
            if (position < data.Length) position++;
            if (line.Length == 0) continue;
            if (!line.StartsWith("-Y ", StringComparison.Ordinal) && !line.StartsWith("+Y ", StringComparison.Ordinal)) continue;

            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 4) return false;
            if (!Int32.TryParse(tokens[1], out height) || !Int32.TryParse(tokens[3], out width)) return false;

            return width > 0 && height > 0;
        }

        return false;
    }

    private static void DecodeScanlines(ReadOnlySpan<Byte> data, ref Int32 position, Int32 width, Int32 height, Byte[] rgbe)
    {
        var scan = new Byte[width];
        var y = 0;
        while (y < height)
        {
            if (position + 4 > data.Length) throw new InvalidDataException("The HDR pixel data is truncated.");

            // 新式 RLE 扫描线以 2,2,widthHi,widthLo 开头，否则退回旧式编码
            if (data[position] != 2 || data[position + 1] != 2 || ((data[position + 2] << 8) | data[position + 3]) != width)
            {
                DecodeFlat(data, ref position, (height - y) * width, rgbe.AsSpan(y * width * 4));

                return;
            }

            position += 4;
            for (var channel = 0; channel < 4; channel++)
            {
                var x = 0;
                while (x < width)
                {
                    if (position >= data.Length) throw new InvalidDataException("The HDR RLE data is truncated.");

                    var count = data[position++];
                    if (count > 128)
                    {
                        count -= 128;
                        if (position >= data.Length || x + count > width) throw new InvalidDataException("The HDR RLE run is invalid.");
                        var value = data[position++];
                        for (var i = 0; i < count; i++) scan[x++] = value;
                    }
                    else
                    {
                        if (count == 0 || position + count > data.Length || x + count > width) throw new InvalidDataException("The HDR RLE literal is invalid.");
                        data.Slice(position, count).CopyTo(scan.AsSpan(x));
                        position += count;
                        x += count;
                    }
                }

                for (var x2 = 0; x2 < width; x2++) rgbe[(y * width + x2) * 4 + channel] = scan[x2];
            }

            y++;
        }
    }

    private static void DecodeFlat(ReadOnlySpan<Byte> data, ref Int32 position, Int32 count, Span<Byte> destination)
    {
        var previous = 0u;
        var shift = 0;
        var index = 0;
        while (index < count)
        {
            if (position + 4 > data.Length) throw new InvalidDataException("The HDR pixel data is truncated.");

            var r = data[position];
            var g = data[position + 1];
            var b = data[position + 2];
            var e = data[position + 3];
            position += 4;

            if (r == 1 && g == 1 && b == 1)
            {
                // 旧式 RLE：1,1,1,count 表示重复上一像素 count << shift 次
                var repeat = (Int32)((Int64)e << shift);
                if (index + repeat > count) throw new InvalidDataException("The HDR run exceeds the image size.");
                for (var i = 0; i < repeat; i++)
                {
                    destination[(index + i) * 4] = (Byte)previous;
                    destination[(index + i) * 4 + 1] = (Byte)(previous >> 8);
                    destination[(index + i) * 4 + 2] = (Byte)(previous >> 16);
                    destination[(index + i) * 4 + 3] = (Byte)(previous >> 24);
                }
                index += repeat;
                shift += 8;
                continue;
            }

            previous = (UInt32)r | (UInt32)g << 8 | (UInt32)b << 16 | (UInt32)e << 24;
            destination[index * 4] = r;
            destination[index * 4 + 1] = g;
            destination[index * 4 + 2] = b;
            destination[index * 4 + 3] = e;
            index++;
            shift = 0;
        }
    }
}

