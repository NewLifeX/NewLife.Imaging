namespace NewLife.Imaging.Codecs.Heif.Container;

/// <summary>HEIF 容器读取</summary>
/// <remarks>
/// 解析 iinf、iloc、iprp/ipco/ipma、iref、idat/mdat。
/// 供 <see cref="HeifImageReader"/> 与测试使用；像素解码见 <see cref="Hevc.HevcPictureDecoder"/>。
/// </remarks>
internal static class HeifContainerReader
{
    private const UInt32 Meta = 0x6d657461;
    private const UInt32 Pitm = 0x7069746d;
    private const UInt32 Iinf = 0x69696e66;
    private const UInt32 Infe = 0x696e6665;
    private const UInt32 Iloc = 0x696c6f63;
    private const UInt32 Iprp = 0x69707270;
    private const UInt32 Ipco = 0x6970636f;
    private const UInt32 Ipma = 0x69706d61;
    private const UInt32 Iref = 0x69726566;
    private const UInt32 Idat = 0x69646174;
    /// <summary>HEVC 解码配置属性</summary>
    public const UInt32 HvcC = 0x68766343;
    /// <summary>图像尺寸属性</summary>
    public const UInt32 Ispe = 0x69737065;
    /// <summary>辅助图像类型属性</summary>
    public const UInt32 AuxC = 0x61757843;

    /// <summary>网格图像项类型</summary>
    public const UInt32 Grid = 0x67726964;

    /// <summary>HEVC 图像项类型 hvc1</summary>
    public const UInt32 Hvc1 = 0x68766331;

    /// <summary>HEVC 图像项类型 hev1</summary>
    public const UInt32 Hev1 = 0x68657631;

    /// <summary>色彩信息属性</summary>
    public const UInt32 Colr = 0x636f6c72;

    /// <summary>清孔属性</summary>
    public const UInt32 Clap = 0x636c6170;

    /// <summary>旋转属性</summary>
    public const UInt32 Irot = 0x69726f74;

    /// <summary>镜像属性</summary>
    public const UInt32 Imir = 0x696d6972;

    /// <summary>像素信息属性</summary>
    public const UInt32 Pixi = 0x70697869;

    /// <summary>EXIF 元数据项类型</summary>
    public const UInt32 Exif = 0x45786966;

    /// <summary>MIME 元数据项类型</summary>
    public const UInt32 Mime = 0x6d696d65;

    /// <summary>数据引用类型 dimg（网格子图）</summary>
    public const UInt32 Dimg = 0x64696d67;

    /// <summary>数据引用类型 auxl（辅助图像）</summary>
    public const UInt32 Auxl = 0x6175786c;

    /// <summary>数据引用类型 thmb（缩略图）</summary>
    public const UInt32 Thmb = 0x74686d62;

    /// <summary>容器项</summary>
    internal sealed class Item
    {
        /// <summary>项编号</summary>
        public UInt32 Id { get; set; }

        /// <summary>项类型</summary>
        public UInt32 Type { get; set; }

        /// <summary>是否隐藏项</summary>
        public Boolean Hidden { get; set; }

        /// <summary>内容类型（mime 项）</summary>
        public String ContentType { get; set; }

        /// <summary>项数据</summary>
        public Byte[] Data { get; set; } = new Byte[0];

        /// <summary>关联属性</summary>
        public List<(UInt32 Type, Byte[] Payload, Boolean Essential)> Properties { get; } = [];

        /// <summary>引用（类型、目标项）</summary>
        public List<(UInt32 Type, List<UInt32> To)> References { get; } = [];

        /// <summary>查找属性</summary>
        /// <param name="type">属性类型</param>
        /// <returns>属性负载，不存在时返回空</returns>
        public Byte[] FindProperty(UInt32 type)
        {
            foreach (var property in Properties)
                if (property.Type == type) return property.Payload;

            return null;
        }
    }

    /// <summary>容器文档</summary>
    internal sealed class Document
    {
        /// <summary>主图项编号</summary>
        public UInt32 PrimaryId { get; set; }

        /// <summary>所有项</summary>
        public List<Item> Items { get; } = [];

