using NewLife.Imaging.Codecs.Heif.Container;
using NewLife.Imaging.Codecs.Heif.Hevc;

namespace NewLife.Imaging.Codecs.Heif;

/// <summary>HEIF/HEIC 图像读取</summary>
/// <remarks>
/// 在 <see cref="HeifContainerReader"/> 之上完成图像语义：主图项（单图或 grid 网格）、Alpha 辅助项、
/// clap/irot/imir 变换、nclx 色彩转换与 EXIF/XMP/ICC 元数据。
/// 像素解码由纯托管 <see cref="HevcPictureDecoder"/> 承担，只支持帧内编码的 HEVC 图像项。
/// </remarks>
internal static class HeifImageReader
{
    /// <summary>解码主图</summary>
    /// <param name="data">文件数据</param>
    /// <param name="image">解码得到的 RGBA 图像</param>
    /// <param name="bitDepth">编码位深</param>
    /// <returns>解码成功时返回 true</returns>
    public static Boolean TryDecode(ReadOnlySpan<Byte> data, out RgbaImage image, out Int32 bitDepth)
    {
        image = null;
        bitDepth = 8;
        if (!HeifContainerReader.TryRead(data, out var document)) return false;
        var primary = document.Find(document.PrimaryId);
        if (primary == null) return false;

        HeifColorInfo color;
        var result = primary.Type == HeifContainerReader.Grid
            ? DecodeGrid(document, primary, out color, out bitDepth)
            : DecodeSingle(primary, out color, out bitDepth);
        if (result == null) return false;

        MergeAlpha(document, primary, result);

        image = ApplyTransforms(result, primary);

        return true;
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">文件数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!HeifContainerReader.TryRead(data, out var document)) return false;
        var primary = document.Find(document.PrimaryId);
        if (primary == null) return false;

        if (!TryGetDisplaySize(document, primary, out var width, out var height)) return false;

        var bitDepth = 8;
        if (primary.Type == HeifContainerReader.Grid)
        {
            foreach (var reference in primary.References)
            {
                if (reference.Type != HeifContainerReader.Dimg || reference.To.Count == 0) continue;
                var tile = document.Find(reference.To[0]);
                if (tile != null) bitDepth = ReadBitDepth(tile);
                break;
            }
        }
        else
        {
            bitDepth = ReadBitDepth(primary);
        }

        var orientation = 1;
        if (TryReadMetadata(data, out var metadata)) orientation = metadata.Orientation;
        info = new ImageFileInfo(width, height, "HEIC", 1, bitDepth, orientation);

        return true;
    }

    /// <summary>读取元数据</summary>
    /// <param name="data">文件数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        if (!HeifContainerReader.TryRead(data, out var document)) return false;

        var result = new ImageMetadata();
        var primary = document.Find(document.PrimaryId);
        foreach (var item in document.Items)
        {
            if (item.Type == HeifContainerReader.Exif)
            {
                var exif = ReadExif(item.Data);
                if (exif != null) result.Exif = exif;
            }
            else if (item.Type == HeifContainerReader.Mime && IsXmlContent(item.ContentType)) result.Xmp = item.Data;
        }

        if (primary != null)
        {
            var color = primary.FindProperty(HeifContainerReader.Colr);
            if (color != null)
            {
                if (HeifColorInfo.TryParse(color, out var info))
                    result.Cicp = [info.Primaries, info.Transfer, info.Matrix, (Byte)(info.FullRange ? 1 : 0)];
                var icc = HeifColorInfo.GetIccProfile(color);
                if (icc != null) result.IccProfile = icc;
            }
        }

        metadata = result;

