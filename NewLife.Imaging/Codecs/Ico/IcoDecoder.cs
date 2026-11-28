using NewLife.Imaging.Codecs.Bmp;
using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Ico;

/// <summary>ICO/CUR 解码器</summary>
/// <remarks>选择面积最大的图像解码，支持 PNG 与 DIB 两种条目，并应用 AND 透明掩码。</remarks>
internal static class IcoDecoder
{
    /// <summary>解码 ICO/CUR 数据，返回面积最大的条目</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data) => Decode(data.Span);

    private static ImageFrame Decode(ReadOnlySpan<Byte> data)
    {
        Validate(data, out var count);
        SelectEntry(data, count, out var bestIndex);

        return DecodeEntry(data, bestIndex);
    }

    /// <summary>解码全部 ICO/CUR 条目</summary>
    public static List<ImageFrame> DecodeFrames(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        Validate(span, out var count);

        var frames = new List<ImageFrame>(count);
        for (var i = 0; i < count; i++) frames.Add(DecodeEntry(span, i));

        return frames;
    }

    /// <summary>读取条目数量与类型</summary>
    public static Boolean TryReadDirectory(ReadOnlySpan<Byte> data, out Int32 count, out Boolean isCursor)
    {
        count = 0;
        isCursor = false;
        if (data.Length < 6 || data[0] != 0 || data[1] != 0 || data[2] is not (1 or 2) || data[3] != 0) return false;

        count = ReadLE16(data, 4);
        isCursor = data[2] == 2;

        return count > 0 && 6 + count * 16 <= data.Length;
    }

    private static void Validate(ReadOnlySpan<Byte> data, out Int32 count)
    {
        if (!TryReadDirectory(data, out count, out _)) throw new InvalidDataException("Not an ICO or CUR file, or the directory is invalid.");
    }

    private static ImageFrame DecodeEntry(ReadOnlySpan<Byte> data, Int32 index)
    {
        var entryOffset = 6 + index * 16;
        if (entryOffset + 16 > data.Length) throw new InvalidDataException("The ICO directory is truncated.");

        var imageOffset = ReadLE32(data, entryOffset + 12);
        var imageSize = ReadLE32(data, entryOffset + 8);
        if (imageOffset < 0 || imageSize <= 0 || imageOffset + imageSize > data.Length) throw new InvalidDataException("The ICO image data is truncated.");

        if (PngShared.HasSignature(data.Slice(imageOffset, imageSize)))
        {
            return PngDecoder.Decode(data.Slice(imageOffset, imageSize));
        }

        return DecodeDib(data, imageOffset, imageSize);
    }

    /// <summary>读取 ICO/CUR 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 6 || span[0] != 0 || span[1] != 0 || span[2] is not (1 or 2) || span[3] != 0) return false;

        var count = ReadLE16(span, 4);
        if (count <= 0 || 6 + count * 16 > span.Length) return false;

        var best = SelectEntry(span, count, out var index);
        var width = best.Width == 0 ? 256 : best.Width;
        var height = best.Height == 0 ? 256 : best.Height;
        var format = span[2] == 2 ? "CUR" : "ICO";

