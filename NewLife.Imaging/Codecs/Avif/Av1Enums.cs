namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 变换类型（对应规范 TX_TYPES 枚举顺序）</summary>
internal enum Av1TxType
{
    /// <summary>DCT_DCT</summary>
    DctDct = 0,
    /// <summary>ADST_DCT</summary>
    AdstDct = 1,
    /// <summary>DCT_ADST</summary>
    DctAdst = 2,
    /// <summary>ADST_ADST</summary>
    AdstAdst = 3,
    /// <summary>FLIPADST_DCT</summary>
    FlipadstDct = 4,
    /// <summary>DCT_FLIPADST</summary>
    DctFlipadst = 5,
    /// <summary>FLIPADST_FLIPADST</summary>
    FlipadstFlipadst = 6,
    /// <summary>ADST_FLIPADST</summary>
    AdstFlipadst = 7,
    /// <summary>FLIPADST_ADST</summary>
    FlipadstAdst = 8,
    /// <summary>IDTX</summary>
    Idtx = 9,
    /// <summary>V_DCT</summary>
    VDct = 10,
    /// <summary>H_DCT</summary>
    HDct = 11,
    /// <summary>V_ADST</summary>
    VAdst = 12,
    /// <summary>H_ADST</summary>
    HAdst = 13,
    /// <summary>V_FLIPADST</summary>
    VFlipadst = 14,
    /// <summary>H_FLIPADST</summary>
    HFlipadst = 15,
}

/// <summary>AV1 变换类（对应规范 TX_CLASS_*）</summary>
internal enum Av1TxClass
{
    /// <summary>二维变换</summary>
    TwoD = 0,
    /// <summary>仅水平</summary>
    Horiz = 1,
    /// <summary>仅垂直</summary>
    Vert = 2,
}

/// <summary>AV1 帧内模式编号（对应规范 INTRA_MODES / UV_INTRA_MODES）</summary>
internal static class Av1IntraMode
{
    /// <summary>DC_PRED</summary>
    public const Int32 DcPred = 0;
    /// <summary>V_PRED</summary>
    public const Int32 VPred = 1;
    /// <summary>H_PRED</summary>
    public const Int32 HPred = 2;
    /// <summary>D45_PRED</summary>
    public const Int32 D45Pred = 3;
    /// <summary>D135_PRED</summary>
    public const Int32 D135Pred = 4;
    /// <summary>D113_PRED</summary>
    public const Int32 D113Pred = 5;
    /// <summary>D157_PRED</summary>
    public const Int32 D157Pred = 6;
    /// <summary>D203_PRED</summary>
    public const Int32 D203Pred = 7;
    /// <summary>D67_PRED</summary>
    public const Int32 D67Pred = 8;
    /// <summary>SMOOTH_PRED</summary>
    public const Int32 SmoothPred = 9;
    /// <summary>SMOOTH_V_PRED</summary>
    public const Int32 SmoothVPred = 10;
    /// <summary>SMOOTH_H_PRED</summary>
    public const Int32 SmoothHPred = 11;
    /// <summary>PAETH_PRED</summary>
    public const Int32 PaethPred = 12;
    /// <summary>UV_CFL_PRED</summary>
    public const Int32 UvCflPred = 13;

    /// <summary>是否为方向模式</summary>
    /// <param name="mode">帧内模式</param>
    /// <returns>方向模式返回 true</returns>
    public static Boolean IsDirectional(Int32 mode) => mode is >= VPred and <= D67Pred;
}
