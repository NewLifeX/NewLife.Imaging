namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 序列参数集</summary>
/// <remarks>只解析解码所需字段：图像尺寸、色度格式、位深、编码块与变换块尺寸、缩放矩阵、SAO/PCM 开关。</remarks>
internal sealed class HevcSps
{
    /// <summary>VPS 标识</summary>
    public Int32 VpsId;

    /// <summary>最大子层数减一</summary>
    public Int32 MaxSubLayersMinus1;

    /// <summary>SPS 标识</summary>
    public Int32 Id;

    /// <summary>色度格式：0 单色、1 4:2:0、2 4:2:2、3 4:4:4</summary>
    public Int32 ChromaFormatIdc;

    /// <summary>是否分离色度平面（4:4:4 扩展）</summary>
    public Boolean SeparateColourPlane;

    /// <summary>编码图像宽度</summary>
    public Int32 Width;

    /// <summary>编码图像高度</summary>
    public Int32 Height;

    /// <summary>编码图像宽度（含裁剪填充）</summary>
    public Int32 CodedWidth;

    /// <summary>编码图像高度（含裁剪填充）</summary>
    public Int32 CodedHeight;

    /// <summary>左裁剪</summary>
    public Int32 CropLeft;

    /// <summary>右裁剪</summary>
    public Int32 CropRight;

    /// <summary>上裁剪</summary>
    public Int32 CropTop;

    /// <summary>下裁剪</summary>
    public Int32 CropBottom;

    /// <summary>色度水平抽样因子</summary>
    public Int32 SubWidthC => ChromaFormatIdc is 1 or 2 ? 2 : 1;

    /// <summary>色度垂直抽样因子</summary>
    public Int32 SubHeightC => ChromaFormatIdc == 1 ? 2 : 1;

    /// <summary>色度阵列类型，0 表示单色或分离平面</summary>
    public Int32 ChromaArrayType => SeparateColourPlane ? 0 : ChromaFormatIdc;

    /// <summary>图像宽度方向 CTB 数</summary>
    public Int32 PicWidthInCtbs => (CodedWidth + (1 << Log2CtbSize) - 1) >> Log2CtbSize;

    /// <summary>图像高度方向 CTB 数</summary>
    public Int32 PicHeightInCtbs => (CodedHeight + (1 << Log2CtbSize) - 1) >> Log2CtbSize;

    /// <summary>亮度位深</summary>
    public Int32 BitDepthLuma;

    /// <summary>色度位深</summary>
    public Int32 BitDepthChroma;

    /// <summary>最小亮度编码块边长的 log2</summary>
    public Int32 Log2MinCbSize;

    /// <summary>编码块最大与最小尺寸差值</summary>
    public Int32 Log2DiffMaxMinCbSize;

    /// <summary>CTB 边长的 log2</summary>
    public Int32 Log2CtbSize => Log2MinCbSize + Log2DiffMaxMinCbSize;

    /// <summary>最小变换块边长的 log2</summary>
    public Int32 Log2MinTbSize;

    /// <summary>变换块最大与最小尺寸差值</summary>
    public Int32 Log2DiffMaxMinTbSize;

    /// <summary>变换块最大边长的 log2</summary>
    public Int32 Log2MaxTbSize => Log2MinTbSize + Log2DiffMaxMinTbSize;

    /// <summary>帧内变换树最大深度</summary>
    public Int32 MaxTransformHierarchyDepthIntra;

    /// <summary>是否启用非对称划分</summary>
    public Boolean AmpEnabled;

    /// <summary>是否启用采样自适应偏移</summary>
    public Boolean SaoEnabled;

    /// <summary>是否启用 PCM</summary>
    public Boolean PcmEnabled;

    /// <summary>PCM 采样位深</summary>
    public Int32 PcmBitDepthLuma;

    /// <summary>PCM 采样位深（色度）</summary>
    public Int32 PcmBitDepthChroma;

    /// <summary>是否启用强帧内平滑</summary>
    public Boolean StrongIntraSmoothing;

    /// <summary>长期参考图像个数</summary>
    public Int32 LongTermRefPicsCount;

    /// <summary>是否携带长期参考图像</summary>
    public Boolean LongTermRefPicsPresent;

    /// <summary>是否启用时域运动矢量预测</summary>
    public Boolean TemporalMvpEnabled;

    /// <summary>是否携带缩放矩阵</summary>
    public Boolean ScalingListEnabled;

    /// <summary>缩放矩阵数据，按 [尺寸][矩阵序号] 保存 DC 与 AC</summary>
    public HevcScalingList ScalingList = new();

    /// <summary>短期参考图像集数量</summary>
    public Int32 ShortTermRefPicSetCount;

    /// <summary>POC 低位比特数</summary>
    public Int32 Log2MaxPicOrderCntLsb;

