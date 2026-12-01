using System.Text;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AVIF 容器写出参数</summary>
internal sealed class AvifWriteOptions
{
    /// <summary>图像宽度</summary>
    public Int32 Width;

    /// <summary>图像高度</summary>
    public Int32 Height;

    /// <summary>位深</summary>
    public Int32 BitDepth = 8;

    /// <summary>是否单色</summary>
    public Boolean Monochrome;

    /// <summary>水平色度子采样</summary>
    public Int32 SubsamplingX;

    /// <summary>垂直色度子采样</summary>
    public Int32 SubsamplingY;

    /// <summary>序列档次</summary>
    public Int32 SeqProfile;

    /// <summary>序列级别</summary>
    public Int32 SeqLevel = 31;

    /// <summary>色度采样位置</summary>
    public Int32 ChromaSamplePosition;

    /// <summary>色彩原色，-1 表示不写 colr</summary>
    public Int32 ColorPrimaries = -1;

    /// <summary>传递特性</summary>
    public Int32 TransferCharacteristics = -1;

    /// <summary>矩阵系数</summary>
    public Int32 MatrixCoefficients = -1;

    /// <summary>是否全范围</summary>
    public Boolean ColorRange;

    /// <summary>Alpha 辅助项的 AV1 码流，null 表示不带 Alpha</summary>
    public Byte[] AlphaAv1;

    /// <summary>Alpha 平面位深</summary>
    public Int32 AlphaBitDepth = 8;

    /// <summary>Alpha 平面宽高</summary>
    public Int32 AlphaWidth;

    /// <summary>Alpha 平面高</summary>
    public Int32 AlphaHeight;
}

/// <summary>AVIF 容器写出（ISOBMFF 最小集）</summary>
/// <remarks>
/// 只做封装：把已编码的 AV1 码流（主图与可选 Alpha 辅助项）打包成 avif 文件，
/// 盒结构为 ftyp + meta(hdlr/pitm/iloc/iinf/iref/iprp) + mdat，与 AV1 编解码本身解耦。
/// </remarks>
internal static class AvifWriter
{
    private const String AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";

    /// <summary>写出 AVIF 文件</summary>
    /// <param name="primaryAv1">主图 AV1 码流</param>
    /// <param name="options">封装参数</param>
    /// <returns>AVIF 字节</returns>
    public static Byte[] Write(Byte[] primaryAv1, AvifWriteOptions options)
    {
        if (primaryAv1 == null) throw new ArgumentNullException(nameof(primaryAv1));
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (options.Width <= 0 || options.Height <= 0) throw new ArgumentException("图像尺寸必须为正。", nameof(options));

        var hasAlpha = options.AlphaAv1 is { Length: > 0 };
        var primaryId = 1;
        var alphaId = 2;
        var alphaWidth = options.AlphaWidth > 0 ? options.AlphaWidth : options.Width;
        var alphaHeight = options.AlphaHeight > 0 ? options.AlphaHeight : options.Height;

        // 属性表：1 ispe(Color) 2 pixi(Color) 3 av1C(Color) 4 colr / 5 ispe(A) 6 pixi(A) 7 av1C(A) 8 auxC
        var properties = new List<Byte[]>
        {
            Box("ispe", FullBoxData(0, 0, U32((UInt32)options.Width), U32((UInt32)options.Height))),
            Box("pixi", FullBoxData(0, 0, new[] { (Byte)(options.Monochrome ? 1 : 3) }, Repeat((Byte)options.BitDepth, options.Monochrome ? 1 : 3))),
            Box("av1C", BuildAv1Config(options, options.Monochrome, options.SubsamplingX, options.SubsamplingY)),
        };
        var primaryAssociations = new List<(Boolean Essential, Int32 Index)>
        {
            (true, 1),
            (false, 2),
            (true, 3),
        };
        if (options.ColorPrimaries >= 0 && options.TransferCharacteristics >= 0 && options.MatrixCoefficients >= 0)
        {
            properties.Add(Box("colr", BuildNclx(options)));
            primaryAssociations.Add((false, properties.Count));
        }

        var alphaAssociations = new List<(Boolean Essential, Int32 Index)>();
        if (hasAlpha)
        {
            properties.Add(Box("ispe", FullBoxData(0, 0, U32((UInt32)alphaWidth), U32((UInt32)alphaHeight))));
            alphaAssociations.Add((true, properties.Count));

            properties.Add(Box("pixi", FullBoxData(0, 0, new[] { (Byte)1 }, [(Byte)options.AlphaBitDepth])));
            alphaAssociations.Add((false, properties.Count));

            properties.Add(Box("av1C", BuildAv1Config(options, true, 1, 1, options.AlphaBitDepth, 0)));
            alphaAssociations.Add((true, properties.Count));

            properties.Add(Box("auxC", BuildAuxC()));
            alphaAssociations.Add((true, properties.Count));
        }

        // meta 内 iloc 需要绝对偏移：先按占位构造，再回填
        var items = new List<(Int32 Id, Byte[] Payload)>
        {
            (primaryId, primaryAv1),
        };
        if (hasAlpha) items.Add((alphaId, options.AlphaAv1));

        var meta = BuildMeta(properties, primaryAssociations, alphaAssociations, items, hasAlpha, primaryId, alphaId, 0, 0, 0, 0);
        var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("avif"), U32(0), Encoding.ASCII.GetBytes("avifmif1miaf"));

