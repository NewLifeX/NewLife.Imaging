namespace NewLife.Imaging.Codecs.Tga;

/// <summary>TGA（Truevision Targa）解码器</summary>
/// <remarks>
/// 支持未压缩与 RLE 编码；8 位灰度、8 位调色板、15/16/24/32 位真彩色；上下原点与左右扫描方向。
/// TGA 没有魔数，格式识别依据头部字段组合与数据长度做启发式判断，注册顺序排在其它格式之后。
/// </remarks>
internal static class TgaDecoder
{
    /// <summary>按头部字段判断是否为可解码的 TGA 数据</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>符合 TGA 头部特征时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 18) return false;

        var colorMapType = data[1];
        if (colorMapType > 1) return false;

        var imageType = data[2];
        if (imageType is not (1 or 2 or 3 or 9 or 10 or 11)) return false;

        var width = Read16(data, 12);
        var height = Read16(data, 14);
        if (width <= 0 || height <= 0) return false;

        var depth = data[16];
        var entrySize = data[7];
        var mapLength = Read16(data, 5);
        if (imageType is 1 or 9)
        {
            if (colorMapType != 1 || depth != 8) return false;
            if (mapLength <= 0 || entrySize is not (15 or 16 or 24 or 32)) return false;
        }
        else if (imageType is 2 or 10)
        {
            if (depth is not (15 or 16 or 24 or 32)) return false;
        }
        else if (depth is not (8 or 16)) return false;

        // 头部 + 图像 ID + 调色板必须落在数据内
        var offset = 18 + data[0];
        if (colorMapType == 1) offset += mapLength * ((entrySize + 7) / 8);

