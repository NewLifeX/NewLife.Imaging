using System.IO.Compression;
using System.Text;

using NewLife.Imaging.Codecs.Png;

namespace NewLife.Imaging.Codecs.Tiff;

/// <summary>基线 TIFF 解码器</summary>
/// <remarks>支持未压缩、单条带或多条带、8/16 位灰度/RGB/RGBA、8 位 CMYK、浮点灰度/RGB 与多页 IFD；不处理压缩。</remarks>
internal static class TiffDecoder
{
    private sealed class Ifd
    {
        public Int32 Width;
        public Int32 Height;
        public Int32 BitsPerSample;
        public Int32 SampleFormat = 1;
        public Int32 Compression;
        public Int32 Photometric;
        public Int32 SamplesPerPixel;
        public Int32 RowsPerStrip;
        public Int32 PlanarConfig;
        public Int32[] StripOffsets = [];
        public Int32[] StripByteCounts = [];
        public Int32[] ColorMap = [];
        public Int32 Orientation = 1;
        public Double DpiX;
        public Double DpiY;
        public Byte[] IccProfile;
        public Byte[] Xmp;
        public Byte[] Iptc;
        public Boolean LittleEndian;
        public String Comment;
    }

    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        var frames = DecodeFrames(data);
        if (frames.Count == 0) throw new InvalidDataException("The TIFF contains no pages.");

