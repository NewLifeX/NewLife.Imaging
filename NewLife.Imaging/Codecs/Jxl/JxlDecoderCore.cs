namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 纯托管解码器（模块化无损）</summary>
/// <remarks>
/// 覆盖模块化无损码流：签名与尺寸头、图像元数据、变换数据段、帧头、TOC、全局段（MA 树与直方图）、
/// 组 token 流以及全部模块化变换（RCT、调色板、Squeeze）与多组/局部树。
/// VarDCT、浮点样本、动画、裁剪与混合等组合会抛 <see cref="NotSupportedException"/>，由 <see cref="JxlDecoder"/> 回退系统 libjxl。
/// </remarks>
internal static class JxlDecoderCore
{
    /// <summary>解码 JPEG XL 码流</summary>
    /// <param name="data">码流字节（裸码流或 JXL 容器）</param>
    /// <param name="maxPixels">允许的最大像素数；0 表示用 <see cref="ImageDecodeLimits.DefaultMaxPixels"/></param>
    /// <returns>图像帧</returns>
    public static ImageFrame Decode(ReadOnlySpan<Byte> data, Int64 maxPixels = 0)
    {
        var bytes = ExtractCodestream(data);
        var reader = new JxlBitReader(bytes);

        if (reader.ReadBits(16) != 0x0AFF) throw new InvalidDataException("不是 JPEG XL 码流。");

        // 在分配 metadata/transform 等对象前先拒绝声明巨图，避免损坏输入放大内存
        var probe = new JxlBitReader(bytes, reader.Position);
        if (JxlSizeHeader.TryRead(probe, out var earlyWidth, out var earlyHeight) && earlyWidth > 0 && earlyHeight > 0)
            ImageDecodeLimits.EnsurePixels(earlyWidth, earlyHeight, maxPixels, "JPEG XL");

        if (!JxlSizeHeader.TryRead(reader, out var width, out var height) || width <= 0 || height <= 0)
            throw new InvalidDataException("JPEG XL 尺寸头解析失败。");

        // 分配任何像素缓冲之前先挡住「头部声明的巨图」，损坏码流常把尺寸位改成天文数字
        ImageDecodeLimits.EnsurePixels(width, height, maxPixels, "JPEG XL");

        var metadata = new JxlImageMetadata();
        if (!JxlImageMetadata.TryRead(reader, metadata))
            throw new NotSupportedException("JPEG XL 图像元数据包含尚未支持的字段。");

        if (metadata.XybEncoded) throw new NotSupportedException("JPEG XL XYB 色彩空间尚未支持。");
        if (metadata.FloatingPoint) throw new NotSupportedException("JPEG XL 浮点样本尚未支持。");
        if (metadata.BitsPerSample is not (8 or 16)) throw new NotSupportedException("JPEG XL 仅支持 8/16 位样本。");
        if (metadata.Orientation != 1) throw new NotSupportedException("JPEG XL 旋转/镜像方向尚未支持。");

        var alpha = 0;
        foreach (var extra in metadata.ExtraChannels)
        {
            if (extra.Type != 0) throw new NotSupportedException("JPEG XL 非 Alpha 附加通道尚未支持。");
            if (extra.DimShift != 0) throw new NotSupportedException("JPEG XL 附加通道降采样尚未支持。");
            if (extra.FloatingPoint) throw new NotSupportedException("JPEG XL 浮点附加通道尚未支持。");

            alpha++;
        }
        if (alpha > 1) throw new NotSupportedException("JPEG XL 多个 Alpha 通道尚未支持。");

        JxlTransformData.Read(reader, metadata.XybEncoded);

        Align(reader);

        var header = JxlFrameHeaderReader.Read(reader, metadata);

        var gray = metadata.ColorEncoding.ColorSpace == 1;
        var colorChannels = gray ? 1 : 3;
        var channels = colorChannels + alpha;

        ImageDecodeLimits.EnsureSamples(width, height, channels, "JPEG XL");

        var groupDim = header.GroupDim;
        var xGroups = (width + groupDim - 1) / groupDim;
        var yGroups = (height + groupDim - 1) / groupDim;
        var groupCount = xGroups * yGroups;
        var single = groupCount == 1;

        if (reader.ReadBit()) throw new NotSupportedException("JPEG XL TOC 段排序（permutation）尚未支持。");
        Align(reader);

        var xDcGroups = ((width + 7) / 8 + groupDim - 1) / groupDim;
        var yDcGroups = ((height + 7) / 8 + groupDim - 1) / groupDim;
        var dcGroupCount = xDcGroups * yDcGroups;

        var sizes = new Int32[single ? 1 : 1 + dcGroupCount + 1 + groupCount];
        for (var i = 0; i < sizes.Length; i++) sizes[i] = ReadTocSize(reader);
        Align(reader);

        var image = JxlModularImage.Create(width, height, channels);
        image.BitDepth = metadata.BitsPerSample;

        // 全局段：MA 树 + 直方图 + 组头（单段时还含全部通道 token）
        var offset = reader.Position / 8;
        var globalReader = new JxlBitReader(bytes, offset * 8);
        offset += sizes[0];

        var decoder = JxlModularDecoder.DecodeGlobal(globalReader, width, height, metadata.BitsPerSample, groupDim, channels);

        if (single)
        {
            decoder.Finish();
            image = decoder.Image;
        }
        else
        {
            // 模块化码流里 DC 组与 AC 全局段为空，直接跳过
            var skip = 1 + dcGroupCount + 1;
            for (var i = 1; i < skip; i++) offset += sizes[i];

            // 分组编号按 libjxl 的 ModularStreamId：1 + 3 * DC 组数 + 量化表数(17) + 组序号
            var baseId = 1 + 3 * dcGroupCount + 17;
            for (var g = 0; g < groupCount; g++)
            {
                var sectionReader = new JxlBitReader(bytes, offset * 8);
                offset += sizes[skip + g];

                var x0 = g % xGroups * groupDim;
                var y0 = g / xGroups * groupDim;
                decoder.DecodeGroup(sectionReader, x0, y0, Math.Min(groupDim, width - x0), Math.Min(groupDim, height - y0), baseId + g);
            }

            decoder.Finish();
            image = decoder.Image;
        }

        return BuildFrame(image, width, height, gray, alpha > 0, metadata.BitsPerSample, colorChannels);
    }

