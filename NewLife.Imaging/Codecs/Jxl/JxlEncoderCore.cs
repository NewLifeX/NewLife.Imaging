using System.Buffers;

namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 纯托管编码器（模块化无损）</summary>
/// <remarks>
/// 码流结构对齐 libjxl 的解码顺序：签名与尺寸头、图像元数据、帧头、TOC、各段数据。
/// 单组图像（宽高都不超过组边长）只有一个 TOC 条目，其余段落为空；
/// 多组图像按「全局段 → DC 组 → AC 全局 → 各 AC 组」排布，组内以 128 &lt;&lt; 位移为边长。
/// 模块化部分使用梯度预测 + 按梯度分桶的 MA 树，熵编码为 rANS。
/// </remarks>
internal static class JxlEncoderCore
{
    private const Int32 GroupSizeShift = 1;
    private const Int32 GroupDim = 128 << GroupSizeShift;

    // 梯度分桶阈值，取自 libjxl 预测器成本估计的固定切分点中较稀疏的一组
    private static readonly Int32[] _cutoffs = [-64, -16, -4, 0, 4, 16, 64];

    /// <summary>编码图像帧</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="target">目标缓冲</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> target)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (frame.Width <= 0 || frame.Height <= 0) throw new ArgumentException("图像尺寸必须为正。", nameof(frame));

        var source = JxlSourceImage.Create(frame);
        var width = source.Width;
        var height = source.Height;

        var tree = width * height >= 256 ? JxlModularTree.CreateGradientTree(_cutoffs) : JxlModularTree.CreateSingleLeaf();

        var xsizeGroups = (width + GroupDim - 1) / GroupDim;
        var ysizeGroups = (height + GroupDim - 1) / GroupDim;
        var groupCount = xsizeGroups * ysizeGroups;
        var singleSection = groupCount == 1;

        var xsizeDcGroups = ((width + 7) / 8 + GroupDim - 1) / GroupDim;
        var ysizeDcGroups = ((height + 7) / 8 + GroupDim - 1) / GroupDim;
        var dcGroupCount = xsizeDcGroups * ysizeDcGroups;

        var globalTokens = new List<JxlToken>();
        var groupTokens = new List<JxlToken>[groupCount];
        for (var i = 0; i < groupCount; i++) groupTokens[i] = [];

        foreach (var channel in source.Channels)
        {
            if (width <= GroupDim && height <= GroupDim)
            {
                EncodeRect(channel, width, 0, 0, width, height, tree, globalTokens);

                continue;
            }

            for (var gy = 0; gy < ysizeGroups; gy++)
            {
                for (var gx = 0; gx < xsizeGroups; gx++)
                {
                    var x0 = gx * GroupDim;
                    var y0 = gy * GroupDim;
                    var w = Math.Min(GroupDim, width - x0);
                    var h = Math.Min(GroupDim, height - y0);
                    EncodeRect(channel, width, x0, y0, w, h, tree, groupTokens[gy * xsizeGroups + gx]);
                }
            }
        }

        var allTokens = new List<JxlToken>(globalTokens.Count);
        allTokens.AddRange(globalTokens);
        foreach (var list in groupTokens) allTokens.AddRange(list);

        var code = JxlEntropyEncoder.Build(allTokens, tree.LeafCount);

        // 全局段：量化矩阵 DC 默认标志 + 树 + 树直方图 + token 直方图 + 全局通道 token
        var globalWriter = new JxlBitWriter();
        globalWriter.WriteBit(true);        // 量化矩阵 DC 全默认（模块化帧同样要写）
        globalWriter.WriteBit(true);        // 使用全局树

        var treeTokens = new List<JxlToken>();
        tree.Tokenize(treeTokens);
        var treeCode = JxlEntropyEncoder.Build(treeTokens, 6);
        JxlEntropyEncoder.WriteHistograms(globalWriter, treeCode, 6);
        JxlEntropyEncoder.WriteTokens(globalWriter, treeTokens, treeCode);

        JxlEntropyEncoder.WriteHistograms(globalWriter, code, tree.LeafCount);
        WriteGroupHeader(globalWriter);
        JxlEntropyEncoder.WriteTokens(globalWriter, globalTokens, code);

        var globalSection = globalWriter.ToArray();

