namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AVIF 图像信息</summary>
internal sealed class AvifInfo
{
    /// <summary>图像宽度</summary>
    public Int32 Width;

    /// <summary>图像高度</summary>
    public Int32 Height;

    /// <summary>位深</summary>
    public Int32 BitDepth = 8;

    /// <summary>是否带 Alpha 辅助项</summary>
    public Boolean HasAlpha;

    /// <summary>是否单色</summary>
    public Boolean Monochrome;

    /// <summary>水平色度子采样</summary>
    public Int32 SubsamplingX;

    /// <summary>垂直色度子采样</summary>
    public Int32 SubsamplingY;

    /// <summary>序列档次</summary>
    public Int32 SeqProfile;

    /// <summary>色彩原色，-1 表示未声明</summary>
    public Int32 ColorPrimaries = -1;

    /// <summary>传递特性，-1 表示未声明</summary>
    public Int32 TransferCharacteristics = -1;

    /// <summary>矩阵系数，-1 表示未声明</summary>
    public Int32 MatrixCoefficients = -1;

    /// <summary>是否全范围</summary>
    public Boolean ColorRange;

    /// <summary>条目数量（含辅助项）</summary>
    public Int32 ItemCount;

    /// <summary>主图的 AV1 序列头</summary>
    public Av1SequenceHeader Sequence;

    /// <summary>主图码流里的 OBU 序列</summary>
    public List<Av1Obu> Obus = [];

    /// <summary>主图的 AV1 码流（iloc 指出的完整条目）</summary>
    public Byte[] PrimaryPayload;

    /// <summary>Alpha 辅助项的 AV1 码流</summary>
    public Byte[] AlphaPayload;
}

/// <summary>AVIF 容器读取（ISOBMFF + AV1 序列头）</summary>
/// <remarks>
/// 只做结构解析：定位主图与 Alpha 辅助项、读出尺寸/位深/色度格式/色彩描述与 AV1 序列头，
/// 为后续 tile 解码提供入口；像素解码见 CODEC-49b。
/// </remarks>
internal static class AvifReader
{
    private const String AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";