    /// <summary>解析 SPS 的 RBSP（去掉 2 字节 NAL 头）</summary>
    /// <param name="rbsp">RBSP 字节</param>
    /// <param name="sps">解析结果</param>
    /// <returns>成功返回 true</returns>
    public static Boolean TryParse(Byte[] rbsp, out HevcSps sps)
    {
        sps = null;
        var reader = new HevcBitReader(rbsp, 2, rbsp.Length - 2);
        try
        {
            var result = new HevcSps { VpsId = (Int32)reader.ReadBits(4) };
            result.MaxSubLayersMinus1 = (Int32)reader.ReadBits(3);
            reader.ReadBits(1);
            SkipProfileTierLevel(ref reader, result.MaxSubLayersMinus1, true);

            result.Id = (Int32)reader.ReadUnsignedExpGolomb();
            var chroma = (Int32)reader.ReadUnsignedExpGolomb();
            result.ChromaFormatIdc = chroma;
            if (chroma == 3) result.SeparateColourPlane = reader.ReadFlag();

            var width = (Int32)reader.ReadUnsignedExpGolomb();
            var height = (Int32)reader.ReadUnsignedExpGolomb();
            result.CodedWidth = width;
            result.CodedHeight = height;
            if (reader.ReadFlag())
            {
                result.CropLeft = (Int32)reader.ReadUnsignedExpGolomb();
                result.CropRight = (Int32)reader.ReadUnsignedExpGolomb();
                result.CropTop = (Int32)reader.ReadUnsignedExpGolomb();
                result.CropBottom = (Int32)reader.ReadUnsignedExpGolomb();
                var subWidth = chroma is 1 or 2 ? 2 : 1;
                var subHeight = chroma == 1 ? 2 : 1;
                result.Width = width - ((result.CropLeft + result.CropRight) * subWidth);
                result.Height = height - ((result.CropTop + result.CropBottom) * subHeight);
            }
            else
            {
                result.Width = width;
                result.Height = height;
            }
            result.BitDepthLuma = (Int32)reader.ReadUnsignedExpGolomb() + 8;
            result.BitDepthChroma = (Int32)reader.ReadUnsignedExpGolomb() + 8;
            result.Log2MaxPicOrderCntLsb = (Int32)reader.ReadUnsignedExpGolomb() + 4;
            var subLayerOrdering = reader.ReadFlag();
            for (var i = subLayerOrdering ? 0 : result.MaxSubLayersMinus1; i <= result.MaxSubLayersMinus1; i++)
            {
                reader.ReadUnsignedExpGolomb();
                reader.ReadUnsignedExpGolomb();
                reader.ReadUnsignedExpGolomb();
            }

            result.Log2MinCbSize = (Int32)reader.ReadUnsignedExpGolomb() + 3;
            result.Log2DiffMaxMinCbSize = (Int32)reader.ReadUnsignedExpGolomb();
            result.Log2MinTbSize = (Int32)reader.ReadUnsignedExpGolomb() + 2;
            result.Log2DiffMaxMinTbSize = (Int32)reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            result.MaxTransformHierarchyDepthIntra = (Int32)reader.ReadUnsignedExpGolomb();

            result.ScalingListEnabled = reader.ReadFlag();
            if (result.ScalingListEnabled && reader.ReadFlag()) result.ScalingList.Read(ref reader);
            result.AmpEnabled = reader.ReadFlag();
            result.SaoEnabled = reader.ReadFlag();
            result.PcmEnabled = reader.ReadFlag();
            if (result.PcmEnabled)
            {
                result.PcmBitDepthLuma = (Int32)reader.ReadBits(4) + 1;
                result.PcmBitDepthChroma = (Int32)reader.ReadBits(4) + 1;
                reader.ReadUnsignedExpGolomb();
                reader.ReadUnsignedExpGolomb();
                reader.ReadBits(1);
            }

            var numShortTerm = (Int32)reader.ReadUnsignedExpGolomb();
            if (numShortTerm is < 0 or > 64) return false;
            result.ShortTermRefPicSetCount = numShortTerm;
            var deltaPocs = new Int32[numShortTerm];
            for (var i = 0; i < numShortTerm; i++) SkipShortTermRefPicSet(ref reader, i, deltaPocs);

            var numLongTermSps = (Int32)reader.ReadUnsignedExpGolomb();
            if (numLongTermSps is < 0 or > 32) return false;
            var numLongTermPics = (Int32)reader.ReadUnsignedExpGolomb();
            if (numLongTermPics is < 0 or > 32) return false;
            result.LongTermRefPicsCount = numLongTermSps + numLongTermPics;
            for (var i = 0; i < numLongTermSps + numLongTermPics; i++)
            {
                if (i < numLongTermSps)
                {
                    reader.ReadBits(HevcSliceHeader.GetBits(numLongTermSps - 1));
                }
                else
                {
                    reader.ReadBits(result.Log2MaxPicOrderCntLsb);
                    reader.ReadBits(1);
                }

                if (reader.ReadFlag()) reader.ReadUnsignedExpGolomb();
            }

            result.LongTermRefPicsPresent = true;
            result.TemporalMvpEnabled = reader.ReadFlag();
            result.StrongIntraSmoothing = reader.ReadFlag();

            if (reader.ReadFlag()) SkipVui(ref reader);
            if (reader.ReadFlag())
            {
                var rangeExtension = reader.ReadFlag();
                var multilayerExtension = reader.ReadFlag();
                reader.ReadFlag();
                var sccExtension = reader.ReadFlag();
                reader.ReadBits(4);
                if (multilayerExtension || sccExtension) return false;
                if (rangeExtension)
                {
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    if (reader.ReadFlag()) result.StrongIntraSmoothing = false;
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                }
            }

            sps = result;

            return true;
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static void SkipProfileTierLevel(ref HevcBitReader reader, Int32 maxSubLayers, Boolean profilePresent)
    {
        if (profilePresent)
        {
            reader.ReadBits(2);
            reader.ReadBits(1);
            reader.ReadBits(5);
            reader.ReadBits(32);
            reader.ReadBits(48);
        }

        reader.ReadBits(8);
        Span<Boolean> profile = stackalloc Boolean[8];
        Span<Boolean> level = stackalloc Boolean[8];
        for (var i = 0; i < maxSubLayers; i++)
        {
            profile[i] = reader.ReadFlag();
            level[i] = reader.ReadFlag();
        }

        if (maxSubLayers > 0)
        {
            for (var i = maxSubLayers; i < 8; i++) reader.ReadBits(2);
        }

        for (var i = 0; i < maxSubLayers; i++)
        {
            if (profile[i])
            {
                reader.ReadBits(2);
                reader.ReadBits(1);
                reader.ReadBits(5);
                reader.ReadBits(32);
                reader.ReadBits(48);
            }

            if (level[i]) reader.ReadBits(8);
        }
    }

    private static void SkipVui(ref HevcBitReader reader)
    {
        if (reader.ReadFlag())
        {
            var aspect = (Int32)reader.ReadBits(8);
            if (aspect == 255)
            {
                reader.ReadBits(16);
                reader.ReadBits(16);
            }
        }

        if (reader.ReadFlag()) reader.ReadBits(1);
        if (reader.ReadFlag())
        {
            reader.ReadBits(3);
            reader.ReadBits(1);
            if (reader.ReadFlag())
            {
                reader.ReadBits(8);
                reader.ReadBits(8);
                reader.ReadBits(8);
            }
        }

        if (reader.ReadFlag())
        {
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
        }

        reader.ReadBits(1);
        reader.ReadBits(1);
        reader.ReadBits(1);
        if (reader.ReadFlag())
        {
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
        }

        if (reader.ReadFlag())
        {
            reader.ReadBits(32);
            reader.ReadBits(32);
            if (reader.ReadFlag()) reader.ReadUnsignedExpGolomb();
            if (reader.ReadFlag()) SkipHrd(ref reader, 0);
        }

        if (reader.ReadFlag())
        {
            reader.ReadBits(1);
            reader.ReadBits(1);
            reader.ReadBits(1);
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
        }
    }

    private static void SkipHrd(ref HevcBitReader reader, Int32 maxSubLayers)
    {
        var nal = reader.ReadFlag();
        var vcl = reader.ReadFlag();
        var subPic = false;
        if (nal || vcl)
        {
            subPic = reader.ReadFlag();
            if (subPic)
            {
                reader.ReadBits(8);
                reader.ReadBits(5);
                reader.ReadBits(1);
                reader.ReadBits(5);
            }

            reader.ReadBits(4);
            reader.ReadBits(4);
            if (subPic) reader.ReadBits(4);
            reader.ReadBits(5);
            reader.ReadBits(5);
            reader.ReadBits(5);
        }

        var cpb = new Int32[maxSubLayers + 1];
        for (var i = 0; i <= maxSubLayers; i++)
        {
            var fixedGeneral = reader.ReadFlag();
            var fixedWithin = fixedGeneral || reader.ReadFlag();
            var lowDelay = false;
            if (fixedWithin) lowDelay = reader.ReadFlag();
            if (!lowDelay) cpb[i] = (Int32)reader.ReadUnsignedExpGolomb();
            if (nal) SkipSubLayerHrd(ref reader, cpb[i], subPic);
            if (vcl) SkipSubLayerHrd(ref reader, cpb[i], subPic);
        }
    }

    private static void SkipSubLayerHrd(ref HevcBitReader reader, Int32 count, Boolean subPic)
    {
        for (var i = 0; i <= count; i++)
        {
            reader.ReadUnsignedExpGolomb();
            reader.ReadUnsignedExpGolomb();
            if (subPic)
            {
                reader.ReadUnsignedExpGolomb();
                reader.ReadUnsignedExpGolomb();
            }

            reader.ReadBits(1);
        }
    }

    private static void SkipShortTermRefPicSet(ref HevcBitReader reader, Int32 index, Int32[] deltaPocs)
    {
        var interPrediction = index != 0 && reader.ReadFlag();
        if (interPrediction)
        {
            var reference = index - 1 - (Int32)reader.ReadUnsignedExpGolomb();
            if (reference < 0 || reference >= index) reference = index - 1;
            reader.ReadBits(1);
            reader.ReadUnsignedExpGolomb();
            var count = deltaPocs[reference] + 1;
            for (var j = 0; j < count; j++)
            {
                if (!reader.ReadFlag()) reader.ReadBits(1);
            }

            deltaPocs[index] = Math.Min(count + 1, 16);

            return;
        }

        var numNegative = (Int32)reader.ReadUnsignedExpGolomb();
        var numPositive = (Int32)reader.ReadUnsignedExpGolomb();
        if (numNegative is < 0 or > 16 || numPositive is < 0 or > 16) numNegative = numPositive = 0;
        for (var i = 0; i < numNegative + numPositive; i++)
        {
            reader.ReadUnsignedExpGolomb();
            reader.ReadBits(1);
        }

        deltaPocs[index] = numNegative + numPositive;
    }
}

/// <summary>HEVC 缩放矩阵</summary>
/// <remarks>按 H.265 7.3.4 保存 4×4/8×8/16×16/32×32 的 DC 系数与 AC 矩阵；未传时由默认推导生成。</remarks>
internal sealed class HevcScalingList
{
    /// <summary>矩阵尺寸档位数：4/8/16/32</summary>
    public const Int32 Sizes = 4;

    /// <summary>尺寸档位对应的边长 log2</summary>
    public static ReadOnlySpan<Int32> Log2Sizes => [2, 3, 4, 5];

    /// <summary>尺寸档位对应的矩阵边长</summary>
    public static ReadOnlySpan<Int32> Dimensions => [4, 8, 16, 32];

    /// <summary>每个尺寸档位的矩阵个数</summary>
    public static ReadOnlySpan<Int32> Counts => [6, 6, 6, 2];

    /// <summary>DC 系数，按 [尺寸][矩阵] 索引</summary>
    public Int32[][] Dc { get; } = CreateDc();

    /// <summary>AC 矩阵，按 [尺寸][矩阵] 索引，行优先</summary>
    public Int32[][][] Ac { get; } = CreateAc();

    /// <summary>读取缩放矩阵数据</summary>
    /// <param name="reader">RBSP 读取器</param>
    public void Read(ref HevcBitReader reader)
    {
        for (var sizeId = 0; sizeId < Sizes; sizeId++)
        {
            var dimension = Dimensions[sizeId];
            for (var matrixId = 0; matrixId < Counts[sizeId]; matrixId++)
            {
                if (!reader.ReadFlag())
                {
                    var predicted = sizeId == 0 ? null : Ac[sizeId - 1][Math.Min(matrixId, Counts[sizeId - 1] - 1)];
                    var dc = sizeId == 0 ? 16 : Dc[sizeId - 1][Math.Min(matrixId, Counts[sizeId - 1] - 1)];
                    Dc[sizeId][matrixId] = dc;
                    if (predicted != null)
                    {
                        var step = dimension / (dimension >> 1);
                        for (var y = 0; y < dimension; y++)
                            for (var x = 0; x < dimension; x++)
                                Ac[sizeId][matrixId][(y * dimension) + x] = predicted[(y / step * (dimension >> 1)) * (dimension >> 1) + (x / step)];
                    }

                    continue;
                }

                var delta = (Int32)reader.ReadSignedExpGolomb();
                Dc[sizeId][matrixId] = (sizeId == 0 && matrixId > 1 ? 16 : 8) + 8 * delta;
                for (var i = 0; i < dimension * dimension; i++) Ac[sizeId][matrixId][i] = 8;
                reader.ReadUnsignedExpGolomb();
            }
        }
    }

    private static Int32[][] CreateDc()
    {
        var result = new Int32[Sizes][];
        for (var i = 0; i < Sizes; i++)
        {
            result[i] = new Int32[Counts[i]];
            for (var k = 0; k < Counts[i]; k++) result[i][k] = 16;
        }

        return result;
    }

    private static Int32[][][] CreateAc()
    {
        var result = new Int32[Sizes][][];
        for (var i = 0; i < Sizes; i++)
        {
            result[i] = new Int32[Counts[i]][];
            var dimension = Dimensions[i];
            for (var k = 0; k < Counts[i]; k++)
            {
                result[i][k] = new Int32[dimension * dimension];
                for (var n = 0; n < result[i][k].Length; n++) result[i][k][n] = 16;
            }
        }

        return result;
    }
}

/// <summary>HEVC 图像参数集</summary>
internal sealed class HevcPps
{
    /// <summary>PPS 标识</summary>
    public Int32 Id;

    /// <summary>引用的 SPS 标识</summary>
    public Int32 SpsId;

    /// <summary>是否允许依赖条带</summary>
    public Boolean DependentSliceSegments;

    /// <summary>是否写图像输出标志</summary>
    public Boolean OutputFlagPresent;

    /// <summary>条带头扩展位数</summary>
    public Int32 ExtraSliceHeaderBits;

    /// <summary>是否启用符号隐藏</summary>
    public Boolean SignDataHiding;

    /// <summary>是否允许条带自定义 CABAC 初始化</summary>
    public Boolean CabacInitPresent;

    /// <summary>默认 L0 参考数减一</summary>
    public Int32 NumRefIdxL0DefaultActive;

    /// <summary>默认 L1 参考数减一</summary>
    public Int32 NumRefIdxL1DefaultActive;

    /// <summary>初始 QP 偏移</summary>
    public Int32 InitQpMinus26;

    /// <summary>是否限制帧内预测参考</summary>
    public Boolean ConstrainedIntraPred;

    /// <summary>是否启用变换跳过</summary>
    public Boolean TransformSkipEnabled;

    /// <summary>是否启用 CU QP 增量</summary>
    public Boolean CuQpDeltaEnabled;

    /// <summary>CU QP 增量深度</summary>
    public Int32 DiffCuQpDeltaDepth;

    /// <summary>Cb QP 偏移</summary>
    public Int32 CbQpOffset;

    /// <summary>Cr QP 偏移</summary>
    public Int32 CrQpOffset;

    /// <summary>是否在条带头写色度 QP 偏移</summary>
    public Boolean SliceChromaQpOffsetsPresent;

    /// <summary>是否启用加权预测</summary>
    public Boolean WeightedPred;

    /// <summary>是否启用加权双预测</summary>
    public Boolean WeightedBipred;

    /// <summary>是否启用变换量化旁路</summary>
    public Boolean TransquantBypass;

    /// <summary>是否启用瓦片</summary>
    public Boolean TilesEnabled;

    /// <summary>瓦片列数</summary>
    public Int32 TileColumns;

    /// <summary>瓦片行数</summary>
    public Int32 TileRows;

    /// <summary>瓦片是否均匀划分</summary>
    public Boolean UniformSpacing = true;

    /// <summary>非均匀瓦片列宽减一（CTB 数）</summary>
    public Int32[] ColumnWidthsMinus1 = [];

    /// <summary>非均匀瓦片行高减一（CTB 数）</summary>
    public Int32[] RowHeightsMinus1 = [];

    /// <summary>是否跨瓦片滤波</summary>
    public Boolean LoopFilterAcrossTiles;

    /// <summary>去块滤波 beta 偏移</summary>
    public Int32 BetaOffsetDiv2;

    /// <summary>去块滤波 tc 偏移</summary>
    public Int32 TcOffsetDiv2;

    /// <summary>变换跳过的最大块尺寸的 log2</summary>
    public Int32 Log2MaxTransformSkipSize = 2;

    /// <summary>色度 QP 列表是否启用</summary>
    public Boolean ChromaQpOffsetListEnabled;

    /// <summary>PPS 缩放矩阵数据</summary>
    public HevcScalingList ScalingList;

    /// <summary>初始 QP，26 加 PPS 偏移</summary>
    public Int32 InitQp => 26 + InitQpMinus26;

    /// <summary>是否启用 WPP</summary>
    public Boolean EntropyCodingSync;

    /// <summary>是否跨条带边界滤波</summary>
    public Boolean LoopFilterAcrossSlices;

    /// <summary>是否携带去块滤波控制字段</summary>
    public Boolean DeblockingFilterControlPresent;

    /// <summary>去块滤波偏移覆盖标志</summary>
    public Boolean DeblockingOverrideEnabled;

    /// <summary>默认是否关闭去块滤波</summary>
    public Boolean DeblockingDisabled;

    /// <summary>是否携带缩放矩阵</summary>
    public Boolean ScalingListPresent;

    /// <summary>是否携带参考列表修改标志</summary>
    public Boolean ListsModificationPresent;

    /// <summary>并行合并层级</summary>
    public Int32 Log2ParallelMergeLevel;

    /// <summary>是否携带条带头扩展</summary>
    public Boolean SliceHeaderExtensionPresent;

    /// <summary>解析 PPS 的 RBSP</summary>
    /// <param name="rbsp">RBSP 字节</param>
    /// <param name="pps">解析结果</param>
    /// <returns>成功返回 true</returns>
    public static Boolean TryParse(Byte[] rbsp, out HevcPps pps)
    {
        pps = null;
        var reader = new HevcBitReader(rbsp, 2, rbsp.Length - 2);
        try
        {
            var result = new HevcPps
            {
                Id = (Int32)reader.ReadUnsignedExpGolomb(),
                SpsId = (Int32)reader.ReadUnsignedExpGolomb(),
                DependentSliceSegments = reader.ReadFlag(),
                OutputFlagPresent = reader.ReadFlag(),
                ExtraSliceHeaderBits = (Int32)reader.ReadBits(3),
                SignDataHiding = reader.ReadFlag(),
                CabacInitPresent = reader.ReadFlag(),
                NumRefIdxL0DefaultActive = (Int32)reader.ReadUnsignedExpGolomb(),
                NumRefIdxL1DefaultActive = (Int32)reader.ReadUnsignedExpGolomb(),
                InitQpMinus26 = reader.ReadSignedExpGolomb(),
                ConstrainedIntraPred = reader.ReadFlag(),
                TransformSkipEnabled = reader.ReadFlag(),
                CuQpDeltaEnabled = reader.ReadFlag(),
            };
            if (result.CuQpDeltaEnabled) result.DiffCuQpDeltaDepth = (Int32)reader.ReadUnsignedExpGolomb();

            result.CbQpOffset = reader.ReadSignedExpGolomb();
            result.CrQpOffset = reader.ReadSignedExpGolomb();
            result.SliceChromaQpOffsetsPresent = reader.ReadFlag();
            result.WeightedPred = reader.ReadFlag();
            result.WeightedBipred = reader.ReadFlag();
            result.TransquantBypass = reader.ReadFlag();
            result.TilesEnabled = reader.ReadFlag();
            result.EntropyCodingSync = reader.ReadFlag();
            if (result.TilesEnabled)
            {
                result.TileColumns = (Int32)reader.ReadUnsignedExpGolomb() + 1;
                result.TileRows = (Int32)reader.ReadUnsignedExpGolomb() + 1;
                if (result.TileColumns > 1 || result.TileRows > 1)
                {
                    result.UniformSpacing = reader.ReadFlag();
                    if (!result.UniformSpacing)
                    {
                        result.ColumnWidthsMinus1 = new Int32[Math.Max(0, result.TileColumns - 1)];
                        for (var i = 0; i < result.ColumnWidthsMinus1.Length; i++)
                            result.ColumnWidthsMinus1[i] = (Int32)reader.ReadUnsignedExpGolomb();
                        result.RowHeightsMinus1 = new Int32[Math.Max(0, result.TileRows - 1)];
                        for (var i = 0; i < result.RowHeightsMinus1.Length; i++)
                            result.RowHeightsMinus1[i] = (Int32)reader.ReadUnsignedExpGolomb();
                    }

                    result.LoopFilterAcrossTiles = reader.ReadFlag();
                }
            }

            result.LoopFilterAcrossSlices = reader.ReadFlag();
            result.DeblockingFilterControlPresent = reader.ReadFlag();
            if (result.DeblockingFilterControlPresent)
            {
                result.DeblockingOverrideEnabled = reader.ReadFlag();
                result.DeblockingDisabled = reader.ReadFlag();
                if (!result.DeblockingDisabled)
                {
                    result.BetaOffsetDiv2 = reader.ReadSignedExpGolomb();
                    result.TcOffsetDiv2 = reader.ReadSignedExpGolomb();
                }
            }

            result.ScalingListPresent = reader.ReadFlag();
            if (result.ScalingListPresent)
            {
                result.ScalingList = new HevcScalingList();
                result.ScalingList.Read(ref reader);
            }

            result.ListsModificationPresent = reader.ReadFlag();
            result.Log2ParallelMergeLevel = (Int32)reader.ReadUnsignedExpGolomb() + 2;
            result.SliceHeaderExtensionPresent = reader.ReadFlag();

            if (reader.ReadFlag())
            {
                var rangeExtension = reader.ReadFlag();
                var multilayerExtension = reader.ReadFlag();
                reader.ReadFlag();
                var sccExtension = reader.ReadFlag();
                reader.ReadBits(4);
                if (rangeExtension)
                {
                    if (result.TransformSkipEnabled) result.Log2MaxTransformSkipSize = (Int32)reader.ReadUnsignedExpGolomb() + 2;
                    reader.ReadBits(1);
                    result.ChromaQpOffsetListEnabled = reader.ReadFlag();
                    if (result.ChromaQpOffsetListEnabled)
                    {
                        reader.ReadUnsignedExpGolomb();
                        var count = (Int32)reader.ReadUnsignedExpGolomb();
                        for (var i = 0; i <= count && i < 64; i++)
                        {
                            reader.ReadSignedExpGolomb();
                            reader.ReadSignedExpGolomb();
                        }
                    }
                }

                if (multilayerExtension || sccExtension) return false;
            }

            pps = result;

            return true;
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }
}

/// <summary>HEVC 条带片段头</summary>
internal sealed class HevcSliceHeader
{
    /// <summary>NAL 类型</summary>
    public Int32 NalType;

    /// <summary>是否为图像首个条带片段</summary>
    public Boolean FirstSliceSegment;

    /// <summary>是否依赖前一条带片段</summary>
    public Boolean DependentSliceSegment;

    /// <summary>使用的 PPS 标识</summary>
    public Int32 PpsId;

    /// <summary>条带片段地址（CTB 栅格序号）</summary>
    public Int32 SegmentAddress;

    /// <summary>所属独立条带的起始 CTB 地址</summary>
    public Int32 SliceAddrRs;

    /// <summary>条带类型：2 表示 I 条带</summary>
    public Int32 SliceType;

    /// <summary>POC 低位</summary>
    public Int32 PicOrderCntLsb;

    /// <summary>条带 QP</summary>
    public Int32 SliceQp;

    /// <summary>是否启用亮度 SAO</summary>
    public Boolean SaoLuma;

    /// <summary>是否启用色度 SAO</summary>
    public Boolean SaoChroma;

    /// <summary>Cb QP 偏移（条带级）</summary>
    public Int32 CbQpOffset;

    /// <summary>Cr QP 偏移（条带级）</summary>
    public Int32 CrQpOffset;

    /// <summary>是否关闭去块滤波</summary>
    public Boolean DeblockingDisabled;

    /// <summary>去块滤波 beta 偏移除二</summary>
    public Int32 BetaOffsetDiv2;

    /// <summary>去块滤波 tc 偏移除二</summary>
    public Int32 TcOffsetDiv2;

    /// <summary>是否跨条带边界滤波</summary>
    public Boolean LoopFilterAcrossSlices;

    /// <summary>入口点偏移（字节）</summary>
    public Int32[] EntryPointOffsets = [];

    /// <summary>CABAC 码流起始字节偏移（去防竞争后的 RBSP）</summary>
    public Int32 DataOffset;

    /// <summary>是否为 IDR 图像</summary>
    public Boolean IsIdr => NalType is 19 or 20;

    /// <summary>解析条带片段头</summary>
    /// <param name="nal">NAL 单元</param>
    /// <param name="sps">序列参数集</param>
    /// <param name="pps">图像参数集</param>
    /// <param name="header">解析结果</param>
    /// <returns>成功返回 true</returns>
    public static Boolean TryParse(Byte[] nal, HevcSps sps, HevcPps pps, out HevcSliceHeader header) =>
        TryParse(nal, sps, pps, null, out header);

    /// <summary>解析条带片段头，依赖条带片段继承前段字段</summary>
    /// <param name="nal">NAL 单元</param>
    /// <param name="sps">序列参数集</param>
    /// <param name="pps">图像参数集</param>
    /// <param name="previous">前一条带片段头</param>
    /// <param name="header">解析结果</param>
    /// <returns>成功返回 true</returns>
    public static Boolean TryParse(Byte[] nal, HevcSps sps, HevcPps pps, HevcSliceHeader previous, out HevcSliceHeader header)
    {
        header = null;
        var rbsp = HevcBitReader.Unescape(nal);
        var reader = new HevcBitReader(rbsp, 2, rbsp.Length - 2);
        try
        {
            var result = new HevcSliceHeader { NalType = (nal[0] >> 1) & 0x3f };
            result.FirstSliceSegment = reader.ReadFlag();
            if (result.NalType is >= 16 and <= 23) reader.ReadFlag();
            result.PpsId = (Int32)reader.ReadUnsignedExpGolomb();
            if (!result.FirstSliceSegment)
            {
                if (pps.DependentSliceSegments) result.DependentSliceSegment = reader.ReadFlag();
                result.SegmentAddress = (Int32)reader.ReadBits(GetBits((sps.PicWidthInCtbs * sps.PicHeightInCtbs) - 1));
            }

            if (!result.DependentSliceSegment)
            {
                result.SliceAddrRs = result.SegmentAddress;
                reader.ReadBits(pps.ExtraSliceHeaderBits);
                result.SliceType = (Int32)reader.ReadUnsignedExpGolomb();
                if (pps.OutputFlagPresent) reader.ReadFlag();
                if (sps.SeparateColourPlane) reader.ReadBits(2);

                if (!result.IsIdr)
                {
                    result.PicOrderCntLsb = (Int32)reader.ReadBits(sps.Log2MaxPicOrderCntLsb);
                    if (!reader.ReadFlag())
                    {
                        SkipShortTermRefPicSet(ref reader, sps.ShortTermRefPicSetCount);
                    }
                    else if (sps.ShortTermRefPicSetCount > 1)
                    {
                        reader.ReadBits(GetBits(sps.ShortTermRefPicSetCount - 1));
                    }

                    if (sps.LongTermRefPicsPresent)
                    {
                        var numLongTermSps = sps.LongTermRefPicsCount > 0 ? (Int32)reader.ReadUnsignedExpGolomb() : 0;
                        if (numLongTermSps > sps.LongTermRefPicsCount) numLongTermSps = 0;
                        var numLongTermPics = (Int32)reader.ReadUnsignedExpGolomb();
                        if (numLongTermPics is < 0 or > 32) numLongTermPics = 0;
                        var total = numLongTermSps + numLongTermPics;
                        for (var i = 0; i < total; i++)
                        {
                            if (i < numLongTermSps)
                            {
                                if (sps.LongTermRefPicsCount > 1)
                                    reader.ReadBits(GetBits(sps.LongTermRefPicsCount - 1));
                            }
                            else
                            {
                                reader.ReadBits(sps.Log2MaxPicOrderCntLsb);
                                reader.ReadBits(1);
                            }

                            if (reader.ReadFlag()) reader.ReadUnsignedExpGolomb();
                        }
                    }

                    if (sps.TemporalMvpEnabled) reader.ReadBits(1);
                }

                if (sps.SaoEnabled)
                {
                    result.SaoLuma = reader.ReadFlag();
                    if (sps.ChromaArrayType != 0) result.SaoChroma = reader.ReadFlag();
                }

                if (result.SliceType != 2)
                {
                    if (pps.ListsModificationPresent && result.SliceType == 1) reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadBits(1);
                    reader.ReadUnsignedExpGolomb();
                }

                result.SliceQp = pps.InitQp + reader.ReadSignedExpGolomb();
                if (pps.SliceChromaQpOffsetsPresent)
                {
                    result.CbQpOffset = reader.ReadSignedExpGolomb();
                    result.CrQpOffset = reader.ReadSignedExpGolomb();
                }

                result.DeblockingDisabled = pps.DeblockingFilterControlPresent && pps.DeblockingDisabled;
                result.BetaOffsetDiv2 = pps.BetaOffsetDiv2;
                result.TcOffsetDiv2 = pps.TcOffsetDiv2;
                if (pps.DeblockingFilterControlPresent && pps.DeblockingOverrideEnabled && reader.ReadFlag())
                {
                    result.DeblockingDisabled = reader.ReadFlag();
                    if (!result.DeblockingDisabled)
                    {
                        result.BetaOffsetDiv2 = reader.ReadSignedExpGolomb();
                        result.TcOffsetDiv2 = reader.ReadSignedExpGolomb();
                    }
                }

                result.LoopFilterAcrossSlices = pps.LoopFilterAcrossSlices;
                if (pps.LoopFilterAcrossSlices && (result.SaoLuma || result.SaoChroma || !result.DeblockingDisabled))
                    result.LoopFilterAcrossSlices = reader.ReadFlag();
            }
            else
            {
                if (previous == null) return false;

                result.SliceAddrRs = previous.SliceAddrRs;
                result.SliceType = previous.SliceType;
                result.SaoLuma = previous.SaoLuma;
                result.SaoChroma = previous.SaoChroma;
                result.SliceQp = previous.SliceQp;
                result.CbQpOffset = previous.CbQpOffset;
                result.CrQpOffset = previous.CrQpOffset;
                result.DeblockingDisabled = previous.DeblockingDisabled;
                result.BetaOffsetDiv2 = previous.BetaOffsetDiv2;
                result.TcOffsetDiv2 = previous.TcOffsetDiv2;
                result.LoopFilterAcrossSlices = previous.LoopFilterAcrossSlices;
            }

            var entryPoints = 0;
            if (pps.TilesEnabled || pps.EntropyCodingSync)
            {
                var count = (Int32)reader.ReadUnsignedExpGolomb();
                if (count is < 0 or > 4096) return false;
                entryPoints = count;
                if (entryPoints > 0)
                {
                    var offsetLength = (Int32)reader.ReadUnsignedExpGolomb() + 1;
                    result.EntryPointOffsets = new Int32[entryPoints];
                    for (var i = 0; i < entryPoints; i++)
                        result.EntryPointOffsets[i] = (Int32)reader.ReadBits(offsetLength) + 1;
                }
            }

            if (pps.SliceHeaderExtensionPresent)
            {
                var length = (Int32)reader.ReadUnsignedExpGolomb();
                reader.ReadBits(length * 8);
            }

            if (!reader.ReadFlag()) return false;
            reader.AlignToByte();
            result.DataOffset = 2 + (reader.Position >> 3);
            header = result;

            return true;
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static void SkipShortTermRefPicSet(ref HevcBitReader reader, Int32 numSets)
    {
        if (numSets != 0 && reader.ReadFlag()) return;

        var numNegative = (Int32)reader.ReadUnsignedExpGolomb();
        var numPositive = (Int32)reader.ReadUnsignedExpGolomb();
        if (numNegative is < 0 or > 16 || numPositive is < 0 or > 16) return;
        for (var i = 0; i < numNegative + numPositive; i++)
        {
            reader.ReadUnsignedExpGolomb();
            reader.ReadBits(1);
        }
    }

    /// <summary>计算表示 0~value 所需的位数</summary>
    /// <param name="value">上界</param>
    /// <returns>位数</returns>
    public static Int32 GetBits(Int32 value)
    {
        var bits = 0;
        while (value > 0)
        {
            bits++;
            value >>= 1;
        }

        return bits;
    }
}