        /// <summary>按编号查找项</summary>
        /// <param name="id">项编号</param>
        /// <returns>项，不存在时返回空</returns>
        public Item Find(UInt32 id)
        {
            foreach (var item in Items)
                if (item.Id == id) return item;

            return null;
        }
    }

    /// <summary>Alpha 辅助项信息</summary>
    public sealed class AlphaItem
    {
        /// <summary>hvcC 负载</summary>
        public Byte[] Configuration { get; set; }

        /// <summary>带 4 字节长度前缀的 IDR NAL</summary>
        public Byte[] Payload { get; set; }

        /// <summary>编码宽度</summary>
        public Int32 Width { get; set; }

        /// <summary>编码高度</summary>
        public Int32 Height { get; set; }
    }

    /// <summary>读取容器结构</summary>
    /// <param name="data">HEIC 文件</param>
    /// <param name="document">容器文档</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryRead(ReadOnlySpan<Byte> data, out Document document)
    {
        document = null;
        var meta = FindBox(data, Meta);
        if (meta.Length < 4) return false;
        meta = meta.Slice(4);

        var result = new Document { PrimaryId = ReadPrimary(meta) };
        var items = ReadItems(meta);
        var locations = ReadLocations(data, meta);
        var properties = ReadProperties(meta);
        var associations = ReadAssociations(meta);
        var references = ReadReferences(meta);

        foreach (var item in items)
        {
            if (locations.TryGetValue(item.Id, out var payload)) item.Data = payload;
            if (associations.TryGetValue(item.Id, out var indices))
            {
                foreach (var (index, essential) in indices)
                {
                    if (index <= 0 || index > properties.Count) continue;
                    var property = properties[index - 1];
                    item.Properties.Add((property.Type, property.Payload, essential));
                }
            }
            if (references.TryGetValue(item.Id, out var refs)) item.References.AddRange(refs);
            result.Items.Add(item);
        }

        document = result;

        return true;
    }

    /// <summary>尝试读取 Alpha 辅助项</summary>
    /// <param name="data">HEIC 文件</param>
    /// <param name="alpha">Alpha 项</param>
    /// <returns>存在 Alpha 项时返回 true</returns>
    public static Boolean TryReadAlpha(ReadOnlySpan<Byte> data, out AlphaItem alpha)
    {
        alpha = null;
        if (!TryRead(data, out var document)) return false;

        foreach (var item in document.Items)
        {
            if (item.Id == document.PrimaryId) continue;
            var configuration = item.FindProperty(HvcC);
            if (configuration == null || item.FindProperty(AuxC) == null) continue;
            var ispe = item.FindProperty(Ispe);
            if (ispe == null || ispe.Length < 12) continue;

            alpha = new AlphaItem
            {
                Configuration = configuration,
                Payload = item.Data,
                Width = (Int32)ReadU32(ispe.AsSpan(4)),
                Height = (Int32)ReadU32(ispe.AsSpan(8)),
            };

            return true;
        }

        return false;
    }

    private static UInt32 ReadPrimary(ReadOnlySpan<Byte> meta)
    {
        var pitm = FindBox(meta, Pitm);
        if (pitm.Length < 6) return 0;

        return pitm[0] == 0 ? ReadU16(pitm.Slice(4)) : ReadU32(pitm.Slice(4));
    }

    private static List<Item> ReadItems(ReadOnlySpan<Byte> meta)
    {
        var items = new List<Item>();
        var iinf = FindBox(meta, Iinf);
        if (iinf.Length < 6) return items;

        var count = ReadU16(iinf.Slice(4));
        var offset = 6;
        for (var i = 0; i < count && offset + 8 <= iinf.Length; i++)
        {
            var size = (Int32)ReadU32(iinf.Slice(offset));
            if (size < 8 || offset + size > iinf.Length) break;
            var type = ReadU32(iinf.Slice(offset + 4));
            if (type == Infe && size >= 16)
            {
                var version = iinf[offset + 8];
                var flags = (UInt32)((iinf[offset + 9] << 16) | (iinf[offset + 10] << 8) | iinf[offset + 11]);
                var idOffset = offset + 12;
                var item = new Item
                {
                    Id = ReadU16(iinf.Slice(idOffset)),
                    Type = ReadU32(iinf.Slice(idOffset + 4)),
                    Hidden = (flags & 1) != 0,
                };
                if (version >= 2)
                {
                    var nameOffset = idOffset + 8;
                    while (nameOffset < offset + size && iinf[nameOffset] != 0) nameOffset++;
                    nameOffset++;
                    if (item.Type == 0x6d696d65 && nameOffset < offset + size)
                    {
                        var end = nameOffset;
                        while (end < offset + size && iinf[end] != 0) end++;
                        item.ContentType = System.Text.Encoding.ASCII.GetString(iinf.Slice(nameOffset, end - nameOffset).ToArray());
                    }
                }
                items.Add(item);
            }

            offset += size;
        }

        return items;
    }

