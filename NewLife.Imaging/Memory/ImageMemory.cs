using System.Buffers;
using System.Runtime.InteropServices;
using NewLife.Data;

namespace NewLife.Imaging;

/// <summary>像素缓冲区分配与映射工厂</summary>
/// <remarks>
/// 统一提供托管数组、数组池、非托管内存与内存映射四类像素内存，返回值均为 <see cref="IMemoryOwner{Byte}"/>。
/// 图像帧不拥有内存，调用方负责在使用完毕后释放所有者；
/// 需要“帧 + 内存”一起释放时使用 <see cref="RentFrame"/> 或 <see cref="LeaseFrame"/>。
/// </remarks>
public static class ImageMemory
{
    /// <summary>分配托管数组缓冲区</summary>
    /// <param name="length">缓冲区长度（字节）</param>
    /// <returns>托管数组内存所有者，释放只是断开引用</returns>
    public static IMemoryOwner<Byte> AllocateManaged(Int32 length) => new ArrayMemoryOwner(length);

    /// <summary>从数组池租用缓冲区，适合频繁创建与释放的中小尺寸帧</summary>
    /// <param name="length">缓冲区长度（字节）</param>
    /// <param name="pool">自定义数组池，为空时使用 <see cref="ArrayPool{Byte}.Shared"/></param>
    /// <returns>池化内存所有者，释放时归还数组</returns>
    public static PooledMemoryOwner AllocatePooled(Int32 length, ArrayPool<Byte> pool = null) => new(pool ?? ArrayPool<Byte>.Shared, length);

    /// <summary>分配指定对齐的非托管内存，适合超大帧、原生互操作与 SIMD 处理</summary>
    /// <param name="length">缓冲区长度（字节）</param>
    /// <param name="alignment">起始地址对齐字节数，必须是 2 的幂</param>
    /// <returns>非托管内存所有者，释放时归还系统内存</returns>
    public static NativeMemoryOwner AllocateNative(Int32 length, Int32 alignment = 64) => new(length, alignment);

    /// <summary>打开已有文件并建立内存映射</summary>
    /// <param name="path">文件路径</param>
    /// <param name="writable">是否以可写方式映射</param>
    /// <returns>文件映射</returns>
    public static MappedFileMemory OpenFile(String path, Boolean writable = false) => MappedFileMemory.Open(path, writable);

    /// <summary>创建或覆盖文件并建立可写内存映射</summary>
    /// <param name="path">文件路径</param>
    /// <param name="capacity">映射容量（字节）</param>
    /// <returns>文件映射</returns>
    public static MappedFileMemory CreateFile(String path, Int64 capacity) => MappedFileMemory.Create(path, capacity);

    /// <summary>创建按名称共享的内存映射，用于跨进程共享像素缓冲区</summary>
    /// <param name="name">共享映射名称</param>
    /// <param name="capacity">映射容量（字节）</param>
    /// <returns>共享映射</returns>
    public static MappedFileMemory CreateShared(String name, Int64 capacity) => MappedFileMemory.CreateShared(name, capacity);

    /// <summary>打开按名称共享的内存映射</summary>
    /// <param name="name">共享映射名称</param>
    /// <param name="capacity">映射容量（字节），必须与创建方一致</param>
    /// <returns>共享映射</returns>
    public static MappedFileMemory OpenShared(String name, Int64 capacity) => MappedFileMemory.OpenShared(name, capacity);

    /// <summary>从数组池租用缓冲区并创建图像帧，帧与池化内存随租约一起释放</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    /// <param name="pool">自定义数组池，为空时使用 <see cref="ArrayPool{Byte}.Shared"/></param>
    /// <returns>图像帧租约</returns>
    public static ImageFrameLease RentFrame(Int32 width, Int32 height, PixelFormat format, Int32 stride = 0, ArrayPool<Byte> pool = null)
    {
        var length = ImageFrame.GetBufferLength(width, height, format, ref stride);

        return LeaseFrame(AllocatePooled(length, pool), width, height, format, stride);
    }

    /// <summary>用 NewLife 数据包租用像素缓冲区并创建图像帧，释放租约时归还数据包</summary>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    /// <returns>图像帧租约</returns>
    /// <remarks><see cref="OwnerPacket"/> 自带引用计数与切片共享，适合需要把帧像素在多个租约间传递的场景。</remarks>
    public static ImageFrameLease RentPacketFrame(Int32 width, Int32 height, PixelFormat format, Int32 stride = 0)
    {
        var length = ImageFrame.GetBufferLength(width, height, format, ref stride);
        var packet = new OwnerPacket(length);

        return LeaseFrame(new PacketMemoryOwner(packet), width, height, format, stride);
    }

    /// <summary>包装已有内存所有者并创建图像帧，释放租约时一并释放所有者</summary>
    /// <param name="owner">像素内存所有者，可为托管数组、池化、非托管或映射视图</param>
    /// <param name="width">宽度（像素）</param>
    /// <param name="height">高度（像素）</param>
    /// <param name="format">像素格式</param>
    /// <param name="stride">行跨度（字节），小于等于 0 时按紧密排列计算</param>
    /// <returns>图像帧租约</returns>
    public static ImageFrameLease LeaseFrame(IMemoryOwner<Byte> owner, Int32 width, Int32 height, PixelFormat format, Int32 stride = 0)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));

        var frame = new ImageFrame(width, height, format, stride, owner.Memory);

        return new ImageFrameLease(frame, owner);
    }

    /// <summary>把 NewLife 数据包适配为像素内存所有者，释放时归还数据包</summary>
    internal sealed class PacketMemoryOwner(IOwnerPacket packet) : IMemoryOwner<Byte>
    {
        public Memory<Byte> Memory => packet.GetMemory();

        public void Dispose() => packet.Dispose();
    }

    /// <summary>托管数组内存所有者，释放时仅断开引用</summary>
    private sealed class ArrayMemoryOwner : MemoryManager<Byte>
    {
        private Byte[] _array;

        public ArrayMemoryOwner(Int32 length)
        {
            if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), length, "Length must be positive");

            _array = new Byte[length];
        }

        public override Span<Byte> GetSpan()
        {
            var array = _array ?? throw new ObjectDisposedException(nameof(ArrayMemoryOwner));

            return new Span<Byte>(array);
        }

        public override unsafe MemoryHandle Pin(Int32 elementIndex = 0)
        {
            var array = _array ?? throw new ObjectDisposedException(nameof(ArrayMemoryOwner));
            var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
            var pointer = (Byte*)handle.AddrOfPinnedObject() + elementIndex;

            return new MemoryHandle(pointer, handle, this);
        }

        public override void Unpin() { }

        protected override void Dispose(Boolean disposing) => _array = null;
    }
}

