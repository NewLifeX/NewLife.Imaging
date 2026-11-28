using System.Buffers;

namespace NewLife.Imaging;

/// <summary>图像帧租约，把图像帧与其像素内存绑定在一起释放</summary>
/// <remarks>
/// 图像帧本身不拥有内存；使用数组池、非托管内存或内存映射创建帧时，
/// 通过租约确保“用完即释放”，避免池化内存忘记归还。
/// </remarks>
public sealed class ImageFrameLease : IDisposable
{
    private Boolean _disposed;

    internal ImageFrameLease(ImageFrame frame, IMemoryOwner<Byte> owner)
    {
        Frame = frame;
        Owner = owner;
    }

    /// <summary>图像帧</summary>
    public ImageFrame Frame { get; }

    /// <summary>像素内存所有者</summary>
    public IMemoryOwner<Byte> Owner { get; }

    /// <summary>是否已释放</summary>
    public Boolean IsDisposed => _disposed;

    /// <summary>释放像素内存，重复调用无副作用</summary>
    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        Owner.Dispose();
    }
}
