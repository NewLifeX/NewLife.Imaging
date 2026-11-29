using System.Text;

using NewLife.Imaging.Codecs.Png;

namespace NewLife.Imaging.Codecs.Exr;

/// <summary>OpenEXR 扫描线解码器</summary>
/// <remarks>
/// 支持扫描线单部件 EXR，压缩方式 NONE/RLE/ZIPS/ZIP；通道类型 HALF/FLOAT/UINT。
/// 输出 RGBA 浮点帧；平铺、深度与多部件文件不支持。
/// </remarks>
internal static class ExrDecoder
{
    private sealed class Channel
    {
        public String Name;
        public Int32 Type;
        public Int32 Bytes;
    }

    /// <summary>判断数据是否为 EXR 魔数开头</summary>
    /// <param name="data">待检测数据</param>
    /// <returns>是 EXR 时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 8 && data[0] == 0x76 && data[1] == 0x2F && data[2] == 0x31 && data[3] == 0x01;

    /// <summary>读取 EXR 文件头信息</summary>
    /// <param name="data">EXR 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!CanDecode(data)) return false;

        try
        {
            if (!TryReadHeader(data, out var header)) return false;

            info = new ImageFileInfo(header.Width, header.Height, "EXR", 1, header.HasFloat ? 32 : 16);

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>把 EXR 数据解码为 RGBA 浮点帧</summary>
    /// <param name="data">EXR 数据</param>
    /// <returns>RGBA 浮点帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        if (!CanDecode(span)) throw new InvalidDataException("The EXR magic is invalid.");
        if (!TryReadHeader(span, out var header)) throw new InvalidDataException("The EXR header is invalid.");

        var width = header.Width;
        var height = header.Height;
        var channels = header.Channels;
        var linesPerBlock = header.Compression switch
        {
            0 or 1 or 2 => 1,
            3 => 16,
            _ => throw new NotSupportedException($"EXR compression {header.Compression} is not supported."),
        };

        // 每个通道单独缓冲，按文件中的通道顺序排列
        var buffers = new Byte[channels.Count][];
        for (var i = 0; i < channels.Count; i++) buffers[i] = new Byte[width * height * channels[i].Bytes];

        var position = header.DataStart;
        var blockCount = (height + linesPerBlock - 1) / linesPerBlock;
        var offsets = new Int64[blockCount];
        for (var i = 0; i < blockCount; i++)
        {
            if (position + 8 > span.Length) throw new InvalidDataException("The EXR offset table is truncated.");
            offsets[i] = BitConverter.ToInt64(span.Slice(position, 8).ToArray(), 0);
            position += 8;
        }

        for (var block = 0; block < blockCount; block++)
        {
            var offset = offsets[block];
            if (offset < 0 || offset + 8 > span.Length) throw new InvalidDataException($"The EXR chunk offset is invalid (offset={offset}, length={span.Length}, table={header.DataStart}).");

            var chunkY = BitConverter.ToInt32(span.Slice((Int32)offset, 4).ToArray(), 0);
            var size = BitConverter.ToInt32(span.Slice((Int32)offset + 4, 4).ToArray(), 0);
            if (size < 0 || offset + 8 + size > span.Length) throw new InvalidDataException("The EXR chunk is truncated.");

            var row = chunkY - header.YMin;
            if (row < 0 || row >= height) throw new InvalidDataException("The EXR chunk row is out of range.");

            var lines = Math.Min(linesPerBlock, height - row);
            var expected = 0;
            foreach (var channel in channels) expected += lines * width * channel.Bytes;

            var raw = Uncompress(header.Compression, span.Slice((Int32)offset + 8, size), expected);

            var cursor = 0;
            for (var ci = 0; ci < channels.Count; ci++)
            {
                var rowBytes = width * channels[ci].Bytes;
                for (var line = 0; line < lines; line++)
                {
                    raw.AsSpan(cursor, rowBytes).CopyTo(buffers[ci].AsSpan((row + line) * rowBytes));
                    cursor += rowBytes;
                }
            }
        }

        var rIndex = Find(channels, "R");
        var gIndex = Find(channels, "G");
        var bIndex = Find(channels, "B");
        var aIndex = Find(channels, "A");
        if (rIndex < 0)
        {
            // 单通道灰度图按 Y 处理
            rIndex = gIndex = bIndex = Find(channels, "Y");
            if (rIndex < 0) throw new InvalidDataException("The EXR has no R/G/B or Y channel.");
        }

        var frame = new ImageFrame(width, height, PixelFormat.RgbaFloat32);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                var d = index * 16;
                var r = Read(channels[rIndex], buffers[rIndex], index);
                var g = Read(channels[gIndex], buffers[gIndex], index);
                var b = Read(channels[bIndex], buffers[bIndex], index);
                var a = aIndex >= 0 ? Read(channels[aIndex], buffers[aIndex], index) : 1f;

                Write(pixels, d, r);
                Write(pixels, d + 4, g);
                Write(pixels, d + 8, b);
                Write(pixels, d + 12, a);
            }
        }

        return frame;
    }

    private sealed class Header
    {
        public List<Channel> Channels;
        public Int32 Compression;
        public Int32 XMin;
        public Int32 YMin;
        public Int32 Width;
        public Int32 Height;
        public Int32 DataStart;
        public Boolean HasFloat;
    }

    private static Boolean TryReadHeader(ReadOnlySpan<Byte> data, out Header header)
    {
        header = null;
        if (data.Length < 8) return false;

        var version = BitConverter.ToInt32(data.Slice(4, 4).ToArray(), 0);
        if ((version & 0xFF) != 2) return false;
        // 平铺(0x200)、深度(0x1000)、多部件(0x2000) 均不支持
        if ((version & 0x3200) != 0) return false;

        var result = new Header { Channels = [], Compression = -1, XMin = 0, YMin = 0 };
        var position = 8;
        while (true)
        {
            var name = ReadCString(data, ref position);
            if (name == null) return false;
            if (name.Length == 0) break;

            var type = ReadCString(data, ref position);
            if (type == null || position + 4 > data.Length) return false;
            var size = BitConverter.ToInt32(data.Slice(position, 4).ToArray(), 0);
            position += 4;
            if (size < 0 || position + size > data.Length) return false;
            var value = data.Slice(position, size);
            position += size;

            switch (name)
            {
                case "channels":
                    result.Channels = ReadChannels(value);
                    break;
                case "compression":
                    if (size > 0) result.Compression = value[0];
                    break;
                case "dataWindow":
                    if (size < 16) return false;
                    result.XMin = BitConverter.ToInt32(value.Slice(0, 4).ToArray(), 0);
                    result.YMin = BitConverter.ToInt32(value.Slice(4, 4).ToArray(), 0);
                    var xMax = BitConverter.ToInt32(value.Slice(8, 4).ToArray(), 0);
                    var yMax = BitConverter.ToInt32(value.Slice(12, 4).ToArray(), 0);
                    result.Width = xMax - result.XMin + 1;
                    result.Height = yMax - result.YMin + 1;
                    break;
            }
        }

        if (result.Channels == null || result.Channels.Count == 0 || result.Compression < 0) return false;
        if (result.Width <= 0 || result.Height <= 0) return false;

        result.DataStart = position;
        foreach (var channel in result.Channels)
        {
            if (channel.Type == 2) result.HasFloat = true;
        }

        header = result;
        return true;
    }

    private static List<Channel> ReadChannels(ReadOnlySpan<Byte> data)
    {
        var list = new List<Channel>();
        var position = 0;
        while (position < data.Length && data[position] != 0)
        {
            var name = ReadCString(data, ref position);
            if (name == null || position + 12 > data.Length) throw new InvalidDataException("The EXR channel list is truncated.");

            var type = BitConverter.ToInt32(data.Slice(position, 4).ToArray(), 0);
            position += 8; // 类型 + pLinear/reserved
            var xSampling = BitConverter.ToInt32(data.Slice(position, 4).ToArray(), 0);
            position += 4;
            var ySampling = BitConverter.ToInt32(data.Slice(position, 4).ToArray(), 0);
            position += 4;

            var bytes = type switch
            {
                0 => 4,
                1 => 2,
                2 => 4,
                _ => throw new NotSupportedException($"EXR pixel type {type} is not supported."),
            };
            if (xSampling != 1 || ySampling != 1) throw new NotSupportedException("EXR subsampled channels are not supported.");

            list.Add(new Channel { Name = name, Type = type, Bytes = bytes });
        }

        return list;
    }

    private static String ReadCString(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        if (position >= data.Length) return null;

        var start = position;
        while (position < data.Length && data[position] != 0) position++;
        if (position >= data.Length) return null;

        var text = Encoding.ASCII.GetString(data.Slice(start, position - start).ToArray());
        position++;

        return text;
    }

    private static Int32 Find(List<Channel> channels, String name)
    {
        for (var i = 0; i < channels.Count; i++)
        {
            if (channels[i].Name == name) return i;
        }

        return -1;
    }

    private static Single Read(Channel channel, Byte[] buffer, Int32 index)
    {
        var offset = index * channel.Bytes;
        return channel.Type switch
        {
            0 => BitConverter.ToUInt32(buffer, offset),
            1 => ToSingle((UInt16)(buffer[offset] | buffer[offset + 1] << 8)),
            _ => BitConverter.ToSingle(buffer, offset),
        };
    }

    private static void Write(Span<Byte> pixels, Int32 offset, Single value)
    {
        var bytes = BitConverter.GetBytes(value);
        pixels[offset] = bytes[0];
        pixels[offset + 1] = bytes[1];
        pixels[offset + 2] = bytes[2];
        pixels[offset + 3] = bytes[3];
    }

    private static Single ToSingle(UInt16 half)
    {
        var sign = (UInt32)(half >> 15) << 31;
        var exponent = (half >> 10) & 0x1F;
        var mantissa = (UInt32)(half & 0x3FF);
        UInt32 bits;
        if (exponent == 0)
        {
            if (mantissa == 0)
            {
                bits = sign;
            }
            else
            {
                // 非规格化数：左移直到出现隐式 1
                var e = 1;
                while ((mantissa & 0x400) == 0)
                {
                    mantissa <<= 1;
                    e--;
                }
                mantissa &= 0x3FF;
                bits = sign | (UInt32)(e + 127 - 15) << 23 | mantissa << 13;
            }
        }
        else if (exponent == 31)
        {
            bits = sign | 0x7F800000u | mantissa << 13;
        }
        else
        {
            bits = sign | (UInt32)(exponent + 127 - 15) << 23 | mantissa << 13;
        }

        return BitsToSingle(bits);
    }

    private static Single BitsToSingle(UInt32 bits)
    {
        var bytes = BitConverter.GetBytes(bits);

        return BitConverter.ToSingle(bytes, 0);
    }

    private static Byte[] Uncompress(Int32 compression, ReadOnlySpan<Byte> data, Int32 expected)
    {
        if (expected <= 0) return [];

        switch (compression)
        {
            case 0:
                if (data.Length < expected) throw new InvalidDataException("The EXR chunk is truncated.");
                return data.Slice(0, expected).ToArray();
            case 1:
                var rle = DecodeRle(data, expected);
                Reconstruct(rle);

                return rle;
            case 2:
            case 3:
                var zip = PngShared.DecompressZlib(data, expected);
                Reconstruct(zip);

                return zip;
            default:
                throw new NotSupportedException($"EXR compression {compression} is not supported.");
        }
    }

    private static Byte[] DecodeRle(ReadOnlySpan<Byte> data, Int32 expected)
    {
        var output = new Byte[expected];
        var input = 0;
        var position = 0;
        while (input < data.Length && position < expected)
        {
            var count = (SByte)data[input++];
            if (count < 0)
            {
                var length = -count;
                if (input + length > data.Length || position + length > expected) throw new InvalidDataException($"The EXR RLE literal is invalid (input={input}, length={length}, data={data.Length}, position={position}, expected={expected}).");
                data.Slice(input, length).CopyTo(output.AsSpan(position));
                input += length;
                position += length;
            }
            else
            {
                var length = count + 1;
                if (input >= data.Length || position + length > expected) throw new InvalidDataException("The EXR RLE run is invalid.");
                var value = data[input++];
                for (var i = 0; i < length; i++) output[position++] = value;
            }
        }

        if (position < expected) throw new InvalidDataException("The EXR RLE data is truncated.");

        return output;
    }

    /// <summary>还原 EXR 的预测差分与奇偶交织</summary>
    private static void Reconstruct(Byte[] data)
    {
        for (var i = 1; i < data.Length; i++) data[i] = (Byte)(data[i] + data[i - 1] - 128);

        var half = (data.Length + 1) / 2;
        var copy = new Byte[data.Length];
        for (var i = 0; i < data.Length; i++) copy[i] = (i & 1) == 0 ? data[i / 2] : data[half + i / 2];
        Buffer.BlockCopy(copy, 0, data, 0, data.Length);
    }
}