        return offset <= data.Length;
    }

    /// <summary>读取 TGA 文件头信息</summary>
    /// <param name="data">TGA 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!CanDecode(data)) return false;

        info = new ImageFileInfo(Read16(data, 12), Read16(data, 14), "TGA", 1, data[16]);

        return true;
    }

    /// <summary>把 TGA 数据解码为图像帧</summary>
    /// <param name="data">TGA 数据</param>
    /// <returns>解码得到的图像帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        if (!CanDecode(span)) throw new InvalidDataException("The TGA header is invalid.");

        var idLength = span[0];
        var colorMapType = span[1];
        var imageType = span[2];
        var mapFirst = Read16(span, 3);
        var mapLength = Read16(span, 5);
        var mapEntrySize = span[7];
        var width = Read16(span, 12);
        var height = Read16(span, 14);
        var depth = span[16];
        var descriptor = span[17];

        var rle = imageType is 9 or 10 or 11;
        var baseType = imageType is 3 or 11 ? 3 : imageType is 1 or 9 ? 1 : 2;
        var offset = 18 + idLength;

        var palette = colorMapType == 1 && mapLength > 0 ? ReadPalette(span, ref offset, mapFirst, mapLength, mapEntrySize) : null;

        var total = width * height;
        var pixels = new UInt32[total];
        var index = 0;
        if (rle)
        {
            while (index < total)
            {
                if (offset >= span.Length) throw new InvalidDataException("The TGA pixel data is truncated.");

                var packet = span[offset++];
                var count = (packet & 0x7F) + 1;
                if (index + count > total) throw new InvalidDataException("The TGA RLE packet exceeds the image size.");

                if ((packet & 0x80) != 0)
                {
                    var value = ReadPixel(span, ref offset, depth, baseType, palette, descriptor);
                    for (var i = 0; i < count; i++) pixels[index++] = value;
                }
                else
                {
                    for (var i = 0; i < count; i++) pixels[index++] = ReadPixel(span, ref offset, depth, baseType, palette, descriptor);
                }
            }
        }
        else
        {
            for (var i = 0; i < total; i++) pixels[i] = ReadPixel(span, ref offset, depth, baseType, palette, descriptor);
        }

        var alphaBits = descriptor & 0x0F;
        var hasAlpha = baseType == 1 && mapEntrySize == 32
            || baseType == 2 && (depth == 32 || (depth is 15 or 16 && alphaBits > 0))
            || baseType == 3 && depth == 16;
        var format = baseType == 3 && depth == 8 ? PixelFormat.Gray8 : hasAlpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24;
        var frame = new ImageFrame(width, height, format);
        var target = frame.GetPixelSpan();
        var bytesPerPixel = format.GetBytesPerPixel();
        var top = (descriptor & 0x20) != 0;
        var right = (descriptor & 0x10) != 0;

        for (var y = 0; y < height; y++)
        {
            var sourceRow = top ? y : height - 1 - y;
            for (var x = 0; x < width; x++)
            {
                var value = pixels[sourceRow * width + (right ? width - 1 - x : x)];
                var d = (y * width + x) * bytesPerPixel;
                if (bytesPerPixel == 1)
                {
                    target[d] = (Byte)value;
                    continue;
                }

                target[d] = (Byte)value;
                target[d + 1] = (Byte)(value >> 8);
                target[d + 2] = (Byte)(value >> 16);
                if (bytesPerPixel == 4) target[d + 3] = (Byte)(value >> 24);
            }
        }

        return frame;
    }

    private static UInt32[] ReadPalette(ReadOnlySpan<Byte> data, ref Int32 offset, Int32 first, Int32 count, Int32 entrySize)
    {
        var bytes = (entrySize + 7) / 8;
        var palette = new UInt32[first + count];
        for (var i = 0; i < count; i++)
        {
            if (offset + bytes > data.Length) throw new InvalidDataException("The TGA color map is truncated.");

            palette[first + i] = entrySize switch
            {
                15 or 16 => From555(Read16(data, offset), entrySize == 16),
                24 => Pack(data[offset + 2], data[offset + 1], data[offset], 255),
                32 => Pack(data[offset + 2], data[offset + 1], data[offset], data[offset + 3]),
                _ => 0u,
            };
            offset += bytes;
        }

        return palette;
    }

    private static UInt32 ReadPixel(ReadOnlySpan<Byte> data, ref Int32 offset, Int32 depth, Int32 baseType, UInt32[] palette, Int32 descriptor)
    {
        if (baseType == 1)
        {
            if (offset >= data.Length) throw new InvalidDataException("The TGA pixel data is truncated.");
            var value = data[offset++];
            if (palette == null || value >= palette.Length) throw new InvalidDataException("The TGA palette index is out of range.");

            return palette[value];
        }

        var bytes = (depth + 7) / 8;
        if (offset + bytes > data.Length) throw new InvalidDataException("The TGA pixel data is truncated.");

        if (baseType == 3)
        {
            if (depth == 8)
            {
                var gray = data[offset++];

                return Pack(gray, gray, gray, 255);
            }

            var level = data[offset];
            var alpha = data[offset + 1];
            offset += 2;

            return Pack(level, level, level, alpha);
        }

        switch (depth)
        {
            case 15:
            case 16:
                var value = Read16(data, offset);
                offset += 2;

                return From555(value, depth == 16 && (descriptor & 0x0F) > 0);
            case 24:
                var b24 = data[offset];
                var g24 = data[offset + 1];
                var r24 = data[offset + 2];
                offset += 3;

                return Pack(r24, g24, b24, 255);
            default:
                var b32 = data[offset];
                var g32 = data[offset + 1];
                var r32 = data[offset + 2];
                var a32 = data[offset + 3];
                offset += 4;

                return Pack(r32, g32, b32, a32);
        }
    }

    private static UInt32 From555(Int32 value, Boolean alphaBit)
    {
        var r = (Byte)(((value >> 10) & 0x1F) << 3);
        var g = (Byte)(((value >> 5) & 0x1F) << 3);
        var b = (Byte)((value & 0x1F) << 3);
        var a = alphaBit ? ((value & 0x8000) != 0 ? (Byte)255 : (Byte)0) : (Byte)255;

        return Pack(r, g, b, a);
    }

    private static UInt32 Pack(Byte r, Byte g, Byte b, Byte a) => (UInt32)r | (UInt32)g << 8 | (UInt32)b << 16 | (UInt32)a << 24;

    private static Int32 Read16(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8;
}
