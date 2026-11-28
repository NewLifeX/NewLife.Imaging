using System.Buffers;
#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
#endif
using System.Runtime.InteropServices;
using System.Text;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 解码器</summary>
/// <remarks>
/// 支持标准 PNG：1/2/4/8/16 位，灰度/RGB/调色板/灰度+Alpha/RGBA，tRNS 透明色，
/// 五种行滤波与 Adam7 隔行。16 位样本按高字节降为 8 位输出。
/// </remarks>
internal static class PngDecoder
{
    /// <summary>解码 PNG 数据</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="target">目标像素格式，为空时保持 PNG 自身格式</param>
    /// <param name="progress">进度回调</param>
    /// <param name="pool">内部暂存缓冲使用的数组池，为空时使用共享池</param>
    public static ImageFrame Decode(ReadOnlySpan<Byte> data, PixelFormat? target = null, IProgress<ImageProgress> progress = null, ArrayPool<Byte> pool = null)
    {
        if (!PngShared.HasSignature(data)) throw new InvalidDataException("Not a PNG file.");

        // 调用方指定了池时全部走调用方的池；否则大缓冲走独立池复用
        var customPool = pool;
        pool ??= ArrayPool<Byte>.Shared;

        var header = default(PngHeader);
        Byte[] palette = null;
        Byte[] trns = null;
        // 单个 IDAT 块直接引用输入，多个块才累积到池化缓冲
        using var idat = new CodecBufferWriter(Math.Max(4096, data.Length / 2));
        var singleIdat = false;
        var singleIdatStart = 0;
        var singleIdatLength = 0;

        var offset = PngShared.Signature.Length;
        while (PngShared.TryReadChunkSpan(data, ref offset, out var type, out var payload))
        {
            switch (type)
            {
                case "IHDR":
                    header = ParseHeader(payload);
                    break;
                case "PLTE":
                    palette = payload.ToArray();
                    break;
                case "tRNS":
                    trns = payload.ToArray();
                    break;
                case "IDAT":
                    if (idat.Length == 0 && !singleIdat)
                    {
                        singleIdat = true;
                        singleIdatStart = offset - payload.Length - 4;
                        singleIdatLength = payload.Length;
                    }
                    else
                    {
                        if (singleIdat)
                        {
                            idat.Write(data.Slice(singleIdatStart, singleIdatLength));
                            singleIdat = false;
                        }
                        idat.Write(payload);
                    }
                    break;
                case "IEND":
                    offset = data.Length;
                    break;
            }

            if (type == "IEND") break;
        }

        if (header.Width <= 0 || header.Height <= 0) throw new InvalidDataException("The PNG header is missing.");
        if (header.ColorType == 3 && (palette == null || palette.Length < 3)) throw new InvalidDataException("The PNG palette is missing.");
        var idatSpan = singleIdat ? data.Slice(singleIdatStart, singleIdatLength) : idat.WrittenSpan;
        if (idatSpan.Length == 0) throw new InvalidDataException("The PNG image data is missing.");

        var expected = ComputeExpectedSize(header);
        var frame = CreateFrame(header, trns, target);

        // 像素流解压到池化缓冲，避免 MemoryStream 扩容与整块 ToArray；大缓冲走独立池以复用
        var raw = customPool != null ? customPool.Rent(expected) : PngShared.RentLarge(expected);
        try
        {
            var written = PngShared.InflateZlib(idatSpan, raw.AsSpan(0, expected));

            DecodePixels(new ReadOnlySpan<Byte>(raw, 0, written), header, palette, trns, frame, progress, pool);
        }
        finally
        {
            if (customPool != null)
                customPool.Return(raw);
            else
                PngShared.ReturnLarge(raw);
        }

        return frame;
    }

    /// <summary>读取 PNG 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!PngShared.HasSignature(data)) return false;

        var header = default(PngHeader);
        var dpiX = 0d;
        var dpiY = 0d;

