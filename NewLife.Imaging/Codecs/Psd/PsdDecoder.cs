namespace NewLife.Imaging.Psd;

/// <summary>PSD 合并图像解码器</summary>
/// <remarks>只读取合并图像数据；图层、蒙版与图像资源被跳过。支持 8 位 RGB/灰度/CMYK/索引色与未压缩/RLE。</remarks>
internal static class PsdDecoder
{
    #region 头部
    /// <summary>检查数据是否为 PSD/PSB</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>是 PSD 数据时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 26 &&
        data[0] == (Byte)'8' && data[1] == (Byte)'B' && data[2] == (Byte)'P' && data[3] == (Byte)'S' &&
        (ReadUInt16(data, 4) == 1 || ReadUInt16(data, 4) == 2);

    /// <summary>读取文件头信息</summary>
    /// <param name="data">PSD 数据</param>
    /// <param name="info">文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!CanDecode(data)) return false;

        try
        {
            var height = checked((Int32)ReadUInt32(data, 14));
            var width = checked((Int32)ReadUInt32(data, 18));
            var depth = ReadUInt16(data, 22);
            info = new ImageFileInfo(width, height, ReadUInt16(data, 4) == 2 ? "PSB" : "PSD", 1, depth);

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
        {
            return false;
        }
    }
    #endregion

    #region 解码
    /// <summary>解码合并图像</summary>
    /// <param name="data">PSD 数据</param>
    /// <returns>图像帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        var span = data.Span;
        if (!CanDecode(span)) throw new InvalidDataException("Not a PSD file.");

        var channels = ReadUInt16(span, 12);
        var height = checked((Int32)ReadUInt32(span, 14));
        var width = checked((Int32)ReadUInt32(span, 18));
        var depth = ReadUInt16(span, 22);
        var mode = ReadUInt16(span, 24);
        var version = ReadUInt16(span, 4);
        if (width <= 0 || height <= 0) throw new InvalidDataException("Invalid PSD dimensions.");
        if (depth != 8) throw new NotSupportedException($"PSD depth {depth} is not supported; only 8-bit images are supported.");
        if (channels < 1 || channels > 56) throw new InvalidDataException("Invalid PSD channel count.");

        var offset = 26;
        var colorLength = ReadLength(span, ref offset, version);
        if (offset + colorLength > span.Length) throw new InvalidDataException("PSD color mode data is truncated.");
        var colorData = span.Slice(offset, colorLength);
        offset += colorLength;

        var resourceLength = ReadLength(span, ref offset, version);
        if (offset + resourceLength > span.Length) throw new InvalidDataException("PSD image resources are truncated.");
        offset += resourceLength;

        var layerLength = ReadLength(span, ref offset, version);
        if (offset + layerLength > span.Length) throw new InvalidDataException("PSD layer info is truncated.");
        offset += layerLength;

        if (offset + 2 > span.Length) throw new InvalidDataException("PSD image data header is truncated.");
        var compression = ReadUInt16(span, offset);
        offset += 2;

        var planeSize = checked(width * height);
        var planes = new Byte[channels][];
        if (compression == 0)
        {
            for (var c = 0; c < channels; c++)
            {
                if (offset + planeSize > span.Length) throw new InvalidDataException("PSD raw image data is truncated.");
                planes[c] = span.Slice(offset, planeSize).ToArray();
                offset += planeSize;
            }
        }
        else if (compression == 1)
        {
            var rowCount = checked(channels * height);
            var counts = new Int32[rowCount];
            var countSize = version == 2 ? 4 : 2;
            for (var i = 0; i < rowCount; i++)
            {
                if (offset + countSize > span.Length) throw new InvalidDataException("PSD RLE table is truncated.");
                counts[i] = version == 2 ? checked((Int32)ReadUInt32(span, offset)) : ReadUInt16(span, offset);
                offset += countSize;
            }

            for (var c = 0; c < channels; c++)
            {
                var plane = new Byte[planeSize];
                planes[c] = plane;
                for (var y = 0; y < height; y++)
                {
                    var count = counts[c * height + y];
                    if (offset + count > span.Length) throw new InvalidDataException("PSD RLE row is truncated.");

                    var written = PackBitsDecode(span.Slice(offset, count), new Span<Byte>(plane, y * width, width));
                    if (written != width) throw new InvalidDataException("PSD RLE row does not match width.");

                    offset += count;
                }
            }
        }
        else
        {
            throw new NotSupportedException($"PSD compression {compression} is not supported.");
        }