    /// <summary>读取 AVIF 结构信息</summary>
    /// <param name="data">AVIF 字节</param>
    /// <returns>结构信息</returns>
    public static AvifInfo Read(ReadOnlySpan<Byte> data)
    {
        var bytes = data.ToArray();
        var info = new AvifInfo();

        var meta = FindBox(bytes, 0, bytes.Length, "meta");
        if (meta.End <= meta.Payload) throw new InvalidDataException("AVIF 缺少 meta 盒。");

        var primary = 0;
        var locations = new Dictionary<Int32, (Int32 Offset, Int32 Length)>();
        var types = new Dictionary<Int32, String>();
        var properties = new List<(String Type, Int32 Payload, Int32 End)>();
        var associations = new Dictionary<Int32, List<Int32>>();
        var alphaItems = new HashSet<Int32>();

        // meta 是完整盒，跳过 version/flags
        var position = meta.Payload + 4;
        while (position + 8 <= meta.End)
        {
            if (!TryReadBox(bytes, position, meta.End, out var box)) break;
            position = box.End;

            switch (box.Type)
            {
                case "pitm":
                    primary = (bytes[box.Payload] == 0)
                        ? (bytes[box.Payload + 4] << 8) | bytes[box.Payload + 5]
                        : ReadU32(bytes, box.Payload + 4);
                    break;

                case "iloc":
                    ReadItemLocations(bytes, box, locations);
                    break;

                case "iinf":
                    ReadItemInfos(bytes, box, types);
                    break;

                case "iprp":
                    ReadProperties(bytes, box, properties, associations);
                    break;

                case "iref":
                    ReadReferences(bytes, box, primary, alphaItems);
                    break;

                default:
                    break;
            }
        }

        info.ItemCount = locations.Count;

        if (properties.Count > 0 && associations.TryGetValue(primary, out var indices))
        {
            foreach (var index in indices)
            {
                if (index < 1 || index > properties.Count) continue;

                var property = properties[index - 1];
                switch (property.Type)
                {
                    case "ispe":
                        if (property.Payload + 12 > property.End) throw new InvalidDataException("AVIF ispe 盒长度不足。");

                        info.Width = ReadU32(bytes, property.Payload + 4);
                        info.Height = ReadU32(bytes, property.Payload + 8);
                        break;

                    case "pixi":
                        if (property.Payload + 5 > property.End) throw new InvalidDataException("AVIF pixi 盒长度不足。");

                        info.BitDepth = bytes[property.Payload + 4];
                        break;

                    case "av1C":
                        ReadAv1Config(bytes, property.Payload, property.End, info);
                        break;

                    case "colr":
                        if (property.Payload + 11 <= property.End && bytes[property.Payload] == (Byte)'n')
                        {
                            info.ColorPrimaries = (bytes[property.Payload + 4] << 8) | bytes[property.Payload + 5];
                            info.TransferCharacteristics = (bytes[property.Payload + 6] << 8) | bytes[property.Payload + 7];
                            info.MatrixCoefficients = (bytes[property.Payload + 8] << 8) | bytes[property.Payload + 9];
                            info.ColorRange = (bytes[property.Payload + 10] & 0x80) != 0;
                        }
                        break;
                }
            }
        }

        // MIAF：Alpha 项带 auxC 属性且类型为 alpha urn；同时兼容 iref 的 auxl 引用
        foreach (var item in associations)
        {
            if (item.Key == primary) continue;

            foreach (var index in item.Value)
            {
                if (index < 1 || index > properties.Count) continue;

                var property = properties[index - 1];
                if (property.Type is not ("auxC")) continue;

                var length = Math.Min(property.End - property.Payload - 4, AlphaUrn.Length);
                if (length > 0 && System.Text.Encoding.ASCII.GetString(bytes, property.Payload + 4, length) == AlphaUrn) alphaItems.Add(item.Key);
            }
        }

        info.HasAlpha = alphaItems.Count > 0;

        if (locations.TryGetValue(primary, out var location) && location.Length > 0 && location.Offset + location.Length <= bytes.Length)
        {
            info.PrimaryPayload = bytes.AsSpan(location.Offset, location.Length).ToArray();
            foreach (var alpha in alphaItems)
            {
                if (!locations.TryGetValue(alpha, out var alphaLocation)) continue;
                if (alphaLocation.Length <= 0 || alphaLocation.Offset + alphaLocation.Length > bytes.Length) continue;

                info.AlphaPayload = bytes.AsSpan(alphaLocation.Offset, alphaLocation.Length).ToArray();

                break;
            }

            info.Obus = EnumerateObus(bytes, location.Offset, location.Length);
            foreach (var obu in info.Obus)
            {
                if (obu.Type != Av1ObuType.SequenceHeader) continue;

                info.Sequence = Av1SequenceHeader.Parse(bytes, obu.Offset, obu.Length);
                info.BitDepth = info.Sequence.BitDepth;
                info.Monochrome = info.Sequence.Monochrome;
                info.SubsamplingX = info.Sequence.SubsamplingX;
                info.SubsamplingY = info.Sequence.SubsamplingY;

                break;
            }
        }

        if (info.Width <= 0 || info.Height <= 0) throw new InvalidDataException("AVIF 缺少图像尺寸（ispe）。");

        // 只做结构解析，这里只挡住会溢出数组长度的尺寸；像素解码落地时必须按 ImageDecodeOptions.MaxPixels 再校验
        ImageDecodeLimits.EnsureSamples(info.Width, info.Height, 1, "AVIF");

        return info;
    }

    private static void ReadAv1Config(Byte[] data, Int32 payload, Int32 end, AvifInfo info)
    {
        if (payload + 3 > end) throw new InvalidDataException("AVIF av1C 盒长度不足。");

        var profile = (data[payload + 1] >> 5) & 0x07;
        var config = data[payload + 2];

        info.SeqProfile = profile;
        if (info.BitDepth <= 8)
        {
            var high = (config >> 6) & 1;
            var twelve = (config >> 5) & 1;
            info.BitDepth = high == 0 ? 8 : (twelve != 0 ? 12 : 10);
        }

        if (info.Sequence == null)
        {
            info.Monochrome = ((config >> 4) & 1) != 0;
            info.SubsamplingX = (config >> 3) & 1;
            info.SubsamplingY = (config >> 2) & 1;
        }
    }

