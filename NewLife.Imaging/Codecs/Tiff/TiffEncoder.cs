using System.Buffers;
using System.Text;

using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Tiff;

/// <summary>TIFF 编码器</summary>
/// <remarks>输出小端、单条带的 baseline TIFF，支持 8/16 位灰度、RGB、32 位浮点 RGB 与 8 位 CMYK，以及可选的 Deflate/LZW/PackBits 压缩。</remarks>
internal static class TiffEncoder
{
    public static void Encode(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> output, TiffEncodeOptions options = null)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (frames.Count == 0) throw new ArgumentException("At least one frame is required.", nameof(frames));

        var pages = new List<Page>(frames.Count);
        foreach (var frame in frames) pages.Add(CreatePage(frame, options));

        var big = options?.BigTiff == true;
        using var stream = new MemoryStream();
        WriteUInt16(stream, 0x4949);
        WriteUInt16(stream, big ? 43 : 42);
        if (big)
        {
            WriteUInt16(stream, 8);
            WriteUInt16(stream, 0);
            WriteUInt64(stream, 16);
        }
        else
            WriteUInt32(stream, 8);

        var metadata = ImageEncoder.ApplyPreservePolicy(options?.Metadata, options);
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            if (page.Tiles != null)
            {
                WriteTiledPage(stream, page, metadata, big, i + 1 < pages.Count);
                continue;
            }

            var ifdOffset = (Int32)stream.Position;
            var tags = new List<Int32> { 256, 257, 258, 259, 262, 273, 277, 278, 279 };
            if (page.SampleFormat != 1) tags.Add(339);
            if (page.ExtraSamples > 0) tags.Add(338);
            if (metadata != null)
            {
                if (metadata.Orientation != 1) tags.Add(274);
                if (!metadata.Comment.IsNullOrEmpty()) tags.Add(270);
                if (metadata.DpiX > 0 && metadata.DpiY > 0)
                {
                    tags.Add(282);
                    tags.Add(283);
                    tags.Add(296);
                }
                tags.Add(305);
                if (metadata.Xmp is { Length: > 0 }) tags.Add(700);
                if (metadata.Iptc is { Length: > 0 }) tags.Add(33723);
            }
            tags.Sort();

            var ifdSize = (big ? 8 : 2) + tags.Count * (big ? 20 : 12) + (big ? 8 : 4);
            var stripOffset = ifdOffset + ifdSize;
            var extraBase = stripOffset + page.Data.Length;
            using var extra = new MemoryStream();

