namespace NewLife.Imaging;

/// <summary>图像帧摘要信息</summary>
/// <remarks>轻量描述图像尺寸、像素格式与缓冲区布局，便于日志、元数据与跨库传递。</remarks>
public sealed class ImageInfo
{
    #region 属性
    /// <summary>宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>像素格式</summary>
    public PixelFormat Format { get; }

    /// <summary>行跨度（字节）</summary>
    public Int32 Stride { get; }

    /// <summary>像素数据长度（字节）</summary>
    public Int32 DataLength { get; }
    #endregion

    #region 构造
    private ImageInfo(Int32 width, Int32 height, PixelFormat format, Int32 stride, Int32 dataLength)
    {
        Width = width;
        Height = height;
        Format = format;
        Stride = stride;
        DataLength = dataLength;
    }
    #endregion

    #region 方法
    /// <summary>从图像帧读取摘要信息</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>图像帧摘要</returns>
    public static ImageInfo From(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        return new ImageInfo(frame.Width, frame.Height, frame.Format, frame.Stride, frame.Data.Length);
    }

    /// <summary>已格式化的摘要信息</summary>
    /// <returns>宽度、高度、像素格式、行跨度与数据长度</returns>
    public override String ToString() => $"{Width}x{Height} {Format} stride={Stride} bytes={DataLength}";
    #endregion
}
