#if NET8_0_OR_GREATER
namespace NewLife.Imaging.Processing;

/// <summary>GPU 加速入口；首次使用时探测 OpenCL，失败后本进程禁用并回退 CPU</summary>
internal static class GpuAccelerator
{
    private static readonly Object _sync = new();
    private static OpenClContext _context;
    private static Boolean _initialized;
    private static Boolean _disabled;

    /// <summary>当前进程是否可用 GPU 加速</summary>
    public static Boolean IsAvailable
    {
        get
        {
            lock (_sync)
            {
                return !_disabled && EnsureInitialized() != null;
            }
        }
    }

    /// <summary>尝试用 GPU 执行分离式卷积；不满足条件或失败时返回 null</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="line">归一化的一维卷积核</param>
    /// <returns>结果帧，失败返回 null</returns>
    public static ImageFrame TryConvolveSeparable(ImageFrame source, Double[] line)
    {
        if (!ImageProcessor.GpuEnabled) return null;
        if ((Int64)source.Width * source.Height < 1000000) return null;

        OpenClContext context;
        lock (_sync)
        {
            if (_disabled) return null;
            context = EnsureInitialized();
            if (context == null) return null;
        }

        var result = context.TryConvolveSeparable(source, line);
        if (result == null)
        {
            lock (_sync)
            {
                _disabled = true;
            }
        }

        return result;
    }

    private static OpenClContext EnsureInitialized()
    {
        if (_initialized) return _context;

        try
        {
            _context = OpenClContext.TryCreate();
        }
        catch (Exception)
        {
            _context = null;
        }

        _initialized = true;
        return _context;
    }
}
#endif
