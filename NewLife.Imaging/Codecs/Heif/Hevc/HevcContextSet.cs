namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>CABAC 上下文布局与初始化</summary>
/// <remarks>
/// 按 H.265 9.3.2 为 I 条带分配 135 个上下文；每段的起始偏移与初始化值一一对应。
/// 状态字节 = (状态索引 &lt;&lt; 1) | MPS，与算术编码器保持一致。
/// </remarks>
internal static class HevcContextSet
{
    /// <summary>sao_merge_left/up_flag</summary>
    public const Int32 SaoMerge = 0;

    /// <summary>sao_type_idx</summary>
    public const Int32 SaoType = SaoMerge + 1;

    /// <summary>split_cu_flag，3 个</summary>
    public const Int32 SplitCu = SaoType + 1;

    /// <summary>cu_transquant_bypass_flag</summary>
    public const Int32 TransquantBypass = SplitCu + 3;

    /// <summary>part_mode</summary>
    public const Int32 PartMode = TransquantBypass + 1;

    /// <summary>prev_intra_luma_pred_flag</summary>
    public const Int32 PrevIntraLumaPred = PartMode + 1;

    /// <summary>intra_chroma_pred_mode</summary>
    public const Int32 IntraChromaPredMode = PrevIntraLumaPred + 1;

    /// <summary>split_transform_flag，3 个</summary>
    public const Int32 SplitTransform = IntraChromaPredMode + 1;

    /// <summary>cbf_luma，2 个</summary>
    public const Int32 CbfLuma = SplitTransform + 3;

    /// <summary>cbf_cb/cbf_cr，5 个</summary>
    public const Int32 CbfChroma = CbfLuma + 2;

    /// <summary>cu_qp_delta_abs，2 个</summary>
    public const Int32 CuQpDelta = CbfChroma + 5;

    /// <summary>transform_skip_flag（亮度、色度各一）</summary>
    public const Int32 TransformSkip = CuQpDelta + 2;

    /// <summary>last_sig_coeff_x_prefix，18 个</summary>
    public const Int32 LastXPrefix = TransformSkip + 2;

    /// <summary>last_sig_coeff_y_prefix，18 个</summary>
    public const Int32 LastYPrefix = LastXPrefix + 18;

    /// <summary>coded_sub_block_flag，4 个</summary>
    public const Int32 CodedSubBlock = LastYPrefix + 18;

    /// <summary>sig_coeff_flag 亮度，27 个</summary>
    public const Int32 SigCoeffLuma = CodedSubBlock + 4;

    /// <summary>sig_coeff_flag 色度，15 个</summary>
    public const Int32 SigCoeffChroma = SigCoeffLuma + 27;

    /// <summary>coeff_abs_level_greater1_flag，24 个</summary>
    public const Int32 Greater1 = SigCoeffChroma + 15;

    /// <summary>coeff_abs_level_greater2_flag，6 个</summary>
    public const Int32 Greater2 = Greater1 + 24;

    /// <summary>上下文总数</summary>
    public const Int32 Count = Greater2 + 6;

    /// <summary>按 I 条带初始化上下文状态</summary>
    /// <param name="states">状态数组，长度不小于 <see cref="Count"/></param>
    /// <param name="sliceQp">条带 QP</param>
    public static void Initialize(Span<Byte> states, Int32 sliceQp)
    {
        states.Clear();
        var values = InitialValues;
        var qp = HevcMath.Clip(sliceQp, 0, 51);
        for (var i = 0; i < Count; i++) states[i] = InitialState(values[i], qp);
    }

    /// <summary>按 H.265 9.3.2.2 由 initValue 与 QP 推导初始状态</summary>
    /// <param name="initValue">初始化值</param>
    /// <param name="qp">条带 QP，0~51</param>
    /// <returns>状态字节</returns>
    public static Byte InitialState(Int32 initValue, Int32 qp)
    {
        var slope = ((initValue >> 4) * 5) - 45;
        var offset = ((initValue & 15) << 3) - 16;
        var value = HevcMath.Clip(((slope * qp) >> 4) + offset, 1, 126);
        var mps = value >= 64 ? 1 : 0;

        return (Byte)(((mps != 0 ? value - 64 : 63 - value) << 1) + mps);
    }

    private static ReadOnlySpan<Byte> InitialValues =>
    [
        153,            // sao_merge
        200,            // sao_type
        139, 141, 157,  // split_cu
        154,            // transquant_bypass
        184,            // part_mode
        184,            // prev_intra_luma_pred
        63,             // intra_chroma_pred_mode
        153, 138, 138,  // split_transform
        111, 141,       // cbf_luma
        94, 138, 182, 154, 154, // cbf_cb / cbf_cr
        154, 154,       // cu_qp_delta_abs
        139, 139,       // transform_skip
        110, 110, 124, 125, 140, 153, 125, 127, 140, 109, 111, 143, 127, 111, 79, 108, 123, 63, // last_x_prefix
        110, 110, 124, 125, 140, 153, 125, 127, 140, 109, 111, 143, 127, 111, 79, 108, 123, 63, // last_y_prefix
        91, 171, 134, 141, // coded_sub_block
        111, 111, 125, 110, 110, 94, 124, 108, 124, 107, 125, 141, 179, 153, 125, 107, 125, 141, 179, 153, 125, 107,
        125, 141, 179, 153, 125, // sig_coeff luma
        140, 139, 182, 182, 152, 136, 152, 136, 153, 136, 139, 111, 136, 139, 111, // sig_coeff chroma
        140, 92, 137, 138, 140, 152, 138, 139, 153, 74, 149, 92, 139, 107, 122, 152, // greater1 luma
        140, 179, 166, 182, 140, 227, 122, 197, // greater1 chroma
        138, 153, 136, 167, 152, 152, // greater2
    ];
}
