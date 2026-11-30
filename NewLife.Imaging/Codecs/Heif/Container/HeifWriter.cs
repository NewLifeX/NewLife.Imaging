namespace NewLife.Imaging.Codecs.Heif.Container;

/// <summary>HEIF 文件写入器</summary>
/// <remarks>
/// 按 ISO/IEC 14496-12 与 ISO/IEC 23008-12 组装 ftyp、meta（hdlr/pitm/iinf/iloc/iprp/iref/grpl）与 mdat。
/// 支持主图、Alpha 辅助图、缩略图、grid 网格、ICC/EXIF/XMP 与 ISO 21496-1 增益图（tmap）。
/// 元数据长度与偏移量无关，因此先按偏移 0 生成一次 meta 取得长度，再按真实 mdat 偏移重建。
/// </remarks>
internal sealed class HeifWriter
{
    private static readonly UInt32 Ftyp = FourCc("ftyp");
    private static readonly UInt32 Meta = FourCc("meta");
    private static readonly UInt32 Hdlr = FourCc("hdlr");
    private static readonly UInt32 Pitm = FourCc("pitm");
    private static readonly UInt32 Iinf = FourCc("iinf");
    private static readonly UInt32 Infe = FourCc("infe");
    private static readonly UInt32 Iloc = FourCc("iloc");
    private static readonly UInt32 Iprp = FourCc("iprp");
    private static readonly UInt32 Ipco = FourCc("ipco");
    private static readonly UInt32 Ipma = FourCc("ipma");
    private static readonly UInt32 Iref = FourCc("iref");
    private static readonly UInt32 Grpl = FourCc("grpl");
    private static readonly UInt32 Altr = FourCc("altr");
    private static readonly UInt32 Dimg = FourCc("dimg");
    private static readonly UInt32 Thmb = FourCc("thmb");
    private static readonly UInt32 Cdsc = FourCc("cdsc");
    private static readonly UInt32 Auxl = FourCc("auxl");
    private static readonly UInt32 HvcC = FourCc("hvcC");
    private static readonly UInt32 Ispe = FourCc("ispe");
    private static readonly UInt32 Pixi = FourCc("pixi");
    private static readonly UInt32 Colr = FourCc("colr");
    private static readonly UInt32 Clap = FourCc("clap");
    private static readonly UInt32 AuxC = FourCc("auxC");
    private static readonly UInt32 Hvc1 = FourCc("hvc1");
    private static readonly UInt32 Grid = FourCc("grid");
    private static readonly UInt32 Tmap = FourCc("tmap");
    private static readonly UInt32 Exif = FourCc("Exif");
    private static readonly UInt32 Mime = FourCc("mime");
    private static readonly UInt32 Mdat = FourCc("mdat");
    private static readonly UInt32 Idat = FourCc("idat");

    private static readonly Byte[] AlphaAuxType = BuildAlphaAuxType();

    private sealed class ItemRecord
    {
        public UInt32 Id;
        public UInt32 Type;
        public Boolean Hidden;
        public Byte[] Data;
        public Boolean InIdat;
        public String ContentType;
        public readonly List<(Int32 Index, Boolean Essential)> Properties = [];
    }

    private sealed class ItemReference
    {
        public UInt32 Type;
        public UInt32 From;
        public List<UInt32> To;
    }

    private readonly List<ItemRecord> _items = [];
    private readonly List<Byte[]> _properties = [];
    private readonly List<ItemReference> _references = [];
    private UInt32 _nextId = 1;

    /// <summary>写 HEIC 文件</summary>
    /// <param name="content">容器内容</param>
    /// <returns>文件字节</returns>
    public static Byte[] Write(HeifContent content)
    {
        if (content?.Primary?.Payloads == null || content.Primary.Payloads.Count == 0)
            throw new ArgumentException("Primary image has no payload.", nameof(content));

        return new HeifWriter().Build(content);
    }

