using System.Buffers;
using System.IO.Compression;
using System.Text;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 编码器</summary>
/// <remarks>输出 8/16 位灰度、真彩色或带 Alpha PNG，逐行选择最优滤波，可选 Adam7 隔行。</remarks>
internal static class PngEncoder
{
    /// <summary>编码图像帧为 PNG 数据</summary>
    public static Byte[] Encode(ImageFrame frame, ImageMetadata metadata = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer, metadata, false);

        return writer.ToArray();
    }

    /// <summary>编码图像帧写入目标缓冲</summary>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageMetadata metadata = null, Boolean interlaced = false, CompressionLevel compressionLevel = CompressionLevel.Optimal)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var width = frame.Width;
        var height = frame.Height;
        var channels = GetChannels(frame.Format);
        var sampleBytes = frame.Format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64 ? 2 : 1;
        var colorType = channels switch
        {
            1 => 0,
            3 => 2,
            4 => 6,
            _ => throw new NotSupportedException($"Pixel format {frame.Format} cannot be encoded as PNG."),
        };

        var rowBytes = width * channels * sampleBytes;
        var pool = ArrayPool<Byte>.Shared;
        var raw = pool.Rent(rowBytes);
        var prior = pool.Rent(rowBytes);
        var filtered = pool.Rent(rowBytes + 1);
        var block = pool.Rent(65536);
        using var compressed = new CodecBufferWriter((Int32)Math.Min(Int32.MaxValue - 64L, (Int64)rowBytes * height / 4 + 1024));
        try
        {
            // zlib 头；压缩数据直接写入池化缓冲，不再构造整幅原始与滤波中间缓冲
            compressed.WriteByte(0x78);
            compressed.WriteByte(0x9C);

            var adler = 1u;
            var blockLength = 0;
            using (var deflate = new DeflateStream(new BufferWriterStream(compressed), compressionLevel, true))
            {
                void WriteRow(Int32 length)
                {
                    var filter = SelectFilter(new ReadOnlySpan<Byte>(raw, 0, length), new ReadOnlySpan<Byte>(prior, 0, length), channels * sampleBytes, new Span<Byte>(filtered, 1, length));
                    filtered[0] = (Byte)filter;

                    if (blockLength + length + 1 > block.Length)
                    {
                        deflate.Write(block, 0, blockLength);
                        adler = PngShared.Adler32Update(adler, new ReadOnlySpan<Byte>(block, 0, blockLength));
                        blockLength = 0;
                    }

                    new ReadOnlySpan<Byte>(filtered, 0, length + 1).CopyTo(new Span<Byte>(block, blockLength, length + 1));
                    blockLength += length + 1;
                }

                if (interlaced)
                {
                    for (var pass = 0; pass < 7; pass++)
                    {
                        var passWidth = (width - _adam7XStart[pass] + _adam7XStep[pass] - 1) / _adam7XStep[pass];
                        var passHeight = (height - _adam7YStart[pass] + _adam7YStep[pass] - 1) / _adam7YStep[pass];
                        if (passWidth <= 0 || passHeight <= 0) continue;

                        var passRowBytes = passWidth * channels * sampleBytes;
                        Array.Clear(prior, 0, passRowBytes);
                        for (var y = 0; y < passHeight; y++)
                        {
                            ExtractPassRow(frame, pass, y, channels, sampleBytes, raw);
                            WriteRow(passRowBytes);
                            Buffer.BlockCopy(raw, 0, prior, 0, passRowBytes);
                        }
                    }
                }
                else
                {
                    Array.Clear(prior, 0, rowBytes);
                    for (var y = 0; y < height; y++)
                    {
                        ExtractRow(frame, y, channels, sampleBytes, raw);
                        WriteRow(rowBytes);
                        Buffer.BlockCopy(raw, 0, prior, 0, rowBytes);
                    }
                }

                if (blockLength > 0)
                {
                    deflate.Write(block, 0, blockLength);
                    adler = PngShared.Adler32Update(adler, new ReadOnlySpan<Byte>(block, 0, blockLength));
                }
            }

            var tail = compressed.GetSpan(4);
            tail[0] = (Byte)(adler >> 24);
            tail[1] = (Byte)(adler >> 16);
            tail[2] = (Byte)(adler >> 8);
            tail[3] = (Byte)adler;
            compressed.Advance(4);

            writer.WriteBytes(PngShared.Signature);

            Span<Byte> ihdr = stackalloc Byte[13];
            ihdr.Clear();
            WriteBE32(ihdr, 0, width);
            WriteBE32(ihdr, 4, height);
            ihdr[8] = (Byte)(sampleBytes * 8);
            ihdr[9] = (Byte)colorType;
            ihdr[12] = interlaced ? (Byte)1 : (Byte)0;

            PngShared.WriteChunk(writer, PngShared.IhdrType, ihdr);
            WriteMetadata(writer, metadata);
            PngShared.WriteChunk(writer, PngShared.IdatType, compressed.WrittenSpan);
            PngShared.WriteChunk(writer, PngShared.IendType, ReadOnlySpan<Byte>.Empty);
        }
        finally
        {
            pool.Return(block);
            pool.Return(filtered);
            pool.Return(prior);
            pool.Return(raw);
        }
    }

    private static void WriteMetadata(IBufferWriter<Byte> writer, ImageMetadata metadata)
    {
        if (metadata == null) return;

        if (metadata.DpiX > 0 || metadata.DpiY > 0)
        {
            var dpiX = metadata.DpiX > 0 ? (Int32)Math.Round(metadata.DpiX / 0.0254) : 0;
            var dpiY = metadata.DpiY > 0 ? (Int32)Math.Round(metadata.DpiY / 0.0254) : dpiX;
            var payload = new Byte[9];
            WriteBE32(payload, 0, dpiX);
            WriteBE32(payload, 4, dpiY);
            payload[8] = 1;
            WriteChunk(writer, "pHYs", payload);
        }

        if (metadata.Exif != null && metadata.Exif.Length > 0) WriteChunk(writer, "eXIf", metadata.Exif);

        if (metadata.Xmp != null && metadata.Xmp.Length > 0)
        {
            var keyword = Encoding.ASCII.GetBytes("XML:com.adobe.xmp");
            var payload = new Byte[keyword.Length + 5 + metadata.Xmp.Length];
            keyword.CopyTo(payload, 0);
            metadata.Xmp.CopyTo(payload, keyword.Length + 5);
            WriteChunk(writer, "iTXt", payload);
        }

        if (metadata.IccProfile != null && metadata.IccProfile.Length > 0)
        {
            var name = Encoding.ASCII.GetBytes("ICC");
            var compressed = PngShared.CompressZlib(metadata.IccProfile);
            var payload = new Byte[name.Length + 2 + compressed.Length];
            name.CopyTo(payload, 0);
            compressed.CopyTo(payload, name.Length + 2);
            WriteChunk(writer, "iCCP", payload);
        }

        if (metadata.Comment != null) WriteText(writer, "Comment", metadata.Comment);

        foreach (var item in metadata.Text)
        {
            if (item.Key == null || item.Value == null) continue;
            WriteText(writer, item.Key, item.Value);
        }
    }

    private static void WriteText(IBufferWriter<Byte> writer, String keyword, String value)
    {
        var key = Encoding.ASCII.GetBytes(keyword);
        var text = Encoding.UTF8.GetBytes(value);
        if (key.Length == 0 || key.Length + 1 + text.Length > 65535) return;

        var payload = new Byte[key.Length + 1 + text.Length];
        key.CopyTo(payload, 0);
        text.CopyTo(payload, key.Length + 1);
        WriteChunk(writer, "tEXt", payload);
    }

    private static void WriteChunk(IBufferWriter<Byte> writer, String type, ReadOnlySpan<Byte> data) => PngShared.WriteChunk(writer, Encoding.ASCII.GetBytes(type), data);

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height / 2 + 1024;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    private static readonly Int32[] _adam7XStart = [0, 4, 0, 2, 0, 1, 0];
    private static readonly Int32[] _adam7YStart = [0, 0, 4, 0, 2, 0, 1];
    private static readonly Int32[] _adam7XStep = [8, 8, 4, 4, 2, 2, 1];
    private static readonly Int32[] _adam7YStep = [8, 8, 8, 4, 4, 2, 2];

    private static void ExtractPassRow(ImageFrame frame, Int32 pass, Int32 y, Int32 channels, Int32 sampleBytes, Byte[] destination)
    {
        var source = frame.GetRowSpan(_adam7YStart[pass] + y * _adam7YStep[pass]);
        var passWidth = (frame.Width - _adam7XStart[pass] + _adam7XStep[pass] - 1) / _adam7XStep[pass];
        for (var x = 0; x < passWidth; x++)
        {
            var sx = _adam7XStart[pass] + x * _adam7XStep[pass];
            var s = sx * channels * sampleBytes;
            var d = x * channels * sampleBytes;
            if (sampleBytes == 2)
            {
                for (var c = 0; c < channels; c++)
                {
                    destination[d + c * 2] = source[s + c * 2 + 1];
                    destination[d + c * 2 + 1] = source[s + c * 2];
                }
            }
            else if (channels == 1)
            {
                destination[d] = source[s];
            }
            else if (channels == 3)
            {
                if (frame.Format == PixelFormat.Bgr24)
                {
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                }
                else
                {
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                }
            }
            else
            {
                if (frame.Format == PixelFormat.Bgra32)
                {
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = source[s + 3];
                }
                else
                {
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                    destination[d + 3] = source[s + 3];
                }
            }
        }
    }

    private static Int32 GetChannels(PixelFormat format) => format switch
    {
        PixelFormat.Gray8 or PixelFormat.Gray16 => 1,
        PixelFormat.Rgb24 or PixelFormat.Bgr24 or PixelFormat.Rgb48 => 3,
        PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 => 4,
        _ => throw new NotSupportedException($"Pixel format {format} cannot be encoded as PNG."),
    };

    private static void ExtractRow(ImageFrame frame, Int32 y, Int32 channels, Int32 sampleBytes, Byte[] destination)
    {
        var source = frame.GetRowSpan(y);
        var width = frame.Width;

        if (sampleBytes == 2)
        {
            var length = width * channels * 2;
            for (var i = 0; i < length; i += 2)
            {
                destination[i] = source[i + 1];
                destination[i + 1] = source[i];
            }

            return;
        }

        if (channels == 1)
        {
            source.CopyTo(destination);
            return;
        }

        if (channels == 4)
        {
            if (frame.Format == PixelFormat.Rgba32)
            {
                source.CopyTo(destination);
            }
            else
            {
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 4;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = source[s + 3];
                }
            }

            return;
        }

        if (frame.Format == PixelFormat.Rgb24)
        {
            source.CopyTo(destination);
        }
        else
        {
            for (var x = 0; x < width; x++)
            {
                var s = x * 3;
                var d = x * 3;
                destination[d] = source[s + 2];
                destination[d + 1] = source[s + 1];
                destination[d + 2] = source[s];
            }
        }
    }

    private static Int32 SelectFilter(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp, Span<Byte> destination)
    {
        var bestFilter = 0;
        var bestScore = ScoreNone(row);

        var score = ScoreSub(row, bpp);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 1;
        }

        score = ScoreUp(row, prior);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 2;
        }

        score = ScoreAverage(row, prior, bpp);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 3;
        }

        score = ScorePaeth(row, prior, bpp);
        if (score < bestScore) bestFilter = 4;

        ApplyFilter(bestFilter, row, prior, bpp, destination);

        return bestFilter;
    }

    /// <summary>滤波后字节的绝对值和（PNG 的滤波选择依据）</summary>
    private static Int64 ScoreByte(Byte value) => value < 128 ? value : 256 - value;

    private static Int64 ScoreNone(ReadOnlySpan<Byte> row)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++) score += ScoreByte(row[i]);

        return score;
    }

    private static Int64 ScoreSub(ReadOnlySpan<Byte> row, Int32 bpp)
    {
        var score = 0L;
        var i = 0;
        for (; i < bpp && i < row.Length; i++) score += ScoreByte(row[i]);
        for (; i < row.Length; i++) score += ScoreByte((Byte)(row[i] - row[i - bpp]));

        return score;
    }

    private static Int64 ScoreUp(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++) score += ScoreByte((Byte)(row[i] - prior[i]));

        return score;
    }

    private static Int64 ScoreAverage(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bpp ? row[i - bpp] : 0;
            score += ScoreByte((Byte)(row[i] - ((left + prior[i]) >> 1)));
        }

        return score;
    }

    private static Int64 ScorePaeth(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bpp ? row[i - bpp] : 0;
            var up = prior[i];
            var upLeft = i >= bpp ? prior[i - bpp] : 0;
            score += ScoreByte((Byte)(row[i] - PngShared.Paeth(left, up, upLeft)));
        }

        return score;
    }

    private static void ApplyFilter(Int32 filter, ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp, Span<Byte> output)
    {
        switch (filter)
        {
            case 0:
                row.CopyTo(output);
                break;

            case 1:
                for (var i = 0; i < row.Length; i++)
                {
                    var left = i >= bpp ? row[i - bpp] : 0;
                    output[i] = (Byte)(row[i] - left);
                }
                break;

            case 2:
                for (var i = 0; i < row.Length; i++)
                {
                    output[i] = (Byte)(row[i] - prior[i]);
                }
                break;

            case 3:
                for (var i = 0; i < row.Length; i++)
                {
                    var left = i >= bpp ? row[i - bpp] : 0;
                    output[i] = (Byte)(row[i] - ((left + prior[i]) >> 1));
                }
                break;

            case 4:
                for (var i = 0; i < row.Length; i++)
                {
                    var left = i >= bpp ? row[i - bpp] : 0;
                    var up = prior[i];
                    var upLeft = i >= bpp ? prior[i - bpp] : 0;
                    output[i] = (Byte)(row[i] - PngShared.Paeth(left, up, upLeft));
                }
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(filter));
        }
    }

    private static void WriteBE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value >> 24);
        buffer[offset + 1] = (Byte)(value >> 16);
        buffer[offset + 2] = (Byte)(value >> 8);
        buffer[offset + 3] = (Byte)value;
    }
}
