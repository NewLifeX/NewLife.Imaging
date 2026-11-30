namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>单幅 HEVC 图像的编码参数</summary>
internal sealed class HevcPictureSettings
{
    /// <summary>编码宽度，必须是 8 的倍数</summary>
    public Int32 Width { get; init; }

    /// <summary>编码高度，必须是 8 的倍数</summary>
    public Int32 Height { get; init; }

    /// <summary>色度格式：1 为 4:2:0，0 为单色</summary>
    public Int32 ChromaFormatIdc { get; init; } = 1;

    /// <summary>位深：8 或 10</summary>
    public Int32 BitDepth { get; init; } = 8;

    /// <summary>基础 QP（不含位深偏移）</summary>
    public Int32 Qp { get; init; } = 26;

    /// <summary>CTB 边长的 log2，固定 4（16×16）</summary>
    public Int32 Log2CtbSize { get; init; } = 4;

    /// <summary>最小 CU 边长的 log2，固定 3（8×8）</summary>
    public const Int32 Log2MinCbSize = 3;

    /// <summary>位深带来的 QP 偏移</summary>
    public Int32 QpBdOffset => 6 * (BitDepth - 8);

    /// <summary>校验参数是否受支持</summary>
    /// <exception cref="ArgumentOutOfRangeException">参数越界</exception>
    /// <exception cref="NotSupportedException">不支持的位深或色度格式</exception>
    public void Validate()
    {
        if (Width <= 0 || (Width & 7) != 0) throw new ArgumentOutOfRangeException(nameof(Width), Width, "Coded width must be a positive multiple of 8.");
        if (Height <= 0 || (Height & 7) != 0) throw new ArgumentOutOfRangeException(nameof(Height), Height, "Coded height must be a positive multiple of 8.");
        if (ChromaFormatIdc is not (0 or 1)) throw new NotSupportedException("Only 4:2:0 and monochrome coding is implemented.");
        if (BitDepth is not (8 or 10)) throw new NotSupportedException("Only 8-bit and 10-bit coding is implemented.");
        if (Qp is < 0 or > 51) throw new ArgumentOutOfRangeException(nameof(Qp), Qp, "QP must be 0..51.");
        if (Log2CtbSize != 4) throw new NotSupportedException("The rewrite uses 16x16 coding tree blocks.");
    }
}
