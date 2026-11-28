namespace NewLife.Imaging.Processing;

/// <summary>图像直方图</summary>
/// <remarks>按通道统计 0~255 的像素数量；灰阶图像三个通道的统计结果相同。</remarks>
public sealed class ImageHistogram
{
    /// <summary>红色通道计数，长度 256</summary>
    public Int32[] Red { get; } = new Int32[256];

    /// <summary>绿色通道计数，长度 256</summary>
    public Int32[] Green { get; } = new Int32[256];

    /// <summary>蓝色通道计数，长度 256</summary>
    public Int32[] Blue { get; } = new Int32[256];

    /// <summary>亮度计数（BT.601 加权），长度 256</summary>
    public Int32[] Luminance { get; } = new Int32[256];

    /// <summary>参与统计的像素总数</summary>
    public Int32 Total { get; internal set; }
}
