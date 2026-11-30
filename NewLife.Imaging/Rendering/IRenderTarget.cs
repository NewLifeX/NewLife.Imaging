using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染目标，渲染引擎把像素写入它的缓冲区</summary>
/// <remarks>
/// 默认实现 <see cref="ImageFrameRenderTarget"/> 包装 <see cref="ImageFrame"/>；
/// 预留接口便于未来接入其它像素后端，当前只提供 CPU 光栅实现。
/// </remarks>
public interface IRenderTarget
{
    /// <summary>宽度（像素）</summary>
    Int32 Width { get; }

    /// <summary>高度（像素）</summary>
    Int32 Height { get; }

    /// <summary>像素格式</summary>
    PixelFormat Format { get; }

    /// <summary>行跨度（字节）</summary>
    Int32 Stride { get; }

    /// <summary>获取整幅像素缓冲区</summary>
    /// <returns>按行连续排列的像素缓冲区</returns>
    Span<Byte> GetPixelSpan();
}

/// <summary>基于 <see cref="ImageFrame"/> 的渲染目标</summary>
/// <remarks>渲染直接改写图像帧的像素缓冲区，不复制数据。</remarks>
public sealed class ImageFrameRenderTarget : IRenderTarget
{
    #region 属性
    /// <summary>底层图像帧</summary>
    public ImageFrame Frame { get; }

    /// <inheritdoc/>
    public Int32 Width => Frame.Width;

    /// <inheritdoc/>
    public Int32 Height => Frame.Height;

    /// <inheritdoc/>
    public PixelFormat Format => Frame.Format;

    /// <inheritdoc/>
    public Int32 Stride => Frame.Stride;
    #endregion

    #region 构造
    /// <summary>包装图像帧创建渲染目标</summary>
    /// <param name="frame">底层图像帧</param>
    public ImageFrameRenderTarget(ImageFrame frame)
    {
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
    }
    #endregion

    #region 方法
    /// <inheritdoc/>
    public Span<Byte> GetPixelSpan() => Frame.GetPixelSpan();
    #endregion
}
