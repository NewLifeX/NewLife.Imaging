namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 序列头信息（still picture 简化路径）</summary>
internal sealed class Av1SequenceInfo
{
    /// <summary>档次</summary>
    public Int32 SeqProfile;

    /// <summary>是否 still picture</summary>
    public Boolean StillPicture;

    /// <summary>是否使用简化 still picture 头</summary>
    public Boolean ReducedStillPictureHeader;

    /// <summary>位深</summary>
    public Int32 BitDepth = 8;

    /// <summary>是否单色</summary>
    public Boolean Monochrome;

    /// <summary>水平色度子采样</summary>
    public Int32 SubsamplingX;

    /// <summary>垂直色度子采样</summary>
    public Int32 SubsamplingY;

    /// <summary>色度采样位置</summary>
    public Int32 ChromaSamplePosition;

    /// <summary>是否独立 UV 量化增量</summary>
    public Boolean SeparateUvDeltaQ;

    /// <summary>是否 128 超块</summary>
    public Boolean Use128SuperBlock;

    /// <summary>是否启用 filter intra</summary>
    public Boolean EnableFilterIntra;

    /// <summary>是否启用 intra 边缘滤波</summary>
    public Boolean EnableIntraEdgeFilter;

    /// <summary>是否启用超分辨率</summary>
    public Boolean EnableSuperRes;

    /// <summary>是否启用 CDEF</summary>
    public Boolean EnableCdef;

    /// <summary>是否启用环路恢复</summary>
    public Boolean EnableRestoration;

    /// <summary>是否写 film grain</summary>
    public Boolean FilmGrainParamsPresent;

    /// <summary>屏幕内容工具：0 关，1 开，2 由帧头决定</summary>
    public Int32 SeqForceScreenContentTools = 2;

    /// <summary>最大帧宽（减一后的位宽推导）</summary>
    public Int32 MaxFrameWidth;

    /// <summary>最大帧高</summary>
    public Int32 MaxFrameHeight;
}

/// <summary>AV1 帧结构信息（still picture 关键帧）</summary>
internal sealed class Av1FrameInfo
{
    /// <summary>帧宽（超分辨率后）</summary>
    public Int32 FrameWidth;

    /// <summary>帧高</summary>
    public Int32 FrameHeight;

    /// <summary>上采样宽度</summary>
    public Int32 UpscaledWidth;

    /// <summary>8×8 模式信息列数</summary>
    public Int32 MiCols;

    /// <summary>8×8 模式信息行数</summary>
    public Int32 MiRows;

    /// <summary>瓦片列数</summary>
    public Int32 TileCols;

    /// <summary>瓦片行数</summary>
    public Int32 TileRows;

    /// <summary>列方向瓦片数对数</summary>
    public Int32 TileColsLog2;

    /// <summary>行方向瓦片数对数</summary>
    public Int32 TileRowsLog2;

    /// <summary>每块瓦片大小字段字节数</summary>
    public Int32 TileSizeBytes = 1;

    /// <summary>基础量化参数</summary>
    public Int32 BaseQIndex;

    /// <summary>是否整帧无损</summary>
    public Boolean CodedLossless;

    /// <summary>TX 模式：0=LARGEST，1=SELECT，2=ONLY_4X4</summary>
    public Int32 TxMode;

    /// <summary>是否允许帧内块复制</summary>
    public Boolean AllowIntrabc;

    /// <summary>瓦片载荷（相对源数据数组的绝对字节偏移与长度）</summary>
    /// <remarks>偏移指向瓦片载荷首字节；非末块的尺寸字段位于上一块载荷之后。</remarks>
    public List<(Int32 Offset, Int32 Length)> Tiles = [];

    /// <summary>帧头占用的字节数</summary>
    /// <remarks>含帧头本身与瓦片组头（瓦片起止编号及其对齐填充），即首个瓦片载荷之前的全部字节。</remarks>
    public Int32 HeaderBytes;

    /// <summary>帧 OBU 载荷总长度（帧头 + 瓦片组头 + 瓦片数据）</summary>
    public Int32 PayloadLength;

    /// <summary>瓦片列起点（模式信息列）</summary>
    public Int32[] MiColStarts = [];

    /// <summary>瓦片行起点（模式信息行）</summary>
    public Int32[] MiRowStarts = [];

    /// <summary>是否禁用 CDF 自适应</summary>
    public Boolean DisableCdfUpdate;