    private Byte[] Build(HeifContent content)
    {
        var primaryConfiguration = DefineProperty(SimpleBox(HvcC, content.Primary.Configuration));
        var primaryColor = DefineColor(content.Primary.Channels, content.IccProfile);
        var primary = AddCodedImage(content.Primary, primaryConfiguration, primaryColor, false, false, []);
        if (content.Alpha != null)
        {
            var configuration = DefineProperty(SimpleBox(HvcC, content.Alpha.Configuration));
            var auxiliary = DefineProperty(FullBox(AuxC, 0, 0, AlphaAuxType));
            var alpha = AddCodedImage(content.Alpha, configuration, 0, true, false, [(auxiliary, true)]);
            AddReference(Auxl, alpha.Id, [primary.Id]);
        }

        ItemRecord toneMap = null;
        if (content.GainMap?.Map != null)
        {
            var configuration = DefineProperty(SimpleBox(HvcC, content.GainMap.Map.Configuration));
            var color = DefineColor(content.GainMap.Map.Channels, null);
            var map = AddCodedImage(content.GainMap.Map, configuration, color, false, true, []);
            toneMap = new ItemRecord
            {
                Id = _nextId++,
                Type = Tmap,
                Data = [0, .. content.GainMap.Metadata ?? []],
                InIdat = true,
            };
            toneMap.Properties.Add((DefineProperty(FullBox(Ispe, 0, 0, IspePayload(content.GainMap.Width, content.GainMap.Height))), false));
            _items.Add(toneMap);
            AddReference(Dimg, toneMap.Id, [primary.Id, map.Id]);
        }

        if (content.Exif is { Length: > 0 })
        {
            var item = new ItemRecord { Id = _nextId++, Type = Exif, Data = new Byte[content.Exif.Length + 4] };
            content.Exif.CopyTo(item.Data, 4);
            _items.Add(item);
            AddReference(Cdsc, item.Id, [primary.Id]);
        }

        if (content.Xmp is { Length: > 0 })
        {
            var item = new ItemRecord { Id = _nextId++, Type = Mime, Data = content.Xmp, ContentType = "application/rdf+xml" };
            _items.Add(item);
            AddReference(Cdsc, item.Id, [primary.Id]);
        }

        if (content.Thumbnail?.Payloads is { Count: > 0 })
        {
            var thumbnail = content.Thumbnail;
            var configuration = DefineProperty(SimpleBox(HvcC, thumbnail.Configuration));
            var color = DefineColor(thumbnail.Channels, content.IccProfile);
            var item = AddCodedImage(thumbnail, configuration, color, false, false, []);
            AddReference(Thmb, item.Id, [primary.Id]);
            if (content.ThumbnailAlpha?.Payloads is { Count: > 0 })
            {
                var alphaConfiguration = DefineProperty(SimpleBox(HvcC, content.ThumbnailAlpha.Configuration));
                var auxiliary = DefineProperty(FullBox(AuxC, 0, 0, AlphaAuxType));
                var alpha = AddCodedImage(content.ThumbnailAlpha, alphaConfiguration, 0, true, false, [(auxiliary, true)]);
                AddReference(Auxl, alpha.Id, [item.Id]);
            }
        }

        Byte[] groups = null;
        if (toneMap != null)
        {
            var payload = new ByteBuffer(16);
            payload.WriteUInt32(_nextId++);
            payload.WriteUInt32(2);
            payload.WriteUInt32(toneMap.Id);
            payload.WriteUInt32(primary.Id);
            groups = SimpleBox(Grpl, FullBox(Altr, 0, 0, payload.Span));
        }

        if (_nextId > 0xffff) throw new NotSupportedException("The image needs more HEIF items than a 16-bit identifier allows.");
        if (_properties.Count > 127) throw new NotSupportedException("Too many HEIF item properties.");

        var ftyp = new ByteBuffer(32);
        ftyp.WriteAscii("heic");
        ftyp.WriteUInt32(0);
        ftyp.WriteAscii("mif1");
        ftyp.WriteAscii("heic");
        if (toneMap != null) ftyp.WriteAscii("tmap");
        var fileType = SimpleBox(Ftyp, ftyp.Span);

        var metaLength = BuildMeta(primary.Id, 0, groups).Length;
        var mdatStart = fileType.Length + metaLength + 8;
        var meta = BuildMeta(primary.Id, mdatStart, groups);
        if (meta.Length != metaLength) throw new InvalidOperationException("The meta box length depends on its content offset.");

        var mdatLength = 8;
        foreach (var item in _items)
        {
            if (!item.InIdat) mdatLength += item.Data.Length;
        }

        var output = new Byte[fileType.Length + meta.Length + mdatLength];
        var offset = 0;
        fileType.CopyTo(output, offset);
        offset += fileType.Length;
        meta.CopyTo(output, offset);
        offset += meta.Length;
        WriteUInt32(output, offset, (UInt32)mdatLength);
        offset += 4;
        WriteUInt32(output, offset, Mdat);
        offset += 4;
        foreach (var item in _items)
        {
            if (item.InIdat) continue;

            item.Data.CopyTo(output, offset);
            offset += item.Data.Length;
        }

        return output;
    }

