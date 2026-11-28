using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace NewLife.Imaging;

/// <summary>内存映射文件，用于超大图像与跨进程共享像素缓冲区</summary>
/// <remarks>
/// 文件映射按页分配，视图起始偏移必须是 <see cref="ViewAlignment"/>（64KB，Windows 映射粒度）的整数倍，
/// 这样映射区起点就是视图起点，跨目标框架都无需额外的指针偏移修正。
/// <see cref="GetView"/> 返回的视图必须在文件释放前全部释放；只读映射的视图不可写入，否则会触发访问冲突。
/// 单个 <see cref="Memory{Byte}"/> 视图仍受 <see cref="Int32"/> 长度限制（约 2GB），超过时按瓦片分视图处理。
/// </remarks>
public sealed class MappedFileMemory : IDisposable
{
    /// <summary>视图偏移对齐字节数（64KB）</summary>
    public const Int32 ViewAlignment = 64 * 1024;

    private MemoryMappedFile _file;
    private readonly Boolean _writable;

    private MappedFileMemory(MemoryMappedFile file, Int64 capacity, Boolean writable, String path, String name)
    {
        _file = file;
        Capacity = capacity;
        _writable = writable;
        Path = path;
        Name = name;
    }

    /// <summary>映射容量（字节）</summary>
    public Int64 Capacity { get; }

    /// <summary>是否可写，只读映射写入会触发访问冲突</summary>
    public Boolean IsWritable => _writable;

    /// <summary>映射文件路径，匿名或共享映射为空</summary>
    public String Path { get; }

    /// <summary>共享映射名称，文件映射为空</summary>
    public String Name { get; }

    /// <summary>是否已释放</summary>
    public Boolean IsDisposed => _file == null;

    /// <summary>创建指定视图，起始偏移按 64KB 对齐</summary>
    /// <param name="offset">视图起始偏移（字节），必须是 64KB 的整数倍</param>
    /// <param name="length">视图长度（字节），不超过 2GB</param>
    /// <returns>视图内存所有者，释放后解除映射</returns>
    public IMemoryOwner<Byte> GetView(Int64 offset, Int32 length)
    {
        var file = _file ?? throw new ObjectDisposedException(nameof(MappedFileMemory));
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), length, "View length must be positive");
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), offset, "View offset must not be negative");
        if (length > Capacity || offset > Capacity - length) throw new ArgumentOutOfRangeException(nameof(length), length, "View exceeds the mapped capacity");

        var pageSize = ViewAlignment;
        if (offset % pageSize != 0) throw new ArgumentOutOfRangeException(nameof(offset), offset, "View offset must be a multiple of 64KB");

        var access = _writable ? MemoryMappedFileAccess.ReadWrite : MemoryMappedFileAccess.Read;
        var accessor = file.CreateViewAccessor(offset, length, access);

        return new MappedViewOwner(accessor, length);
    }

    /// <summary>打开已有文件并建立映射</summary>
    /// <param name="path">文件路径</param>
    /// <param name="writable">是否以可写方式映射</param>
    /// <returns>文件映射</returns>
    public static MappedFileMemory Open(String path, Boolean writable = false)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (!System.IO.File.Exists(path)) throw new FileNotFoundException("Mapped file does not exist", path);

        var capacity = new System.IO.FileInfo(path).Length;
        var access = writable ? MemoryMappedFileAccess.ReadWrite : MemoryMappedFileAccess.Read;
        var file = MemoryMappedFile.CreateFromFile(path, System.IO.FileMode.Open, null, 0, access);

        return new MappedFileMemory(file, capacity, writable, path, null);
    }

    /// <summary>创建或覆盖指定文件并建立可写映射</summary>
    /// <param name="path">文件路径</param>
    /// <param name="capacity">映射容量（字节）</param>
    /// <returns>文件映射</returns>
    public static MappedFileMemory Create(String path, Int64 capacity)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive");

        var file = MemoryMappedFile.CreateFromFile(path, System.IO.FileMode.Create, null, capacity, MemoryMappedFileAccess.ReadWrite);

        return new MappedFileMemory(file, capacity, true, path, null);
    }

    /// <summary>创建按名称共享的内存映射，用于跨进程共享像素缓冲区</summary>
    /// <param name="name">共享映射名称</param>
    /// <param name="capacity">映射容量（字节）</param>
    /// <returns>共享映射</returns>
    /// <remarks>命名映射依赖系统共享内存，目前仅 Windows 全面支持；跨平台场景请用文件映射。</remarks>
    public static MappedFileMemory CreateShared(String name, Int64 capacity)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive");

        var file = MemoryMappedFile.CreateNew(name, capacity);

        return new MappedFileMemory(file, capacity, true, null, name);
    }

    /// <summary>打开按名称共享的内存映射</summary>
    /// <param name="name">共享映射名称</param>
    /// <param name="capacity">映射容量（字节），必须与创建方一致</param>
    /// <returns>共享映射</returns>
    /// <remarks>命名映射依赖系统共享内存，目前仅 Windows 全面支持；跨平台场景请用文件映射。</remarks>
    public static MappedFileMemory OpenShared(String name, Int64 capacity)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive");

#pragma warning disable CA1416 // 命名映射在 Windows 与 .NET Core 3.0+ 的 Unix 上可用，分析器只标注了 Windows
        var file = MemoryMappedFile.OpenExisting(name);
#pragma warning restore CA1416

        return new MappedFileMemory(file, capacity, true, null, name);
    }

    /// <summary>释放映射文件，必须先释放全部视图</summary>
    public void Dispose()
    {
        var file = _file;
        if (file == null) return;

        _file = null;
        file.Dispose();
    }

    /// <summary>单个映射视图，释放时解除指针并关闭访问器</summary>
    private sealed class MappedViewOwner : MemoryManager<Byte>
    {
        private MemoryMappedViewAccessor _accessor;
        private readonly Int32 _length;
        private unsafe Byte* _pointer;

        public unsafe MappedViewOwner(MemoryMappedViewAccessor accessor, Int32 length)
        {
            _accessor = accessor;
            _length = length;

            Byte* pointer = null;
            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            // 视图偏移按 64KB 对齐时，映射区起点即视图起点，无需 PointerOffset（net45 无此属性）
            _pointer = pointer;
        }

        public override unsafe Span<Byte> GetSpan()
        {
            if (_accessor == null) throw new ObjectDisposedException(nameof(MappedFileMemory));

            return new Span<Byte>(_pointer, _length);
        }

        public override unsafe MemoryHandle Pin(Int32 elementIndex = 0)
        {
            if (_accessor == null) throw new ObjectDisposedException(nameof(MappedFileMemory));

            return new MemoryHandle(_pointer + elementIndex, default, this);
        }

        public override void Unpin() { }

        protected override unsafe void Dispose(Boolean disposing)
        {
            var accessor = _accessor;
            if (accessor == null) return;

            _accessor = null;
            _pointer = null;
            accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            accessor.Dispose();
        }
    }
}

