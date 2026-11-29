using System.Runtime.InteropServices;
using System.Text;
#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
#endif

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Pnm;

/// <summary>Netpbm 解码器</summary>
/// <remarks>支持 PBM/PGM/PPM 的 ASCII 与二进制形式，以及 PAM（P7）。</remarks>
internal static class PnmDecoder
{
    /// <summary>解码 Netpbm 数据</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data) => Decode(data.Span, null, default);

    /// <summary>解码 Netpbm 数据，可指定目标像素格式以避免二次转换</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? target, Memory<Byte> outputBuffer = default) => Decode(data.Span, target, outputBuffer);

#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static ImageFrame Decode(ReadOnlySpan<Byte> data, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (data.Length < 2 || data[0] != 'P' || data[1] < '1' || data[1] > '7') throw new InvalidDataException("Not a Netpbm file.");

        var reader = new PnmReader(data);
        var magic = reader.ReadToken();
        if (magic.Length != 2) throw new InvalidDataException("Invalid Netpbm magic.");

        if (magic == "P7") return DecodePam(ref reader);

        var width = reader.ReadInt();
        var height = reader.ReadInt();
        if (width <= 0 || height <= 0) throw new InvalidDataException("The Netpbm dimensions are invalid.");
        if ((Int64)width * height * 4 > Int32.MaxValue) throw new InvalidDataException("The Netpbm image is too large.");

        var maxValue = magic is "P1" or "P4" ? 1 : reader.ReadInt();
        if (maxValue <= 0 || maxValue > 65535) throw new InvalidDataException("The Netpbm maximum value is invalid.");