    private Int32 DefineProperty(Byte[] box)
    {
        _properties.Add(box);

        return _properties.Count;
    }

    private Int32 DefineColor(Int32 channels, Byte[] iccProfile)
    {
        if (iccProfile is { Length: > 0 })
        {
            var payload = new ByteBuffer(iccProfile.Length + 4);
            payload.WriteAscii("prof");
            payload.WriteBytes(iccProfile);

            return DefineProperty(SimpleBox(Colr, payload.Span));
        }

        if (channels == 1) return 0;

        return DefineProperty(SimpleBox(Colr, NclxPayload()));
    }

    private ItemRecord AddCodedImage(HeifCodedImage image, Int32 configuration, Int32 color, Boolean alpha, Boolean hidden,
        (Int32 Index, Boolean Essential)[] extra)
    {
        var channels = alpha ? 1 : image.Channels;
        if (!image.IsGrid)
        {
            var item = new ItemRecord { Id = _nextId++, Type = Hvc1, Hidden = hidden, Data = image.Payloads[0] };
            item.Properties.Add((configuration, true));
            item.Properties.Add((DefineProperty(FullBox(Ispe, 0, 0, IspePayload(image.CodedWidth, image.CodedHeight))), false));
            item.Properties.Add((DefineProperty(FullBox(Pixi, 0, 0, PixiPayload(channels, image.BitDepth))), false));
            item.Properties.AddRange(extra);
            if (color > 0) item.Properties.Add((color, false));
            if (image.CodedWidth != image.DisplayWidth || image.CodedHeight != image.DisplayHeight)
                item.Properties.Add((DefineProperty(SimpleBox(Clap, ClapPayload(image.DisplayWidth, image.DisplayHeight, image.CodedWidth, image.CodedHeight))), true));
            _items.Add(item);

            return item;
        }

        if (image.Payloads.Count != image.Columns * image.Rows)
            throw new ArgumentException("Grid payload count does not match its columns and rows.", nameof(image));

        var grid = new ItemRecord
        {
            Id = _nextId++,
            Type = Grid,
            Hidden = hidden,
            Data = GridDescriptor(image),
            InIdat = true,
        };
        grid.Properties.Add((DefineProperty(FullBox(Ispe, 0, 0, IspePayload(image.DisplayWidth, image.DisplayHeight))), false));
        grid.Properties.Add((DefineProperty(FullBox(Pixi, 0, 0, PixiPayload(channels, image.BitDepth))), false));
        grid.Properties.AddRange(extra);
        if (color > 0) grid.Properties.Add((color, false));
        _items.Add(grid);

        var tileIspe = DefineProperty(FullBox(Ispe, 0, 0, IspePayload(image.CodedWidth, image.CodedHeight)));
        var tilePixi = alpha ? DefineProperty(FullBox(Pixi, 0, 0, PixiPayload(channels, image.BitDepth))) : 0;
        var tiles = new List<UInt32>(image.Payloads.Count);
        foreach (var payload in image.Payloads)
        {
            var tile = new ItemRecord { Id = _nextId++, Type = Hvc1, Hidden = true, Data = payload };
            tile.Properties.Add((configuration, true));
            tile.Properties.Add((tileIspe, false));
            if (tilePixi > 0) tile.Properties.Add((tilePixi, false));
            _items.Add(tile);
            tiles.Add(tile.Id);
        }

        AddReference(Dimg, grid.Id, tiles);

        return grid;
    }