        // mdat 起点 = ftyp + meta + mdat 头
        var mdatPayloadStart = ftyp.Length + meta.Length + 8;
        var offsets = new List<Int32>();
        var position = mdatPayloadStart;
        foreach (var item in items)
        {
            offsets.Add(position);
            position += item.Payload.Length;
        }

        meta = BuildMeta(properties, primaryAssociations, alphaAssociations, items, hasAlpha, primaryId, alphaId,
            offsets[0], items[0].Payload.Length, hasAlpha ? offsets[1] : 0, hasAlpha ? items[1].Payload.Length : 0);

        // 回填后 meta 长度可能与占位一致，重新核算 mdat 起点
        mdatPayloadStart = ftyp.Length + meta.Length + 8;
        if (mdatPayloadStart != offsets[0])
        {
            var shift = mdatPayloadStart - offsets[0];
            for (var i = 0; i < offsets.Count; i++) offsets[i] += shift;

            meta = BuildMeta(properties, primaryAssociations, alphaAssociations, items, hasAlpha, primaryId, alphaId,
                offsets[0], items[0].Payload.Length, hasAlpha ? offsets[1] : 0, hasAlpha ? items[1].Payload.Length : 0);
        }

        var mdatPayload = Concat(items.Select(e => e.Payload).ToArray());
        var mdat = Box("mdat", mdatPayload);

        var result = new Byte[ftyp.Length + meta.Length + mdat.Length];
        var cursor = 0;
        foreach (var part in new[] { ftyp, meta, mdat })
        {
            Buffer.BlockCopy(part, 0, result, cursor, part.Length);
            cursor += part.Length;
        }

