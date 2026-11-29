using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
#endif

using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Bmp;

/// <summary>BMP 解码器</summary>
/// <remarks>支持 1/4/8/16/24/32 位、BI_RGB/BI_BITFIELDS/BI_ALPHABITFIELDS 与 RLE4/RLE8。</remarks>
internal static class BmpDecoder
{
    /// <summary>解码 BMP 数据</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data) => Decode(data.Span, null, default);

    /// <summary>解码 BMP 数据，可指定目标像素格式以避免二次转换</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? target, Memory<Byte> outputBuffer = default) => Decode(data.Span, target, outputBuffer);

#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static ImageFrame Decode(ReadOnlySpan<Byte> data, PixelFormat? target, Memory<Byte> outputBuffer)
    {
        if (data.Length < 26 || data[0] != 'B' || data[1] != 'M') throw new InvalidDataException("Not a BMP file.");

        var pixelOffset = ReadLE32(data, 10);
        var headerSize = ReadLE32(data, 14);
        if (headerSize < 12 || 14 + headerSize > data.Length) throw new InvalidDataException("The BMP header is invalid.");

        Int32 width;
        Int32 height;
        Int32 bitCount;
        Int32 compression = 0;
        Int32 paletteOffset;
        Int32 paletteEntrySize;
        Int32 paletteCount;
        Int32 maskOffset = 0;
        UInt32 redMask = 0;
        UInt32 greenMask = 0;
        UInt32 blueMask = 0;
        UInt32 alphaMask = 0;

        if (headerSize == 12)
        {
            width = ReadLE16(data, 18);
            height = ReadLE16(data, 20);
            bitCount = ReadLE16(data, 24);
            paletteOffset = 26;
            paletteEntrySize = 3;
            paletteCount = bitCount <= 8 ? 1 << bitCount : 0;
        }
        else
        {
            width = ReadLE32Signed(data, 18);
            height = ReadLE32Signed(data, 22);
            bitCount = ReadLE16(data, 28);
            compression = ReadLE32(data, 30);
            paletteOffset = 14 + headerSize;
            paletteEntrySize = 4;
            paletteCount = bitCount <= 8 ? 1 << bitCount : 0;

            if (compression == 3 || compression == 6)
            {
                maskOffset = paletteOffset;
                if (headerSize >= 52 && 14 + 40 <= data.Length)
                {
                    redMask = ReadLE32U(data, 14 + 40);
                    greenMask = ReadLE32U(data, 14 + 44);
                    blueMask = ReadLE32U(data, 14 + 48);
                    if (headerSize >= 56) alphaMask = ReadLE32U(data, 14 + 52);
                }
                else
                {
                    if (maskOffset + 12 > data.Length) throw new InvalidDataException("The BMP color masks are truncated.");
                    redMask = ReadLE32U(data, maskOffset);
                    greenMask = ReadLE32U(data, maskOffset + 4);
                    blueMask = ReadLE32U(data, maskOffset + 8);
                    maskOffset += 12;
                    if (compression == 6)
                    {
                        if (maskOffset + 4 > data.Length) throw new InvalidDataException("The BMP alpha mask is truncated.");
                        alphaMask = ReadLE32U(data, maskOffset);
                        maskOffset += 4;
                    }
                }
            }
        }

        var topDown = height < 0;
        if (height < 0) height = -height;
        if (width <= 0 || height <= 0) throw new InvalidDataException("The BMP dimensions are invalid.");
        if ((Int64)width * height * 4 > Int32.MaxValue) throw new InvalidDataException("The BMP image is too large.");
        if (bitCount is not (1 or 2 or 4 or 8 or 16 or 24 or 32)) throw new NotSupportedException($"BMP with {bitCount} bits per pixel is not supported.");

        if (compression == 5)
        {
            if (pixelOffset <= 0 || pixelOffset >= data.Length) throw new InvalidDataException("The embedded PNG payload is missing.");

            return PngDecoder.Decode(data.Slice(pixelOffset), target, null, null, outputBuffer);
        }

        var palette = paletteCount > 0 ? ReadPalette(data, paletteOffset, paletteCount, paletteEntrySize) : null;

        if (bitCount == 16 && compression == 0)
        {
            redMask = 0x7C00;
            greenMask = 0x03E0;
            blueMask = 0x001F;
        }
        else if (bitCount == 32 && compression == 0)
        {
            redMask = 0x00FF0000;
            greenMask = 0x0000FF00;
            blueMask = 0x000000FF;
        }

        Byte[] indices = null;
        if (compression is 1 or 2)
        {
            if (bitCount is not (4 or 8)) throw new NotSupportedException("BMP RLE requires 4 or 8 bits per pixel.");
            indices = DecodeRle(data, pixelOffset, width, height, bitCount == 8);
        }

        var hasAlpha = bitCount == 32 && (alphaMask != 0 || compression == 6 || HasAlpha(data, pixelOffset, width, height));
        // 24 位与 32 位可直接写目标 32 位格式，省掉 RGB/灰度中间帧与整图转换
        var direct = target is PixelFormat.Rgba32 or PixelFormat.Bgra32 && bitCount is 24 or 32;
        var format = direct ? target.Value : hasAlpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24;
        var frame = ImageFrame.CreateDecoded(width, height, format, outputBuffer);
        var rowBytes = ((width * bitCount + 31) / 32) * 4;
        var stride = frame.Stride;
        var pixels = frame.GetPixelSpan();

        for (var row = 0; row < height; row++)
        {
            var y = topDown ? row : height - 1 - row;
            var destination = y * stride;

            if (indices != null)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = indices[y * width + x];
                    WritePalette(pixels, destination, x, palette, index);
                }
                continue;
            }