        switch (magic)
        {
            case "P1":
                return DecodePbmAscii(ref reader, width, height);
            case "P2":
                return DecodePgmAscii(ref reader, width, height, maxValue, target, outputBuffer);
            case "P3":
                return DecodePpmAscii(ref reader, width, height, maxValue, target, outputBuffer);
            case "P4":
                reader.SkipOneWhitespace();
                return DecodePbmRaw(ref reader, width, height);
            case "P5":
                reader.SkipOneWhitespace();
                return DecodePgmRaw(ref reader, width, height, maxValue, target, outputBuffer);
            case "P6":
                reader.SkipOneWhitespace();
                return DecodePpmRaw(ref reader, width, height, maxValue, target, outputBuffer);
            default:
                throw new NotSupportedException($"Netpbm format {magic} is not supported.");
        }
    }

    /// <summary>读取 Netpbm 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 2 || span[0] != 'P' || span[1] < '1' || span[1] > '7') return false;

        try
        {
            var reader = new PnmReader(span);
            var magic = reader.ReadToken();
            if (magic == "P7")
            {
                var pam = ReadPamHeader(ref reader);
                if (pam.Width <= 0 || pam.Height <= 0) return false;

                info = new ImageFileInfo(pam.Width, pam.Height, "PNM", 1, pam.MaxValue > 255 ? 16 : 8, 1);
                return true;
            }

            var width = reader.ReadInt();
            var height = reader.ReadInt();
            var maxValue = magic is "P1" or "P4" ? 1 : reader.ReadInt();
            if (width <= 0 || height <= 0 || maxValue <= 0) return false;

            info = new ImageFileInfo(width, height, "PNM", 1, maxValue > 255 ? 16 : 8, 1);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ImageFrame DecodePbmAscii(ref PnmReader reader, Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Gray8);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x] = reader.ReadInt() == 0 ? (Byte)255 : (Byte)0;
        }

        return frame;
    }

    private static ImageFrame DecodePgmAscii(ref PnmReader reader, Int32 width, Int32 height, Int32 maxValue, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (target == PixelFormat.Gray16 || target == PixelFormat.Rgba64)
        {
            var wide = ImageFrame.CreateDecoded(width, height, target.Value, outputBuffer);
            for (var y = 0; y < height; y++)
            {
                var row = wide.GetRowSpan(y);
                var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
                for (var x = 0; x < width; x++)
                {
                    var value = (UInt16)Scale16(reader.ReadInt(), maxValue);
                    if (target == PixelFormat.Gray16)
                        samples[x] = value;
                    else
                    {
                        var offset = x * 4;
                        samples[offset] = value;
                        samples[offset + 1] = value;
                        samples[offset + 2] = value;
                        samples[offset + 3] = UInt16.MaxValue;
                    }
                }
            }

            return wide;
        }

        var frame = ImageFrame.CreateDecoded(width, height, PixelFormat.Gray8, outputBuffer);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x] = Scale(reader.ReadInt(), maxValue);
        }

        return frame;
    }

    private static ImageFrame DecodePpmAscii(ref PnmReader reader, Int32 width, Int32 height, Int32 maxValue, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (target == PixelFormat.Rgb48 || target == PixelFormat.Rgba64)
        {
            var wide = ImageFrame.CreateDecoded(width, height, target.Value, outputBuffer);
            for (var y = 0; y < height; y++)
            {
                var row = wide.GetRowSpan(y);
                var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
                for (var x = 0; x < width; x++)
                {
                    var offset = target == PixelFormat.Rgb48 ? x * 3 : x * 4;
                    samples[offset] = (UInt16)Scale16(reader.ReadInt(), maxValue);
                    samples[offset + 1] = (UInt16)Scale16(reader.ReadInt(), maxValue);
                    samples[offset + 2] = (UInt16)Scale16(reader.ReadInt(), maxValue);
                    if (target == PixelFormat.Rgba64) samples[offset + 3] = UInt16.MaxValue;
                }
            }

            return wide;
        }

        var frame = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgb24, outputBuffer);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 3;
                row[offset] = Scale(reader.ReadInt(), maxValue);
                row[offset + 1] = Scale(reader.ReadInt(), maxValue);
                row[offset + 2] = Scale(reader.ReadInt(), maxValue);
            }
        }

        return frame;
    }

    private static ImageFrame DecodePbmRaw(ref PnmReader reader, Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Gray8);
        var rowBytes = (width + 7) / 8;
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var b = 0; b < rowBytes; b++)
            {
                var value = reader.ReadByte();
                for (var bit = 0; bit < 8; bit++)
                {
                    var x = b * 8 + bit;
                    if (x >= width) break;

                    row[x] = ((value >> (7 - bit)) & 1) == 0 ? (Byte)255 : (Byte)0;
                }
            }
        }

        return frame;
    }

    private static ImageFrame DecodePgmRaw(ref PnmReader reader, Int32 width, Int32 height, Int32 maxValue, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (maxValue == 255)
        {
            if (target == PixelFormat.Rgba32)
            {
                var rgba = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgba32, outputBuffer);
                for (var y = 0; y < height; y++)
                {
                    var source = reader.ReadSpan(width);
                    var dst = MemoryMarshal.Cast<Byte, UInt32>(rgba.GetRowSpan(y));
                    for (var x = 0; x < width; x++) dst[x] = source[x] * 0x010101u | 0xFF000000u;
                }

                return rgba;
            }

            var frame = ImageFrame.CreateDecoded(width, height, PixelFormat.Gray8, outputBuffer);
            for (var y = 0; y < height; y++) reader.ReadExactly(frame.GetRowSpan(y).Slice(0, width));
            return frame;
        }

        if (target == PixelFormat.Gray16 || target == PixelFormat.Rgba64)
        {
            var wide = ImageFrame.CreateDecoded(width, height, target.Value, outputBuffer);
            for (var y = 0; y < height; y++)
            {
                var row = wide.GetRowSpan(y);
                var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
                for (var x = 0; x < width; x++)
                {
                    var value = (UInt16)Scale16(reader.ReadSample(maxValue), maxValue);
                    if (target == PixelFormat.Gray16)
                        samples[x] = value;
                    else
                    {
                        var offset = x * 4;
                        samples[offset] = value;
                        samples[offset + 1] = value;
                        samples[offset + 2] = value;
                        samples[offset + 3] = UInt16.MaxValue;
                    }
                }
            }

            return wide;
        }

        var result = ImageFrame.CreateDecoded(width, height, PixelFormat.Gray8, outputBuffer);
        var table = BuildScaleTable(maxValue);
        for (var y = 0; y < height; y++)
        {
            var row = result.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x] = table[reader.ReadSample(maxValue)];
        }

        return result;
    }

    private static ImageFrame DecodePpmRaw(ref PnmReader reader, Int32 width, Int32 height, Int32 maxValue, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (maxValue == 255)
        {
            if (target == PixelFormat.Rgba32)
            {
                var rgba = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgba32, outputBuffer);
                for (var y = 0; y < height; y++)
                {
                    var source = reader.ReadSpan(width * 3);
                    ImageProcessor.ExpandToFourChannels(source, rgba.GetRowSpan(y), false);
                }

                return rgba;
            }

            var frame = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgb24, outputBuffer);
            var length = width * 3;
            for (var y = 0; y < height; y++) reader.ReadExactly(frame.GetRowSpan(y).Slice(0, length));
            return frame;
        }

        if (target == PixelFormat.Rgb48 || target == PixelFormat.Rgba64)
        {
            var wide = ImageFrame.CreateDecoded(width, height, target.Value, outputBuffer);
            for (var y = 0; y < height; y++)
            {
                var row = wide.GetRowSpan(y);
                var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
                for (var x = 0; x < width; x++)
                {
                    var offset = target == PixelFormat.Rgb48 ? x * 3 : x * 4;
                    samples[offset] = (UInt16)Scale16(reader.ReadSample(maxValue), maxValue);
                    samples[offset + 1] = (UInt16)Scale16(reader.ReadSample(maxValue), maxValue);
                    samples[offset + 2] = (UInt16)Scale16(reader.ReadSample(maxValue), maxValue);
                    if (target == PixelFormat.Rgba64) samples[offset + 3] = UInt16.MaxValue;
                }
            }

            return wide;
        }

        var result = ImageFrame.CreateDecoded(width, height, PixelFormat.Rgb24, outputBuffer);
        var table = BuildScaleTable(maxValue);
        for (var y = 0; y < height; y++)
        {
            var row = result.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 3;
                row[offset] = table[reader.ReadSample(maxValue)];
                row[offset + 1] = table[reader.ReadSample(maxValue)];
                row[offset + 2] = table[reader.ReadSample(maxValue)];
            }
        }

        return result;
    }

    /// <summary>为 0~maxValue 建立缩放查表，避免逐采样点做整数除法</summary>
    private static Byte[] BuildScaleTable(Int32 maxValue)
    {
        var table = new Byte[maxValue + 1];
        for (var i = 0; i <= maxValue; i++) table[i] = Scale(i, maxValue);

        return table;
    }

    private static ImageFrame DecodePam(ref PnmReader reader)
    {
        var pam = ReadPamHeader(ref reader);
        if (pam.Width <= 0 || pam.Height <= 0) throw new InvalidDataException("The PAM dimensions are invalid.");
        if (pam.Depth is < 1 or > 4) throw new NotSupportedException($"PAM with {pam.Depth} channels is not supported.");

        var format = pam.Depth switch
        {
            1 => PixelFormat.Gray8,
            2 => PixelFormat.Rgba32,
            3 => PixelFormat.Rgb24,
            _ => PixelFormat.Rgba32,
        };
        var frame = new ImageFrame(pam.Width, pam.Height, format);

        for (var y = 0; y < pam.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < pam.Width; x++)
            {
                if (format == PixelFormat.Gray8)
                {
                    row[x] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                }
                else if (format == PixelFormat.Rgb24)
                {
                    var offset = x * 3;
                    row[offset] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                    row[offset + 1] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                    row[offset + 2] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                }
                else
                {
                    var offset = x * 4;
                    if (pam.Depth == 2)
                    {
                        var gray = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                        var alpha = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                        row[offset] = gray;
                        row[offset + 1] = gray;
                        row[offset + 2] = gray;
                        row[offset + 3] = alpha;
                    }
                    else
                    {
                        row[offset] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                        row[offset + 1] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                        row[offset + 2] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                        row[offset + 3] = Scale(reader.ReadSample(pam.MaxValue), pam.MaxValue);
                    }
                }
            }
        }

        return frame;
    }

    private static PamHeader ReadPamHeader(ref PnmReader reader)
    {
        var width = 0;
        var height = 0;
        var depth = 1;
        var maxValue = 255;

        while (true)
        {
            var line = reader.ReadLine();
            if (line == null) throw new InvalidDataException("The PAM header is truncated.");
            if (line.StartsWith("ENDHDR", StringComparison.Ordinal)) break;
            if (line.Length == 0 || line[0] == '#') continue;

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            switch (parts[0])
            {
                case "WIDTH": width = Int32.Parse(parts[1]); break;
                case "HEIGHT": height = Int32.Parse(parts[1]); break;
                case "DEPTH": depth = Int32.Parse(parts[1]); break;
                case "MAXVAL": maxValue = Int32.Parse(parts[1]); break;
            }
        }

        return new PamHeader(width, height, depth, maxValue);
    }

    private static Byte Scale(Int32 value, Int32 maxValue)
    {
        if (maxValue == 255) return (Byte)Math.Min(255, Math.Max(0, value));

        return (Byte)Math.Min(255, Math.Max(0, (value * 255 + maxValue / 2) / maxValue));
    }

    private static Int32 Scale16(Int32 value, Int32 maxValue)
    {
        if (maxValue == 65535) return Math.Min(65535, Math.Max(0, value));

        return (Int32)Math.Min(65535, Math.Max(0, ((Int64)value * 65535 + maxValue / 2) / maxValue));
    }

    private ref struct PnmReader
    {
        private readonly ReadOnlySpan<Byte> _data;
        private Int32 _position;

        public PnmReader(ReadOnlySpan<Byte> data) => _data = data;

        public Byte ReadByte()
        {
            if (_position >= _data.Length) throw new InvalidDataException("The Netpbm data is truncated.");
            return _data[_position++];
        }

        /// <summary>整段读取到目标缓冲，避免逐字节的边界检查</summary>
        public void ReadExactly(Span<Byte> destination)
        {
            if (_position + destination.Length > _data.Length) throw new InvalidDataException("The Netpbm data is truncated.");
            _data.Slice(_position, destination.Length).CopyTo(destination);
            _position += destination.Length;
        }

        /// <summary>直接暴露下一段只读数据，供解码器零拷贝转换</summary>
        public ReadOnlySpan<Byte> ReadSpan(Int32 length)
        {
            if (_position + length > _data.Length) throw new InvalidDataException("The Netpbm data is truncated.");
            var span = _data.Slice(_position, length);
            _position += length;

            return span;
        }

        public Int32 ReadSample(Int32 maxValue)
        {
            if (maxValue <= 255) return ReadByte();

            var high = ReadByte();
            var low = ReadByte();
            return high << 8 | low;
        }

        public void Skip(Int32 count) => _position += count;

        public void SkipOneWhitespace()
        {
            if (_position < _data.Length && IsWhitespace(_data[_position])) _position++;
        }

        public String ReadToken()
        {
            SkipWhitespaceAndComments();
            if (_position >= _data.Length) return null;

            var start = _position;
            while (_position < _data.Length && !IsWhitespace(_data[_position]) && _data[_position] != '#') _position++;

            return EncodingCompat.GetString(Encoding.ASCII, _data.Slice(start, _position - start));
        }

        public Int32 ReadInt()
        {
            var token = ReadToken();
            if (token == null) throw new InvalidDataException("The Netpbm header is truncated.");

            return Int32.Parse(token);
        }

        public String ReadLine()
        {
            if (_position >= _data.Length) return null;

            var start = _position;
            while (_position < _data.Length && _data[_position] != '\n') _position++;
            var end = _position;
            if (_position < _data.Length) _position++;

            if (end > start && _data[end - 1] == '\r') end--;
            return EncodingCompat.GetString(Encoding.ASCII, _data.Slice(start, end - start));
        }

        private void SkipWhitespaceAndComments()
        {
            while (_position < _data.Length)
            {
                var value = _data[_position];
                if (IsWhitespace(value))
                {
                    _position++;
                    continue;
                }

                if (value == '#')
                {
                    while (_position < _data.Length && _data[_position] != '\n') _position++;
                    continue;
                }

                break;
            }
        }

        private static Boolean IsWhitespace(Byte value) => value is (Byte)' ' or (Byte)'\t' or (Byte)'\r' or (Byte)'\n' or (Byte)'\f';
    }

    private readonly struct PamHeader
    {
        public readonly Int32 Width;
        public readonly Int32 Height;
        public readonly Int32 Depth;
        public readonly Int32 MaxValue;

        public PamHeader(Int32 width, Int32 height, Int32 depth, Int32 maxValue)
        {
            Width = width;
            Height = height;
            Depth = depth;
            MaxValue = maxValue;
        }
    }
}





