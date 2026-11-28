using System.Buffers;
using System.Runtime.InteropServices;

namespace NewLife.Imaging;

/// <summary>非托管像素内存所有者，释放时归还系统内存</summary>
/// <remarks>
/// 不进入 GC 堆，适合超大图像帧、与其他原生库共享缓冲区以及需要固定对齐的 SIMD 处理。
/// 分配时按 <see cref="Alignment"/> 对齐并清零；释放后继续访问会抛出 <see cref="ObjectDisposedException"/>。
/// 内存不归 GC 管理，调用方必须确保在帧使用完毕后释放。
/// </remarks>
public sealed class NativeMemoryOwner : MemoryManager<Byte>
{
    private readonly Int32 _length;
    private readonly Int32 _alignment;
    private IntPtr _pointer;

#if !NET6_0_OR_GREATER
    private readonly IntPtr _allocated;
#endif

    internal NativeMemoryOwner(Int32 length, Int32 alignment)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), length, "Length must be positive");
        if (alignment <= 0 || (alignment & (alignment - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Alignment must be a power of two");

        _length = length;
        _alignment = alignment;

#if NET6_0_OR_GREATER
        unsafe
        {
            _pointer = (IntPtr)NativeMemory.AlignedAlloc((UIntPtr)length, (UIntPtr)alignment);
        }
#else
        // 多分配 alignment 字节，向上取整得到对齐地址
        _allocated = Marshal.AllocHGlobal(new IntPtr(length + alignment));
        var address = _allocated.ToInt64();
        _pointer = new IntPtr((address + alignment - 1) / alignment * alignment);
#endif

        // 清零，避免把进程内的残留数据带进图像
        unsafe { new Span<Byte>((void*)_pointer, length).Clear(); }
    }

    /// <summary>缓冲区长度</summary>
    public Int32 Length => _length;

    /// <summary>起始地址对齐字节数</summary>
    public Int32 Alignment => _alignment;

    /// <summary>缓冲区起始地址，可直接传给原生代码</summary>
    public IntPtr Pointer => _pointer;

    /// <summary>是否已释放</summary>
    public Boolean IsDisposed => _pointer == IntPtr.Zero;

    /// <summary>获取像素数据视图</summary>
    /// <returns>非托管内存的数据视图</returns>
    public override unsafe Span<Byte> GetSpan()
    {
        var pointer = _pointer;
        if (pointer == IntPtr.Zero) throw new ObjectDisposedException(nameof(NativeMemoryOwner));

        return new Span<Byte>((void*)pointer, _length);
    }

    /// <summary>固定缓冲区，非托管内存无需固定，直接返回指针</summary>
    /// <param name="elementIndex">起始元素偏移</param>
    /// <returns>指向非托管内存的内存句柄</returns>
    public override unsafe MemoryHandle Pin(Int32 elementIndex = 0)
    {
        var pointer = _pointer;
        if (pointer == IntPtr.Zero) throw new ObjectDisposedException(nameof(NativeMemoryOwner));

        return new MemoryHandle((Byte*)pointer + elementIndex, default, this);
    }

    /// <summary>取消固定，非托管内存无需固定</summary>
    public override void Unpin() { }

    /// <summary>释放非托管内存</summary>
    public void Dispose() => Dispose(true);

    /// <summary>释放非托管内存</summary>
    /// <param name="disposing">是否由托管代码调用</param>
    protected override unsafe void Dispose(Boolean disposing)
    {
        var pointer = _pointer;
        if (pointer == IntPtr.Zero) return;

        _pointer = IntPtr.Zero;
#if NET6_0_OR_GREATER
        NativeMemory.AlignedFree((void*)pointer);
#else
        Marshal.FreeHGlobal(_allocated);
#endif
    }
}