        return frames[0];
    }

    public static List<ImageFrame> DecodeFrames(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        var ifds = ReadIfds(span);
        var frames = new List<ImageFrame>(ifds.Count);
        foreach (var ifd in ifds) frames.Add(DecodePage(span, ifd));

        return frames;
    }

    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        try
        {
            var ifds = ReadIfds(data);
            if (ifds.Count == 0) return false;

            var first = ifds[0];
            info = new ImageFileInfo(first.Width, first.Height, "TIFF", ifds.Count, first.BitsPerSample, first.Orientation, first.DpiX, first.DpiY);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is OverflowException)
        {
            return false;
        }
    }

    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        try
        {
            var ifds = ReadIfds(data);
            if (ifds.Count == 0) return false;

            var first = ifds[0];
            metadata = new ImageMetadata
            {
                Orientation = first.Orientation,
                DpiX = first.DpiX,
                DpiY = first.DpiY,
                Comment = first.Comment,
                IccProfile = first.IccProfile,
                Exif = null,
                Xmp = first.Xmp,
                Iptc = first.Iptc,
                FrameCount = ifds.Count,
            };

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is OverflowException)
        {
            return false;
        }
    }

    private static List<Ifd> ReadIfds(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 8) throw new InvalidDataException("The TIFF header is truncated.");

        var little = data[0] == 0x49 && data[1] == 0x49;
        var big = data[0] == 0x4D && data[1] == 0x4D;
        if (!little && !big) throw new InvalidDataException("The TIFF byte order is invalid.");

        var magic = Read16(data, 2, little);
        if (magic != 42) throw new InvalidDataException("The TIFF magic is invalid.");

        var offset = (Int32)Read32(data, 4, little);
        var ifds = new List<Ifd>();
        var visited = new HashSet<Int32>();

        while (offset > 0)
        {
            if (offset < 8 || offset + 2 > data.Length) throw new InvalidDataException("The TIFF IFD offset is invalid.");
            if (!visited.Add(offset)) throw new InvalidDataException("The TIFF IFD chain contains a loop.");

            var count = Read16(data, offset, little);
            var entries = offset + 2;
            if (count < 0 || entries + count * 12 + 4 > data.Length) throw new InvalidDataException("The TIFF IFD is truncated.");

            var tags = new Dictionary<Int32, TiffTag>(count);
            for (var i = 0; i < count; i++)
            {
                var entry = entries + i * 12;
                var tag = Read16(data, entry, little);
                var type = Read16(data, entry + 2, little);
                var valueCount = (Int32)Read32(data, entry + 4, little);
                tags[tag] = new TiffTag(type, valueCount, entry + 8);
            }

            var ifd = new Ifd
            {
                Width = GetInt(data, tags, 256, little, 0),
                Height = GetInt(data, tags, 257, little, 0),
                BitsPerSample = GetInt(data, tags, 258, little, 8),
                SampleFormat = GetInt(data, tags, 339, little, 1),
                Compression = GetInt(data, tags, 259, little, 1),
                Photometric = GetInt(data, tags, 262, little, 2),
                SamplesPerPixel = GetInt(data, tags, 277, little, 0),
                RowsPerStrip = GetInt(data, tags, 278, little, 0),
                PlanarConfig = GetInt(data, tags, 284, little, 1),
                StripOffsets = GetInts(data, tags, 273, little),
                StripByteCounts = GetInts(data, tags, 279, little),
                ColorMap = GetInts(data, tags, 320, little),
                Orientation = GetInt(data, tags, 274, little, 1),
                DpiX = GetRational(data, tags, 282, little),
                DpiY = GetRational(data, tags, 283, little),
                Comment = GetAscii(data, tags, 270, little),
                IccProfile = GetBytes(data, tags, 34675, little),
                Xmp = GetBytes(data, tags, 700, little),
                Iptc = GetBytes(data, tags, 33723, little),
                LittleEndian = little,
            };

            var unit = GetInt(data, tags, 296, little, 2);
            if (unit == 3)
            {
                ifd.DpiX *= 2.54;
                ifd.DpiY *= 2.54;
            }

            if (ifd.Width <= 0 || ifd.Height <= 0) throw new InvalidDataException("The TIFF page dimensions are invalid.");
            if (ifd.SamplesPerPixel <= 0) ifd.SamplesPerPixel = ifd.Photometric == 2 ? 3 : 1;
            if (ifd.RowsPerStrip <= 0) ifd.RowsPerStrip = ifd.Height;
            if (ifd.StripOffsets.Length == 0 || ifd.StripByteCounts.Length == 0) throw new InvalidDataException("The TIFF strip tags are missing.");

            ifds.Add(ifd);

            offset = (Int32)Read32(data, entries + count * 12, little);
        }

        return ifds;
    }

    private static ImageFrame DecodePage(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        if (ifd.PlanarConfig != 1) throw new NotSupportedException("Planar TIFF is not supported.");
        if (ifd.BitsPerSample is not (8 or 16 or 32)) throw new NotSupportedException($"TIFF bit depth {ifd.BitsPerSample} is not supported.");

        var samples = ifd.SamplesPerPixel;
        var indexed = ifd.Photometric == 3 && samples == 1;
        var wide = ifd.BitsPerSample == 16;
        var float32 = ifd.BitsPerSample == 32 && ifd.SampleFormat == 3;
        if (ifd.BitsPerSample == 32 && !float32) throw new NotSupportedException("32-bit integer TIFF is not supported.");
        if (float32 && !(ifd.Photometric == 2 && samples == 3) && !(ifd.Photometric == 1 && samples == 1)) throw new NotSupportedException("Only gray or RGB float TIFF is supported.");

        var format = float32
            ? samples == 1 ? PixelFormat.GrayFloat32 : PixelFormat.RgbFloat32
            : ifd.Photometric switch
            {
                1 when samples == 1 => wide ? PixelFormat.Gray16 : PixelFormat.Gray8,
                2 when samples == 3 => wide ? PixelFormat.Rgb48 : PixelFormat.Rgb24,
                2 when samples == 4 => wide ? PixelFormat.Rgba64 : PixelFormat.Rgba32,
                3 when samples == 1 => PixelFormat.Gray8,
                5 when samples == 4 && ifd.BitsPerSample == 8 => PixelFormat.Cmyk32,
                _ => throw new NotSupportedException($"TIFF photometric {ifd.Photometric} with {samples} samples is not supported."),
            };
        if (indexed && wide) throw new NotSupportedException("16-bit palette TIFF is not supported.");

        var frame = new ImageFrame(ifd.Width, ifd.Height, format);
        var pixels = frame.GetPixelSpan();
        var rowBytes = ifd.Width * (ifd.BitsPerSample / 8 * samples);
        var written = 0;

        for (var i = 0; i < ifd.StripOffsets.Length; i++)
        {
            var offset = ifd.StripOffsets[i];
            var length = i < ifd.StripByteCounts.Length ? ifd.StripByteCounts[i] : 0;
            if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF strip is truncated.");

            var strip = data.Slice(offset, length);
            var remaining = pixels.Length - written;
            var expected = Math.Min((Int64)rowBytes * ifd.RowsPerStrip, remaining);

            // 无压缩与 zlib 压缩可直接写入目标帧，省掉整条带的中间副本
            if (ifd.Compression == 1)
            {
                var count = (Int32)Math.Min(length, remaining);
                strip.Slice(0, count).CopyTo(pixels.Slice(written));
                written += count;
                continue;
            }
            if (ifd.Compression is 8 or 32946 && expected > 0)
            {
                var count = 0;
                try
                {
                    var target = pixels.Slice(written, (Int32)expected);
                    // Adobe Deflate 带 zlib 头，Deflate 多为原始 deflate，按头字节区分，都走自研解压器
                    count = IsZlibStream(strip) ? PngShared.InflateZlib(strip, target) : PngShared.InflateRaw(strip, target);
                }
                catch (InvalidDataException) { }
                if (count > 0)
                {
                    written += count;
                    continue;
                }
            }

            var block = DecompressStrip(strip, ifd.Compression);
            var size = Math.Min(block.Length, remaining);
            block.AsSpan(0, size).CopyTo(pixels.Slice(written));
            written += size;
        }

        if (written < pixels.Length) throw new InvalidDataException("The TIFF pixel data is truncated.");
        if ((wide || float32) && !ifd.LittleEndian)
        {
            var size = float32 ? 4 : 2;
            for (var i = 0; i + size - 1 < pixels.Length; i += size)
            {
                for (var j = 0; j < size / 2; j++)
                {
                    var value = pixels[i + j];
                    pixels[i + j] = pixels[i + size - 1 - j];
                    pixels[i + size - 1 - j] = value;
                }
            }
        }
        if (indexed) return ApplyColorMap(frame, ifd.ColorMap);

        return frame;
    }

    private static Boolean IsZlibStream(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 6) return false;

        var cmf = data[0];
        return (cmf & 0x0F) == 8 && ((cmf << 8) | data[1]) % 31 == 0;
    }

    private static Byte[] DecompressStrip(ReadOnlySpan<Byte> data, Int32 compression) => compression switch
    {
        1 => data.ToArray(),
        5 => DecompressLzw(data),
        8 or 32946 => DecompressDeflate(data),
        32773 => DecompressPackBits(data),
        _ => throw new NotSupportedException($"TIFF compression {compression} is not supported."),
    };

    private static Byte[] DecompressDeflate(ReadOnlySpan<Byte> data)
    {
        try
        {
            return PngShared.DecompressZlib(data, 0);
        }
        catch (InvalidDataException)
        {
            using var input = new MemoryStream(data.ToArray());
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            deflate.CopyTo(output);

            return output.ToArray();
        }
    }

    private static Byte[] DecompressPackBits(ReadOnlySpan<Byte> data)
    {
        var output = new List<Byte>(data.Length * 2);
        var position = 0;
        while (position < data.Length)
        {
            var header = (SByte)data[position++];
            if (header >= 0)
            {
                var count = header + 1;
                if (position + count > data.Length) break;
                for (var i = 0; i < count; i++) output.Add(data[position++]);
            }
            else if (header != -128)
            {
                if (position >= data.Length) break;
                var value = data[position++];
                var count = 1 - header;
                for (var i = 0; i < count; i++) output.Add(value);
            }
        }

        return output.ToArray();
    }

    private static Byte[] DecompressLzw(ReadOnlySpan<Byte> data)
    {
        var output = new List<Byte>(data.Length * 3);
        var dictionary = new List<Byte[]>(4096);
        for (var i = 0; i < 256; i++) dictionary.Add([(Byte)i]);
        dictionary.Add(null);
        dictionary.Add(null);

        var codeSize = 9;
        var bitPosition = 0;
        Byte[] previous = null;

        while (TryReadCode(data, ref bitPosition, codeSize, out var code))
        {
            if (code == 256)
            {
                dictionary.RemoveRange(258, dictionary.Count - 258);
                codeSize = 9;
                previous = null;
                continue;
            }
            if (code == 257) break;

            Byte[] entry;
            if (code < dictionary.Count && dictionary[code] != null)
            {
                entry = dictionary[code];
            }
            else if (code == dictionary.Count && previous != null)
            {
                entry = new Byte[previous.Length + 1];
                previous.CopyTo(entry, 0);
                entry[previous.Length] = previous[0];
            }
            else
            {
                throw new InvalidDataException($"The TIFF LZW stream is invalid (code={code}, count={dictionary.Count}, bits={codeSize}, position={bitPosition}).");
            }

            output.AddRange(entry);
            if (previous != null && dictionary.Count < 4096)
            {
                var next = new Byte[previous.Length + 1];
                previous.CopyTo(next, 0);
                next[previous.Length] = entry[0];
                dictionary.Add(next);
                if (codeSize < 12 && dictionary.Count == (1 << codeSize) - 1) codeSize++;
            }

            previous = entry;
        }

        return output.ToArray();
    }

    private static Boolean TryReadCode(ReadOnlySpan<Byte> data, ref Int32 bitPosition, Int32 codeSize, out Int32 code)
    {
        code = 0;
        if (bitPosition + codeSize > data.Length * 8) return false;

        for (var i = 0; i < codeSize; i++)
        {
            var bit = (data[bitPosition >> 3] >> (7 - (bitPosition & 7))) & 1;
            code = (code << 1) | bit;
            bitPosition++;
        }

        return true;
    }

    private static ImageFrame ApplyColorMap(ImageFrame indices, Int32[] colorMap)
    {
        if (colorMap.Length < 768) throw new InvalidDataException("The TIFF color map is invalid.");

        var result = new ImageFrame(indices.Width, indices.Height, PixelFormat.Rgb24);
        var source = indices.GetPixelSpan();
        var target = result.GetPixelSpan();
        for (var i = 0; i < source.Length; i++)
        {
            var index = source[i];
            target[i * 3] = (Byte)(colorMap[index] >> 8);
            target[i * 3 + 1] = (Byte)(colorMap[256 + index] >> 8);
            target[i * 3 + 2] = (Byte)(colorMap[512 + index] >> 8);
        }

        return result;
    }

    private static String GetAscii(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry) || entry.Type != 2 || entry.Count <= 0) return null;

        var total = entry.Count;
        var offset = total <= 4 ? entry.ValueOffset : (Int32)Read32(data, entry.ValueOffset, little);
        if (offset < 0 || offset + total > data.Length) return null;

        var bytes = data.Slice(offset, total);
        var end = bytes.IndexOf((Byte)0);
        if (end >= 0) bytes = bytes.Slice(0, end);

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static Int32 GetInt(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little, Int32 defaultValue)
    {
        var values = GetTagValues(data, tags, tag, little);

        return values.Length > 0 ? (Int32)values[0] : defaultValue;
    }

    private static Int32[] GetInts(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        var values = GetTagValues(data, tags, tag, little);
        var result = new Int32[values.Length];
        for (var i = 0; i < values.Length; i++) result[i] = (Int32)values[i];

        return result;
    }

    private static Double GetRational(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry) || entry.Type != 5 || entry.Count < 1) return 0;

        var offset = (Int32)Read32(data, entry.ValueOffset, little);
        if (offset < 0 || offset + 8 > data.Length) return 0;

        var numerator = Read32(data, offset, little);
        var denominator = Read32(data, offset + 4, little);

        return denominator == 0 ? 0 : (Double)numerator / denominator;
    }

    private static Byte[] GetBytes(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry) || entry.Count <= 0) return null;
        if (entry.Type != 1 && entry.Type != 7) return null;

        var total = entry.Count;
        var offset = total <= 4 ? entry.ValueOffset : (Int32)Read32(data, entry.ValueOffset, little);
        if (offset < 0 || offset + total > data.Length) return null;

        return data.Slice(offset, total).ToArray();
    }

    private static UInt32[] GetTagValues(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry)) return [];

        var size = entry.Type switch
        {
            1 => 1,
            3 => 2,
            4 => 4,
            _ => 0,
        };
        if (size == 0 || entry.Count < 0) throw new NotSupportedException($"TIFF field type {entry.Type} is not supported.");

        var total = (Int64)size * entry.Count;
        var offset = total <= 4 ? entry.ValueOffset : (Int32)Read32(data, entry.ValueOffset, little);
        if (offset < 0 || offset + total > data.Length) throw new InvalidDataException("The TIFF tag value is truncated.");

        var values = new UInt32[entry.Count];
        for (var i = 0; i < entry.Count; i++)
        {
            values[i] = size switch
            {
                1 => data[offset + i],
                2 => (UInt32)Read16(data, offset + i * 2, little),
                4 => Read32(data, offset + i * 4, little),
                _ => 0,
            };
        }

        return values;
    }

    private static Int32 Read16(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset < 0 || offset + 2 > data.Length) throw new InvalidDataException("The TIFF data is truncated.");

        return little ? data[offset] | data[offset + 1] << 8 : data[offset] << 8 | data[offset + 1];
    }

    private static UInt32 Read32(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset < 0 || offset + 4 > data.Length) throw new InvalidDataException("The TIFF data is truncated.");

        return little
            ? (UInt32)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24)
            : (UInt32)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);
    }

    private readonly struct TiffTag
    {
        public Int32 Type { get; }
        public Int32 Count { get; }
        public Int32 ValueOffset { get; }

        public TiffTag(Int32 type, Int32 count, Int32 valueOffset)
        {
            Type = type;
            Count = count;
            ValueOffset = valueOffset;
        }
    }
}