            if (big) WriteUInt64(stream, tags.Count); else WriteUInt16(stream, tags.Count);
            foreach (var tag in tags)
            {
                switch (tag)
                {
                    case 256: WriteTag(stream, 256, 4, 1, page.Width, big); break;
                    case 257: WriteTag(stream, 257, 4, 1, page.Height, big); break;
                    case 258:
                        if (page.SamplesPerPixel > 1)
                        {
                            if (big && page.SamplesPerPixel * 2 <= 8)
                            {
                                Int64 packed = 0;
                                for (var sample = 0; sample < page.SamplesPerPixel; sample++) packed |= (Int64)page.BitsPerSample << (sample * 16);
                                WriteTag(stream, 258, 3, page.SamplesPerPixel, packed, big);
                            }
                            else
                            {
                                var offset = extraBase + (Int32)extra.Position;
                                for (var sample = 0; sample < page.SamplesPerPixel; sample++) WriteUInt16(extra, page.BitsPerSample);
                                WriteTag(stream, 258, 3, page.SamplesPerPixel, offset, big);
                            }
                        }
                        else
                        {
                            WriteTag(stream, 258, 3, 1, page.BitsPerSample, big);
                        }
                        break;
                    case 259: WriteTag(stream, 259, 3, 1, page.Compression, big); break;
                    case 262: WriteTag(stream, 262, 3, 1, page.Photometric, big); break;
                    case 273: WriteTag(stream, 273, 4, 1, stripOffset, big); break;
                    case 277: WriteTag(stream, 277, 3, 1, page.SamplesPerPixel, big); break;
                    case 278: WriteTag(stream, 278, 4, 1, page.Height, big); break;
                    case 279: WriteTag(stream, 279, 4, 1, page.Data.Length, big); break;
                    case 338: WriteTag(stream, 338, 3, 1, page.ExtraSamples, big); break;
                    case 339: WriteTag(stream, 339, 3, 1, page.SampleFormat, big); break;
                    case 274: WriteTag(stream, 274, 3, 1, metadata.Orientation, big); break;
                    case 270:
                        WriteAsciiTag(stream, 270, metadata.Comment, extraBase, extra, big);
                        break;
                    case 282:
                        WriteRationalTag(stream, 282, metadata.DpiX, extraBase, extra, big);
                        break;
                    case 283:
                        WriteRationalTag(stream, 283, metadata.DpiY, extraBase, extra, big);
                        break;
                    case 296: WriteTag(stream, 296, 3, 1, 2, big); break;
                    case 305:
                        WriteAsciiTag(stream, 305, "NewLife.Imaging", extraBase, extra, big);
                        break;
                    case 700:
                        WriteByteTag(stream, 700, metadata.Xmp, extraBase, extra, big);
                        break;
                    case 33723:
                        WriteByteTag(stream, 33723, metadata.Iptc, extraBase, extra, big);
                        break;
                }
            }

            var nextIfd = i + 1 < pages.Count ? extraBase + (Int32)extra.Length : 0;
            if (big) WriteUInt64(stream, nextIfd); else WriteUInt32(stream, nextIfd);

