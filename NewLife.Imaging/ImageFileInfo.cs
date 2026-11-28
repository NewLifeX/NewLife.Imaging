namespace NewLife.Imaging;

/// <summary>图像文件头信息</summary>
/// <remarks>只描述编码文件本身，不持有像素数据；与 <see cref="ImageInfo"/>（已解码帧的摘要）区分。</remarks>
public sealed class ImageFileInfo
{
    #region 属性
    /// <summary>宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>格式名称，例如 PNG、JPEG</summary>
    public String Format { get; }

    /// <summary>帧数，静态图为 1</summary>
    public Int32 FrameCount { get; }

    /// <summary>存储位深，每通道位数</summary>
    public Int32 BitDepth { get; }

    /// <summary>EXIF 方向，1 表示正常方向</summary>
    public Int32 Orientation { get; }

    /// <summary>水平分辨率（DPI），未知时为 0</summary>
    public Double DpiX { get; }

    /// <summary>垂直分辨率（DPI），未知时为 0</summary>
    public Double DpiY { get; }
    #endregion

    #region 构造
    /// <summary>创建图像文件头信息</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">格式名称</param>
    /// <param name="frameCount">帧数</param>
    /// <param name="bitDepth">存储位深</param>
    /// <param name="orientation">EXIF 方向</param>
    /// <param name="dpiX">水平分辨率</param>
    /// <param name="dpiY">垂直分辨率</param>
    public ImageFileInfo(Int32 width, Int32 height, String format, Int32 frameCount = 1, Int32 bitDepth = 8, Int32 orientation = 1, Double dpiX = 0, Double dpiY = 0)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        Width = width;
        Height = height;
        Format = format ?? throw new ArgumentNullException(nameof(format));
        FrameCount = frameCount < 1 ? 1 : frameCount;
        BitDepth = bitDepth < 1 ? 1 : bitDepth;
        Orientation = orientation < 1 || orientation > 8 ? 1 : orientation;
        DpiX = dpiX < 0 ? 0 : dpiX;
        DpiY = dpiY < 0 ? 0 : dpiY;
    }
    #endregion

    #region 方法
    /// <summary>已格式化的文件头信息</summary>
    /// <returns>格式、尺寸、位深与帧数</returns>
    public override String ToString() => $"{Format} {Width}x{Height} {BitDepth}bit frames={FrameCount}";
    #endregion
}