        return true;
    }

    #region 解码
    private static RgbaImage DecodeSingle(HeifContainerReader.Item item, out HeifColorInfo color, out Int32 bitDepth)
    {
        color = ReadColor(item);
        var picture = DecodeHevc(item);
        bitDepth = picture.BitDepthLuma;

        var (width, height) = ReadIspe(item, picture.Width, picture.Height);

        return HeifColorConverter.ToRgba(picture, width, height, color, null, 8);
    }

    private static RgbaImage DecodeGrid(HeifContainerReader.Document document, HeifContainerReader.Item grid, out HeifColorInfo color, out Int32 bitDepth)
    {
        var payload = grid.Data;
        if (payload == null || payload.Length < 8) throw new InvalidDataException("The grid item payload is invalid.");

        var flags = payload[1];
        var rows = payload[2] + 1;
        var columns = payload[3] + 1;
        var wide = (flags & 1) != 0;
        var outputWidth = wide ? (Int32)ReadU32(payload, 4) : ReadU16(payload, 4);
        var outputHeight = wide ? (Int32)ReadU32(payload, 8) : ReadU16(payload, 6);
        if (outputWidth <= 0 || outputHeight <= 0) throw new InvalidDataException("The grid item size is invalid.");

        var tiles = new List<UInt32>();
        foreach (var reference in grid.References)
        {
            if (reference.Type == HeifContainerReader.Dimg) tiles.AddRange(reference.To);
        }
        if (tiles.Count < rows * columns) throw new InvalidDataException("The grid item is missing tiles.");

        color = HeifColorInfo.Default;
        bitDepth = 8;
        UInt16[] canvas = null;
        var depth = 0;
        var left = 0;
        var top = 0;
        var rowHeight = 0;
        for (var index = 0; index < rows * columns; index++)
        {
            var tile = document.Find(tiles[index]);
            if (tile == null) throw new InvalidDataException("The grid tile item is missing.");

            var picture = DecodeHevc(tile);
            var (tileWidth, tileHeight) = ReadIspe(tile, picture.Width, picture.Height);
            if (index == 0)
            {
                color = ReadColor(tile);
                bitDepth = picture.BitDepthLuma;
                depth = bitDepth > 8 ? 10 : 8;
                canvas = new UInt16[(Int64)outputWidth * outputHeight * 4];
                for (var i = 3; i < canvas.Length; i += 4) canvas[i] = (UInt16)((1 << depth) - 1);
            }

            var image = HeifColorConverter.ToRgba(picture, tileWidth, tileHeight, color, null, 8);
            Blit(image, canvas, outputWidth, outputHeight, left, top, depth);
            if (index % columns == columns - 1)
            {
                left = 0;
                top += rowHeight;
                rowHeight = 0;
            }
            else
            {
                left += tileWidth;
                if (tileHeight > rowHeight) rowHeight = tileHeight;
            }
        }

        return RgbaImage.Create(outputWidth, outputHeight, depth, canvas);
    }

    private static HevcPictureBuffer DecodeHevc(HeifContainerReader.Item item)
    {
        var configuration = item.FindProperty(HeifContainerReader.HvcC);
        if (configuration == null) throw new InvalidDataException("The HEVC configuration is missing.");

        return DecodeHevc(configuration, item.Data);
    }

    private static HevcPictureBuffer DecodeHevc(Byte[] configuration, Byte[] payload)
    {
        HevcSps sps = null;
        HevcPps pps = null;
        foreach (var nal in HevcConfiguration.ReadNalUnits(configuration))
        {
            switch (HevcBitReader.GetNalType(nal))
            {
                case HevcNal.Sps:
                    if (HevcSps.TryParse(HevcBitReader.Unescape(nal), out var parsedSps)) sps = parsedSps;
                    break;
                case HevcNal.Pps:
                    if (HevcPps.TryParse(HevcBitReader.Unescape(nal), out var parsedPps)) pps = parsedPps;
                    break;
            }
        }
        if (sps == null || pps == null) throw new InvalidDataException("The HEVC parameter sets are missing.");

        var slices = new List<(Int32 NalType, Byte[] Nal)>();
        foreach (var nal in HevcBitReader.SplitLengthPrefixed(payload, HevcConfiguration.GetLengthSize(configuration)))
        {
            var type = HevcBitReader.GetNalType(nal);
            if (type is >= 16 and <= 21) slices.Add((type, nal));
        }
        if (slices.Count == 0) throw new InvalidDataException("The HEVC image data is empty.");

        return new HevcPictureDecoder(sps, pps).Decode(slices);
    }

    private static void Blit(RgbaImage image, UInt16[] canvas, Int32 canvasWidth, Int32 canvasHeight, Int32 left, Int32 top, Int32 depth)
    {
        var maximum = (1 << depth) - 1;
        var scale = image.Depth == depth ? 1 : (1 << (depth - image.Depth));
        for (var y = 0; y < image.Height; y++)
        {
            var targetY = top + y;
            if (targetY < 0 || targetY >= canvasHeight) continue;

            for (var x = 0; x < image.Width; x++)
            {
                var targetX = left + x;
                if (targetX < 0 || targetX >= canvasWidth) continue;

                var source = ((y * image.Width) + x) * 4;
                var target = (Int32)((((Int64)targetY * canvasWidth) + targetX) * 4);
                canvas[target] = (UInt16)Math.Min(maximum, image.Pixels[source] * scale);
                canvas[target + 1] = (UInt16)Math.Min(maximum, image.Pixels[source + 1] * scale);
                canvas[target + 2] = (UInt16)Math.Min(maximum, image.Pixels[source + 2] * scale);
                canvas[target + 3] = (UInt16)Math.Min(maximum, image.Pixels[source + 3] * scale);
            }
        }
    }
    #endregion

    #region Alpha
    private static void MergeAlpha(HeifContainerReader.Document document, HeifContainerReader.Item primary, RgbaImage image)
    {
        var alpha = FindAlpha(document, primary);
        if (alpha == null) return;

        HevcPictureBuffer picture;
        try
        {
            picture = DecodeHevc(alpha);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Alpha 是可选增强：解码失败时按完全不透明处理，不影响主图
            return;
        }

        var plane = Resample(picture.Planes[0], picture.Strides[0], picture.PlaneWidths[0], picture.PlaneHeights[0], image.Width, image.Height);
        var maximum = (1 << image.Depth) - 1;
        var sourceMaximum = (1 << picture.BitDepthLuma) - 1;
        for (var y = 0; y < image.Height; y++)
        {
            var line = y * image.Width;
            for (var x = 0; x < image.Width; x++)
            {
                var value = plane[line + x];
                if (sourceMaximum != maximum) value = (UInt16)((((Int64)value * maximum) + (sourceMaximum >> 1)) / sourceMaximum);
                image.Pixels[(line + x) * 4 + 3] = value;
            }
        }
    }

    private static HeifContainerReader.Item FindAlpha(HeifContainerReader.Document document, HeifContainerReader.Item primary)
    {
        foreach (var item in document.Items)
        {
            if (item.Id == primary.Id) continue;

            var auxC = item.FindProperty(HeifContainerReader.AuxC);
            if (auxC == null || !IsAlphaType(auxC)) continue;
            if (!IsHevcImage(item)) continue;

            return item;
        }

        return null;
    }

    private static Boolean IsAlphaType(ReadOnlySpan<Byte> auxC)
    {
        foreach (var text in new[] { "urn:mpeg:hevc:2015:auxid:1", "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha" })
        {
            if (auxC.IndexOf(System.Text.Encoding.ASCII.GetBytes(text)) >= 0) return true;
        }

        return false;
    }

    private static UInt16[] Resample(UInt16[] plane, Int32 stride, Int32 sourceWidth, Int32 sourceHeight, Int32 width, Int32 height)
    {
        if (sourceWidth == width && sourceHeight == height && stride == width) return plane;

        var result = new UInt16[width * height];
        for (var y = 0; y < height; y++)
        {
            var sourceY = (Int32)((Int64)y * sourceHeight / height);
            if (sourceY >= sourceHeight) sourceY = sourceHeight - 1;

            var row = sourceY * stride;
            var line = y * width;
            for (var x = 0; x < width; x++)
            {
                var sourceX = (Int32)((Int64)x * sourceWidth / width);
                if (sourceX >= sourceWidth) sourceX = sourceWidth - 1;

                result[line + x] = plane[row + sourceX];
            }
        }

        return result;
    }
    #endregion

    #region 变换
    private static RgbaImage ApplyTransforms(RgbaImage image, HeifContainerReader.Item item)
    {
        var result = image;
        var clap = item.FindProperty(HeifContainerReader.Clap);
        if (clap != null && clap.Length >= 32) result = ApplyCleanAperture(result, clap);

        var irot = item.FindProperty(HeifContainerReader.Irot);
        if (irot != null && irot.Length >= 1) result = result.Rotate(irot[0] & 3);

        var imir = item.FindProperty(HeifContainerReader.Imir);
        if (imir != null && imir.Length >= 1) result = result.Mirror((imir[0] & 1) == 0);

        return result;
    }

    private static RgbaImage ApplyCleanAperture(RgbaImage image, ReadOnlySpan<Byte> clap)
    {
        var width = (Int32)Math.Round((Double)ReadU32(clap, 0) / ReadU32(clap, 4));
        var height = (Int32)Math.Round((Double)ReadU32(clap, 8) / ReadU32(clap, 12));
        var offsetX = (Double)ReadI32(clap, 16) / ReadI32(clap, 20);
        var offsetY = (Double)ReadI32(clap, 24) / ReadI32(clap, 28);
        if (width <= 0 || height <= 0) return image;

        var left = (Int32)Math.Round((image.Width / 2.0) + offsetX - (width / 2.0));
        var top = (Int32)Math.Round((image.Height / 2.0) + offsetY - (height / 2.0));
        left = Math.Max(0, Math.Min(image.Width - width, left));
        top = Math.Max(0, Math.Min(image.Height - height, top));
        width = Math.Min(width, image.Width - left);
        height = Math.Min(height, image.Height - top);

        return image.Crop(left, top, width, height);
    }
    #endregion

    #region 辅助
    private static Boolean IsHevcImage(HeifContainerReader.Item item) =>
        item.Type == HeifContainerReader.Hvc1 || item.Type == HeifContainerReader.Hev1;

    private static (Int32 Width, Int32 Height) ReadIspe(HeifContainerReader.Item item, Int32 codedWidth, Int32 codedHeight)
    {
        var ispe = item.FindProperty(HeifContainerReader.Ispe);
        if (ispe == null || ispe.Length < 12) return (codedWidth, codedHeight);

        var width = (Int32)ReadU32(ispe, 4);
        var height = (Int32)ReadU32(ispe, 8);
        if (width <= 0 || width > codedWidth) width = codedWidth;
        if (height <= 0 || height > codedHeight) height = codedHeight;

        return (width, height);
    }

    private static HeifColorInfo ReadColor(HeifContainerReader.Item item)
    {
        var payload = item.FindProperty(HeifContainerReader.Colr);

        return payload != null && HeifColorInfo.TryParse(payload, out var info) ? info : HeifColorInfo.Default;
    }

    private static Int32 ReadBitDepth(HeifContainerReader.Item item)
    {
        var configuration = item.FindProperty(HeifContainerReader.HvcC);
        if (configuration == null) return 8;

        foreach (var nal in HevcConfiguration.ReadNalUnits(configuration))
        {
            if (HevcBitReader.GetNalType(nal) == HevcNal.Sps && HevcSps.TryParse(HevcBitReader.Unescape(nal), out var sps)) return sps.BitDepthLuma;
        }

        return 8;
    }

    private static Boolean TryGetDisplaySize(HeifContainerReader.Document document, HeifContainerReader.Item primary, out Int32 width, out Int32 height)
    {
        width = 0;
        height = 0;
        if (primary.Type == HeifContainerReader.Grid)
        {
            var payload = primary.Data;
            if (payload == null || payload.Length < 8) return false;

            var wide = (payload[1] & 1) != 0;
            width = wide ? (Int32)ReadU32(payload, 4) : ReadU16(payload, 4);
            height = wide ? (Int32)ReadU32(payload, 8) : ReadU16(payload, 6);

            return width > 0 && height > 0;
        }

        var ispe = primary.FindProperty(HeifContainerReader.Ispe);
        if (ispe == null || ispe.Length < 12) return false;

        width = (Int32)ReadU32(ispe, 4);
        height = (Int32)ReadU32(ispe, 8);

        return width > 0 && height > 0;
    }

    private static Byte[] ReadExif(Byte[] payload)
    {
        if (payload == null || payload.Length < 8) return null;

        var offset = (Int32)ReadU32(payload, 0) + 4;
        if (offset < 0 || offset >= payload.Length) offset = 4;
        if (offset + 6 <= payload.Length && payload[offset] == 'E' && payload[offset + 1] == 'x' && payload[offset + 2] == 'i' && payload[offset + 3] == 'f') offset += 6;

        return offset < payload.Length ? payload.AsSpan(offset).ToArray() : null;
    }

    private static Boolean IsXmlContent(String contentType)
    {
        if (contentType == null) return false;

        return contentType.Contains("rdf+xml") || contentType.Contains("xml");
    }

    private static UInt16 ReadU16(ReadOnlySpan<Byte> data, Int32 offset) => (UInt16)((data[offset] << 8) | data[offset + 1]);

    private static UInt32 ReadU32(ReadOnlySpan<Byte> data, Int32 offset) =>
        ((UInt32)data[offset] << 24) | ((UInt32)data[offset + 1] << 16) | ((UInt32)data[offset + 2] << 8) | data[offset + 3];

    private static Int32 ReadI32(ReadOnlySpan<Byte> data, Int32 offset) => (Int32)ReadU32(data, offset);
    #endregion
}