            stream.Write(page.Data, 0, page.Data.Length);
            if (extra.Length > 0) stream.Write(extra.GetBuffer(), 0, (Int32)extra.Length);
        }

        output.WriteBytes(stream.GetBuffer().AsSpan(0, (Int32)stream.Length));
    }

    private static void WriteTiledPage(Stream stream, Page page, ImageMetadata metadata, Boolean big, Boolean hasNext)
    {
        var tags = new List<Int32> { 256, 257, 258, 259, 262, 277, 322, 323, 324, 325 };
        if (page.SampleFormat != 1) tags.Add(339);
        if (page.ExtraSamples > 0) tags.Add(338);
        if (metadata != null)
        {
            if (metadata.Orientation != 1) tags.Add(274);
            if (!metadata.Comment.IsNullOrEmpty()) tags.Add(270);
            if (metadata.DpiX > 0 && metadata.DpiY > 0)
            {
                tags.Add(282);
                tags.Add(283);
                tags.Add(296);
            }
            tags.Add(305);
            if (metadata.Xmp is { Length: > 0 }) tags.Add(700);
            if (metadata.Iptc is { Length: > 0 }) tags.Add(33723);
        }
        tags.Sort();

        var ifdOffset = (Int32)stream.Position;
        var ifdSize = (big ? 8 : 2) + tags.Count * (big ? 20 : 12) + (big ? 8 : 4);
        var offsetsArray = ifdOffset + ifdSize;
        var countsArray = offsetsArray + page.Tiles.Length * 4;
        var tilesOffset = countsArray + page.Tiles.Length * 4;
        var extraBase = tilesOffset;
        foreach (var tile in page.Tiles) extraBase += tile.Length;
        using var extra = new MemoryStream();

        if (big) WriteUInt64(stream, tags.Count); else WriteUInt16(stream, tags.Count);
        foreach (var tag in tags)
        {
            switch (tag)
            {
                case 256: WriteTag(stream, 256, 4, 1, page.Width, big); break;
                case 257: WriteTag(stream, 257, 4, 1, page.Height, big); break;
                case 258:
                    if (page.SamplesPerPixel > 1)
                    {
                        if (big && page.SamplesPerPixel * 2 <= 8)
                        {
                            Int64 packed = 0;
                            for (var sample = 0; sample < page.SamplesPerPixel; sample++) packed |= (Int64)page.BitsPerSample << (sample * 16);
                            WriteTag(stream, 258, 3, page.SamplesPerPixel, packed, big);
                        }
                        else
                        {
                            var offset = extraBase + (Int32)extra.Position;
                            for (var sample = 0; sample < page.SamplesPerPixel; sample++) WriteUInt16(extra, page.BitsPerSample);
                            WriteTag(stream, 258, 3, page.SamplesPerPixel, offset, big);
                        }
                    }
                    else
                        WriteTag(stream, 258, 3, 1, page.BitsPerSample, big);
                    break;
                case 259: WriteTag(stream, 259, 3, 1, page.Compression, big); break;
                case 262: WriteTag(stream, 262, 3, 1, page.Photometric, big); break;
                case 277: WriteTag(stream, 277, 3, 1, page.SamplesPerPixel, big); break;
                case 322: WriteTag(stream, 322, 3, 1, page.TileWidth, big); break;
                case 323: WriteTag(stream, 323, 3, 1, page.TileHeight, big); break;
                case 324: WriteTag(stream, 324, 4, page.Tiles.Length, offsetsArray, big); break;
                case 325: WriteTag(stream, 325, 4, page.Tiles.Length, countsArray, big); break;
                case 338: WriteTag(stream, 338, 3, 1, page.ExtraSamples, big); break;
                case 339: WriteTag(stream, 339, 3, 1, page.SampleFormat, big); break;
                case 274: WriteTag(stream, 274, 3, 1, metadata.Orientation, big); break;
                case 270: WriteAsciiTag(stream, 270, metadata.Comment, extraBase, extra, big); break;
                case 282: WriteRationalTag(stream, 282, metadata.DpiX, extraBase, extra, big); break;
                case 283: WriteRationalTag(stream, 283, metadata.DpiY, extraBase, extra, big); break;
                case 296: WriteTag(stream, 296, 3, 1, 2, big); break;
                case 305: WriteAsciiTag(stream, 305, "NewLife.Imaging", extraBase, extra, big); break;
                case 700: WriteByteTag(stream, 700, metadata.Xmp, extraBase, extra, big); break;
                case 33723: WriteByteTag(stream, 33723, metadata.Iptc, extraBase, extra, big); break;
            }
        }

        if (big) WriteUInt64(stream, hasNext ? extraBase + extra.Length : 0); else WriteUInt32(stream, hasNext ? extraBase + (Int32)extra.Length : 0);

        var tileOffset = tilesOffset;
        foreach (var tile in page.Tiles)
        {
            WriteUInt32(stream, tileOffset);
            tileOffset += tile.Length;
        }
        foreach (var tile in page.Tiles) WriteUInt32(stream, tile.Length);
        foreach (var tile in page.Tiles) stream.Write(tile, 0, tile.Length);
        if (extra.Length > 0) stream.Write(extra.GetBuffer(), 0, (Int32)extra.Length);
    }

    private static Page CreatePage(ImageFrame frame, TiffEncodeOptions options)
    {
        var format = frame.Format;
        if (format == PixelFormat.Gray8)
        {
            var data = ReadGray8(frame);
            return Compress(frame.Width, frame.Height, 8, 1, data, options);
        }
        if (format == PixelFormat.Gray16)
        {
            var data = ReadGray16(frame);
            return Compress(frame.Width, frame.Height, 16, 1, data, options);
        }
        if (format == PixelFormat.Rgb48)
        {
            var data = ReadRgb48(frame);
            return Compress(frame.Width, frame.Height, 16, 3, data, options);
        }
        if (format == PixelFormat.Rgba32 || format == PixelFormat.Bgra32)
        {
            var rgba = format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgba32);
            return Compress(frame.Width, frame.Height, 8, 4, ReadRgba8(rgba), options, 1, 2, 1);
        }
        if (format == PixelFormat.Rgba64)
        {
            return Compress(frame.Width, frame.Height, 16, 4, ReadRgba16(frame), options, 1, 2, 1);
        }
        if (format == PixelFormat.RgbFloat32)
        {
            var data = ReadRgbFloat(frame);
            return Compress(frame.Width, frame.Height, 32, 3, data, options, 3);
        }
        if (format == PixelFormat.RgbaFloat32)
        {
            var data = ReadRgbFloat(ImageProcessor.Convert(frame, PixelFormat.RgbFloat32));
            return Compress(frame.Width, frame.Height, 32, 3, data, options, 3);
        }
        if (format == PixelFormat.GrayFloat32)
        {
            var data = frame.GetPixelSpan().ToArray();
            return Compress(frame.Width, frame.Height, 32, 1, data, options, 3);
        }
        if (format == PixelFormat.Cmyk32)
        {
            var data = frame.GetPixelSpan().ToArray();
            return Compress(frame.Width, frame.Height, 8, 4, data, options, 1, 5);
        }

        var rgb = format == PixelFormat.Rgb24 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        return Compress(frame.Width, frame.Height, 8, 3, ReadRgb8(rgb), options);
    }

    private static Page Compress(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Byte[] data, TiffEncodeOptions options, Int32 sampleFormat = 1, Int32 photometric = 0, Int32 extraSamples = 0)
    {
        if (photometric <= 0) photometric = samplesPerPixel > 1 ? 2 : 1;
        if (options?.Tiled == true) return CompressTiles(width, height, bitsPerSample, samplesPerPixel, data, options, sampleFormat, photometric, extraSamples);

        var compression = TiffCompression.None;
        var kind = options?.Compression ?? TiffCompression.None;
        switch (kind)
        {
            case TiffCompression.Deflate:
                data = PngShared.CompressZlib(data);
                compression = TiffCompression.Deflate;
                break;
            case TiffCompression.Lzw:
                data = CompressLzw(data);
                compression = TiffCompression.Lzw;
                break;
            case TiffCompression.PackBits:
                data = CompressPackBits(data, width * samplesPerPixel * bitsPerSample / 8);
                compression = TiffCompression.PackBits;
                break;
        }

        return new Page(width, height, bitsPerSample, samplesPerPixel, (Int32)compression, data, sampleFormat, photometric, extraSamples);
    }

    private static Page CompressTiles(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Byte[] data, TiffEncodeOptions options, Int32 sampleFormat, Int32 photometric, Int32 extraSamples)
    {
        var tileWidth = Math.Max(1, options.TileWidth);
        var tileHeight = Math.Max(1, options.TileHeight);
        var bytesPerPixel = bitsPerSample / 8 * samplesPerPixel;
        var sourceStride = width * bytesPerPixel;
        var tileStride = tileWidth * bytesPerPixel;
        var tilesX = (width + tileWidth - 1) / tileWidth;
        var tilesY = (height + tileHeight - 1) / tileHeight;
        var tiles = new Byte[tilesX * tilesY][];

        for (var ty = 0; ty < tilesY; ty++)
        {
            for (var tx = 0; tx < tilesX; tx++)
            {
                var tile = new Byte[tileHeight * tileStride];
                var left = tx * tileWidth;
                var top = ty * tileHeight;
                var cols = Math.Min(tileWidth, width - left);
                var rows = Math.Min(tileHeight, height - top);
                for (var row = 0; row < rows; row++)
                {
                    data.AsSpan((top + row) * sourceStride + left * bytesPerPixel, cols * bytesPerPixel)
                        .CopyTo(tile.AsSpan(row * tileStride, cols * bytesPerPixel));
                }

                tiles[ty * tilesX + tx] = options.Compression switch
                {
                    TiffCompression.Deflate => PngShared.CompressZlib(tile),
                    TiffCompression.Lzw => CompressLzw(tile),
                    TiffCompression.PackBits => CompressPackBits(tile, tileStride),
                    _ => tile,
                };
            }
        }

        return new Page(width, height, bitsPerSample, samplesPerPixel, (Int32)options.Compression, null, sampleFormat, photometric, extraSamples)
        {
            TileWidth = tileWidth,
            TileHeight = tileHeight,
            Tiles = tiles,
        };
    }

    private static Byte[] ReadGray8(ImageFrame frame)
    {
        var rowBytes = frame.Width;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] ReadGray16(ImageFrame frame)
    {
        var rowBytes = frame.Width * 2;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] ReadRgb8(ImageFrame frame)
    {
        var rowBytes = frame.Width * 3;
        var data = new Byte[rowBytes * frame.Height];
        var row = new Byte[rowBytes];
        for (var y = 0; y < frame.Height; y++)
        {
            ImageFrameRgb.ReadRow(frame, y, row);
            row.CopyTo(data, y * rowBytes);
        }

        return data;
    }

    private static Byte[] ReadRgb48(ImageFrame frame)
    {
        var rowBytes = frame.Width * 6;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] ReadRgbFloat(ImageFrame frame)
    {
        var rowBytes = frame.Width * 12;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] ReadRgba8(ImageFrame frame)
    {
        var rowBytes = frame.Width * 4;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] ReadRgba16(ImageFrame frame)
    {
        var rowBytes = frame.Width * 8;
        var data = new Byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++) frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));

        return data;
    }

    private static Byte[] CompressPackBits(Byte[] data, Int32 rowBytes)
    {
        using var output = new MemoryStream(data.Length / 2 + 16);
        var position = 0;
        while (position < data.Length)
        {
            var rowEnd = Math.Min(position + rowBytes, data.Length);
            while (position < rowEnd)
            {
                var run = 1;
                while (position + run < rowEnd && run < 128 && data[position + run] == data[position]) run++;

                if (run >= 3)
                {
                    output.WriteByte((Byte)(257 - run));
                    output.WriteByte(data[position]);
                    position += run;
                    continue;
                }

                var start = position;
                while (position < rowEnd && position - start < 128)
                {
                    var nextRun = 1;
                    while (position + nextRun < rowEnd && nextRun < 3 && data[position + nextRun] == data[position]) nextRun++;
                    if (nextRun >= 3) break;
                    position++;
                }

                var count = position - start;
                output.WriteByte((Byte)(count - 1));
                output.Write(data, start, count);
            }
        }

        return output.ToArray();
    }

    private static Byte[] CompressLzw(Byte[] data)
    {
        using var output = new MemoryStream(data.Length / 2 + 16);
        var dictionary = new Dictionary<Int32, Int32>(4096);
        var nextCode = 258;
        var codeSize = 9;
        var bitBuffer = 0;
        var bitCount = 0;

        void WriteCode(Int32 code)
        {
            for (var i = codeSize - 1; i >= 0; i--)
            {
                bitBuffer = bitBuffer << 1 | code >> i & 1;
                bitCount++;
                if (bitCount == 8)
                {
                    output.WriteByte((Byte)bitBuffer);
                    bitBuffer = 0;
                    bitCount = 0;
                }
            }
        }

        WriteCode(256);
        if (data.Length == 0)
        {
            WriteCode(257);
        }
        else
        {
            var prefix = (Int32)data[0];
            for (var i = 1; i < data.Length; i++)
            {
                var value = data[i];
                var key = prefix << 8 | value;
                if (dictionary.TryGetValue(key, out var code))
                {
                    prefix = code;
                    continue;
                }

                WriteCode(prefix);
                if (nextCode < 4096)
                {
                    dictionary[key] = nextCode++;
                    if (codeSize < 12 && nextCode == (1 << codeSize)) codeSize++;
                }
                else
                {
                    WriteCode(256);
                    dictionary.Clear();
                    nextCode = 258;
                    codeSize = 9;
                }
                prefix = value;
            }

            WriteCode(prefix);
            WriteCode(257);
        }

        if (bitCount > 0) output.WriteByte((Byte)(bitBuffer << (8 - bitCount)));

        return output.ToArray();
    }

    private static void WriteAsciiTag(Stream stream, Int32 tag, String value, Int32 extraBase, MemoryStream extra, Boolean big)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var total = bytes.Length + 1;
        if (total <= (big ? 8 : 4))
        {
            Int64 packed = 0;
            for (var i = 0; i < bytes.Length; i++) packed |= (Int64)bytes[i] << (i * 8);
            WriteTag(stream, tag, 2, total, packed, big);
            return;
        }

        var offset = extraBase + (Int32)extra.Position;
        extra.Write(bytes, 0, bytes.Length);
        extra.WriteByte(0);
        WriteTag(stream, tag, 2, total, offset, big);
    }

    private static void WriteRationalTag(Stream stream, Int32 tag, Double value, Int32 extraBase, MemoryStream extra, Boolean big)
    {
        var numerator = (Int32)Math.Round(value * 100);
        if (big)
        {
            Int64 packed = (UInt32)numerator | (Int64)100 << 32;
            WriteTag(stream, tag, 5, 1, packed, big);
            return;
        }

        var offset = extraBase + (Int32)extra.Position;
        WriteUInt32(extra, numerator);
        WriteUInt32(extra, 100);
        WriteTag(stream, tag, 5, 1, offset, big);
    }

    private static void WriteByteTag(Stream stream, Int32 tag, Byte[] value, Int32 extraBase, MemoryStream extra, Boolean big)
    {
        if (value.Length <= (big ? 8 : 4))
        {
            Int64 packed = 0;
            for (var i = 0; i < value.Length; i++) packed |= (Int64)value[i] << (i * 8);
            WriteTag(stream, tag, 1, value.Length, packed, big);
            return;
        }

        var offset = extraBase + (Int32)extra.Position;
        extra.Write(value, 0, value.Length);
        WriteTag(stream, tag, 1, value.Length, offset, big);
    }

    private static void WriteTag(Stream stream, Int32 tag, Int32 type, Int32 count, Int64 value, Boolean big)
    {
        WriteUInt16(stream, tag);
        WriteUInt16(stream, type);
        if (big)
        {
            WriteUInt64(stream, count);
            WriteUInt64(stream, value);
        }
        else
        {
            WriteUInt32(stream, count);
            WriteUInt32(stream, (Int32)value);
        }
    }

    private static void WriteUInt64(Stream stream, Int64 value)
    {
        for (var i = 0; i < 8; i++) stream.WriteByte((Byte)(value >> (i * 8)));
    }

    private static void WriteUInt16(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
    }

    private static void WriteUInt32(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
        stream.WriteByte((Byte)(value >> 16));
        stream.WriteByte((Byte)(value >> 24));
    }

    private sealed class Page
    {
        public Page(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Int32 compression, Byte[] data, Int32 sampleFormat, Int32 photometric, Int32 extraSamples)
        {
            Width = width;
            Height = height;
            BitsPerSample = bitsPerSample;
            SamplesPerPixel = samplesPerPixel;
            Compression = compression;
            Data = data;
            SampleFormat = sampleFormat;
            Photometric = photometric;
            ExtraSamples = extraSamples;
        }

        public Int32 Width { get; }

        public Int32 Height { get; }

        public Int32 BitsPerSample { get; }

        public Int32 SamplesPerPixel { get; }

        public Int32 Compression { get; }

        public Int32 SampleFormat { get; }

        public Int32 Photometric { get; }

        public Int32 ExtraSamples { get; }

        public Byte[] Data { get; }

        public Int32 TileWidth { get; init; }

        public Int32 TileHeight { get; init; }

        public Byte[][] Tiles { get; init; }

    }
}