        var groupSections = new Byte[groupCount][];
        for (var i = 0; i < groupCount; i++)
        {
            if (groupTokens[i].Count == 0)
            {
                groupSections[i] = [];

                continue;
            }

            var writer = new JxlBitWriter();
            WriteGroupHeader(writer);
            JxlEntropyEncoder.WriteTokens(writer, groupTokens[i], code);
            groupSections[i] = writer.ToArray();
        }

        var metadata = new JxlImageMetadata
        {
            Width = width,
            Height = height,
            BitsPerSample = source.BitsPerSample,
            Modular16BitSufficient = source.BitsPerSample <= 16,
            XybEncoded = false,
            ColorEncoding = source.IsGray
                ? new JxlColorEncoding { AllDefault = false, ColorSpace = 1, WhitePoint = 1, TransferFunction = 13, RenderingIntent = 1 }
                : new JxlColorEncoding { AllDefault = true },
        };
        if (source.HasAlpha) metadata.ExtraChannels.Add(JxlExtraChannelInfo.CreateAlpha(source.BitsPerSample));

        var header = new JxlBitWriter();
        header.WriteBits(0x0AFF, 16);
        JxlSizeHeader.Write(header, width, height);
        JxlImageMetadata.Write(header, metadata);
        JxlTransformData.Write(header);
        header.AlignToByte();
        JxlFrameHeader.Write(header, GroupSizeShift, metadata.XybEncoded, metadata.ExtraChannels.Count);

        header.WriteBit(false);     // TOC 段顺序不打乱（permutation = 0）
        header.AlignToByte();

        var sizes = new List<Int32>();
        sizes.Add(globalSection.Length);
        if (!singleSection)
        {
            for (var i = 0; i < dcGroupCount; i++) sizes.Add(0);
            sizes.Add(0);
            foreach (var section in groupSections) sizes.Add(section.Length);
        }
        foreach (var size in sizes) WriteTocEntry(header, size);
        header.AlignToByte();

        var head = header.ToArray();
        var total = head.Length + globalSection.Length;
        foreach (var section in groupSections) total += section.Length;

        var span = target.GetSpan(total);
        head.CopyTo(span);
        var offset = head.Length;
        globalSection.CopyTo(span.Slice(offset));
        offset += globalSection.Length;
        foreach (var section in groupSections)
        {
            section.CopyTo(span.Slice(offset));
            offset += section.Length;
        }
        target.Advance(total);
    }

    private static void WriteGroupHeader(JxlBitWriter writer)
    {
        writer.WriteBit(true);      // 使用全局树
        writer.WriteBit(true);      // 加权预测器头整段默认
        writer.WriteBits(0, 2);     // 变换数量 0
    }

    private static void WriteTocEntry(JxlBitWriter writer, Int32 size)
    {
        var value = (UInt32)size;
        if (value < 1024)
        {
            writer.WriteBits(0, 2);
            writer.WriteBits(value, 10);
        }
        else if (value - 1024 < 1u << 14)
        {
            writer.WriteBits(1, 2);
            writer.WriteBits(value - 1024, 14);
        }
        else if (value >= 17408 && value - 17408 < 1u << 22)
        {
            writer.WriteBits(2, 2);
            writer.WriteBits(value - 17408, 22);
        }
        else
        {
            writer.WriteBits(3, 2);
            writer.WriteBits(value - 4211712, 30);
        }
    }

    private static void EncodeRect(Int32[] data, Int32 stride, Int32 x0, Int32 y0, Int32 width, Int32 height, JxlModularTree tree, List<JxlToken> tokens)
    {
        for (var y = 0; y < height; y++)
        {
            var row = (y0 + y) * stride + x0;
            for (var x = 0; x < width; x++)
            {
                var position = row + x;
                var value = data[position];

                var left = x > 0 ? data[position - 1] : (y > 0 ? data[position - stride] : 0);
                var top = y > 0 ? data[position - stride] : left;
                var topLeft = x > 0 && y > 0 ? data[position - stride - 1] : left;

                var gradient = left + top - topLeft;
                var low = Math.Min(left, top);
                var high = Math.Max(left, top);
                var guess = gradient < low ? low : (gradient > high ? high : gradient);

                tokens.Add(new JxlToken(tree.Lookup(gradient), JxlMath.PackSigned(value - guess)));
            }
        }
    }
}
