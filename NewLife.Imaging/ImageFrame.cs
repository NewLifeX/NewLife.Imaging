namespace NewLife.Imaging;

/// <summary>图像帧，表示一块按行排列的像素缓冲区</summary>
/// <remarks>
/// 像素数据以一维内存块存储，行与行之间按 <see cref="Stride"/> 字节对齐。
/// 紧密排列时 <see cref="Stride"/> 等于宽度乘以每像素字节数；编解码器可使用更大的行跨度保存对齐填充。
/// 缓冲区可来自托管数组、池化缓冲、非托管内存或内存映射视图；图像帧不拥有内存，调用方必须保证内存在帧的使用期内有效。
/// 同步热点路径使用 <see cref="GetPixelSpan"/> 与 <see cref="GetRowSpan"/>，异步或并行处理使用 <see cref="GetRowMemory"/>。
/// </remarks>
public sealed class ImageFrame
{
    #region 属性
    /// <summary>宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>像素格式</summary>
    public PixelFormat Format { get; }

    /// <summary>行跨度，每行起始字节之间的间隔（字节）</summary>
    public Int32 Stride { get; }

    /// <summary>像素数据缓冲区</summary>
    /// <remarks>长度恒等于 <see cref="Stride"/> 乘以 <see cref="Height"/>，不包含调用方缓冲区的尾部多余字节。</remarks>
    public Memory<Byte> Data { get; }

    private readonly Int32 _rowBytes;
    #endregion

    #region 构造
    /// <summary>创建指定尺寸与像素格式的图像帧，缓冲区按行紧密排列</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    public ImageFrame(Int32 width, Int32 height, PixelFormat format) : this(width, height, format, 0, default) { }

    /// <summary>创建指定行跨度的图像帧，行跨度大于每行有效字节数时按行补齐</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    public ImageFrame(Int32 width, Int32 height, PixelFormat format, Int32 stride) : this(width, height, format, stride, default) { }

    /// <summary>创建图像帧，可包装已有像素缓冲区</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    /// <param name="data">像素缓冲区，为空时自动分配托管数组；长度大于图像所需时只使用前段</param>
    public ImageFrame(Int32 width, Int32 height, PixelFormat format, Int32 stride, Memory<Byte> data)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        var length = GetBufferLength(width, height, format, ref stride);
        if (!data.IsEmpty && data.Length < length)
            throw new ArgumentException("Pixel buffer is smaller than the image requires", nameof(data));

        Width = width;
        Height = height;
        Format = format;
        Stride = stride;
        _rowBytes = width * format.GetBytesPerPixel();
        Data = data.IsEmpty ? new Byte[length] : data.Slice(0, length);
    }

    /// <summary>计算缓冲区所需长度，并按需补全行跨度</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    /// <returns>缓冲区所需字节数</returns>
    internal static Int32 GetBufferLength(Int32 width, Int32 height, PixelFormat format, ref Int32 stride)
    {
        var rowBytes = (Int64)width * format.GetBytesPerPixel();
        if (rowBytes > Int32.MaxValue) throw new ArgumentOutOfRangeException(nameof(width), width, "Image row is too large");

        if (stride <= 0) stride = (Int32)rowBytes;
        if (stride < rowBytes) throw new ArgumentOutOfRangeException(nameof(stride), stride, "Stride is smaller than the row size");

        var length = (Int64)stride * height;
        if (length > Int32.MaxValue) throw new ArgumentOutOfRangeException(nameof(height), height, "Image buffer is too large");

        return (Int32)length;
    }
    #endregion

    #region 方法
    /// <summary>创建指定尺寸与像素格式的图像帧，缓冲区按行紧密排列</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <returns>新建的图像帧</returns>
    public static ImageFrame Create(Int32 width, Int32 height, PixelFormat format) => new(width, height, format);

    /// <summary>解码器创建输出帧：调用方提供足够大的缓冲时直接包装，否则新建托管数组</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="buffer">调用方提供的输出缓冲，可为空</param>
    /// <returns>包装调用方缓冲或新建的图像帧</returns>
    internal static ImageFrame CreateDecoded(Int32 width, Int32 height, PixelFormat format, Memory<Byte> buffer)
    {
        if (!buffer.IsEmpty && buffer.Length >= (Int64)width * height * format.GetBytesPerPixel())
            return new ImageFrame(width, height, format, 0, buffer);

        return new ImageFrame(width, height, format);
    }

    /// <summary>获取整幅图像的像素数据视图</summary>
    /// <returns>覆盖整个缓冲区的像素数据视图，零拷贝</returns>
    public Span<Byte> GetPixelSpan() => Data.Span;

    /// <summary>获取指定行的像素数据视图</summary>
    /// <param name="y">行号，从 0 开始</param>
    /// <returns>该行有效像素数据视图，不包含行尾填充</returns>
    public Span<Byte> GetRowSpan(Int32 y)
    {
        if (y < 0 || y >= Height) throw new ArgumentOutOfRangeException(nameof(y), y, "Row index is out of range");

        return Data.Span.Slice(y * Stride, _rowBytes);
    }

    /// <summary>获取指定行的像素数据内存块，用于异步或并行处理</summary>
    /// <param name="y">行号，从 0 开始</param>
    /// <returns>该行有效像素数据内存块，不包含行尾填充</returns>
    public Memory<Byte> GetRowMemory(Int32 y)
    {
        if (y < 0 || y >= Height) throw new ArgumentOutOfRangeException(nameof(y), y, "Row index is out of range");

        return Data.Slice(y * Stride, _rowBytes);
    }

    /// <summary>复制当前图像帧</summary>
    /// <returns>像素数据独立的新图像帧，缓冲区为托管数组</returns>
    public ImageFrame Clone() => new(Width, Height, Format, Stride, ToArray());

    /// <summary>复制像素数据</summary>
    /// <returns>像素数据副本</returns>
    public Byte[] ToArray() => Data.Span.ToArray();

    /// <summary>已格式化的图像帧摘要</summary>
    /// <returns>宽度、高度、像素格式与行跨度</returns>
    public override String ToString() => $"{Width}x{Height} {Format} stride={Stride}";
    #endregion
}