        return result;
    }

    private static Byte[] BuildMeta(List<Byte[]> properties, List<(Boolean Essential, Int32 Index)> primaryAssociations,
        List<(Boolean Essential, Int32 Index)> alphaAssociations, List<(Int32 Id, Byte[] Payload)> items, Boolean hasAlpha,
        Int32 primaryId, Int32 alphaId, Int32 primaryOffset, Int32 primaryLength, Int32 alphaOffset, Int32 alphaLength)
    {
        var hdlr = Box("hdlr", FullBoxData(0, 0, U32(0), Encoding.ASCII.GetBytes("pict"), new Byte[12], [0]));

        var pitm = Box("pitm", FullBoxData(0, 0, U16((UInt16)primaryId)));

        var locations = new List<Byte[]>();
        foreach (var item in items)
        {
            var offset = item.Id == primaryId ? primaryOffset : alphaOffset;
            var length = item.Id == primaryId ? primaryLength : alphaLength;
            if (length <= 0) continue;

            // item_ID(16) + data_reference_index(16) + base_offset(32，绝对偏移) + extent_count(16) + extent_offset(32) + extent_length(32)
            locations.Add(Concat(U16((UInt16)item.Id), U16(0), U32((UInt32)offset), U16(1), U32(0), U32((UInt32)length)));
        }

        var iloc = Box("iloc", FullBoxData(0, 0, [(Byte)0x44, (Byte)0x40], U16((UInt16)locations.Count), Concat(locations.ToArray())));

        var infes = new List<Byte[]>
        {
            Box("infe", FullBoxData(2, 0, U16((UInt16)primaryId), U16(0), Encoding.ASCII.GetBytes("av01"), [0])),
        };
        if (hasAlpha) infes.Add(Box("infe", FullBoxData(2, 0, U16((UInt16)alphaId), U16(0), Encoding.ASCII.GetBytes("av01"), [0])));
        var iinf = Box("iinf", FullBoxData(0, 0, U16((UInt16)infes.Count), Concat(infes.ToArray())));

        var children = new List<Byte[]> { hdlr, pitm, iloc, iinf };

        if (hasAlpha)
        {
            // iref 内部按引用类型分盒：auxl(from=Alpha, to=主图)
            var auxl = Box("auxl", U16((UInt16)alphaId), U16(1), U16((UInt16)primaryId));
            var iref = Box("iref", FullBoxData(0, 0, auxl));
            children.Add(iref);
        }

        var ipco = Box("ipco", Concat(properties.ToArray()));

        var entries = new List<Byte[]>
        {
            BuildIpmaEntry(primaryId, primaryAssociations),
        };
        if (hasAlpha) entries.Add(BuildIpmaEntry(alphaId, alphaAssociations));
        var ipma = Box("ipma", FullBoxData(0, 0, U32((UInt32)entries.Count), Concat(entries.ToArray())));
        children.Add(Box("iprp", ipco, ipma));

        return Box("meta", FullBoxData(0, 0, Concat(children.ToArray())));
    }

    private static Byte[] BuildIpmaEntry(Int32 id, List<(Boolean Essential, Int32 Index)> associations)
    {
        var data = new List<Byte>();
        data.AddRange(U16((UInt16)id));
        data.Add((Byte)associations.Count);
        foreach (var (essential, index) in associations)
            data.Add((Byte)((essential ? 0x80 : 0) | (index & 0x7F)));

        return data.ToArray();
    }

    private static Byte[] BuildAv1Config(AvifWriteOptions options, Boolean monochrome, Int32 subsamplingX, Int32 subsamplingY, Int32 bitDepth = 0, Int32 chromaSamplePosition = 0)
    {
        if (bitDepth <= 0) bitDepth = options.BitDepth;

        var high = bitDepth > 8 ? 1 : 0;
        var twelve = bitDepth > 10 ? 1 : 0;

        // marker(1) version(7) | seq_profile(3) seq_level_idx_0(5) | seq_tier_0(1) high_bitdepth(1) twelve_bit(1) monochrome(1) subsampling_x(1) subsampling_y(1) chroma_sample_position(2) reserved(3) | initial_presentation_delay_present(1) reserved(4)
        return
        [
            0x81,
            (Byte)(((options.SeqProfile & 0x07) << 5) | (options.SeqLevel & 0x1F)),
            (Byte)((high << 6) | (twelve << 5) | ((monochrome ? 1 : 0) << 4) | ((subsamplingX & 1) << 3) | ((subsamplingY & 1) << 2) | (chromaSamplePosition & 0x03)),
            0x00,
        ];
    }

    private static Byte[] BuildNclx(AvifWriteOptions options) =>
        FullBoxData(0, 0, Encoding.ASCII.GetBytes("nclx"), U16((UInt16)options.ColorPrimaries), U16((UInt16)options.TransferCharacteristics),
            U16((UInt16)options.MatrixCoefficients), [(Byte)(options.ColorRange ? 0x80 : 0)]);

    private static Byte[] BuildAuxC()
    {
        var urn = Encoding.ASCII.GetBytes(AlphaUrn);
        var data = new Byte[urn.Length + 1];
        Buffer.BlockCopy(urn, 0, data, 0, urn.Length);
        data[urn.Length] = 0;

        return FullBoxData(0, 0, data);
    }

    private static Byte[] Box(String type, params Byte[][] parts)
    {
        var payload = Concat(parts);
        var result = new Byte[8 + payload.Length];
        var size = (UInt32)result.Length;
        result[0] = (Byte)(size >> 24);
        result[1] = (Byte)(size >> 16);
        result[2] = (Byte)(size >> 8);
        result[3] = (Byte)size;

        var name = Encoding.ASCII.GetBytes(type);
        for (var i = 0; i < 4; i++) result[4 + i] = name[i];

        Buffer.BlockCopy(payload, 0, result, 8, payload.Length);

        return result;
    }

    private static Byte[] FullBoxData(Int32 version, Int32 flags, params Byte[][] parts)
    {
        var header = new Byte[] { (Byte)version, (Byte)(flags >> 16), (Byte)(flags >> 8), (Byte)flags };

        return Concat([header, Concat(parts)]);
    }

    private static Byte[] U16(UInt16 value) => [(Byte)(value >> 8), (Byte)value];

    private static Byte[] U32(UInt32 value) => [(Byte)(value >> 24), (Byte)(value >> 16), (Byte)(value >> 8), (Byte)value];

    private static Byte[] Repeat(Byte value, Int32 count)
    {
        var result = new Byte[count];
        for (var i = 0; i < count; i++) result[i] = value;

        return result;
    }

    private static Byte[] Concat(params Byte[][] parts)
    {
        var total = 0;
        foreach (var part in parts)
        {
            if (part != null) total += part.Length;
        }

        var result = new Byte[total];
        var offset = 0;
        foreach (var part in parts)
        {
            if (part == null) continue;

            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }
}
