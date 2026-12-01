namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 解码输出：重建后的 Y/Cb/Cr 平面</summary>
/// <remarks>样本按位深保存为 UInt16；单色只有 Y 平面。平面尺寸为编码尺寸，显示裁剪由调用方处理。</remarks>
internal sealed class HevcPictureBuffer
{
    #region 属性
    /// <summary>编码宽度</summary>
    public Int32 Width { get; }

    /// <summary>编码高度</summary>
    public Int32 Height { get; }

    /// <summary>色度格式：0 单色、1 4:2:0、2 4:2:2、3 4:4:4</summary>
    public Int32 ChromaFormatIdc { get; }

    /// <summary>色度阵列类型，分离色彩平面时为 0</summary>
    public Int32 ChromaArrayType { get; }

    /// <summary>亮度位深</summary>
    public Int32 BitDepthLuma { get; }

    /// <summary>色度位深</summary>
    public Int32 BitDepthChroma { get; }

    /// <summary>色度水平抽样因子</summary>
    public Int32 SubWidthC { get; }

    /// <summary>色度垂直抽样因子</summary>
    public Int32 SubHeightC { get; }

    /// <summary>平面数组，依次为 Y、Cb、Cr</summary>
    public UInt16[][] Planes { get; }

    /// <summary>平面行跨度</summary>
    public Int32[] Strides { get; }

    /// <summary>平面宽度</summary>
    public Int32[] PlaneWidths { get; }

    /// <summary>平面高度</summary>
    public Int32[] PlaneHeights { get; }
    #endregion

    /// <summary>按序列参数集分配平面</summary>
    /// <param name="sps">序列参数集</param>
    public HevcPictureBuffer(HevcSps sps)
    {
        Width = sps.CodedWidth;
        Height = sps.CodedHeight;
        ChromaFormatIdc = sps.ChromaFormatIdc;
        ChromaArrayType = sps.ChromaArrayType;
        BitDepthLuma = sps.BitDepthLuma;
        BitDepthChroma = sps.BitDepthChroma;
        SubWidthC = sps.SubWidthC;
        SubHeightC = sps.SubHeightC;

        var count = ChromaArrayType == 0 ? 1 : 3;
        Planes = new UInt16[count][];
        Strides = new Int32[count];
        PlaneWidths = new Int32[count];
        PlaneHeights = new Int32[count];
        for (var c = 0; c < count; c++)
        {
            var width = c == 0 ? Width : (Width + SubWidthC - 1) / SubWidthC;
            var height = c == 0 ? Height : (Height + SubHeightC - 1) / SubHeightC;
            PlaneWidths[c] = width;
            PlaneHeights[c] = height;
            Strides[c] = width;
            Planes[c] = new UInt16[width * height];
        }
    }
}