    private static Dictionary<UInt32, Byte[]> ReadLocations(ReadOnlySpan<Byte> data, ReadOnlySpan<Byte> meta)
    {
        var result = new Dictionary<UInt32, Byte[]>();
        var iloc = FindBox(meta, Iloc);
        if (iloc.Length < 8) return result;

        var version = iloc[0];
        var offsetSize = iloc[4] >> 4;
        var lengthSize = iloc[4] & 15;
        var baseOffsetSize = iloc[5] >> 4;
        var indexSize = iloc[5] & 15;
        var count = ReadU16(iloc.Slice(6));
        var offset = 8;
        var idat = FindBox(meta, Idat);
        for (var i = 0; i < count && offset + 2 <= iloc.Length; i++)
        {
            var id = ReadU16(iloc.Slice(offset));
            offset += 2;
            var construction = 0;
            if (version >= 1)
            {
                if (offset + 2 > iloc.Length) break;
                construction = ReadU16(iloc.Slice(offset));
                offset += 2;
            }
            offset += 2; // data_reference_index
            var baseOffset = baseOffsetSize > 0 ? ReadSized(iloc.Slice(offset), baseOffsetSize) : 0;
            offset += baseOffsetSize;
            if (offset + 2 > iloc.Length) break;
            var extentCount = ReadU16(iloc.Slice(offset));
            offset += 2;
            var payloads = new List<Byte[]>();
            for (var e = 0; e < extentCount && offset < iloc.Length; e++)
            {
                if (indexSize > 0) offset += indexSize;
                var extentOffset = ReadSized(iloc.Slice(offset), offsetSize);
                offset += offsetSize;
                var extentLength = ReadSized(iloc.Slice(offset), lengthSize);
                offset += lengthSize;
                var start = baseOffset + extentOffset;
                ReadOnlySpan<Byte> source;
                if (construction == 1)
                {
                    if (start < 0 || extentLength < 0 || start + extentLength > idat.Length) continue;
                    source = idat.Slice((Int32)start, (Int32)extentLength);
                }
                else
                {
                    if (start < 0 || extentLength < 0 || start + extentLength > data.Length) continue;
                    source = data.Slice((Int32)start, (Int32)extentLength);
                }
                payloads.Add(source.ToArray());
            }
            if (payloads.Count > 0)
            {
                if (payloads.Count == 1) result[id] = payloads[0];
                else
                {
                    var length = 0;
                    foreach (var payload in payloads) length += payload.Length;
                    var joined = new Byte[length];
                    var at = 0;
                    foreach (var payload in payloads)
                    {
                        payload.CopyTo(joined, at);
                        at += payload.Length;
                    }
                    result[id] = joined;
                }
            }
        }

        return result;
    }

    private static List<(UInt32 Type, Byte[] Payload)> ReadProperties(ReadOnlySpan<Byte> meta)
    {
        var result = new List<(UInt32, Byte[])>();
        var iprp = FindBox(meta, Iprp);
        if (iprp.Length == 0) return result;
        var ipco = FindBox(iprp, Ipco);
        if (ipco.Length == 0) return result;

        var offset = 0;
        while (offset + 8 <= ipco.Length)
        {
            var size = (Int32)ReadU32(ipco.Slice(offset));
            if (size < 8 || offset + size > ipco.Length) break;
            var type = ReadU32(ipco.Slice(offset + 4));
            result.Add((type, ipco.Slice(offset + 8, size - 8).ToArray()));
            offset += size;
        }

        return result;
    }