    /// <summary>是否允许屏幕内容工具</summary>
    public Boolean AllowScreenContentTools;

    /// <summary>是否使用简化变换类型集</summary>
    public Boolean ReducedTxSet;

    /// <summary>是否使用量化矩阵</summary>
    public Boolean UsingQMatrix;

    /// <summary>亮度量化矩阵级别</summary>
    public Int32 QmY;

    /// <summary>色度量化矩阵级别</summary>
    public Int32 QmU;

    /// <summary>色度 V 量化矩阵级别</summary>
    public Int32 QmV;

    /// <summary>块级量化索引增量是否存在</summary>
    public Boolean DeltaQPresent;

    /// <summary>量化索引增量位数</summary>
    public Int32 DeltaQRes;

    /// <summary>环路滤波增量是否存在</summary>
    public Boolean DeltaLfPresent;

    /// <summary>环路滤波增量位数</summary>
    public Int32 DeltaLfRes;

    /// <summary>环路滤波增量是否分平面</summary>
    public Boolean DeltaLfMulti;

    /// <summary>亮度 DC 量化增量</summary>
    public Int32 DeltaQYDc;

    /// <summary>色度 U DC 量化增量</summary>
    public Int32 DeltaQUDc;

    /// <summary>色度 U AC 量化增量</summary>
    public Int32 DeltaQUAc;

    /// <summary>色度 V DC 量化增量</summary>
    public Int32 DeltaQVDc;

    /// <summary>色度 V AC 量化增量</summary>
    public Int32 DeltaQVAc;

    /// <summary>是否启用分段</summary>
    public Boolean SegmentationEnabled;

    /// <summary>分段特征值，索引 [分段][特征]，未启用时为 <c>null</c></summary>
    public Int32[][] SegmentFeatures;

    /// <summary>最大有效分段编号</summary>
    public Int32 LastActiveSegId;

    /// <summary>分段编号是否在 skip 之前读取</summary>
    public Boolean SegIdPreSkip;

    /// <summary>各分段的量化索引，未启用分段时只有第 0 项有效</summary>
    public Int32[] QIndexBySegment;

    /// <summary>各分段的整块无损标记</summary>
    public Boolean[] LosslessBySegment;

    /// <summary>环路滤波级别：Y、U、V、U/V 共用</summary>
    public Int32[] LoopFilterLevel = new Int32[4];

    /// <summary>环路滤波锐度</summary>
    public Int32 LoopFilterSharpness;

    /// <summary>环路滤波参考帧增量是否启用</summary>
    public Boolean LoopFilterDeltaEnabled;

    /// <summary>环路滤波参考帧增量，按 INTRA/LAST/LAST2/LAST3/GOLDEN/BWDREF/ALTREF2/ALTREF 排列</summary>
    public Int32[] LoopFilterRefDeltas = [1, 0, 0, 0, -1, 0, -1, -1];

    /// <summary>环路滤波模式增量</summary>
    public Int32[] LoopFilterModeDeltas = new Int32[2];

    /// <summary>CDEF 阻尼</summary>
    public Int32 CdefDamping = 3;

    /// <summary>CDEF 强度档位数对数</summary>
    public Int32 CdefBits;

    /// <summary>CDEF 亮度主强度</summary>
    public Int32[] CdefYPri = [0];

    /// <summary>CDEF 亮度次强度</summary>
    public Int32[] CdefYSec = [0];

    /// <summary>CDEF 色度主强度</summary>
    public Int32[] CdefUvPri = [0];

    /// <summary>CDEF 色度次强度</summary>
    public Int32[] CdefUvSec = [0];

    /// <summary>各平面的环路恢复类型：0 关、1 Wiener、2 Sgrproj、3 可切换</summary>
    public Int32[] FrameRestorationType = new Int32[3];

    /// <summary>是否存在环路恢复单元需要读取</summary>
    public Boolean UsesLr;

    /// <summary>各平面的环路恢复单元尺寸</summary>
    public Int32[] LoopRestorationSize = new Int32[3];

    /// <summary>色度环路恢复是否单独缩放单元尺寸</summary>
    public Boolean LrUvShift;
}