            var source = pixelOffset + row * rowBytes;
            if (source + rowBytes > data.Length) throw new InvalidDataException("The BMP pixel data is truncated.");

            switch (bitCount)
            {
                case 1:
                case 2:
                case 4:
                case 8:
                {
                    var mask = (1 << bitCount) - 1;
                    var pixelsPerByte = 8 / bitCount;
                    for (var x = 0; x < width; x++)
                    {
                        var value = data[source + x / pixelsPerByte];
                        var shift = 8 - bitCount - (x % pixelsPerByte) * bitCount;
                        var index = (value >> shift) & mask;
                        WritePalette(pixels, destination, x, palette, index);
                    }
                    break;
                }

                case 16:
                {
                    for (var x = 0; x < width; x++)
                    {
                        var value = (UInt32)(data[source + x * 2] | data[source + x * 2 + 1] << 8);
                        var r = Extract(value, redMask);
                        var g = Extract(value, greenMask);
                        var b = Extract(value, blueMask);
                        WriteRgb(pixels, destination, x, r, g, b);
                    }
                    break;
                }

                case 24:
                {
                    if (frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32)
                    {
                        // BGR 三字节 → BGRX/RGBA 四字节，SSSE3 一次展开 4 个像素
                        var source24 = data.Slice(source, width * 3);
                        var target24 = pixels.Slice(destination, width * 4);
                        ImageProcessor.ExpandToFourChannels(source24, target24, frame.Format == PixelFormat.Rgba32);
                    }
                    else
                    {
                        for (var x = 0; x < width; x++)
                        {
                            var offset = source + x * 3;
                            WriteRgb(pixels, destination, x, data[offset + 2], data[offset + 1], data[offset]);
                        }
                    }
                    break;
                }

                case 32:
                {
                    var packedTarget = frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32;
                    var dst = packedTarget ? MemoryMarshal.Cast<Byte, UInt32>(pixels.Slice(destination, width * 4)) : default;
                    var rgba = frame.Format == PixelFormat.Rgba32;
                    for (var x = 0; x < width; x++)
                    {
                        var offset = source + x * 4;
                        var value = (UInt32)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24);
                        var r = Extract(value, redMask);
                        var g = Extract(value, greenMask);
                        var b = Extract(value, blueMask);
                        var a = alphaMask != 0 ? Extract(value, alphaMask) : data[offset + 3];
                        if (alphaMask == 0 && !hasAlpha) a = 255;

                        if (packedTarget)
                        {
                            dst[x] = rgba
                                ? (UInt32)r | (UInt32)g << 8 | (UInt32)b << 16 | (UInt32)a << 24
                                : (UInt32)b | (UInt32)g << 8 | (UInt32)r << 16 | (UInt32)a << 24;
                        }
                        else
                        {
                            WriteRgb(pixels, destination, x, r, g, b);
                        }
                    }
                    break;
                }
            }
        }

        return frame;
    }

    /// <summary>读取 BMP 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 26 || span[0] != 'B' || span[1] != 'M') return false;

        var data = span.ToArray();
        var headerSize = ReadLE32(data, 14);
        if (headerSize < 12 || 14 + headerSize > data.Length) return false;

        Int32 width;
        Int32 height;
        Int32 bitCount;
        var dpiX = 0d;
        var dpiY = 0d;

        if (headerSize == 12)
        {
            width = ReadLE16(data, 18);
            height = ReadLE16(data, 20);
            bitCount = ReadLE16(data, 24);
        }
        else
        {
            width = ReadLE32Signed(data, 18);
            height = ReadLE32Signed(data, 22);
            bitCount = ReadLE16(data, 28);
            if (headerSize >= 40 && 14 + 44 <= data.Length)
            {
                dpiX = ReadLE32Signed(data, 38) * 0.0254;
                dpiY = ReadLE32Signed(data, 42) * 0.0254;
            }
        }

        if (height < 0) height = -height;
        if (width <= 0 || height <= 0) return false;

        info = new ImageFileInfo(width, height, "BMP", 1, bitCount, 1, dpiX, dpiY);
        return true;
    }

    /// <summary>读取 BMP 元数据</summary>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> span, out ImageMetadata metadata)
    {
        metadata = null;
        if (!TryReadInfo(span, out var info)) return false;

        metadata = new ImageMetadata
        {
            DpiX = info.DpiX,
            DpiY = info.DpiY,
        };
        return true;
    }

    private static Byte[] ReadPalette(ReadOnlySpan<Byte> data, Int32 offset, Int32 count, Int32 entrySize)
    {
        var palette = new Byte[count * 3];
        var required = offset + count * entrySize;
        if (required > data.Length) throw new InvalidDataException("The BMP palette is truncated.");

        for (var i = 0; i < count; i++)
        {
            var source = offset + i * entrySize;
            palette[i * 3] = data[source + 2];
            palette[i * 3 + 1] = data[source + 1];
            palette[i * 3 + 2] = data[source];
        }

        return palette;
    }

    private static Boolean HasAlpha(ReadOnlySpan<Byte> data, Int32 pixelOffset, Int32 width, Int32 height)
    {
        var rowBytes = width * 4;
        if ((Int64)pixelOffset + (Int64)rowBytes * height > data.Length) return false;

        for (var y = 0; y < height; y++)
        {
            var row = pixelOffset + y * rowBytes;
            for (var x = 0; x < width; x++)
            {
                if (data[row + x * 4 + 3] != 0) return true;
            }
        }

        return false;
    }

    private static Byte[] DecodeRle(ReadOnlySpan<Byte> data, Int32 offset, Int32 width, Int32 height, Boolean eightBit)
    {
        var indices = new Byte[width * height];
        var position = offset;
        var x = 0;
        var y = height - 1;

        while (position + 1 < data.Length && y >= 0)
        {
            var count = data[position++];
            var value = data[position++];

            if (count > 0)
            {
                for (var i = 0; i < count && x < width; i++)
                {
                    indices[y * width + x] = eightBit ? value : (Byte)((i & 1) == 0 ? value >> 4 : value & 0x0F);
                    x++;
                }
                continue;
            }

            if (value == 0)
            {
                x = 0;
                y--;
            }
            else if (value == 1)
            {
                break;
            }
            else if (value == 2)
            {
                if (position + 1 >= data.Length) break;
                x += data[position++];
                y -= data[position++];
            }
            else
            {
                var absolute = value;
                var bytes = eightBit ? absolute : (absolute + 1) / 2;
                if (position + bytes > data.Length) break;

                for (var i = 0; i < absolute && x < width; i++)
                {
                    var index = eightBit ? data[position + i] : (i & 1) == 0 ? data[position + i / 2] >> 4 : data[position + i / 2] & 0x0F;
                    indices[y * width + x] = (Byte)index;
                    x++;
                }

                position += bytes;
                if ((bytes & 1) != 0 && position < data.Length) position++;
            }
        }

        return indices;
    }

    private static void WritePalette(Span<Byte> pixels, Int32 destination, Int32 x, Byte[] palette, Int32 index)
    {
        var offset = index * 3;
        if (palette == null || offset + 2 >= palette.Length) return;

        var target = destination + x * 3;
        pixels[target] = palette[offset];
        pixels[target + 1] = palette[offset + 1];
        pixels[target + 2] = palette[offset + 2];
    }

    private static void WriteRgb(Span<Byte> pixels, Int32 destination, Int32 x, Byte r, Byte g, Byte b)
    {
        var target = destination + x * 3;
        pixels[target] = r;
        pixels[target + 1] = g;
        pixels[target + 2] = b;
    }

    private static Byte Extract(UInt32 value, UInt32 mask)
    {
        if (mask == 0) return 0;

        var shift = 0;
        while (((mask >> shift) & 1) == 0 && shift < 32) shift++;
        var max = mask >> shift;
        var component = (value & mask) >> shift;
        if (max == 0) return 0;

        return (Byte)((component * 255 + max / 2) / max);
    }

    private static Int32 ReadLE16(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8;

    private static Int32 ReadLE32(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;

    private static Int32 ReadLE32Signed(ReadOnlySpan<Byte> data, Int32 offset) => ReadLE32(data, offset);

    private static UInt32 ReadLE32U(ReadOnlySpan<Byte> data, Int32 offset) => (UInt32)ReadLE32(data, offset);
}