    private static Dictionary<UInt32, List<(Int32 Index, Boolean Essential)>> ReadAssociations(ReadOnlySpan<Byte> meta)
    {
        var result = new Dictionary<UInt32, List<(Int32, Boolean)>>();
        var iprp = FindBox(meta, Iprp);
        if (iprp.Length == 0) return result;
        var ipma = FindBox(iprp, Ipma);
        if (ipma.Length < 8) return result;

        var version = ipma[0];
        var count = (Int32)ReadU32(ipma.Slice(4));
        var offset = 8;
        for (var i = 0; i < count && offset < ipma.Length; i++)
        {
            var id = version < 1 ? ReadU16(ipma.Slice(offset)) : ReadU32(ipma.Slice(offset));
            offset += version < 1 ? 2 : 4;
            if (offset >= ipma.Length) break;
            var associations = ipma[offset++];
            var list = new List<(Int32, Boolean)>(associations);
            for (var j = 0; j < associations && offset < ipma.Length; j++)
            {
                Int32 value;
                if ((ipma[3] & 1) != 0)
                {
                    if (offset + 2 > ipma.Length) break;
                    value = (ipma[offset] << 8) | ipma[offset + 1];
                    offset += 2;
                }
                else
                {
                    value = ipma[offset++];
                }

                if ((ipma[3] & 1) != 0)
                    list.Add((value & 0x7fff, (value & 0x8000) != 0));
                else
                    list.Add((value & 0x7f, (value & 0x80) != 0));
            }

            result[id] = list;
        }

        return result;
    }

    private static Dictionary<UInt32, List<(UInt32 Type, List<UInt32> To)>> ReadReferences(ReadOnlySpan<Byte> meta)
    {
        var result = new Dictionary<UInt32, List<(UInt32, List<UInt32>)>>();
        var iref = FindBox(meta, Iref);
        if (iref.Length < 12) return result;

        var offset = 4;
        while (offset + 8 <= iref.Length)
        {
            var size = (Int32)ReadU32(iref.Slice(offset));
            if (size < 8 || offset + size > iref.Length) break;
            var type = ReadU32(iref.Slice(offset + 4));
            var payload = iref.Slice(offset + 8, size - 8);
            if (payload.Length >= 4)
            {
                var from = ReadU16(payload);
                var count = ReadU16(payload.Slice(2));
                var to = new List<UInt32>(count);
                for (var i = 0; i < count && 4 + i * 2 + 2 <= payload.Length; i++)
                    to.Add(ReadU16(payload.Slice(4 + i * 2)));
                if (!result.TryGetValue(from, out var list))
                {
                    list = [];
                    result[from] = list;
                }
                list.Add((type, to));
            }
            offset += size;
        }

        return result;
    }

    private static ReadOnlySpan<Byte> FindBox(ReadOnlySpan<Byte> data, UInt32 type, Int32 skip = 0)
    {
        var offset = skip;
        while (offset + 8 <= data.Length)
        {
            var size = (Int32)ReadU32(data.Slice(offset));
            if (size < 8 || offset + size > data.Length) break;
            if (ReadU32(data.Slice(offset + 4)) == type) return data.Slice(offset + 8, size - 8);
            offset += size;
        }

        return default;
    }

    private static Int64 ReadSized(ReadOnlySpan<Byte> data, Int32 size) => size switch
    {
        0 => 0,
        1 => data.Length > 0 ? data[0] : 0,
        2 => data.Length >= 2 ? ReadU16(data) : 0,
        4 => data.Length >= 4 ? ReadU32(data) : 0,
        8 => data.Length >= 8 ? ((Int64)ReadU32(data) << 32) | ReadU32(data.Slice(4)) : 0,
        _ => 0,
    };

    private static UInt16 ReadU16(ReadOnlySpan<Byte> data) => (UInt16)((data[0] << 8) | data[1]);

    private static UInt32 ReadU32(ReadOnlySpan<Byte> data) =>
        ((UInt32)data[0] << 24) | ((UInt32)data[1] << 16) | ((UInt32)data[2] << 8) | data[3];
}