    private void AddReference(UInt32 type, UInt32 from, List<UInt32> to) =>
        _references.Add(new ItemReference { Type = type, From = from, To = to });

    private Byte[] BuildMeta(UInt32 primary, Int64 mdatStart, Byte[] groups)
    {
        var body = new ByteBuffer(1024);

        var handler = new ByteBuffer(32);
        handler.WriteUInt32(0);
        handler.WriteAscii("pict");
        handler.WriteZeros(12);
        handler.WriteByte(0);
        body.WriteBytes(FullBox(Hdlr, 0, 0, handler.Span));

        var pitm = new ByteBuffer(4);
        pitm.WriteUInt16(primary);
        body.WriteBytes(FullBox(Pitm, 0, 0, pitm.Span));

        var info = new ByteBuffer(256);
        info.WriteUInt16((UInt32)_items.Count);
        foreach (var item in _items)
        {
            var entry = new ByteBuffer(32);
            entry.WriteUInt16(item.Id);
            entry.WriteUInt16(0);
            entry.WriteUInt32(item.Type);
            entry.WriteByte(0);
            if (item.ContentType != null) entry.WriteCString(item.ContentType);
            info.WriteBytes(FullBox(Infe, 2, item.Hidden ? 1u : 0u, entry.Span));
        }

        body.WriteBytes(FullBox(Iinf, 0, 0, info.Span));

        var locations = new ByteBuffer(128);
        locations.WriteByte(0x44);
        locations.WriteByte(0x00);
        locations.WriteUInt16((UInt32)_items.Count);
        var fileOffset = mdatStart;
        var itemOffset = 0L;
        foreach (var item in _items)
        {
            locations.WriteUInt16(item.Id);
            locations.WriteUInt16(item.InIdat ? 1u : 0u);
            locations.WriteUInt16(0);
            locations.WriteUInt16(1);
            locations.WriteUInt32((UInt32)(item.InIdat ? itemOffset : fileOffset));
            locations.WriteUInt32((UInt32)item.Data.Length);
            if (item.InIdat) itemOffset += item.Data.Length;
            else fileOffset += item.Data.Length;
        }

        body.WriteBytes(FullBox(Iloc, 1, 0, locations.Span));

        var properties = new ByteBuffer(512);
        foreach (var property in _properties) properties.WriteBytes(property);
        var associations = new ByteBuffer(128);
        associations.WriteUInt32((UInt32)_items.Count);
        foreach (var item in _items)
        {
            associations.WriteUInt16(item.Id);
            associations.WriteByte((Byte)item.Properties.Count);
            foreach (var (index, essential) in item.Properties)
                associations.WriteByte((Byte)((essential ? 0x80 : 0) | index));
        }

        var iprp = new ByteBuffer(properties.Length + associations.Length + 32);
        iprp.WriteBytes(SimpleBox(Ipco, properties.Span));
        iprp.WriteBytes(FullBox(Ipma, 0, 0, associations.Span));
        body.WriteBytes(SimpleBox(Iprp, iprp.Span));

        if (_references.Count > 0)
        {
            var references = new ByteBuffer(128);
            foreach (var reference in _references)
            {
                var entry = new ByteBuffer(8 + (reference.To.Count * 2));
                entry.WriteUInt16(reference.From);
                entry.WriteUInt16((UInt32)reference.To.Count);
                foreach (var id in reference.To) entry.WriteUInt16(id);
                references.WriteBytes(SimpleBox(reference.Type, entry.Span));
            }

            body.WriteBytes(FullBox(Iref, 0, 0, references.Span));
        }

        if (groups is { Length: > 0 }) body.WriteBytes(groups);

        var itemData = new ByteBuffer(128);
        foreach (var item in _items)
        {
            if (item.InIdat) itemData.WriteBytes(item.Data);
        }

        if (itemData.Length > 0) body.WriteBytes(SimpleBox(Idat, itemData.Span));

        return FullBox(Meta, 0, 0, body.Span);
    }