        info = new ImageFileInfo(width, height, format, count, best.BitCount < 1 ? 32 : best.BitCount, 1);
        return true;
    }

    private static IcoEntry SelectEntry(ReadOnlySpan<Byte> data, Int32 count, out Int32 index)
    {
        var best = default(IcoEntry);
        var bestScore = -1L;
        index = 0;

        for (var i = 0; i < count; i++)
        {
            var offset = 6 + i * 16;
            var entry = new IcoEntry
            {
                Width = data[offset],
                Height = data[offset + 1],
                BitCount = ReadLE16(data, offset + 6),
            };
            var width = entry.Width == 0 ? 256 : entry.Width;
            var height = entry.Height == 0 ? 256 : entry.Height;
            var score = (Int64)width * height * 1000 + entry.BitCount;
            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
                index = i;
            }
        }

        return best;
    }

    private static ImageFrame DecodeDib(ReadOnlySpan<Byte> data, Int32 imageOffset, Int32 imageSize)
    {
        var headerSize = ReadLE32(data, imageOffset);
        if (headerSize < 12 || imageOffset + headerSize > data.Length) throw new InvalidDataException("The ICO DIB header is invalid.");

        Int32 width;
        Int32 height;
        Int32 bitCount;
        Int32 compression = 0;
        Int32 paletteEntrySize;

        if (headerSize == 12)
        {
            width = ReadLE16(data, imageOffset + 4);
            height = ReadLE16(data, imageOffset + 6);
            bitCount = ReadLE16(data, imageOffset + 10);
            paletteEntrySize = 3;
        }
        else
        {
            width = ReadLE32(data, imageOffset + 4);
            height = ReadLE32(data, imageOffset + 8);
            bitCount = ReadLE16(data, imageOffset + 14);
            compression = ReadLE32(data, imageOffset + 16);
            paletteEntrySize = 4;
        }

        if (width <= 0 || height <= 0) throw new InvalidDataException("The ICO image dimensions are invalid.");
        var actualHeight = height / 2;
        if (actualHeight <= 0) throw new InvalidDataException("The ICO image height is invalid.");

        var paletteCount = bitCount <= 8 ? 1 << bitCount : 0;
        var paletteBytes = paletteCount * paletteEntrySize;
        var maskBytes = compression is 3 or 6 ? (compression == 6 ? 16 : 12) : 0;
        var xorRowBytes = ((width * bitCount + 31) / 32) * 4;
        var xorSize = xorRowBytes * actualHeight;
        var pixelOffset = 14 + headerSize + paletteBytes + maskBytes;
        var xorOffset = imageOffset + headerSize + paletteBytes + maskBytes;

        if (xorOffset + xorSize > imageOffset + imageSize) throw new InvalidDataException("The ICO pixel data is truncated.");

        var bmp = new Byte[pixelOffset + xorSize];
        bmp[0] = (Byte)'B';
        bmp[1] = (Byte)'M';
        WriteLE32(bmp, 2, bmp.Length);
        WriteLE32(bmp, 10, pixelOffset);
        data.Slice(imageOffset, headerSize).CopyTo(bmp.AsSpan(14, headerSize));

        if (headerSize == 12)
        {
            bmp[14 + 6] = (Byte)actualHeight;
            bmp[14 + 7] = (Byte)(actualHeight >> 8);
        }
        else
        {
            WriteLE32(bmp, 14 + 8, actualHeight);
        }

        if (paletteBytes > 0) data.Slice(imageOffset + headerSize, paletteBytes).CopyTo(bmp.AsSpan(14 + headerSize, paletteBytes));
        if (maskBytes > 0) data.Slice(imageOffset + headerSize + paletteBytes, maskBytes).CopyTo(bmp.AsSpan(14 + headerSize + paletteBytes, maskBytes));
        data.Slice(xorOffset, xorSize).CopyTo(bmp.AsSpan(pixelOffset, xorSize));

        var frame = BmpDecoder.Decode(bmp);
        if (frame.Format != PixelFormat.Rgba32) frame = ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        var andRowBytes = ((width + 31) / 32) * 4;
        var andOffset = xorOffset + xorSize;
        if (andOffset + andRowBytes * actualHeight <= data.Length)
        {
            for (var y = 0; y < actualHeight; y++)
            {
                var maskRow = andOffset + (actualHeight - 1 - y) * andRowBytes;
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    if ((data[maskRow + x / 8] & (0x80 >> (x % 8))) != 0) row[x * 4 + 3] = 0;
                }
            }
        }

        return frame;
    }

    private static Int32 ReadLE16(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8;

    private static Int32 ReadLE32(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;

    private static void WriteLE32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private struct IcoEntry
    {
        public Byte Width;
        public Byte Height;
        public Int32 BitCount;
    }
}