    private static void ReadItemLocations(Byte[] data, (String Type, Int32 Payload, Int32 End) box, Dictionary<Int32, (Int32, Int32)> locations)
    {
        if (box.Payload + 6 > box.End) throw new InvalidDataException("AVIF iloc 盒长度不足。");

        var version = data[box.Payload];
        var position = box.Payload + 4;
        var offsetSize = (data[position] >> 4) & 0x0F;
        var lengthSize = data[position] & 0x0F;
        var baseOffsetSize = (data[position + 1] >> 4) & 0x0F;
        var indexSize = version >= 1 ? data[position + 1] & 0x0F : 0;
        position += 2;

        var count = version < 2 ? ReadU16(data, position) : (Int32)ReadU32(data, position);
        position += version < 2 ? 2 : 4;

        for (var i = 0; i < count && position < box.End; i++)
        {
            var id = version < 2 ? ReadU16(data, position) : (Int32)ReadU32(data, position);
            position += version < 2 ? 2 : 4;

            if (version >= 1) position += 2;     // construction_method
            position += 2;                       // data_reference_index

            var baseOffset = ReadVariable(data, ref position, baseOffsetSize);
            var extents = ReadU16(data, position);
            position += 2;

            var offset = baseOffset;
            var length = 0L;
            for (var extent = 0; extent < extents; extent++)
            {
                if (indexSize > 0) ReadVariable(data, ref position, indexSize);
                var extentOffset = ReadVariable(data, ref position, offsetSize);
                var extentLength = ReadVariable(data, ref position, lengthSize);
                if (extent == 0)
                {
                    offset = baseOffset + extentOffset;
                    length = extentLength;
                }
            }

            if (position > box.End) throw new InvalidDataException("AVIF iloc 条目越界。");

            locations[id] = ((Int32)offset, (Int32)length);
        }
    }

    private static void ReadItemInfos(Byte[] data, (String Type, Int32 Payload, Int32 End) box, Dictionary<Int32, String> types)
    {
        var version = data[box.Payload];
        var position = box.Payload + 4 + (version == 0 ? 2 : 4);
        while (position + 8 <= box.End)
        {
            if (!TryReadBox(data, position, box.End, out var info)) break;
            position = info.End;
            if (info.Type is not ("infe")) continue;

            var infoVersion = data[info.Payload];
            if (info.Payload + 12 > info.End) throw new InvalidDataException("AVIF infe 盒长度不足。");

            var id = infoVersion < 3 ? ReadU16(data, info.Payload + 4) : (Int32)ReadU32(data, info.Payload + 4);
            var type = $"{(Char)data[info.Payload + 8]}{(Char)data[info.Payload + 9]}{(Char)data[info.Payload + 10]}{(Char)data[info.Payload + 11]}";
            types[id] = type;
        }
    }

    private static void ReadProperties(Byte[] data, (String Type, Int32 Payload, Int32 End) box, List<(String, Int32, Int32)> properties, Dictionary<Int32, List<Int32>> associations)
    {
        var position = box.Payload;
        while (position + 8 <= box.End)
        {
            if (!TryReadBox(data, position, box.End, out var child)) break;
            position = child.End;

            if (child.Type is "ipco")
            {
                var cursor = child.Payload;
                while (cursor + 8 <= child.End)
                {
                    if (!TryReadBox(data, cursor, child.End, out var property)) break;
                    properties.Add((property.Type, property.Payload, property.End));
                    cursor = property.End;
                }
            }
            else if (child.Type is "ipma")
            {
                if (child.Payload + 8 > child.End) throw new InvalidDataException("AVIF ipma 盒长度不足。");

                var version = data[child.Payload];
                var wide = (data[child.Payload + 1] & 1) != 0;
                var cursor = child.Payload + 4;
                var count = ReadU32(data, cursor);
                cursor += 4;
                for (var i = 0; i < count && cursor < child.End; i++)
                {
                    var id = version < 1 ? ReadU16(data, cursor) : (Int32)ReadU32(data, cursor);
                    cursor += version < 1 ? 2 : 4;
                    if (cursor >= child.End) throw new InvalidDataException("AVIF ipma 条目越界。");

                    var associationCount = data[cursor++];
                    var list = new List<Int32>();
                    for (var j = 0; j < associationCount; j++)
                    {
                        int index;
                        if (wide)
                        {
                            if (cursor + 2 > child.End) throw new InvalidDataException("AVIF ipma 关联项越界。");

                            index = ((data[cursor] & 0x7F) << 8) | data[cursor + 1];
                            cursor += 2;
                        }
                        else
                        {
                            if (cursor + 1 > child.End) throw new InvalidDataException("AVIF ipma 关联项越界。");

                            index = data[cursor] & 0x7F;
                            cursor += 1;
                        }
                        list.Add(index);
                    }

                    associations[id] = list;
                }
            }
        }
    }

