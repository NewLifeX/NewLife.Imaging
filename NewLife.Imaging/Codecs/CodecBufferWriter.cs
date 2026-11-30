using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>基于数组池的可增长字节写入器，编解码器统一写出目标</summary>
/// <remarks>
/// 缓冲从 <see cref="ArrayPool{Byte}.Shared"/> 借用，容量不足时按倍数增长；
/// 数组池按容量分桶复用，常见图片尺寸的大缓冲也能在多次编码之间复用（池上限因运行时而异）。
/// 释放时归还缓冲，<see cref="ToArray"/> 生成精确长度的独立副本。
/// </remarks>
internal sealed class CodecBufferWriter : IBufferWriter<Byte>, IDisposable
{
    private Byte[] _buffer;
    private Int32 _length;

    /// <summary>创建写入器</summary>
    /// <param name="initialCapacity">初始容量（字节）</param>
    public CodecBufferWriter(Int32 initialCapacity = 4096)
    {
        if (initialCapacity <= 0) initialCapacity = 4096;

        _buffer = ArrayPool<Byte>.Shared.Rent(initialCapacity);
    }

    #region 属性
    /// <summary>已写入的字节数</summary>
    public Int32 Length => _length;

    /// <summary>已写入数据的只读视图</summary>
    public ReadOnlySpan<Byte> WrittenSpan
    {
        get
        {
            var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CodecBufferWriter));

            return new ReadOnlySpan<Byte>(buffer, 0, _length);
        }
    }
    #endregion

    #region 写入
    /// <summary>申请可写内存块，容量不足时自动扩容</summary>
    /// <param name="sizeHint">期望的最小可写字节数</param>
    /// <returns>可写内存块，未使用部分不计入长度</returns>
    public Memory<Byte> GetMemory(Int32 sizeHint = 0)
    {
        Ensure(sizeHint > 0 ? sizeHint : 1);
        var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CodecBufferWriter));

        return new Memory<Byte>(buffer, _length, buffer.Length - _length);
    }

    /// <summary>申请可写跨度，容量不足时自动扩容</summary>
    /// <param name="sizeHint">期望的最小可写字节数</param>
    /// <returns>可写跨度，未使用部分不计入长度</returns>
    public Span<Byte> GetSpan(Int32 sizeHint = 0)
    {
        Ensure(sizeHint > 0 ? sizeHint : 1);
        var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CodecBufferWriter));

        return new Span<Byte>(buffer, _length, buffer.Length - _length);
    }

    /// <summary>确认已写入的字节数</summary>
    /// <param name="count">写入字节数</param>
    public void Advance(Int32 count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not be negative");

        Ensure(0);
        if (_length + count > _buffer.Length) throw new ArgumentOutOfRangeException(nameof(count), count, "Advance exceeds the writable buffer");

        _length += count;
    }

    /// <summary>写入字节块</summary>
    /// <param name="data">待写入数据</param>
    public void Write(ReadOnlySpan<Byte> data)
    {
        if (data.Length == 0) return;

        Ensure(data.Length);
        data.CopyTo(new Span<Byte>(_buffer, _length, data.Length));
        _length += data.Length;
    }

    /// <summary>写入单个字节</summary>
    /// <param name="value">字节值</param>
    public void WriteByte(Byte value)
    {
        Ensure(1);
        _buffer[_length++] = value;
    }
    #endregion

    #region 输出
    /// <summary>复制为长度精确的独立数组</summary>
    /// <returns>已写入数据的副本</returns>
    public Byte[] ToArray()
    {
        var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CodecBufferWriter));
        if (_length == 0) return [];
#if NET6_0_OR_GREATER
        var array = GC.AllocateUninitializedArray<Byte>(_length);
#else
        var array = new Byte[_length];
#endif
        Buffer.BlockCopy(buffer, 0, array, 0, _length);

        return array;
    }
    #endregion

    #region 辅助
    private void Ensure(Int32 size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Size must not be negative");

        var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CodecBufferWriter));
        if (_length + (Int64)size <= buffer.Length) return;

        Grow((Int32)Math.Min(Int32.MaxValue - 64L, _length + (Int64)size));
    }

    private void Grow(Int32 required)
    {
        var size = _buffer.Length;
        while (size < required)
        {
            var next = (Int64)size * 2;
            size = next > Int32.MaxValue - 64L ? Int32.MaxValue - 64 : (Int32)next;
        }

        var buffer = ArrayPool<Byte>.Shared.Rent(size);
        Buffer.BlockCopy(_buffer, 0, buffer, 0, _length);
        ArrayPool<Byte>.Shared.Return(_buffer);
        _buffer = buffer;
    }
    #endregion

    #region 释放
    /// <summary>归还池化缓冲，重复调用无副作用</summary>
    public void Dispose()
    {
        var buffer = _buffer;
        if (buffer == null) return;

        _buffer = null;
        _length = 0;
        ArrayPool<Byte>.Shared.Return(buffer);
    }
    #endregion
}

/// <summary>编解码器内部使用的缓冲写入扩展</summary>
/// <remarks>net45 没有 <c>BuffersExtensions.Write</c>，这里提供跨目标框架一致的写入方法。</remarks>
internal static class BufferWriterExtensions
{
    /// <summary>写入字节块</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="data">待写入数据</param>
    public static void WriteBytes(this IBufferWriter<Byte> writer, ReadOnlySpan<Byte> data)
    {
        if (data.Length == 0) return;

        var span = writer.GetSpan(data.Length);
        data.CopyTo(span);
        writer.Advance(data.Length);
    }

    /// <summary>写入单个字节</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="value">字节值</param>
    public static void WriteByteValue(this IBufferWriter<Byte> writer, Byte value)
    {
        var span = writer.GetSpan(1);
        span[0] = value;
        writer.Advance(1);
    }
}
