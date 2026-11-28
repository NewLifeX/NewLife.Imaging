using System.Buffers;
using System.Runtime.InteropServices;

namespace NewLife.Imaging;

/// <summary>基于数组池的像素内存所有者，释放时把数组归还给池</summary>
/// <remarks>
/// 适合频繁创建与释放的中小尺寸图像帧，避免大对象堆反复分配。
/// 数组池按 2 的幂取整，大尺寸缓冲区会放大占用，超大图应改用非托管内存或内存映射。
/// 释放后继续访问会抛出 <see cref="ObjectDisposedException"/>。
/// </remarks>
public sealed class PooledMemoryOwner : MemoryManager<Byte>
{
    private readonly ArrayPool<Byte> _pool;
    private readonly Int32 _length;
    private Byte[] _array;

    internal PooledMemoryOwner(ArrayPool<Byte> pool, Int32 length)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), length, "Length must be positive");

        _pool = pool;
        _length = length;
        _array = pool.Rent(length);
    }

    /// <summary>请求的缓冲区长度，可能小于数组池实际返回的数组长度</summary>
    public Int32 Length => _length;

    /// <summary>是否已释放</summary>
    public Boolean IsDisposed => _array == null;

    /// <summary>获取像素数据视图</summary>
    /// <returns>长度为请求长度的像素数据视图</returns>
    public override Span<Byte> GetSpan()
    {
        var array = _array ?? throw new ObjectDisposedException(nameof(PooledMemoryOwner));

        return new Span<Byte>(array, 0, _length);
    }

    /// <summary>固定缓冲区，供本机代码访问</summary>
    /// <param name="elementIndex">起始元素偏移</param>
    /// <returns>固定后的内存句柄</returns>
    public override unsafe MemoryHandle Pin(Int32 elementIndex = 0)
    {
        var array = _array ?? throw new ObjectDisposedException(nameof(PooledMemoryOwner));
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        var pointer = (Byte*)handle.AddrOfPinnedObject() + elementIndex;

        return new MemoryHandle(pointer, handle, this);
    }

    /// <summary>取消固定，实际句柄由 <see cref="MemoryHandle"/> 释放</summary>
    public override void Unpin() { }

    /// <summary>释放缓冲区并归还数组池</summary>
    public void Dispose() => Dispose(true);

    /// <summary>释放缓冲区并归还数组池</summary>
    /// <param name="disposing">是否由托管代码调用</param>
    protected override void Dispose(Boolean disposing)
    {
        var array = _array;
        if (array == null) return;

        _array = null;
        _pool.Return(array);
    }
}