    private static void ReadReferences(Byte[] data, (String Type, Int32 Payload, Int32 End) box, Int32 primary, HashSet<Int32> alphaItems)
    {
        var version = data[box.Payload];
        var position = box.Payload + 4;
        while (position + 8 <= box.End)
        {
            if (!TryReadBox(data, position, box.End, out var child)) break;
            position = child.End;

            var cursor = child.Payload;
            if (cursor + (version == 0 ? 4 : 8) > child.End) throw new InvalidDataException("AVIF iref 条目越界。");

            var from = version == 0 ? ReadU16(data, cursor) : (Int32)ReadU32(data, cursor);
            cursor += version == 0 ? 2 : 4;
            var count = ReadU16(data, cursor);
            cursor += 2;
            for (var i = 0; i < count; i++)
            {
                if (cursor + (version == 0 ? 2 : 4) > child.End) throw new InvalidDataException("AVIF iref 条目越界。");

                var to = version == 0 ? ReadU16(data, cursor) : (Int32)ReadU32(data, cursor);
                cursor += version == 0 ? 2 : 4;

                // auxl：from 为辅助项，to 为被辅助的主图
                if (child.Type is "auxl" && to == primary) alphaItems.Add(from);
            }
        }
    }

    /// <summary>枚举 AV1 OBU</summary>
    /// <param name="data">数据</param>
    /// <param name="offset">起始字节</param>
    /// <param name="length">长度</param>
    /// <returns>OBU 列表</returns>
    public static List<Av1Obu> EnumerateObus(Byte[] data, Int32 offset, Int32 length)
    {
        var result = new List<Av1Obu>();
        var position = offset;
        var end = Math.Min(offset + length, data.Length);
        while (position < end)
        {
            var header = data[position];
            if ((header & 0x80) != 0) throw new InvalidDataException("AV1 OBU 头高位非法。");

            var type = (Av1ObuType)((header >> 3) & 0x0F);
            var extension = (header & 0x04) != 0;
            var hasSize = (header & 0x02) != 0;
            position++;

            if (extension) position++;
            var size = hasSize ? Av1BitReader.ReadLeb128(data, ref position) : end - position;
            if (size < 0 || position + size > end) throw new InvalidDataException("AV1 OBU 长度越界。");

            if (type is not (Av1ObuType.TemporalDelimiter or Av1ObuType.Reserved))
                result.Add(new Av1Obu { Type = type, Offset = position, Length = size });

            position += size;
        }

        return result;
    }

    private static (String Type, Int32 Payload, Int32 End) FindBox(Byte[] data, Int32 start, Int32 end, String type)
    {
        var position = start;
        while (position + 8 <= end)
        {
            if (!TryReadBox(data, position, end, out var box)) break;
            if (box.Type == type) return box;

            position = box.End;
        }

        return default;
    }

    private static Boolean TryReadBox(Byte[] data, Int32 position, Int32 limit, out (String Type, Int32 Payload, Int32 End) box)
    {
        box = default;
        if (position + 8 > limit) return false;

        var size = ReadU32(data, position);
        var type = $"{(Char)data[position + 4]}{(Char)data[position + 5]}{(Char)data[position + 6]}{(Char)data[position + 7]}";
        var header = 8;

        if (size == 1)
        {
            if (position + 16 > limit) return false;

            size = 0;
            for (var i = 0; i < 8; i++) size = (size << 8) | data[position + 8 + i];
            header = 16;
        }
        else if (size == 0)
        {
            size = limit - position;
        }

        if (size < header || position + size > limit) return false;

        box = (type, position + header, position + size);

        return true;
    }

    private static Int32 ReadU16(Byte[] data, Int32 position)
    {
        if (position < 0 || position + 2 > data.Length) throw new InvalidDataException("AVIF 数据在读取 16 位字段时越界。");

        return (data[position] << 8) | data[position + 1];
    }

    private static Int32 ReadU32(Byte[] data, Int32 position)
    {
        if (position < 0 || position + 4 > data.Length) throw new InvalidDataException("AVIF 数据在读取 32 位字段时越界。");

        return (data[position] << 24) | (data[position + 1] << 16) | (data[position + 2] << 8) | data[position + 3];
    }

    private static Int64 ReadVariable(Byte[] data, ref Int32 position, Int32 size)
    {
        // iloc 的offset/length 字段只允许 0/4/8 字节，越界或异常长度一律视为数据损坏
        if (size is not (0 or 4 or 8)) throw new InvalidDataException($"AVIF iloc 字段长度非法：{size}。");
        if (position < 0 || position + size > data.Length) throw new InvalidDataException("AVIF 数据在读取 iloc 字段时越界。");

        var value = 0L;
        for (var i = 0; i < size; i++) value = (value << 8) | data[position++];

        return value;
    }
}