        var offset = PngShared.Signature.Length;
        while (PngShared.TryReadChunk(data, ref offset, out var type, out var payload))
        {
            if (type == "IHDR")
            {
                header = ParseHeader(payload);
                if (header.Width <= 0 || header.Height <= 0) return false;
            }
            else if (type == "pHYs" && payload.Length >= 9 && payload[8] == 1)
            {
                dpiX = PngShared.ReadInt32BE(payload, 0) * 0.0254;
                dpiY = PngShared.ReadInt32BE(payload, 4) * 0.0254;
            }
            else if (type == "IEND")
            {
                break;
            }
        }

        if (header.Width <= 0 || header.Height <= 0) return false;

        info = new ImageFileInfo(header.Width, header.Height, "PNG", 1, header.BitDepth, 1, dpiX, dpiY);
        return true;
    }

    /// <summary>读取 PNG 元数据</summary>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> span, out ImageMetadata metadata)
    {
        metadata = null;
        if (!PngShared.HasSignature(span)) return false;

        var data = span.ToArray();
        var result = new ImageMetadata();
        var offset = PngShared.Signature.Length;

        while (PngShared.TryReadChunk(data, ref offset, out var type, out var payload))
        {
            switch (type)
            {
                case "pHYs":
                    if (payload.Length >= 9 && payload[8] == 1)
                    {
                        result.DpiX = PngShared.ReadInt32BE(payload, 0) * 0.0254;
                        result.DpiY = PngShared.ReadInt32BE(payload, 4) * 0.0254;
                    }
                    break;

                case "iCCP":
                    ParseIccp(payload, result);
                    break;

                case "tEXt":
                    ParseText(payload, result);
                    break;

                case "zTXt":
                    ParseCompressedText(payload, result);
                    break;

                case "iTXt":
                    ParseInternationalText(payload, result);
                    break;

                case "eXIf":
                    result.Exif = payload;
                    break;
            }

            if (type == "IEND") break;
        }

        metadata = result;
        return true;
    }

    private static void ParseIccp(Byte[] payload, ImageMetadata metadata)
    {
        var separator = Array.IndexOf(payload, (Byte)0);
        if (separator < 0 || separator + 2 > payload.Length) return;
        if (payload[separator + 1] != 0) return;

        try
        {
            metadata.IccProfile = PngShared.DecompressZlib(new ReadOnlySpan<Byte>(payload, separator + 2, payload.Length - separator - 2), 0);
        }
        catch
        {
            // 损坏的 ICC 块不影响其他元数据
        }
    }

    private static void ParseText(Byte[] payload, ImageMetadata metadata)
    {
        var separator = Array.IndexOf(payload, (Byte)0);
        if (separator < 0 || separator + 1 > payload.Length) return;

        var keyword = Encoding.ASCII.GetString(payload, 0, separator);
        var text = Encoding.UTF8.GetString(payload, separator + 1, payload.Length - separator - 1);
        metadata.Text[keyword] = text;
    }

    private static void ParseCompressedText(Byte[] payload, ImageMetadata metadata)
    {
        var separator = Array.IndexOf(payload, (Byte)0);
        if (separator < 0 || separator + 2 > payload.Length) return;
        if (payload[separator + 1] != 0) return;

        try
        {
            var text = PngShared.DecompressZlib(new ReadOnlySpan<Byte>(payload, separator + 2, payload.Length - separator - 2), 0);
            metadata.Text[Encoding.ASCII.GetString(payload, 0, separator)] = Encoding.UTF8.GetString(text);
        }
        catch
        {
            // 损坏的文本块不影响其他元数据
        }
    }

    private static void ParseInternationalText(Byte[] payload, ImageMetadata metadata)
    {
        var first = Array.IndexOf(payload, (Byte)0);
        if (first < 0 || first + 3 > payload.Length) return;

        var keyword = Encoding.ASCII.GetString(payload, 0, first);
        var compressed = payload[first + 1] != 0;
        if (payload[first + 2] != 0) return;

        var position = first + 3;
        var languageEnd = Array.IndexOf(payload, (Byte)0, position);
        if (languageEnd < 0) return;
        position = languageEnd + 1;

        var translatedEnd = Array.IndexOf(payload, (Byte)0, position);
        if (translatedEnd < 0) return;
        position = translatedEnd + 1;

        try
        {
            var bytes = new ReadOnlySpan<Byte>(payload, position, payload.Length - position);
            var text = compressed ? PngShared.DecompressZlib(bytes, 0) : bytes.ToArray();
            if (keyword == "XML:com.adobe.xmp")
                metadata.Xmp = text;
            else
                metadata.Text[keyword] = Encoding.UTF8.GetString(text);
        }
        catch
        {
            // 损坏的文本块不影响其他元数据
        }
    }

    private static PngHeader ParseHeader(ReadOnlySpan<Byte> payload)
    {
        if (payload.Length < 13) throw new InvalidDataException("The PNG IHDR chunk is truncated.");

        var header = new PngHeader
        {
            Width = PngShared.ReadInt32BE(payload, 0),
            Height = PngShared.ReadInt32BE(payload, 4),
            BitDepth = payload[8],
            ColorType = payload[9],
            Compression = payload[10],
            Filter = payload[11],
            Interlace = payload[12],
        };

        if (header.Width <= 0 || header.Height <= 0) throw new InvalidDataException("The PNG dimensions are invalid.");
        if ((Int64)header.Width * header.Height * 4 > Int32.MaxValue) throw new InvalidDataException("The PNG image is too large.");
        if (header.Compression != 0) throw new InvalidDataException("Unsupported PNG compression method.");
        if (header.Filter != 0) throw new InvalidDataException("Unsupported PNG filter method.");
        if (header.Interlace is not (0 or 1)) throw new InvalidDataException("Unsupported PNG interlace method.");

        var valid = header.ColorType switch
        {
            0 => header.BitDepth is 1 or 2 or 4 or 8 or 16,
            2 => header.BitDepth is 8 or 16,
            3 => header.BitDepth is 1 or 2 or 4 or 8,
            4 => header.BitDepth is 8 or 16,
            6 => header.BitDepth is 8 or 16,
            _ => false,
        };
        if (!valid) throw new InvalidDataException("Invalid PNG bit depth or color type.");

        return header;
    }

    private static ImageFrame CreateFrame(PngHeader header, Byte[] trns, PixelFormat? target)
    {
        var hasTrns = trns != null && header.ColorType switch
        {
            0 => trns.Length >= 2,
            2 => trns.Length >= 6,
            3 => HasNonOpaque(trns),
            _ => false,
        };

        if (!hasTrns && header.BitDepth == 16)
        {
            if (target == PixelFormat.Gray16 && header.ColorType == 0) return new ImageFrame(header.Width, header.Height, PixelFormat.Gray16);
            if (target == PixelFormat.Rgb48 && header.ColorType == 2) return new ImageFrame(header.Width, header.Height, PixelFormat.Rgb48);
            if (target == PixelFormat.Rgba64 && header.ColorType is 0 or 2 or 4 or 6) return new ImageFrame(header.Width, header.Height, PixelFormat.Rgba64);
        }

        var format = header.ColorType switch
        {
            0 => hasTrns ? PixelFormat.Rgba32 : PixelFormat.Gray8,
            2 => hasTrns ? PixelFormat.Rgba32 : PixelFormat.Rgb24,
            3 => hasTrns ? PixelFormat.Rgba32 : PixelFormat.Rgb24,
            _ => PixelFormat.Rgba32,
        };

        return new ImageFrame(header.Width, header.Height, format);
    }

    private static Boolean HasNonOpaque(Byte[] trns)
    {
        for (var i = 0; i < trns.Length; i++)
        {
            if (trns[i] != 255) return true;
        }

        return false;
    }

    private static Int32 ComputeExpectedSize(PngHeader header)
    {
        var channels = GetChannels(header.ColorType);
        var total = 0L;
        foreach (var pass in GetPasses(header))
        {
            if (pass.Width <= 0 || pass.Height <= 0) continue;

            var rowBytes = (pass.Width * channels * header.BitDepth + 7) / 8;
            total += (Int64)(rowBytes + 1) * pass.Height;
        }

        if (total > Int32.MaxValue) throw new InvalidDataException("The PNG image is too large.");

        return (Int32)total;
    }

    private static void DecodePixels(ReadOnlySpan<Byte> raw, PngHeader header, Byte[] palette, Byte[] trns, ImageFrame frame, IProgress<ImageProgress> progress, ArrayPool<Byte> pool)
    {
        pool ??= ArrayPool<Byte>.Shared;

        // 非隔行 8 位整字节格式：直接反滤波到目标帧，省掉行缓冲与第二次整行拷贝
        if (TryDecodeDirect(raw, header, trns, frame, progress, pool)) return;

        var channels = GetChannels(header.ColorType);
        var position = 0;
        var totalRows = 0;
        foreach (var item in GetPasses(header)) if (item.Width > 0 && item.Height > 0) totalRows += item.Height;
        var doneRows = 0;

        foreach (var pass in GetPasses(header))
        {
            if (pass.Width <= 0 || pass.Height <= 0) continue;

            var rowBytes = (pass.Width * channels * header.BitDepth + 7) / 8;
            var bpp = Math.Max(1, (channels * header.BitDepth + 7) / 8);
            var prior = pool.Rent(rowBytes);
            var row = pool.Rent(rowBytes);
            try
            {
                var rowSpan = row.AsSpan(0, rowBytes);
                var priorSpan = prior.AsSpan(0, rowBytes);
                // 池化数组可能带旧数据，首行的“上一行”必须全零
                priorSpan.Clear();

                for (var py = 0; py < pass.Height; py++)
                {
                    if (position >= raw.Length) throw new InvalidDataException("The PNG pixel stream is truncated.");
                    var filter = raw[position++];
                    if (position + rowBytes > raw.Length) throw new InvalidDataException("The PNG pixel stream is truncated.");

                    raw.Slice(position, rowBytes).CopyTo(rowSpan);
                    position += rowBytes;

                    Unfilter(filter, rowSpan, priorSpan, bpp);
                    WriteRow(frame, header, palette, trns, rowSpan, pass, py);

                    var temp = rowSpan;
                    rowSpan = priorSpan;
                    priorSpan = temp;

                    progress?.Report(new ImageProgress(++doneRows, totalRows, "decode"));
                }
            }
            finally
            {
                pool.Return(row);
                pool.Return(prior);
            }
        }
    }

    /// <summary>非隔行 8 位灰度/RGB/RGBA 直接反滤波到目标帧</summary>
    private static Boolean TryDecodeDirect(ReadOnlySpan<Byte> raw, PngHeader header, Byte[] trns, ImageFrame frame, IProgress<ImageProgress> progress, ArrayPool<Byte> pool)
    {
        if (header.Interlace != 0 || header.BitDepth != 8 || trns != null) return false;

        var colorType = header.ColorType;
        if (colorType == 0 && frame.Format != PixelFormat.Gray8) return false;
        else if (colorType == 2 && frame.Format != PixelFormat.Rgb24) return false;
        else if (colorType == 6 && frame.Format != PixelFormat.Rgba32) return false;
        else if (colorType is not (0 or 2 or 6)) return false;

        var channels = GetChannels(colorType);
        var rowBytes = frame.Width * channels;
        var height = frame.Height;
        if ((Int64)(rowBytes + 1) * height > raw.Length) throw new InvalidDataException("The PNG pixel stream is truncated.");

        var first = pool.Rent(rowBytes);
        first.AsSpan(0, rowBytes).Clear();
        try
        {
            var position = 0;
            for (var y = 0; y < height; y++)
            {
                var filter = raw[position++];
                var row = frame.GetRowSpan(y);
                raw.Slice(position, rowBytes).CopyTo(row);
                position += rowBytes;

                var above = y > 0 ? frame.GetRowSpan(y - 1) : new ReadOnlySpan<Byte>(first, 0, rowBytes);
                Unfilter(filter, row, above, channels);
                progress?.Report(new ImageProgress(y + 1, height, "decode"));
            }
        }
        finally
        {
            pool.Return(first);
        }

        return true;
    }

    private static void Unfilter(Int32 filter, Span<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        switch (filter)
        {
            case 0:
                break;

            case 1:
            {
                // 前 bpp 字节的左侧视为 0，单独处理后主循环不再逐字节判断
                var start = Math.Min(bpp, row.Length);
                for (var i = start; i < row.Length; i++) row[i] += row[i - bpp];
                break;
            }

            case 2:
                AddPrior(row, prior);
                break;

            case 3:
            {
                var start = Math.Min(bpp, row.Length);
                for (var i = 0; i < start; i++) row[i] += (Byte)(prior[i] >> 1);
                for (var i = start; i < row.Length; i++) row[i] += (Byte)((row[i - bpp] + prior[i]) >> 1);
                break;
            }

            case 4:
            {
#if NET8_0_OR_GREATER
                if (TryUnfilterPaethVector(row, prior, bpp)) break;
#endif
                var start = Math.Min(bpp, row.Length);
                for (var i = 0; i < start; i++) row[i] += prior[i];
                for (var i = start; i < row.Length; i++)
                {
                    row[i] += PngShared.Paeth(row[i - bpp], prior[i], prior[i - bpp]);
                }
                break;
            }

            default:
                throw new InvalidDataException($"Unsupported PNG filter type {filter}.");
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Paeth 反滤波逐像素向量化：同一像素的 3~4 个通道并行计算</summary>
    private static unsafe Boolean TryUnfilterPaethVector(Span<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        if (bpp is not (3 or 4) || !Vector128.IsHardwareAccelerated) return false;

        var length = row.Length;
        if (length < 16) return false;

        var head = Math.Min(bpp, length);
        for (var i = 0; i < head; i++) row[i] += prior[i];

        var mask = Vector128.Create((Int16)0xFF);
        Span<Byte> tmp = stackalloc Byte[16];
        var limit = length - 8;
        var i0 = bpp;
        for (; i0 <= limit; i0 += bpp)
        {
            var a = LoadByteQuad(row, i0 - bpp);
            var b = LoadByteQuad(prior, i0);
            var c = LoadByteQuad(prior, i0 - bpp);
            var d = LoadByteQuad(row, i0);

            var p = a + b - c;
            var pa = Vector128.Abs(p - a);
            var pb = Vector128.Abs(p - b);
            var pc = Vector128.Abs(p - c);
            var smallest = Vector128.Min(pa, Vector128.Min(pb, pc));
            var nearest = Vector128.ConditionalSelect(Vector128.Equals(pa, smallest), a,
                Vector128.ConditionalSelect(Vector128.Equals(pb, smallest), b, c));
            var value = Vector128.BitwiseAnd(d + nearest, mask);

            // PNG 滤波按 256 取模；值已掩到 0~255，无符号 Narrow 精确截断
            Vector128.Narrow(value.AsUInt16(), Vector128<UInt16>.Zero).CopyTo(tmp);
            if (bpp == 4)
                Unsafe.WriteUnaligned(ref row[i0], Unsafe.ReadUnaligned<UInt32>(ref tmp[0]));
            else
            {
                row[i0] = tmp[0];
                row[i0 + 1] = tmp[1];
                row[i0 + 2] = tmp[2];
            }
        }

        for (; i0 < length; i0++) row[i0] += PngShared.Paeth(row[i0 - bpp], prior[i0], prior[i0 - bpp]);

        return true;
    }

    /// <summary>把连续 8 个字节装进 8 个 Int16 通道（每字节一个通道）</summary>
    private static Vector128<Int16> LoadByteQuad(ReadOnlySpan<Byte> data, Int32 offset)
    {
        var value = Unsafe.ReadUnaligned<UInt64>(ref MemoryMarshal.GetReference(data.Slice(offset)));
        var bytes = Vector128.Create(value, 0UL).AsByte();
        var words = Vector128.Widen(bytes).Lower;

        return words.AsInt16();
    }
#endif

    /// <summary>Up 滤波逐字节相加，按 8 字节做无进位拆分的并行加法</summary>
    private static void AddPrior(Span<Byte> row, ReadOnlySpan<Byte> prior)
    {
        const UInt64 Low = 0x7F7F7F7F7F7F7F7FUL;
        const UInt64 High = 0x8080808080808080UL;

        var count = row.Length & ~7;
        var i = 0;
        if (count > 0)
        {
            var target = MemoryMarshal.Cast<Byte, UInt64>(row.Slice(0, count));
            var source = MemoryMarshal.Cast<Byte, UInt64>(prior.Slice(0, count));
            for (var k = 0; k < target.Length; k++)
            {
                var left = target[k];
                var right = source[k];
                target[k] = ((left & Low) + (right & Low)) ^ ((left ^ right) & High);
            }

            i = count;
        }

        for (; i < row.Length; i++) row[i] += prior[i];
    }

    private static void WriteRow(ImageFrame frame, PngHeader header, Byte[] palette, Byte[] trns, ReadOnlySpan<Byte> row, PngPass pass, Int32 py)
    {
        var bitDepth = header.BitDepth;
        var stride = frame.Stride;
        var pixels = frame.GetPixelSpan();
        var y = pass.Y0 + py * pass.Dy;

        if (bitDepth == 16 && frame.Format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64)
        {
            WriteRow16(frame, header, row, pass, y);
            return;
        }

        // 非隔行 8 位常见格式直接整行拷贝
        if (header.Interlace == 0 && bitDepth == 8 && pass.Dx == 1)
        {
            if (header.ColorType == 0 && frame.Format == PixelFormat.Gray8)
            {
                row.CopyTo(pixels.Slice(y * stride, row.Length));
                return;
            }
            if (header.ColorType == 2 && frame.Format == PixelFormat.Rgb24)
            {
                row.CopyTo(pixels.Slice(y * stride, row.Length));
                return;
            }
            if (header.ColorType == 6 && frame.Format == PixelFormat.Rgba32)
            {
                row.CopyTo(pixels.Slice(y * stride, row.Length));
                return;
            }
        }

        for (var px = 0; px < pass.Width; px++)
        {
            var x = pass.X0 + px * pass.Dx;

            switch (header.ColorType)
            {
                case 0:
                {
                    var gray = ReadSample(row, px, bitDepth);
                    var value = ScaleTo8(gray, bitDepth);
                    if (frame.Format == PixelFormat.Gray8)
                    {
                        pixels[y * stride + x] = value;
                    }
                    else
                    {
                        var transparent = trns != null && trns.Length >= 2 ? (trns[0] << 8) | trns[1] : -1;
                        var alpha = gray == transparent ? (Byte)0 : (Byte)255;
                        var offset = y * stride + x * 4;
                        pixels[offset] = value;
                        pixels[offset + 1] = value;
                        pixels[offset + 2] = value;
                        pixels[offset + 3] = alpha;
                    }
                    break;
                }

                case 2:
                {
                    var r = ReadSample(row, px * 3, bitDepth);
                    var g = ReadSample(row, px * 3 + 1, bitDepth);
                    var b = ReadSample(row, px * 3 + 2, bitDepth);
                    var rr = ScaleTo8(r, bitDepth);
                    var gg = ScaleTo8(g, bitDepth);
                    var bb = ScaleTo8(b, bitDepth);
                    if (frame.Format == PixelFormat.Rgb24)
                    {
                        var offset = y * stride + x * 3;
                        pixels[offset] = rr;
                        pixels[offset + 1] = gg;
                        pixels[offset + 2] = bb;
                    }
                    else
                    {
                        var transparent = trns != null && trns.Length >= 6;
                        var tr = transparent ? (trns[0] << 8) | trns[1] : -1;
                        var tg = transparent ? (trns[2] << 8) | trns[3] : -1;
                        var tb = transparent ? (trns[4] << 8) | trns[5] : -1;
                        var alpha = transparent && r == tr && g == tg && b == tb ? (Byte)0 : (Byte)255;
                        var offset = y * stride + x * 4;
                        pixels[offset] = rr;
                        pixels[offset + 1] = gg;
                        pixels[offset + 2] = bb;
                        pixels[offset + 3] = alpha;
                    }
                    break;
                }

                case 3:
                {
                    var index = ReadSample(row, px, bitDepth);
                    var paletteOffset = index * 3;
                    if (paletteOffset + 2 >= palette.Length) throw new InvalidDataException("The PNG palette index is out of range.");

                    var r = palette[paletteOffset];
                    var g = palette[paletteOffset + 1];
                    var b = palette[paletteOffset + 2];
                    if (frame.Format == PixelFormat.Rgb24)
                    {
                        var offset = y * stride + x * 3;
                        pixels[offset] = r;
                        pixels[offset + 1] = g;
                        pixels[offset + 2] = b;
                    }
                    else
                    {
                        var alpha = trns != null && index < trns.Length ? trns[index] : (Byte)255;
                        var offset = y * stride + x * 4;
                        pixels[offset] = r;
                        pixels[offset + 1] = g;
                        pixels[offset + 2] = b;
                        pixels[offset + 3] = alpha;
                    }
                    break;
                }

                case 4:
                {
                    var gray = ScaleTo8(ReadSample(row, px * 2, bitDepth), bitDepth);
                    var alpha = ScaleTo8(ReadSample(row, px * 2 + 1, bitDepth), bitDepth);
                    var offset = y * stride + x * 4;
                    pixels[offset] = gray;
                    pixels[offset + 1] = gray;
                    pixels[offset + 2] = gray;
                    pixels[offset + 3] = alpha;
                    break;
                }

                case 6:
                {
                    var offset = y * stride + x * 4;
                    pixels[offset] = ScaleTo8(ReadSample(row, px * 4, bitDepth), bitDepth);
                    pixels[offset + 1] = ScaleTo8(ReadSample(row, px * 4 + 1, bitDepth), bitDepth);
                    pixels[offset + 2] = ScaleTo8(ReadSample(row, px * 4 + 2, bitDepth), bitDepth);
                    pixels[offset + 3] = ScaleTo8(ReadSample(row, px * 4 + 3, bitDepth), bitDepth);
                    break;
                }
            }
        }
    }

    private static void WriteRow16(ImageFrame frame, PngHeader header, ReadOnlySpan<Byte> row, PngPass pass, Int32 y)
    {
        var pixels = frame.GetPixelSpan();
        var stride = frame.Stride;

        for (var px = 0; px < pass.Width; px++)
        {
            var x = pass.X0 + px * pass.Dx;

            switch (header.ColorType)
            {
                case 0 when frame.Format == PixelFormat.Gray16:
                    Write16(pixels, y * stride + x * 2, ReadSample(row, px, 16));
                    break;

                case 0 when frame.Format == PixelFormat.Rgba64:
                    Write16(pixels, y * stride + x * 8, ReadSample(row, px, 16));
                    Write16(pixels, y * stride + x * 8 + 2, ReadSample(row, px, 16));
                    Write16(pixels, y * stride + x * 8 + 4, ReadSample(row, px, 16));
                    Write16(pixels, y * stride + x * 8 + 6, 65535);
                    break;

                case 2 when frame.Format == PixelFormat.Rgb48:
                    Write16(pixels, y * stride + x * 6, ReadSample(row, px * 3, 16));
                    Write16(pixels, y * stride + x * 6 + 2, ReadSample(row, px * 3 + 1, 16));
                    Write16(pixels, y * stride + x * 6 + 4, ReadSample(row, px * 3 + 2, 16));
                    break;

                case 2 when frame.Format == PixelFormat.Rgba64:
                    Write16(pixels, y * stride + x * 8, ReadSample(row, px * 3, 16));
                    Write16(pixels, y * stride + x * 8 + 2, ReadSample(row, px * 3 + 1, 16));
                    Write16(pixels, y * stride + x * 8 + 4, ReadSample(row, px * 3 + 2, 16));
                    Write16(pixels, y * stride + x * 8 + 6, 65535);
                    break;

                case 4 when frame.Format == PixelFormat.Rgba64:
                    var gray = ReadSample(row, px * 2, 16);
                    Write16(pixels, y * stride + x * 8, gray);
                    Write16(pixels, y * stride + x * 8 + 2, gray);
                    Write16(pixels, y * stride + x * 8 + 4, gray);
                    Write16(pixels, y * stride + x * 8 + 6, ReadSample(row, px * 2 + 1, 16));
                    break;

                case 6 when frame.Format == PixelFormat.Rgba64:
                    Write16(pixels, y * stride + x * 8, ReadSample(row, px * 4, 16));
                    Write16(pixels, y * stride + x * 8 + 2, ReadSample(row, px * 4 + 1, 16));
                    Write16(pixels, y * stride + x * 8 + 4, ReadSample(row, px * 4 + 2, 16));
                    Write16(pixels, y * stride + x * 8 + 6, ReadSample(row, px * 4 + 3, 16));
                    break;

                default:
                    throw new InvalidDataException("The PNG color type cannot be decoded to the requested pixel format.");
            }
        }
    }

    private static void Write16(Span<Byte> pixels, Int32 offset, Int32 value)
    {
        pixels[offset] = (Byte)value;
        pixels[offset + 1] = (Byte)(value >> 8);
    }

    private static Int32 ReadSample(ReadOnlySpan<Byte> row, Int32 index, Int32 bitDepth)
    {
        if (bitDepth == 8) return row[index];
        if (bitDepth == 16) return (row[index * 2] << 8) | row[index * 2 + 1];

        var bitIndex = index * bitDepth;
        var byteIndex = bitIndex >> 3;
        var shift = 8 - bitDepth - (bitIndex & 7);
        var mask = (1 << bitDepth) - 1;

        return (row[byteIndex] >> shift) & mask;
    }

    private static Byte ScaleTo8(Int32 value, Int32 bitDepth)
    {
        if (bitDepth == 8) return (Byte)value;
        if (bitDepth == 16) return (Byte)(value >> 8);

        var max = (1 << bitDepth) - 1;
        return (Byte)((value * 255 + max / 2) / max);
    }

    private static Int32 GetChannels(Int32 colorType) => colorType switch
    {
        0 => 1,
        2 => 3,
        3 => 1,
        4 => 2,
        6 => 4,
        _ => throw new InvalidDataException($"Unsupported PNG color type {colorType}."),
    };

    private static PngPass[] GetPasses(PngHeader header)
    {
        if (header.Interlace == 0) return [new PngPass(0, 0, 1, 1, header.Width, header.Height)];

        (Int32 x0, Int32 y0, Int32 dx, Int32 dy)[] spec =
        [
            (0, 0, 8, 8),
            (4, 0, 8, 8),
            (0, 4, 4, 8),
            (2, 0, 4, 4),
            (0, 2, 2, 4),
            (1, 0, 2, 2),
            (0, 1, 1, 2),
        ];

        var passes = new PngPass[spec.Length];
        for (var i = 0; i < spec.Length; i++)
        {
            var (x0, y0, dx, dy) = spec[i];
            var width = header.Width > x0 ? (header.Width - x0 + dx - 1) / dx : 0;
            var height = header.Height > y0 ? (header.Height - y0 + dy - 1) / dy : 0;
            passes[i] = new PngPass(x0, y0, dx, dy, width, height);
        }

        return passes;
    }

    private struct PngHeader
    {
        public Int32 Width;
        public Int32 Height;
        public Int32 BitDepth;
        public Int32 ColorType;
        public Int32 Compression;
        public Int32 Filter;
        public Int32 Interlace;
    }

    private readonly struct PngPass
    {
        public readonly Int32 X0;
        public readonly Int32 Y0;
        public readonly Int32 Dx;
        public readonly Int32 Dy;
        public readonly Int32 Width;
        public readonly Int32 Height;

        public PngPass(Int32 x0, Int32 y0, Int32 dx, Int32 dy, Int32 width, Int32 height)
        {
            X0 = x0;
            Y0 = y0;
            Dx = dx;
            Dy = dy;
            Width = width;
            Height = height;
        }
    }
}


