using System.Buffers;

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

        using var stream = new MemoryStream();
        WriteUInt16(stream, 0x4949);
        WriteUInt16(stream, 42);
        WriteUInt32(stream, 8);

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var ifdOffset = (Int32)stream.Position;
            var tagCount = page.SampleFormat == 1 ? 9 : 10;
            var ifdSize = 2 + tagCount * 12 + 4;
            var bitsSize = page.SamplesPerPixel > 1 ? page.SamplesPerPixel * 2 : 0;
            var stripOffset = ifdOffset + ifdSize;
            var bitsOffset = stripOffset + page.Data.Length;
            var nextIfd = i + 1 < pages.Count ? bitsOffset + bitsSize : 0;

            WriteUInt16(stream, tagCount);
            WriteTag(stream, 256, 4, 1, page.Width);
            WriteTag(stream, 257, 4, 1, page.Height);
            WriteTag(stream, 258, 3, page.SamplesPerPixel, page.SamplesPerPixel > 1 ? bitsOffset : page.BitsPerSample);
            WriteTag(stream, 259, 3, 1, page.Compression);
            WriteTag(stream, 262, 3, 1, page.Photometric);
            WriteTag(stream, 273, 4, 1, stripOffset);
            WriteTag(stream, 277, 3, 1, page.SamplesPerPixel);
            WriteTag(stream, 278, 4, 1, page.Height);
            WriteTag(stream, 279, 4, 1, page.Data.Length);
            if (page.SampleFormat != 1) WriteTag(stream, 339, 3, 1, page.SampleFormat);
            WriteUInt32(stream, nextIfd);

            stream.Write(page.Data, 0, page.Data.Length);

            if (page.SamplesPerPixel > 1)
            {
                for (var sample = 0; sample < page.SamplesPerPixel; sample++) WriteUInt16(stream, page.BitsPerSample);
            }
        }

        output.WriteBytes(stream.GetBuffer().AsSpan(0, (Int32)stream.Length));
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
        if (format == PixelFormat.Rgba64)
        {
            var data = ReadRgb48(ImageProcessor.Convert(frame, PixelFormat.Rgb48));
            return Compress(frame.Width, frame.Height, 16, 3, data, options);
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

    private static Page Compress(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Byte[] data, TiffEncodeOptions options, Int32 sampleFormat = 1, Int32 photometric = 0)
    {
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

        if (photometric <= 0) photometric = samplesPerPixel > 1 ? 2 : 1;
        return new Page(width, height, bitsPerSample, samplesPerPixel, (Int32)compression, data, sampleFormat, photometric);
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

    private static void WriteTag(Stream stream, Int32 tag, Int32 type, Int32 count, Int32 value)
    {
        WriteUInt16(stream, tag);
        WriteUInt16(stream, type);
        WriteUInt32(stream, count);
        WriteUInt32(stream, value);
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
        public Page(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Int32 compression, Byte[] data, Int32 sampleFormat, Int32 photometric)
        {
            Width = width;
            Height = height;
            BitsPerSample = bitsPerSample;
            SamplesPerPixel = samplesPerPixel;
            Compression = compression;
            Data = data;
            SampleFormat = sampleFormat;
            Photometric = photometric;
        }

        public Int32 Width { get; }

        public Int32 Height { get; }

        public Int32 BitsPerSample { get; }

        public Int32 SamplesPerPixel { get; }

        public Int32 Compression { get; }

        public Int32 SampleFormat { get; }

        public Int32 Photometric { get; }

        public Byte[] Data { get; }
    }
}