/// <summary>AV1 帧头与瓦片结构解析（still picture 简化路径）</summary>
/// <remarks>
/// 对齐 AV1 规范 <c>uncompressed_header</c> / <c>tile_info</c> / <c>tile_group_obu</c>，
/// 只支持 <c>reduced_still_picture_header=1</c> 的静态图（AVIF 静态图的常规形态），
/// 其余组合抛 <see cref="NotSupportedException"/>。像素级的 tile 解码见 CODEC-49b。
/// </remarks>
internal static class Av1FrameParser
{

    private const Int32 MaxTileWidth = 4096;
    private const Int32 MaxTileArea = 4096 * 2304;

    // 分段特征：位宽、上限、是否有符号
    private static readonly Int32[] _remapLrType = [0, 3, 1, 2];
    private static readonly Int32[] _segFeatureBits = [8, 6, 6, 6, 6, 3, 0, 0];
    private static readonly Int32[] _segFeatureMax = [255, 63, 63, 63, 63, 7, 0, 0];
    private static readonly Boolean[] _segFeatureSigned = [true, true, true, true, true, false, false, false];

    /// <summary>解析 AV1 序列头</summary>
    /// <param name="data">OBU 数据</param>
    /// <param name="obu">序列头 OBU</param>
    /// <returns>序列头信息</returns>
    public static Av1SequenceInfo ParseSequence(Byte[] data, Av1Obu obu)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));

        var reader = new Av1BitReader(data, obu.Offset, obu.Length);
        var info = new Av1SequenceInfo
        {
            SeqProfile = (Int32)reader.ReadBits(3),
        };
        info.StillPicture = reader.ReadBit();
        info.ReducedStillPictureHeader = reader.ReadBit();

        if (info.ReducedStillPictureHeader)
        {
            reader.ReadBits(5);     // seq_level_idx[0]
        }
        else
        {
            if (reader.ReadBit())
            {
                reader.ReadBits(32);
                reader.ReadBits(32);
                if (reader.ReadBit()) reader.ReadUvlc();
            }

            var decoderModelInfo = reader.ReadBit();
            if (decoderModelInfo)
            {
                reader.ReadBits(5);
                reader.ReadBits(32);
                reader.ReadBits(5);
                reader.ReadBits(5);
            }

            var initialDisplayDelay = reader.ReadBit();
            var points = (Int32)reader.ReadBits(5) + 1;
            for (var i = 0; i < points; i++)
            {
                reader.ReadBits(12);
                var level = (Int32)reader.ReadBits(5);
                if (level > 7) reader.ReadBit();
                if (decoderModelInfo && reader.ReadBit())
                {
                    for (var j = 0; j < 8; j++) reader.ReadBit();
                }
                if (initialDisplayDelay && reader.ReadBit()) reader.ReadBits(4);
            }
        }

        var widthBits = (Int32)reader.ReadBits(4) + 1;
        var heightBits = (Int32)reader.ReadBits(4) + 1;
        info.MaxFrameWidth = (Int32)reader.ReadBits(widthBits) + 1;
        info.MaxFrameHeight = (Int32)reader.ReadBits(heightBits) + 1;

        if (!info.ReducedStillPictureHeader && reader.ReadBit())
        {
            reader.ReadBits(4);
            reader.ReadBits(3);
        }

        info.Use128SuperBlock = reader.ReadBit();
        info.EnableFilterIntra = reader.ReadBit();
        info.EnableIntraEdgeFilter = reader.ReadBit();

        if (info.ReducedStillPictureHeader)
        {
            info.SeqForceScreenContentTools = 2;
        }
        else
        {
            reader.ReadBits(4);     // interintra / masked / warped / dual_filter
            var orderHint = reader.ReadBit();
            if (orderHint)
            {
                reader.ReadBit();   // enable_jnt_comp
                reader.ReadBit();   // enable_ref_frame_mvs
            }

            var chooseScreenContent = reader.ReadBit();
            info.SeqForceScreenContentTools = chooseScreenContent ? 2 : (Int32)reader.ReadBits(1);
            if (info.SeqForceScreenContentTools > 0)
            {
                var chooseIntegerMv = reader.ReadBit();
                if (!chooseIntegerMv) reader.ReadBit();
            }

            if (orderHint) reader.ReadBits(3);
        }

        info.EnableSuperRes = reader.ReadBit();
        info.EnableCdef = reader.ReadBit();
        info.EnableRestoration = reader.ReadBit();

        ReadColorConfig(reader, info);
        info.FilmGrainParamsPresent = reader.ReadBit();

        return info;
    }

    /// <summary>解析帧头与瓦片结构</summary>
    /// <param name="data">OBU 数据</param>
    /// <param name="sequence">序列头</param>
    /// <param name="frameObu">OBU_FRAME 或 OBU_TILE_GROUP</param>
    /// <returns>帧信息</returns>
    public static Av1FrameInfo ParseFrame(Byte[] data, Av1SequenceInfo sequence, Av1Obu frameObu)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (sequence == null) throw new ArgumentNullException(nameof(sequence));

        if (!sequence.ReducedStillPictureHeader || !sequence.StillPicture)
            throw new NotSupportedException("AV1 仅支持 reduced_still_picture_header 的静态图。");

        var reader = new Av1BitReader(data, frameObu.Offset, frameObu.Length);
        var info = new Av1FrameInfo();

        var frameWidth = sequence.MaxFrameWidth;
        var frameHeight = sequence.MaxFrameHeight;

        // ---- uncompressed_header ----
        info.DisableCdfUpdate = reader.ReadBit();
        var allowScreenContentTools = sequence.SeqForceScreenContentTools == 2 ? reader.ReadBit() : sequence.SeqForceScreenContentTools > 0;
        info.AllowScreenContentTools = allowScreenContentTools;

        // frame_size：reduced 模式下尺寸取序列头的最大尺寸
        // superres_params
        var useSuperres = sequence.EnableSuperRes && reader.ReadBit();
        var superresDenom = 8;
        if (useSuperres) superresDenom = (Int32)reader.ReadBits(3) + 9;
        info.UpscaledWidth = frameWidth;
        info.FrameWidth = (frameWidth * 8 + superresDenom / 2) / superresDenom;
        info.FrameHeight = frameHeight;

        // 尺寸来自序列头，可能被篡改成极大值；只做结构解析，这里挡住会让数组长度溢出的尺寸
        ImageDecodeLimits.EnsureSamples(info.FrameWidth, info.FrameHeight, 1, "AV1");

        // render_size
        if (reader.ReadBit())
        {
            reader.ReadBits(16);
            reader.ReadBits(16);
        }

        if (allowScreenContentTools && info.UpscaledWidth == info.FrameWidth)
        {
            info.AllowIntrabc = reader.ReadBit();
        }

        info.MiCols = 2 * ((info.FrameWidth + 7) >> 3);
        info.MiRows = 2 * ((info.FrameHeight + 7) >> 3);

        ReadTileInfo(reader, info, sequence);

        ReadQuantization(reader, sequence, info);

        // 分段参数之后才能确定 CodedLossless
        ReadSegmentation(reader, info);
        var qindexBySegment = ComputeSegmentQIndex(info.BaseQIndex, info.SegmentationEnabled ? info.SegmentFeatures : null);
        info.QIndexBySegment = qindexBySegment;

        if (info.BaseQIndex > 0)
        {
            info.DeltaQPresent = reader.ReadBit();
            if (info.DeltaQPresent) info.DeltaQRes = (Int32)reader.ReadBits(2);
        }

        if (info.DeltaQPresent && !info.AllowIntrabc)
        {
            info.DeltaLfPresent = reader.ReadBit();
            if (info.DeltaLfPresent)
            {
                info.DeltaLfRes = (Int32)reader.ReadBits(2);
                info.DeltaLfMulti = reader.ReadBit();
            }
        }

        // CodedLossless：所有分段的 qindex 与量化增量都为 0
        var lossless = true;
        foreach (var qindex in qindexBySegment)
        {
            if (qindex != 0)
            {
                lossless = false;

                break;
            }
        }
        info.CodedLossless = lossless && info.DeltaQYDc == 0 && info.DeltaQUDc == 0 && info.DeltaQUAc == 0 && info.DeltaQVDc == 0 && info.DeltaQVAc == 0;

        info.LosslessBySegment = new Boolean[8];
        for (var segment = 0; segment < 8; segment++)
            info.LosslessBySegment[segment] = qindexBySegment[segment] == 0 && info.DeltaQYDc == 0 && info.DeltaQUDc == 0 && info.DeltaQUAc == 0 && info.DeltaQVDc == 0 && info.DeltaQVAc == 0;

        ReadLoopFilter(reader, sequence, info);
        ReadCdef(reader, sequence, info);
        ReadLoopRestoration(reader, sequence, info);

        info.TxMode = info.CodedLossless ? 2 : (reader.ReadBit() ? 1 : 0);

        info.ReducedTxSet = reader.ReadBit();

        ReadFilmGrain(reader, sequence, info);

        // 帧头与瓦片数据之间按字节对齐
        Align(reader);

        var tileGroupOffset = reader.Position / 8 - frameObu.Offset;
        ParseTileGroup(data, frameObu, tileGroupOffset, info);

        return info;
    }

    private static void ReadColorConfig(Av1BitReader reader, Av1SequenceInfo info)
    {
        var highBitDepth = reader.ReadBit();
        var twelveBit = false;
        if (info.SeqProfile == 2 && highBitDepth) twelveBit = reader.ReadBit();
        info.BitDepth = !highBitDepth ? 8 : (twelveBit ? 12 : 10);

        info.Monochrome = info.SeqProfile != 1 && reader.ReadBit();

        var described = reader.ReadBit();
        var primaries = -1;
        var transfer = -1;
        var matrix = -1;
        if (described)
        {
            primaries = (Int32)reader.ReadBits(8);
            transfer = (Int32)reader.ReadBits(8);
            matrix = (Int32)reader.ReadBits(8);
        }

        if (info.Monochrome)
        {
            reader.ReadBit();           // color_range
            info.SubsamplingX = 1;
            info.SubsamplingY = 1;
            info.SeparateUvDeltaQ = false;

            return;
        }

        if (primaries == 1 && transfer == 13 && matrix == 0)
        {
            info.SubsamplingX = 0;
            info.SubsamplingY = 0;
        }
        else
        {
            reader.ReadBit();           // color_range
            if (info.SeqProfile == 0)
            {
                info.SubsamplingX = 1;
                info.SubsamplingY = 1;
            }
            else if (info.SeqProfile == 1)
            {
                info.SubsamplingX = 0;
                info.SubsamplingY = 0;
            }
            else if (info.BitDepth == 12)
            {
                info.SubsamplingX = reader.ReadBit() ? 1 : 0;
                info.SubsamplingY = info.SubsamplingX != 0 && reader.ReadBit() ? 1 : 0;
            }
            else
            {
                info.SubsamplingX = 1;
                info.SubsamplingY = 0;
            }
        }

        if (info.SubsamplingX != 0 && info.SubsamplingY != 0) info.ChromaSamplePosition = (Int32)reader.ReadBits(2);

        info.SeparateUvDeltaQ = reader.ReadBit();
    }

    private static void ReadTileInfo(Av1BitReader reader, Av1FrameInfo info, Av1SequenceInfo sequence)
    {
        var sbShift = sequence.Use128SuperBlock ? 5 : 4;
        var sbSize = sbShift + 2;
        var sbCols = sequence.Use128SuperBlock ? (info.MiCols + 31) >> 5 : (info.MiCols + 15) >> 4;
        var sbRows = sequence.Use128SuperBlock ? (info.MiRows + 31) >> 5 : (info.MiRows + 15) >> 4;

        var maxTileWidthSb = MaxTileWidth >> sbSize;
        var maxTileAreaSb = MaxTileArea >> (2 * sbSize);
        var minLog2TileCols = TileLog2(maxTileWidthSb, sbCols);
        var maxLog2TileCols = TileLog2(1, Math.Min(sbCols, 64));
        var maxLog2TileRows = TileLog2(1, Math.Min(sbRows, 64));
        var minLog2Tiles = Math.Max(minLog2TileCols, TileLog2(maxTileAreaSb, sbRows * sbCols));

        var uniform = reader.ReadBit();
        if (uniform)
        {
            var tileColsLog2 = minLog2TileCols;
            while (tileColsLog2 < maxLog2TileCols)
            {
                if (!reader.ReadBit()) break;

                tileColsLog2++;
            }

            var tileWidthSb = (sbCols + (1 << tileColsLog2) - 1) >> tileColsLog2;
            var colStarts = new List<Int32>();
            for (var start = 0; start < sbCols; start += tileWidthSb) colStarts.Add(start << sbShift);
            colStarts.Add(info.MiCols);
            info.MiColStarts = colStarts.ToArray();
            info.TileCols = colStarts.Count - 1;
            info.TileColsLog2 = tileColsLog2;

            var minLog2TileRows = Math.Max(minLog2Tiles - tileColsLog2, 0);
            var tileRowsLog2 = minLog2TileRows;
            while (tileRowsLog2 < maxLog2TileRows)
            {
                if (!reader.ReadBit()) break;

                tileRowsLog2++;
            }

            var tileHeightSb = (sbRows + (1 << tileRowsLog2) - 1) >> tileRowsLog2;
            var rowStarts = new List<Int32>();
            for (var start = 0; start < sbRows; start += tileHeightSb) rowStarts.Add(start << sbShift);
            rowStarts.Add(info.MiRows);
            info.MiRowStarts = rowStarts.ToArray();
            info.TileRows = rowStarts.Count - 1;
            info.TileRowsLog2 = tileRowsLog2;
        }
        else
        {
            throw new NotSupportedException("AV1 非均匀瓦片划分尚未支持。");
#pragma warning disable CS0162
            var colStarts = new List<Int32>();
            var startSb = 0;
            while (startSb < sbCols)
            {
                colStarts.Add(startSb << sbShift);
                var maxWidth = Math.Min(sbCols - startSb, maxTileWidthSb);
                var width = ReadNs(reader, maxWidth) + 1;
                startSb += width;
            }

            colStarts.Add(info.MiCols);
            info.MiColStarts = colStarts.ToArray();
            info.TileCols = colStarts.Count - 1;
            info.TileColsLog2 = TileLog2(1, info.TileCols);

            var areaSb = minLog2Tiles > 0 ? (sbRows * sbCols) >> (minLog2Tiles + 1) : maxTileAreaSb;
            var rowStarts = new List<Int32>();
            startSb = 0;
            while (startSb < sbRows)
            {
                rowStarts.Add(startSb << sbShift);
                var maxHeight = Math.Min(sbRows - startSb, Math.Max(1, areaSb / Math.Max(1, sbCols)));
                var height = ReadNs(reader, maxHeight) + 1;
                startSb += height;
            }

            rowStarts.Add(info.MiRows);
            info.MiRowStarts = rowStarts.ToArray();
            info.TileRows = rowStarts.Count - 1;
            info.TileRowsLog2 = TileLog2(1, info.TileRows);
#pragma warning restore CS0162
        }

        if (info.TileColsLog2 > 0 || info.TileRowsLog2 > 0)
        {
            reader.ReadBits(info.TileColsLog2 + info.TileRowsLog2);     // context_update_tile_id
            info.TileSizeBytes = (Int32)reader.ReadBits(2) + 1;
        }
    }

    private static void ReadQuantization(Av1BitReader reader, Av1SequenceInfo sequence, Av1FrameInfo info)
    {
        info.BaseQIndex = (Int32)reader.ReadBits(8);
        info.DeltaQYDc = ReadDeltaQ(reader);

        if (!sequence.Monochrome)
        {
            var diffUv = sequence.SeparateUvDeltaQ && reader.ReadBit();
            info.DeltaQUDc = ReadDeltaQ(reader);
            info.DeltaQUAc = ReadDeltaQ(reader);
            if (diffUv)
            {
                info.DeltaQVDc = ReadDeltaQ(reader);
                info.DeltaQVAc = ReadDeltaQ(reader);
            }
            else
            {
                info.DeltaQVDc = info.DeltaQUDc;
                info.DeltaQVAc = info.DeltaQUAc;
            }
        }

        // 规范中 qm_y/qm_u 恒为读出，单色码流同样写出；qm_v 由 separate_uv_delta_q 决定
        info.UsingQMatrix = reader.ReadBit();
        if (info.UsingQMatrix)
        {
            info.QmY = (Int32)reader.ReadBits(4);
            info.QmU = (Int32)reader.ReadBits(4);
            info.QmV = sequence.SeparateUvDeltaQ ? (Int32)reader.ReadBits(4) : info.QmU;
        }
    }

    private static Int32 ReadDeltaQ(Av1BitReader reader)
    {
        if (!reader.ReadBit()) return 0;

        // su(1 + 6)：7 位补码
        var value = (Int32)reader.ReadBits(7);
        if ((value & 0x40) != 0) value -= 0x80;

        return value;
    }

    private static void ReadSegmentation(Av1BitReader reader, Av1FrameInfo info)
    {
        info.SegmentationEnabled = reader.ReadBit();
        if (!info.SegmentationEnabled) return;

        // primary_ref_frame == PRIMARY_REF_NONE：update_map/update_data 恒为 1，不写比特
        var features = new Int32[8][];
        for (var segment = 0; segment < 8; segment++)
        {
            features[segment] = new Int32[8];
            for (var feature = 0; feature < 8; feature++)
            {
                if (!reader.ReadBit()) continue;

                info.LastActiveSegId = segment;

                // SEG_LVL_REF_FRAME 及之后的特征决定分段编号是否在 skip 之前读取
                if (feature >= 5) info.SegIdPreSkip = true;

                var bits = _segFeatureBits[feature];
                if (bits == 0)
                {
                    features[segment][feature] = 1;

                    continue;
                }

                var value = (Int32)reader.ReadBits(bits + (_segFeatureSigned[feature] ? 1 : 0));
                if (_segFeatureSigned[feature])
                {
                    // su(n)：按补码解释，最高位为符号位
                    var signMask = 1 << (bits + 1 - 1);
                    if ((value & signMask) != 0) value -= 2 * signMask;

                    value = Math.Max(-_segFeatureMax[feature], Math.Min(_segFeatureMax[feature], value));
                }

                features[segment][feature] = value;
            }
        }
        info.SegmentFeatures = features;

        // segmentation_temporal_update 仅用于帧间，intra 不写
    }

    private static Int32[] ComputeSegmentQIndex(Int32 baseQIndex, Int32[][] features)
    {
        var result = new Int32[8];
        for (var segment = 0; segment < 8; segment++)
        {
            var value = baseQIndex;
            var altQ = features == null ? 0 : features[segment][0];
            if (altQ != 0) value = Math.Max(0, Math.Min(255, baseQIndex + altQ));

            result[segment] = value;
        }

        return result;
    }

    private static void ReadLoopFilter(Av1BitReader reader, Av1SequenceInfo sequence, Av1FrameInfo info)
    {
        if (info.CodedLossless || info.AllowIntrabc) return;

        info.LoopFilterLevel[0] = (Int32)reader.ReadBits(6);
        info.LoopFilterLevel[1] = (Int32)reader.ReadBits(6);

        if (!sequence.Monochrome && (info.LoopFilterLevel[0] != 0 || info.LoopFilterLevel[1] != 0))
        {
            info.LoopFilterLevel[2] = (Int32)reader.ReadBits(6);
            info.LoopFilterLevel[3] = (Int32)reader.ReadBits(6);
        }

        info.LoopFilterSharpness = (Int32)reader.ReadBits(3);
        info.LoopFilterDeltaEnabled = reader.ReadBit();
        if (info.LoopFilterDeltaEnabled && reader.ReadBit())   // delta_update
        {
            for (var i = 0; i < 8; i++)
            {
                if (reader.ReadBit())
                {
                    var value = (Int32)reader.ReadBits(7);
                    if ((value & 0x40) != 0) value -= 0x80;
                    info.LoopFilterRefDeltas[i] = value;
                }
            }

            for (var i = 0; i < 2; i++)
            {
                if (reader.ReadBit())
                {
                    var value = (Int32)reader.ReadBits(7);
                    if ((value & 0x40) != 0) value -= 0x80;
                    info.LoopFilterModeDeltas[i] = value;
                }
            }
        }
    }

    private static void ReadCdef(Av1BitReader reader, Av1SequenceInfo sequence, Av1FrameInfo info)
    {
        if (info.CodedLossless || info.AllowIntrabc || !sequence.EnableCdef) return;

        info.CdefDamping = (Int32)reader.ReadBits(2) + 3;
        info.CdefBits = (Int32)reader.ReadBits(2);
        var count = 1 << info.CdefBits;
        info.CdefYPri = new Int32[count];
        info.CdefYSec = new Int32[count];
        info.CdefUvPri = new Int32[count];
        info.CdefUvSec = new Int32[count];
        for (var i = 0; i < count; i++)
        {
            info.CdefYPri[i] = (Int32)reader.ReadBits(4);
            info.CdefYSec[i] = (Int32)reader.ReadBits(2);
            if (info.CdefYSec[i] == 3) info.CdefYSec[i] = 4;
            if (!sequence.Monochrome)
            {
                info.CdefUvPri[i] = (Int32)reader.ReadBits(4);
                info.CdefUvSec[i] = (Int32)reader.ReadBits(2);
                if (info.CdefUvSec[i] == 3) info.CdefUvSec[i] = 4;
            }
        }
    }

    private static void ReadLoopRestoration(Av1BitReader reader, Av1SequenceInfo sequence, Av1FrameInfo info)
    {
        if (info.CodedLossless || info.AllowIntrabc || !sequence.EnableRestoration) return;

        // 码流类型编码经 Remap_Lr_Type 映射为：0 关、1 Wiener、2 Sgrproj、3 可切换
        var usesChromaLr = false;
        var planes = sequence.Monochrome ? 1 : 3;
        for (var i = 0; i < planes; i++)
        {
            var type = (Int32)reader.ReadBits(2);
            info.FrameRestorationType[i] = _remapLrType[type];
            if (info.FrameRestorationType[i] != 0)
            {
                info.UsesLr = true;
                if (i > 0) usesChromaLr = true;
            }
        }

        if (!info.UsesLr) return;

        var unitShift = 0;
        if (sequence.Use128SuperBlock)
        {
            unitShift = (Int32)reader.ReadBits(1) + 1;
        }
        else
        {
            unitShift = (Int32)reader.ReadBits(1);
            if (unitShift != 0) unitShift += (Int32)reader.ReadBits(1);
        }

        info.LoopRestorationSize[0] = 256 >> (2 - unitShift);

        if (sequence.SubsamplingX != 0 && sequence.SubsamplingY != 0 && usesChromaLr) info.LrUvShift = reader.ReadBit();
        var uvShift = info.LrUvShift ? 1 : 0;
        info.LoopRestorationSize[1] = info.LoopRestorationSize[0] >> uvShift;
        info.LoopRestorationSize[2] = info.LoopRestorationSize[0] >> uvShift;
    }

    private static void ReadFilmGrain(Av1BitReader reader, Av1SequenceInfo sequence, Av1FrameInfo info)
    {
        if (!sequence.FilmGrainParamsPresent) return;

        // 有 film grain 时后续语法尚未实现，直接拒绝，避免误解析瓦片数据
        throw new NotSupportedException("AV1 film grain 参数尚未支持。");
    }

    private static void ParseTileGroup(Byte[] data, Av1Obu frameObu, Int32 headerBytes, Av1FrameInfo info)
    {
        var groupStart = frameObu.Offset + headerBytes;
        var groupLength = frameObu.Length - headerBytes;
        if (groupLength < 0) throw new InvalidDataException("AV1 帧头超出 OBU 长度。");

        var reader = new Av1BitReader(data, groupStart, groupLength);
        var numTiles = info.TileCols * info.TileRows;
        var tgStart = 0;
        var tgEnd = numTiles - 1;

        if (numTiles > 1 && reader.ReadBit())
        {
            var bits = info.TileColsLog2 + info.TileRowsLog2;
            tgStart = (Int32)reader.ReadBits(bits);
            tgEnd = (Int32)reader.ReadBits(bits);
        }

        Align(reader);

        var position = reader.Position / 8 - groupStart;
        info.HeaderBytes = headerBytes + position;
        info.PayloadLength = frameObu.Length;
        for (var tile = tgStart; tile <= tgEnd; tile++)
        {
            var last = tile == tgEnd;
            var remaining = groupLength - position;
            var size = remaining;
            if (!last)
            {
                var value = 0;
                for (var i = 0; i < info.TileSizeBytes; i++) value |= data[groupStart + position + i] << (8 * i);
                position += info.TileSizeBytes;
                size = value + 1;
            }

            if (size < 0 || position + size > groupLength) throw new InvalidDataException("AV1 瓦片长度越界。");

            info.Tiles.Add((groupStart + position, size));
            position += size;
        }
    }

    private static Int32 ReadNs(Av1BitReader reader, Int32 n)
    {
        if (n <= 1) return 0;

        var w = FloorLog2((UInt32)n) + 1;
        var m = (1 << w) - n;
        var v = (Int32)reader.ReadBits(w - 1);
        if (v < m) return v;

        return (v << 1) - m + (Int32)reader.ReadBits(1);
    }

    private static Int32 FloorLog2(UInt32 value)
    {
        var result = 0;
        while (value >= 2)
        {
            value >>= 1;
            result++;
        }

        return result;
    }

    private static Int32 TileLog2(Int32 blockSize, Int32 target)
    {
        var k = 0;
        while ((Int64)blockSize << k < target) k++;

        return k;
    }

    private static void Align(Av1BitReader reader)
    {
        var padding = (8 - (reader.Position & 7)) & 7;
        if (padding > 0) reader.ReadBits(padding);
    }
}