    private static Byte[] GridDescriptor(HeifCodedImage image)
    {
        var large = image.DisplayWidth > 0xffff || image.DisplayHeight > 0xffff;
        var buffer = new ByteBuffer(12);
        buffer.WriteByte(0);
        buffer.WriteByte((Byte)(large ? 1 : 0));
        buffer.WriteByte((Byte)(image.Rows - 1));
        buffer.WriteByte((Byte)(image.Columns - 1));
        if (large)
        {
            buffer.WriteUInt32((UInt32)image.DisplayWidth);
            buffer.WriteUInt32((UInt32)image.DisplayHeight);
        }
        else
        {
            buffer.WriteUInt16((UInt32)image.DisplayWidth);
            buffer.WriteUInt16((UInt32)image.DisplayHeight);
        }

        return buffer.ToArray();
    }

    private static Byte[] IspePayload(Int32 width, Int32 height)
    {
        var buffer = new ByteBuffer(8);
        buffer.WriteUInt32((UInt32)width);
        buffer.WriteUInt32((UInt32)height);

        return buffer.ToArray();
    }

    private static Byte[] PixiPayload(Int32 channels, Int32 bitDepth)
    {
        var buffer = new ByteBuffer(6);
        buffer.WriteByte((Byte)channels);
        for (var i = 0; i < channels; i++) buffer.WriteByte((Byte)bitDepth);

        return buffer.ToArray();
    }

    private static Byte[] NclxPayload()
    {
        var buffer = new ByteBuffer(7);
        buffer.WriteAscii("nclx");
        buffer.WriteUInt16(1);
        buffer.WriteUInt16(13);
        buffer.WriteUInt16(6);
        buffer.WriteByte(0x80);

        return buffer.ToArray();
    }

    private static Byte[] ClapPayload(Int32 width, Int32 height, Int32 codedWidth, Int32 codedHeight)
    {
        var buffer = new ByteBuffer(32);
        buffer.WriteUInt32((UInt32)width);
        buffer.WriteUInt32(1);
        buffer.WriteUInt32((UInt32)height);
        buffer.WriteUInt32(1);
        buffer.WriteInt32(width - codedWidth);
        buffer.WriteUInt32(2);
        buffer.WriteInt32(height - codedHeight);
        buffer.WriteUInt32(2);

        return buffer.ToArray();
    }

    private static Byte[] BuildAlphaAuxType()
    {
        var buffer = new ByteBuffer(32);
        buffer.WriteAscii("urn:mpeg:hevc:2015:auxid:1");
        buffer.WriteByte(0);

        return buffer.ToArray();
    }

    private static Byte[] SimpleBox(UInt32 type, ReadOnlySpan<Byte> payload)
    {
        var buffer = new ByteBuffer(payload.Length + 8);
        buffer.WriteUInt32((UInt32)(payload.Length + 8));
        buffer.WriteUInt32(type);
        buffer.WriteBytes(payload);

        return buffer.ToArray();
    }

    private static Byte[] FullBox(UInt32 type, Byte version, UInt32 flags, ReadOnlySpan<Byte> payload)
    {
        var buffer = new ByteBuffer(payload.Length + 12);
        buffer.WriteUInt32((UInt32)(payload.Length + 12));
        buffer.WriteUInt32(type);
        buffer.WriteByte(version);
        buffer.WriteByte((Byte)(flags >> 16));
        buffer.WriteByte((Byte)(flags >> 8));
        buffer.WriteByte((Byte)flags);
        buffer.WriteBytes(payload);

        return buffer.ToArray();
    }

    private static UInt32 FourCc(String text) =>
        ((UInt32)text[0] << 24) | ((UInt32)text[1] << 16) | ((UInt32)text[2] << 8) | text[3];

    private static void WriteUInt32(Byte[] buffer, Int32 offset, UInt32 value)
    {
        buffer[offset] = (Byte)(value >> 24);
        buffer[offset + 1] = (Byte)(value >> 16);
        buffer[offset + 2] = (Byte)(value >> 8);
        buffer[offset + 3] = (Byte)value;
    }
}