        return ConvertPlanes(planes, colorData, width, height, mode);
    }

    private static ImageFrame ConvertPlanes(Byte[][] planes, ReadOnlySpan<Byte> colorData, Int32 width, Int32 height, Int32 mode)
    {
        var count = width * height;
        switch (mode)
        {
            case 1:
                {
                    var frame = ImageFrame.Create(width, height, PixelFormat.Gray8);
                    planes[0].AsSpan(0, count).CopyTo(frame.GetPixelSpan());

                    return frame;
                }
            case 2:
                {
                    if (colorData.Length < 768) throw new InvalidDataException("PSD indexed palette is missing.");
                    var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
                    var destination = frame.GetPixelSpan();
                    var indices = planes[0];
                    for (var i = 0; i < count; i++)
                    {
                        var offset = indices[i] * 3;
                        destination[i * 3] = colorData[offset];
                        destination[i * 3 + 1] = colorData[offset + 1];
                        destination[i * 3 + 2] = colorData[offset + 2];
                    }

                    return frame;
                }
            case 3:
                {
                    if (planes.Length < 3) throw new InvalidDataException("PSD RGB channels are incomplete.");
                    var hasAlpha = planes.Length >= 4;
                    var frame = ImageFrame.Create(width, height, hasAlpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24);
                    var destination = frame.GetPixelSpan();
                    var red = planes[0];
                    var green = planes[1];
                    var blue = planes[2];
                    if (hasAlpha)
                    {
                        var alpha = planes[3];
                        for (var i = 0; i < count; i++)
                        {
                            destination[i * 4] = red[i];
                            destination[i * 4 + 1] = green[i];
                            destination[i * 4 + 2] = blue[i];
                            destination[i * 4 + 3] = alpha[i];
                        }
                    }
                    else
                    {
                        for (var i = 0; i < count; i++)
                        {
                            destination[i * 3] = red[i];
                            destination[i * 3 + 1] = green[i];
                            destination[i * 3 + 2] = blue[i];
                        }
                    }

                    return frame;
                }
            case 4:
                {
                    if (planes.Length < 4) throw new InvalidDataException("PSD CMYK channels are incomplete.");
                    var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
                    var destination = frame.GetPixelSpan();
                    var cyan = planes[0];
                    var magenta = planes[1];
                    var yellow = planes[2];
                    var black = planes[3];
                    for (var i = 0; i < count; i++)
                    {
                        var k = black[i];
                        destination[i * 3] = (Byte)(255 - Math.Min(255, cyan[i] + k));
                        destination[i * 3 + 1] = (Byte)(255 - Math.Min(255, magenta[i] + k));
                        destination[i * 3 + 2] = (Byte)(255 - Math.Min(255, yellow[i] + k));
                    }

                    return frame;
                }
            default:
                throw new NotSupportedException($"PSD color mode {mode} is not supported.");
        }
    }

    private static Int32 PackBitsDecode(ReadOnlySpan<Byte> source, Span<Byte> destination)
    {
        var sourceIndex = 0;
        var destinationIndex = 0;
        while (sourceIndex < source.Length && destinationIndex < destination.Length)
        {
            var header = (SByte)source[sourceIndex++];
            if (header >= 0)
            {
                var count = header + 1;
                if (sourceIndex + count > source.Length) count = source.Length - sourceIndex;
                if (destinationIndex + count > destination.Length) count = destination.Length - destinationIndex;
                source.Slice(sourceIndex, count).CopyTo(destination.Slice(destinationIndex));
                sourceIndex += count;
                destinationIndex += count;
            }
            else if (header != -128)
            {
                var count = 1 - header;
                if (sourceIndex >= source.Length) break;

                var value = source[sourceIndex++];
                if (destinationIndex + count > destination.Length) count = destination.Length - destinationIndex;
                destination.Slice(destinationIndex, count).Fill(value);
                destinationIndex += count;
            }
        }

        return destinationIndex;
    }
    #endregion

    #region 辅助
    private static Int32 ReadLength(ReadOnlySpan<Byte> data, ref Int32 offset, Int32 version)
    {
        if (version == 2)
        {
            if (offset + 8 > data.Length) throw new InvalidDataException("PSD section length is truncated.");

            var large = ReadUInt64(data, offset);
            offset += 8;
            if (large > Int32.MaxValue) throw new InvalidDataException("PSD section is too large.");

            return (Int32)large;
        }

        if (offset + 4 > data.Length) throw new InvalidDataException("PSD section length is truncated.");

        var value = ReadUInt32(data, offset);
        offset += 4;
        if (value > Int32.MaxValue) throw new InvalidDataException("PSD section is too large.");

        return (Int32)value;
    }

    private static UInt16 ReadUInt16(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 2 > data.Length) throw new InvalidDataException("PSD data is truncated.");

        return (UInt16)(data[offset] << 8 | data[offset + 1]);
    }

    private static UInt32 ReadUInt32(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 4 > data.Length) throw new InvalidDataException("PSD data is truncated.");

        return (UInt32)data[offset] << 24 | (UInt32)data[offset + 1] << 16 | (UInt32)data[offset + 2] << 8 | data[offset + 3];
    }

    private static UInt64 ReadUInt64(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 8 > data.Length) throw new InvalidDataException("PSD data is truncated.");

        return (UInt64)ReadUInt32(data, offset) << 32 | ReadUInt32(data, offset + 4);
    }
    #endregion
}