    private static Int32 ReadTocSize(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => (Int32)reader.ReadBits(10),
        1 => (Int32)reader.ReadBits(14) + 1024,
        2 => (Int32)reader.ReadBits(22) + 17408,
        _ => (Int32)reader.ReadBits(30) + 4211712,
    };

    private static void Align(JxlBitReader reader)
    {
        var padding = (8 - (reader.Position & 7)) & 7;
        if (padding > 0) reader.ReadBits(padding);
    }

    private static ImageFrame BuildFrame(JxlModularImage image, Int32 width, Int32 height, Boolean gray, Boolean alpha, Int32 bits, Int32 colorChannels)
    {        var format = (gray, alpha, bits) switch
        {
            (true, false, 8) => PixelFormat.Gray8,
            (true, false, _) => PixelFormat.Gray16,
            (true, true, 8) => PixelFormat.Rgba32,
            (true, true, _) => PixelFormat.Rgba64,
            (false, false, 8) => PixelFormat.Rgb24,
            (false, false, _) => PixelFormat.Rgb48,
            (false, true, 8) => PixelFormat.Rgba32,
            _ => PixelFormat.Rgba64,
        };

        if (image.Channels.Count < colorChannels) throw new InvalidDataException("JPEG XL 通道数量不足。");

        var frame = ImageFrame.Create(width, height, format);
        var bpp = format.GetBytesPerPixel();
        var wide = bits == 16;

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            var offset = y * width;
            for (var x = 0; x < width; x++)
            {
                var position = offset + x;
                var target = x * bpp;
                if (gray)
                {
                    WriteSample(row, target, image.Channels[0].Data[position], wide);
                    if (alpha)
                    {
                        // 灰度 + Alpha 输出为 RGBA：三个颜色分量都取灰度值
                        WriteSample(row, target + (wide ? 2 : 1), image.Channels[0].Data[position], wide);
                        WriteSample(row, target + (wide ? 4 : 2), image.Channels[0].Data[position], wide);
                        WriteSample(row, target + bpp - (wide ? 2 : 1), image.Channels[1].Data[position], wide);
                    }

                    continue;
                }

                WriteSample(row, target, image.Channels[0].Data[position], wide);
                WriteSample(row, target + (wide ? 2 : 1), image.Channels[1].Data[position], wide);
                WriteSample(row, target + (wide ? 4 : 2), image.Channels[2].Data[position], wide);
                if (alpha) WriteSample(row, target + (wide ? 6 : 3), image.Channels[3].Data[position], wide);
            }
        }

        return frame;
    }

    private static void WriteSample(Span<Byte> row, Int32 index, Int32 value, Boolean wide)
    {
        if (wide)
        {
            row[index] = (Byte)value;
            row[index + 1] = (Byte)(value >> 8);
        }
        else
        {
            row[index] = (Byte)value;
        }
    }

    private static Byte[] ExtractCodestream(ReadOnlySpan<Byte> data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0x0A) return data.ToArray();

        if (data.Length >= 12 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
            data[4] == (Byte)'J' && data[5] == (Byte)'X' && data[6] == (Byte)'L' && data[7] == (Byte)' ')
        {
            var parts = new List<Byte[]>();
            var position = 12;
            while (position + 8 <= data.Length)
            {
                var size = ReadBigEndian32(data, position);
                var header = 8L;
                if (size == 1)
                {
                    if (position + 16 > data.Length) break;

                    size = 0;
                    for (var i = 0; i < 8; i++) size = (size << 8) | data[position + 8 + i];
                    header = 16;
                }
                else if (size == 0)
                {
                    size = data.Length - position;
                }

                if (size < header || position + size > data.Length) break;

                var type = $"{(Char)data[position + 4]}{(Char)data[position + 5]}{(Char)data[position + 6]}{(Char)data[position + 7]}";
                var payloadStart = (Int32)(position + header);
                var payloadLength = (Int32)(size - header);
                if (type is "jxlc")
                    parts.Add(data.Slice(payloadStart, payloadLength).ToArray());
                else if (type is "jxlp" && payloadLength > 4)
                    parts.Add(data.Slice(payloadStart + 4, payloadLength - 4).ToArray());

                position += (Int32)size;
            }

            if (parts.Count == 0) throw new InvalidDataException("JPEG XL 容器里没有找到码流盒。");

            if (parts.Count == 1) return parts[0];

            var total = 0;
            foreach (var part in parts) total += part.Length;

            var result = new Byte[total];
            var offset = 0;
            foreach (var part in parts)
            {
                part.CopyTo(result, offset);
                offset += part.Length;
            }

            return result;
        }

        throw new InvalidDataException("不是 JPEG XL 码流。");
    }

    private static Int64 ReadBigEndian32(ReadOnlySpan<Byte> data, Int32 index) =>
        ((Int64)data[index] << 24) | ((Int64)data[index + 1] << 16) | ((Int64)data[index + 2] << 8) | data[index + 3];
}
