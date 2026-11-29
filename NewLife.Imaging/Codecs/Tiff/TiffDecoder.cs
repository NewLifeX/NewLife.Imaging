using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

using NewLife.Imaging.Codecs.Jpeg;
using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Tiff;

/// <summary>基线 TIFF 解码器</summary>
/// <remarks>支持未压缩、单条带或多条带、8/16 位灰度/RGB/RGBA、8 位 CMYK、浮点灰度/RGB 与多页 IFD；压缩支持 Deflate、LZW 与 PackBits。</remarks>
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
        public Int32 TileWidth;
        public Int32 TileHeight;
        public Int32[] TileOffsets = [];
        public Int32[] TileByteCounts = [];
        public Int32[] ColorMap = [];
        public Int32 T4Options;
        public Byte[] JpegTables;
        public Int32 Orientation = 1;
        public Double DpiX;
        public Double DpiY;
        public Byte[] IccProfile;
        public Byte[] Xmp;
        public Byte[] Iptc;
        public Boolean LittleEndian;
        public String Comment;
    }

    private readonly struct TiffTag
    {
        public Int32 Type { get; }
        public Int64 Count { get; }
        public Int32 ValueOffset { get; }
        public Boolean BigTiff { get; }

        public TiffTag(Int32 type, Int64 count, Int32 valueOffset, Boolean bigTiff)
        {
            Type = type;
            Count = count;
            ValueOffset = valueOffset;
            BigTiff = bigTiff;
        }
    }

    public static ImageFrame Decode(ReadOnlyMemory<Byte> data) => Decode(data, null);

    /// <summary>解码首帧，可指定目标像素格式</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="target">目标像素格式，为 Rgba32 时 8/16 位灰度/RGB/RGBA 与 8 位 CMYK 直接写入目标帧</param>
    /// <returns>解码得到的图像帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? target)
    {
        var span = data.Span;
        var ifds = ReadIfds(span);
        if (ifds.Count == 0) throw new InvalidDataException("The TIFF contains no pages.");

        return DecodePage(span, ifds[0], target);
    }

    public static List<ImageFrame> DecodeFrames(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        var ifds = ReadIfds(span);
        var frames = new List<ImageFrame>(ifds.Count);
        foreach (var ifd in ifds) frames.Add(DecodePage(span, ifd, null));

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
        var bigEndian = data[0] == 0x4D && data[1] == 0x4D;
        if (!little && !bigEndian) throw new InvalidDataException("The TIFF byte order is invalid.");

        var magic = Read16(data, 2, little);
        if (magic is not (42 or 43)) throw new InvalidDataException("The TIFF magic is invalid.");

        var bigTiff = magic == 43;
        if (bigTiff && (data.Length < 16 || Read16(data, 4, little) != 8)) throw new InvalidDataException("The BigTIFF header is invalid.");

        Int64 offset = bigTiff ? (Int64)Read64(data, 8, little) : Read32(data, 4, little);
        var ifds = new List<Ifd>();
        var visited = new HashSet<Int64>();

        while (offset > 0)
        {
            if (offset < (bigTiff ? 16 : 8) || offset + (bigTiff ? 8 : 2) > data.Length) throw new InvalidDataException("The TIFF IFD offset is invalid.");
            if (!visited.Add(offset)) throw new InvalidDataException("The TIFF IFD chain contains a loop.");

            var count = bigTiff ? (Int64)Read64(data, (Int32)offset, little) : Read16(data, (Int32)offset, little);
            var entries = offset + (bigTiff ? 8 : 2);
            var entrySize = bigTiff ? 20 : 12;
            var nextSize = bigTiff ? 8 : 4;
            if (count < 0 || entries + count * entrySize + nextSize > data.Length) throw new InvalidDataException("The TIFF IFD is truncated.");

            var tags = new Dictionary<Int32, TiffTag>((Int32)count);
            for (var i = 0; i < count; i++)
            {
                var entry = (Int32)(entries + i * entrySize);
                var tag = Read16(data, entry, little);
                var type = Read16(data, entry + 2, little);
                var valueCount = bigTiff ? (Int64)Read64(data, entry + 4, little) : Read32(data, entry + 4, little);
                tags[tag] = new TiffTag(type, valueCount, entry + (bigTiff ? 12 : 8), bigTiff);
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
                TileWidth = GetInt(data, tags, 322, little, 0),
                TileHeight = GetInt(data, tags, 323, little, 0),
                TileOffsets = GetInts(data, tags, 324, little),
                TileByteCounts = GetInts(data, tags, 325, little),
                ColorMap = GetInts(data, tags, 320, little),
                T4Options = GetInt(data, tags, 292, little, 0),
                JpegTables = GetBytes(data, tags, 347, little),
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
            if ((ifd.StripOffsets.Length == 0 || ifd.StripByteCounts.Length == 0) &&
                (ifd.TileOffsets.Length == 0 || ifd.TileByteCounts.Length == 0))
                throw new InvalidDataException("The TIFF strip or tile tags are missing.");

            ifds.Add(ifd);

            offset = bigTiff ? (Int64)Read64(data, (Int32)(entries + count * entrySize), little) : Read32(data, (Int32)(entries + count * entrySize), little);
        }

        return ifds;
    }

    private static ImageFrame DecodePage(ReadOnlySpan<Byte> data, Ifd ifd, PixelFormat? target)
    {
        if (ifd.Compression is 3 or 4) return DecodeCcitt(data, ifd);
        if (ifd.Compression == 7) return DecodeJpeg(data, ifd);
        if (ifd.PlanarConfig == 2) return DecodePlanar(data, ifd);
        if (ifd.PlanarConfig != 1) throw new NotSupportedException("Planar TIFF is not supported.");
        if (ifd.TileOffsets.Length > 0) return DecodeTiles(data, ifd);
        if (ifd.BitsPerSample is 1 or 2 or 4) return DecodeLowBit(data, ifd);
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

        // 直出 RGBA32：省掉中间格式整帧与二次转换；16 位与 CMYK 复用同一套条带展开
        if (target == PixelFormat.Rgba32 && !float32 && !indexed)
        {
            if (ifd.Photometric == 2 && samples == 3) return DecodeToRgba(data, ifd, wide ? DirectKind.Rgb16 : DirectKind.Rgb8);
            if (wide && ifd.Photometric == 2 && samples == 4) return DecodeToRgba(data, ifd, DirectKind.Rgba16);
            if (wide && ifd.Photometric == 1 && samples == 1) return DecodeToRgba(data, ifd, DirectKind.Gray16);
            if (!wide && ifd.Photometric == 5 && samples == 4) return DecodeToRgba(data, ifd, DirectKind.Cmyk8);
        }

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
                    var span = pixels.Slice(written, (Int32)expected);
                    // Adobe Deflate 带 zlib 头，Deflate 多为原始 deflate，按头字节区分，都走自研解压器
                    count = IsZlibStream(strip) ? PngShared.InflateZlib(strip, span) : PngShared.InflateRaw(strip, span);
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

    private static ImageFrame DecodePlanar(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        var bits = ifd.BitsPerSample;
        if (bits is not (8 or 16 or 32)) throw new NotSupportedException($"Planar TIFF bit depth {bits} is not supported.");
        if (bits == 32 && ifd.SampleFormat != 3) throw new NotSupportedException("Planar 32-bit integer TIFF is not supported.");

        var samples = ifd.SamplesPerPixel;
        if (samples is not (1 or 2 or 3 or 4)) throw new NotSupportedException($"Planar TIFF with {samples} samples is not supported.");
        if (ifd.Photometric == 5 && (samples != 4 || bits != 8)) throw new NotSupportedException("Planar CMYK TIFF must be 8-bit with four samples.");

        var bytesPerSample = bits / 8;
        var rowBytes = ifd.Width * bytesPerSample;
        var planeSize = rowBytes * ifd.Height;
        var stripsPerPlane = (ifd.Height + ifd.RowsPerStrip - 1) / ifd.RowsPerStrip;
        if (ifd.StripOffsets.Length < stripsPerPlane * samples) throw new InvalidDataException("The planar TIFF strip table is truncated.");

        var planes = new Byte[samples][];
        for (var plane = 0; plane < samples; plane++)
        {
            var bytes = new Byte[planeSize];
            for (var strip = 0; strip < stripsPerPlane; strip++)
            {
                var index = plane * stripsPerPlane + strip;
                var offset = ifd.StripOffsets[index];
                var length = index < ifd.StripByteCounts.Length ? ifd.StripByteCounts[index] : 0;
                if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("The planar TIFF strip is truncated.");

                var block = DecompressStrip(data.Slice(offset, length), ifd.Compression);
                var row = strip * ifd.RowsPerStrip;
                var rows = Math.Min(ifd.RowsPerStrip, ifd.Height - row);
                var count = Math.Min(block.Length, rows * rowBytes);
                block.AsSpan(0, count).CopyTo(bytes.AsSpan(row * rowBytes, count));
            }
            planes[plane] = bytes;
        }

        var format = ifd.Photometric == 5
            ? PixelFormat.Cmyk32
            : bits == 32
                ? samples switch { 1 => PixelFormat.GrayFloat32, 3 => PixelFormat.RgbFloat32, _ => PixelFormat.RgbaFloat32 }
                : bits == 16
                    ? samples switch { 1 => PixelFormat.Gray16, 3 => PixelFormat.Rgb48, _ => PixelFormat.Rgba64 }
                    : samples switch { 1 => PixelFormat.Gray8, 3 => PixelFormat.Rgb24, _ => PixelFormat.Rgba32 };
        var frame = new ImageFrame(ifd.Width, ifd.Height, format);
        var target = frame.GetPixelSpan();
        var bigEndian = !ifd.LittleEndian;
        var targetBytes = format.GetBytesPerPixel();
        var total = ifd.Width * ifd.Height;

        for (var i = 0; i < total; i++)
        {
            var d = i * targetBytes;
            if (ifd.Photometric == 5)
            {
                target[d] = planes[0][i];
                target[d + 1] = planes[1][i];
                target[d + 2] = planes[2][i];
                target[d + 3] = planes[3][i];
                continue;
            }

            if (bits == 8)
            {
                if (samples == 1)
                {
                    target[d] = planes[0][i];
                    continue;
                }

                var gray = planes[0][i];
                target[d] = samples is 3 or 4 ? planes[0][i] : gray;
                target[d + 1] = samples is 3 or 4 ? planes[1][i] : gray;
                target[d + 2] = samples is 3 or 4 ? planes[2][i] : gray;
                if (samples is 2 or 4) target[d + 3] = planes[samples - 1][i];
                continue;
            }

            var size = bits / 8;
            var offset0 = i * size;
            if (bits == 16)
            {
                if (samples == 1)
                {
                    WriteSample(target, d, ReadSample(planes[0].AsSpan(), offset0, bigEndian));
                    continue;
                }

                var gray = ReadSample(planes[0].AsSpan(), offset0, bigEndian);
                WriteSample(target, d, gray);
                WriteSample(target, d + 2, samples is 3 or 4 ? ReadSample(planes[1].AsSpan(), offset0, bigEndian) : gray);
                WriteSample(target, d + 4, samples is 3 or 4 ? ReadSample(planes[2].AsSpan(), offset0, bigEndian) : gray);
                WriteSample(target, d + 6, samples is 2 or 4 ? ReadSample(planes[samples - 1].AsSpan(), offset0, bigEndian) : UInt16.MaxValue);
                continue;
            }

            var gray32 = ReadFloat(planes[0].AsSpan(), offset0, bigEndian);
            if (samples == 1)
            {
                WriteFloat(target, d, gray32);
                continue;
            }

            WriteFloat(target, d, gray32);
            WriteFloat(target, d + 4, samples is 3 or 4 ? ReadFloat(planes[1].AsSpan(), offset0, bigEndian) : gray32);
            WriteFloat(target, d + 8, samples is 3 or 4 ? ReadFloat(planes[2].AsSpan(), offset0, bigEndian) : gray32);
            WriteFloat(target, d + 12, samples is 2 or 4 ? ReadFloat(planes[samples - 1].AsSpan(), offset0, bigEndian) : 1f);
        }

        return frame;
    }

    private static void WriteSample(Span<Byte> target, Int32 offset, UInt16 value)
    {
        target[offset] = (Byte)value;
        target[offset + 1] = (Byte)(value >> 8);
    }

    private static Single ReadFloat(ReadOnlySpan<Byte> data, Int32 offset, Boolean bigEndian)
    {
        Span<Byte> bytes = stackalloc Byte[4];
        if (bigEndian)
        {
            bytes[0] = data[offset + 3];
            bytes[1] = data[offset + 2];
            bytes[2] = data[offset + 1];
            bytes[3] = data[offset];
        }
        else
        {
            bytes[0] = data[offset];
            bytes[1] = data[offset + 1];
            bytes[2] = data[offset + 2];
            bytes[3] = data[offset + 3];
        }
        return BitConverter.ToSingle(bytes.ToArray(), 0);
    }

    private static void WriteFloat(Span<Byte> target, Int32 offset, Single value)
    {
        var bytes = BitConverter.GetBytes(value);
        target[offset] = bytes[0];
        target[offset + 1] = bytes[1];
        target[offset + 2] = bytes[2];
        target[offset + 3] = bytes[3];
    }

    private static ImageFrame DecodeLowBit(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        if (ifd.SamplesPerPixel != 1) throw new NotSupportedException("Low-bit TIFF requires one sample per pixel.");
        if (ifd.Photometric is not (0 or 1 or 3)) throw new NotSupportedException($"Low-bit TIFF photometric {ifd.Photometric} is not supported.");

        var width = ifd.Width;
        var height = ifd.Height;
        var bits = ifd.BitsPerSample;
        var rowBytes = (width * bits + 7) / 8;
        var frame = new ImageFrame(width, height, PixelFormat.Gray8);
        var pixels = frame.GetPixelSpan();
        var writtenRows = 0;

        for (var i = 0; i < ifd.StripOffsets.Length && writtenRows < height; i++)
        {
            var offset = ifd.StripOffsets[i];
            var length = i < ifd.StripByteCounts.Length ? ifd.StripByteCounts[i] : 0;
            if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF strip is truncated.");

            var strip = DecompressStrip(data.Slice(offset, length), ifd.Compression);
            var rows = Math.Min(height - writtenRows, Math.Max(1, ifd.RowsPerStrip));
            var available = Math.Min(rows, strip.Length / rowBytes);
            for (var row = 0; row < available; row++)
            {
                var source = strip.AsSpan(row * rowBytes, rowBytes);
                var target = pixels.Slice((writtenRows + row) * width, width);
                for (var x = 0; x < width; x++)
                {
                    var bit = x * bits;
                    var value = source[bit / 8] >> (8 - bits - bit % 8) & ((1 << bits) - 1);
                    if (ifd.Photometric == 3)
                        target[x] = (Byte)value;
                    else
                    {
                        var gray = bits switch
                        {
                            1 => value == 0 ? (Byte)0 : (Byte)255,
                            2 => (Byte)(value * 85),
                            _ => (Byte)(value * 17),
                        };
                        if (ifd.Photometric == 0) gray = (Byte)(255 - gray);
                        target[x] = gray;
                    }
                }
            }

            writtenRows += available;
        }

        if (writtenRows < height) throw new InvalidDataException("The TIFF pixel data is truncated.");
        if (ifd.Photometric == 3) return ApplyColorMap(frame, ifd.ColorMap, 1 << bits);

        return frame;
    }

    private static ImageFrame DecodeCcitt(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        var frame = new ImageFrame(ifd.Width, ifd.Height, PixelFormat.Gray8);
        var target = frame.GetPixelSpan();
        var written = 0;
        for (var i = 0; i < ifd.StripOffsets.Length && written < ifd.Height; i++)
        {
            var offset = ifd.StripOffsets[i];
            var length = i < ifd.StripByteCounts.Length ? ifd.StripByteCounts[i] : 0;
            if (offset < 0 || length <= 0 || offset + length > data.Length) throw new InvalidDataException("The CCITT strip is truncated.");

            var rows = Math.Min(ifd.RowsPerStrip, ifd.Height - written);
            var block = CcittDecoder.Decode(data.Slice(offset, length), ifd.Width, rows, ifd.Compression == 4, (ifd.T4Options & 1) != 0);
            block.CopyTo(target.Slice(written * ifd.Width, block.Length));
            written += rows;
        }

        if (written < ifd.Height) throw new InvalidDataException("The CCITT data is truncated.");

        return frame;
    }

    private static ImageFrame DecodeJpeg(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        var blocks = new List<(Int32 X, Int32 Y, Int32 Width, Int32 Height, Byte[] Data)>();
        if (ifd.TileOffsets.Length > 0)
        {
            if (ifd.TileWidth <= 0 || ifd.TileHeight <= 0) throw new InvalidDataException("The TIFF tile dimensions are invalid.");
            var tilesX = (ifd.Width + ifd.TileWidth - 1) / ifd.TileWidth;
            var tilesY = (ifd.Height + ifd.TileHeight - 1) / ifd.TileHeight;
            for (var ty = 0; ty < tilesY; ty++)
            {
                for (var tx = 0; tx < tilesX; tx++)
                {
                    var index = ty * tilesX + tx;
                    if (index >= ifd.TileOffsets.Length) throw new InvalidDataException("The TIFF tile table is truncated.");
                    var offset = ifd.TileOffsets[index];
                    var length = index < ifd.TileByteCounts.Length ? ifd.TileByteCounts[index] : 0;
                    if (offset < 0 || length <= 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF JPEG tile is truncated.");
                    blocks.Add((tx * ifd.TileWidth, ty * ifd.TileHeight,
                        Math.Min(ifd.TileWidth, ifd.Width - tx * ifd.TileWidth),
                        Math.Min(ifd.TileHeight, ifd.Height - ty * ifd.TileHeight),
                        BuildJpegData(data.Slice(offset, length), ifd.JpegTables)));
                }
            }
        }
        else
        {
            for (var i = 0; i < ifd.StripOffsets.Length; i++)
            {
                var offset = ifd.StripOffsets[i];
                var length = i < ifd.StripByteCounts.Length ? ifd.StripByteCounts[i] : 0;
                if (offset < 0 || length <= 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF JPEG strip is truncated.");
                var y = i * ifd.RowsPerStrip;
                if (y >= ifd.Height) break;
                blocks.Add((0, y, ifd.Width, Math.Min(ifd.RowsPerStrip, ifd.Height - y), BuildJpegData(data.Slice(offset, length), ifd.JpegTables)));
            }
        }

        if (blocks.Count == 0) throw new InvalidDataException("The TIFF contains no JPEG blocks.");

        var first = JpegDecoder.Decode(blocks[0].Data);
        var format = first.Format;
        var frame = new ImageFrame(ifd.Width, ifd.Height, format);
        var target = frame.GetPixelSpan();
        var bytesPerPixel = format.GetBytesPerPixel();
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var image = i == 0 ? first : JpegDecoder.Decode(block.Data);
            if (image.Format != format) image = ImageProcessor.Convert(image, format);
            var source = image.GetPixelSpan();
            var rows = Math.Min(block.Height, image.Height);
            var cols = Math.Min(block.Width, image.Width);
            var copy = cols * bytesPerPixel;
            for (var row = 0; row < rows; row++)
            {
                source.Slice(row * image.Stride, copy).CopyTo(target.Slice(((block.Y + row) * ifd.Width + block.X) * bytesPerPixel, copy));
            }
        }

        return frame;
    }

    private static Byte[] BuildJpegData(ReadOnlySpan<Byte> strip, Byte[] tables)
    {
        if (strip.Length >= 2 && strip[0] == 0xFF && strip[1] == 0xD8) return strip.ToArray();
        if (tables == null || tables.Length < 2) return strip.ToArray();

        var tableEnd = tables.Length;
        if (tableEnd >= 2 && tables[tableEnd - 2] == 0xFF && tables[tableEnd - 1] == 0xD9) tableEnd -= 2;
        var hasSoi = tables.Length >= 2 && tables[0] == 0xFF && tables[1] == 0xD8;
        var prefix = hasSoi ? 0 : 2;
        var result = new Byte[prefix + tableEnd + strip.Length + 2];
        var position = 0;
        if (!hasSoi)
        {
            result[0] = 0xFF;
            result[1] = 0xD8;
            position = 2;
        }
        tables.AsSpan(0, tableEnd).CopyTo(result.AsSpan(position));
        position += tableEnd;
        strip.CopyTo(result.AsSpan(position));
        position += strip.Length;
        if (!(strip.Length >= 2 && strip[^2] == 0xFF && strip[^1] == 0xD9))
        {
            result[position++] = 0xFF;
            result[position++] = 0xD9;
        }

        return result.AsSpan(0, position).ToArray();
    }

    private static ImageFrame DecodeTiles(ReadOnlySpan<Byte> data, Ifd ifd)
    {
        if (ifd.TileWidth <= 0 || ifd.TileHeight <= 0) throw new InvalidDataException("The TIFF tile dimensions are invalid.");
        if (ifd.Photometric == 3) throw new NotSupportedException("Palette TIFF tiles are not supported.");

        var bits = ifd.BitsPerSample;
        if (bits is not (8 or 16 or 32)) throw new NotSupportedException($"TIFF tile bit depth {bits} is not supported.");
        if (bits == 32 && ifd.SampleFormat != 3) throw new NotSupportedException("32-bit integer TIFF tiles are not supported.");

        var samples = ifd.SamplesPerPixel;
        if (ifd.Photometric == 5 && (samples != 4 || bits != 8)) throw new NotSupportedException("CMYK TIFF tiles must be 8-bit with four samples.");

        var format = ifd.Photometric == 5
            ? PixelFormat.Cmyk32
            : bits == 32
                ? samples switch { 1 => PixelFormat.GrayFloat32, 3 => PixelFormat.RgbFloat32, 4 => PixelFormat.RgbaFloat32, _ => throw new NotSupportedException() }
                : bits == 16
                    ? samples switch { 1 => PixelFormat.Gray16, 3 => PixelFormat.Rgb48, 4 => PixelFormat.Rgba64, _ => throw new NotSupportedException() }
                    : samples switch { 1 => PixelFormat.Gray8, 3 => PixelFormat.Rgb24, 4 => PixelFormat.Rgba32, _ => throw new NotSupportedException() };

        var bytesPerPixel = bits / 8 * samples;
        var frame = new ImageFrame(ifd.Width, ifd.Height, format);
        var target = frame.GetPixelSpan();
        var tilesX = (ifd.Width + ifd.TileWidth - 1) / ifd.TileWidth;
        var tilesY = (ifd.Height + ifd.TileHeight - 1) / ifd.TileHeight;
        if (ifd.TileOffsets.Length < tilesX * tilesY) throw new InvalidDataException("The TIFF tile table is truncated.");

        for (var ty = 0; ty < tilesY; ty++)
        {
            for (var tx = 0; tx < tilesX; tx++)
            {
                var index = ty * tilesX + tx;
                var offset = ifd.TileOffsets[index];
                var length = index < ifd.TileByteCounts.Length ? ifd.TileByteCounts[index] : 0;
                if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF tile is truncated.");

                var block = DecompressStrip(data.Slice(offset, length), ifd.Compression);
                var tileRowBytes = ifd.TileWidth * bytesPerPixel;
                var left = tx * ifd.TileWidth;
                var top = ty * ifd.TileHeight;
                var cols = Math.Min(ifd.TileWidth, ifd.Width - left);
                var rows = Math.Min(ifd.TileHeight, ifd.Height - top);
                var copyBytes = cols * bytesPerPixel;
                for (var row = 0; row < rows; row++)
                {
                    var sourceOffset = row * tileRowBytes;
                    if (sourceOffset + copyBytes > block.Length) throw new InvalidDataException("The TIFF tile data is truncated.");
                    block.AsSpan(sourceOffset, copyBytes).CopyTo(target.Slice(((top + row) * ifd.Width + left) * bytesPerPixel, copyBytes));
                }
            }
        }

        if (!ifd.LittleEndian && bits is 16 or 32)
        {
            var size = bits / 8;
            for (var i = 0; i + size - 1 < target.Length; i += size)
            {
                for (var j = 0; j < size / 2; j++)
                {
                    var value = target[i + j];
                    target[i + j] = target[i + size - 1 - j];
                    target[i + size - 1 - j] = value;
                }
            }
        }

        return frame;
    }

    /// <summary>直出 RGBA32 时的源像素布局</summary>
    private enum DirectKind
    {
        Rgb8,
        Gray16,
        Rgb16,
        Rgba16,
        Cmyk8,
    }

    /// <summary>按目标格式直接展开条带为 RGBA32，省掉中间像素格式的整帧缓冲</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="ifd">当前页的目录项</param>
    /// <param name="kind">源像素布局</param>
    /// <returns>RGBA32 帧</returns>
    private static ImageFrame DecodeToRgba(ReadOnlySpan<Byte> data, Ifd ifd, DirectKind kind)
    {
        var sourceBytes = GetDirectBytes(kind);
        var frame = new ImageFrame(ifd.Width, ifd.Height, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        var total = ifd.Width * ifd.Height;
        var rowBytes = ifd.Width * sourceBytes;
        var stripBytes = (Int64)rowBytes * ifd.RowsPerStrip;
        var bigEndian = !ifd.LittleEndian;
        var written = 0;

        for (var i = 0; i < ifd.StripOffsets.Length && written < total; i++)
        {
            var offset = ifd.StripOffsets[i];
            var length = i < ifd.StripByteCounts.Length ? ifd.StripByteCounts[i] : 0;
            if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("The TIFF strip is truncated.");

            var strip = data.Slice(offset, length);
            var want = (Int32)Math.Min(stripBytes, (Int64)(total - written) * sourceBytes);
            if (want <= 0) break;

            // 无压缩条带直接从源数据展开；压缩条带解到池化缓冲再展开，避免每条带一次整块分配
            if (ifd.Compression == 1)
            {
                var raw = strip.Slice(0, Math.Min(strip.Length, want));
                var count = raw.Length / sourceBytes;
                if (count > 0)
                {
                    ConvertPixels(raw, pixels.Slice(written * 4, count * 4), count, kind, bigEndian);
                    written += count;
                }
                continue;
            }

            var buffer = PngShared.RentLarge(want);
            try
            {
                var size = 0;
                if (ifd.Compression is 8 or 32946)
                {
                    try
                    {
                        var span = buffer.AsSpan(0, want);
                        size = IsZlibStream(strip) ? PngShared.InflateZlib(strip, span) : PngShared.InflateRaw(strip, span);
                    }
                    catch (InvalidDataException) { size = 0; }
                }

                if (size <= 0)
                {
                    // LZW/PackBits 或 zlib 回退：走通用解压
                    var block = DecompressStrip(strip, ifd.Compression);
                    var fallback = Math.Min(block.Length, want) / sourceBytes;
                    if (fallback > 0)
                    {
                        ConvertPixels(block, pixels.Slice(written * 4, fallback * 4), fallback, kind, bigEndian);
                        written += fallback;
                    }
                    continue;
                }

                var pixelsInStrip = Math.Min(size, want) / sourceBytes;
                if (pixelsInStrip > 0)
                {
                    ConvertPixels(buffer.AsSpan(0, pixelsInStrip * sourceBytes), pixels.Slice(written * 4, pixelsInStrip * 4), pixelsInStrip, kind, bigEndian);
                    written += pixelsInStrip;
                }
            }
            finally
            {
                PngShared.ReturnLarge(buffer);
            }
        }

        if (written < total) throw new InvalidDataException("The TIFF pixel data is truncated.");

        return frame;
    }

    /// <summary>源像素每像素占用的字节数</summary>
    /// <param name="kind">源像素布局</param>
    /// <returns>每像素字节数</returns>
    private static Int32 GetDirectBytes(DirectKind kind) => kind switch
    {
        DirectKind.Rgb8 => 3,
        DirectKind.Gray16 => 2,
        DirectKind.Rgb16 => 6,
        DirectKind.Rgba16 => 8,
        _ => 4,
    };

    /// <summary>把紧密排列的源像素展开成 RGBA32，一次写入一个 32 位像素</summary>
    /// <param name="source">源像素数据</param>
    /// <param name="dest">RGBA 目标</param>
    /// <param name="count">像素个数</param>
    /// <param name="kind">源像素布局</param>
    /// <param name="bigEndian">16 位样本是否大端</param>
    private static void ConvertPixels(ReadOnlySpan<Byte> source, Span<Byte> dest, Int32 count, DirectKind kind, Boolean bigEndian)
    {
        switch (kind)
        {
            case DirectKind.Rgb8:
                for (var i = 0; i < count; i++)
                {
                    var s = i * 3;
                    WritePixel(dest, i, source[s], source[s + 1], source[s + 2], 255);
                }
                break;

            case DirectKind.Gray16:
                for (var i = 0; i < count; i++)
                {
                    var v = ToByte8(ReadSample(source, i * 2, bigEndian));
                    WritePixel(dest, i, v, v, v, 255);
                }
                break;

            case DirectKind.Rgb16:
                for (var i = 0; i < count; i++)
                {
                    var s = i * 6;
                    WritePixel(dest, i, ToByte8(ReadSample(source, s, bigEndian)), ToByte8(ReadSample(source, s + 2, bigEndian)), ToByte8(ReadSample(source, s + 4, bigEndian)), 255);
                }
                break;

            case DirectKind.Rgba16:
                for (var i = 0; i < count; i++)
                {
                    var s = i * 8;
                    WritePixel(dest, i, ToByte8(ReadSample(source, s, bigEndian)), ToByte8(ReadSample(source, s + 2, bigEndian)), ToByte8(ReadSample(source, s + 4, bigEndian)), ToByte8(ReadSample(source, s + 6, bigEndian)));
                }
                break;

            default:
                for (var i = 0; i < count; i++)
                {
                    var s = i * 4;
                    // 与宽帧转换同一条公式：r = (1-c)*(1-k)，再乘 255 取整
                    var k = 1f - source[s + 3] / 255f;
                    WritePixel(dest, i,
                        (Byte)Math.Round((1f - source[s] / 255f) * k * 255f),
                        (Byte)Math.Round((1f - source[s + 1] / 255f) * k * 255f),
                        (Byte)Math.Round((1f - source[s + 2] / 255f) * k * 255f),
                        255);
                }
                break;
        }
    }

    /// <summary>写入一个 RGBA32 像素</summary>
    /// <param name="dest">RGBA 目标</param>
    /// <param name="index">像素序号</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">Alpha 分量</param>
    private static void WritePixel(Span<Byte> dest, Int32 index, Byte r, Byte g, Byte b, Byte a)
    {
        var value = (UInt32)r | (UInt32)g << 8 | (UInt32)b << 16 | (UInt32)a << 24;
#if NET8_0_OR_GREATER
        Unsafe.WriteUnaligned(ref dest[index * 4], value);
#else
        var d = index * 4;
        dest[d] = r;
        dest[d + 1] = g;
        dest[d + 2] = b;
        dest[d + 3] = a;
#endif
    }

    /// <summary>按文件字节序读取 16 位样本</summary>
    /// <param name="source">源像素数据</param>
    /// <param name="offset">样本偏移</param>
    /// <param name="bigEndian">是否大端</param>
    /// <returns>16 位样本值</returns>
    private static UInt16 ReadSample(ReadOnlySpan<Byte> source, Int32 offset, Boolean bigEndian) => bigEndian
        ? (UInt16)(source[offset] << 8 | source[offset + 1])
        : (UInt16)(source[offset] | source[offset + 1] << 8);

    /// <summary>16 位样本缩放到 8 位，取整方式与宽帧转换保持一致</summary>
    /// <param name="value">16 位样本值</param>
    /// <returns>8 位样本值</returns>
    private static Byte ToByte8(UInt16 value) => (Byte)Math.Round(value / 65535f * 255f);

    private static Boolean IsZlibStream(ReadOnlySpan<Byte> data)    {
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

    private static ImageFrame ApplyColorMap(ImageFrame indices, Int32[] colorMap) => ApplyColorMap(indices, colorMap, 256);

    private static ImageFrame ApplyColorMap(ImageFrame indices, Int32[] colorMap, Int32 colors)
    {
        if (colorMap.Length < colors * 3) throw new InvalidDataException("The TIFF color map is invalid.");

        var result = new ImageFrame(indices.Width, indices.Height, PixelFormat.Rgb24);
        var source = indices.GetPixelSpan();
        var target = result.GetPixelSpan();
        for (var i = 0; i < source.Length; i++)
        {
            var index = Math.Min(colors - 1, source[i]);
            target[i * 3] = (Byte)(colorMap[index] >> 8);
            target[i * 3 + 1] = (Byte)(colorMap[colors + index] >> 8);
            target[i * 3 + 2] = (Byte)(colorMap[colors * 2 + index] >> 8);
        }

        return result;
    }

    private static String GetAscii(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry) || entry.Type != 2 || entry.Count <= 0) return null;

        var total = entry.Count;
        if (total > Int32.MaxValue) return null;
        var offset = GetValueOffset(data, entry, little, total);
        if (offset < 0 || offset + total > data.Length) return null;

        var bytes = data.Slice((Int32)offset, (Int32)total);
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

        var offset = GetValueOffset(data, entry, little, 8);
        if (offset < 0 || offset + 8 > data.Length) return 0;

        var numerator = Read32(data, (Int32)offset, little);
        var denominator = Read32(data, (Int32)offset + 4, little);

        return denominator == 0 ? 0 : (Double)numerator / denominator;
    }

    private static Byte[] GetBytes(ReadOnlySpan<Byte> data, Dictionary<Int32, TiffTag> tags, Int32 tag, Boolean little)
    {
        if (!tags.TryGetValue(tag, out var entry) || entry.Count <= 0) return null;
        if (entry.Type != 1 && entry.Type != 7) return null;

        var total = entry.Count;
        if (total > Int32.MaxValue) return null;
        var offset = GetValueOffset(data, entry, little, total);
        if (offset < 0 || offset + total > data.Length) return null;

        return data.Slice((Int32)offset, (Int32)total).ToArray();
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
        if (size == 0 || entry.Count < 0 || entry.Count > Int32.MaxValue) throw new NotSupportedException($"TIFF field type {entry.Type} is not supported.");

        var total = (Int64)size * entry.Count;
        var offset = GetValueOffset(data, entry, little, total);
        if (offset < 0 || offset + total > data.Length) throw new InvalidDataException("The TIFF tag value is truncated.");

        var values = new UInt32[entry.Count];
        for (var i = 0; i < entry.Count; i++)
        {
            values[i] = size switch
            {
                1 => data[(Int32)offset + i],
                2 => (UInt32)Read16(data, (Int32)offset + i * 2, little),
                4 => Read32(data, (Int32)offset + i * 4, little),
                _ => 0,
            };
        }

        return values;
    }

    private static Int64 GetValueOffset(ReadOnlySpan<Byte> data, TiffTag entry, Boolean little, Int64 total)
    {
        var inline = entry.BigTiff ? 8 : 4;
        if (total <= inline) return entry.ValueOffset;

        return entry.BigTiff ? (Int64)Read64(data, entry.ValueOffset, little) : Read32(data, entry.ValueOffset, little);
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

    private static UInt64 Read64(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset < 0 || offset + 8 > data.Length) throw new InvalidDataException("The TIFF data is truncated.");

        UInt64 value = 0;
        for (var i = 0; i < 8; i++)
        {
            var index = little ? offset + 7 - i : offset + i;
            value = value << 8 | data[index];
        }

        return value;
    }
}
