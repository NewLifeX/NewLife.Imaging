using NewLife.Imaging.Codecs;

namespace NewLife.Imaging.Rendering;

/// <summary>GIF 动画写出器，把逐帧渲染结果写成动画 GIF</summary>
/// <remarks>
/// 复用主包的 GIF 多帧编码器，边写入边输出到目标流；
/// 每帧可单独指定延时，所有帧尺寸必须一致。首帧决定逻辑屏幕尺寸。
/// 调用 <see cref="Complete"/> 或 <see cref="Dispose"/> 结束动画，重复调用只生效一次。
/// </remarks>
public sealed class GifRenderWriter : IDisposable
{
    #region 属性
    private readonly StreamBufferWriter _buffer;
    private readonly IImageFrameWriter _writer;
    private readonly Int32 _width;
    private readonly Int32 _height;
    private Boolean _completed;
    private Boolean _disposed;

    /// <summary>已写入帧数</summary>
    public Int32 FrameCount { get; private set; }

    /// <summary>动画宽度（像素）</summary>
    public Int32 Width => _width;

    /// <summary>动画高度（像素）</summary>
    public Int32 Height => _height;
    #endregion

    #region 构造
    /// <summary>创建 GIF 动画写出器</summary>
    /// <param name="stream">目标流，写出器不负责关闭</param>
    /// <param name="width">帧宽度（像素）</param>
    /// <param name="height">帧高度（像素）</param>
    /// <param name="loopCount">循环次数，0 表示无限循环</param>
    /// <param name="colors">调色板颜色数，最大 256</param>
    /// <param name="transparent">是否把 Alpha 小于 128 的像素写为透明色</param>
    public GifRenderWriter(Stream stream, Int32 width, Int32 height, Int32 loopCount = 0, Int32 colors = 256, Boolean transparent = true)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");
        if (loopCount < 0) throw new ArgumentOutOfRangeException(nameof(loopCount), loopCount, "Loop count must not be negative");
        if (colors <= 0 || colors > 256) throw new ArgumentOutOfRangeException(nameof(colors), colors, "Colors must be between 1 and 256");

        _width = width;
        _height = height;

        _buffer = new StreamBufferWriter(stream);
        var options = new GifEncodeOptions
        {
            LoopCount = loopCount,
            Colors = colors,
            Transparent = transparent,
        };

        _writer = new GifCodec().CreateWriter(_buffer, options);
    }
    #endregion

    #region 方法
    /// <summary>追加一帧</summary>
    /// <param name="frame">帧图像，尺寸必须与写出器一致</param>
    /// <param name="delay">帧显示时长</param>
    public void AddFrame(ImageFrame frame, TimeSpan delay) => AddFrame(frame, (Int32)Math.Round(delay.TotalMilliseconds));

    /// <summary>追加一帧</summary>
    /// <param name="frame">帧图像，尺寸必须与写出器一致</param>
    /// <param name="delayMilliseconds">帧显示时长（毫秒），最小按 GIF 精度取整到 10 毫秒</param>
    public void AddFrame(ImageFrame frame, Int32 delayMilliseconds)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (_completed || _disposed) throw new InvalidOperationException("The writer has already been completed.");
        if (frame.Width != _width || frame.Height != _height)
            throw new ArgumentException($"Frame size {frame.Width}x{frame.Height} does not match the animation size {_width}x{_height}.", nameof(frame));
        if (delayMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(delayMilliseconds), delayMilliseconds, "Delay must not be negative");

        _writer.WriteFrame(frame, new ImageFrameEncodeOptions { Duration = TimeSpan.FromMilliseconds(delayMilliseconds) });
        FrameCount++;
    }

    /// <summary>完成动画并刷出全部数据；没有帧时不写任何数据</summary>
    public void Complete()
    {
        if (_completed || _disposed) return;

        if (FrameCount > 0) _writer.Commit();
        _completed = true;
    }

    /// <summary>完成动画并释放缓冲，不关闭目标流</summary>
    public void Dispose()
    {
        if (_disposed) return;

        try
        {
            Complete();
        }
        finally
        {
            _writer.Dispose();
            _buffer.Dispose();
            _disposed = true;
        }
    }
    #endregion
}
