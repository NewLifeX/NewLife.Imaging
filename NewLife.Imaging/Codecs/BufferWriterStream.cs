using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>把 <see cref="IBufferWriter{Byte}"/> 适配为只写流，供 DeflateStream 等压缩组件使用</summary>
/// <remarks>只支持写入，读取、定位与长度查询都会抛出 <see cref="NotSupportedException"/>。</remarks>
internal sealed class BufferWriterStream : Stream
{
    private readonly IBufferWriter<Byte> _writer;

    public BufferWriterStream(IBufferWriter<Byte> writer) => _writer = writer ?? throw new ArgumentNullException(nameof(writer));

    public override Boolean CanRead => false;

    public override Boolean CanSeek => false;

    public override Boolean CanWrite => true;

    public override Int64 Length => throw new NotSupportedException();

    public override Int64 Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override Int32 Read(Byte[] buffer, Int32 offset, Int32 count) => throw new NotSupportedException();

    public override Int64 Seek(Int64 offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(Int64 value) => throw new NotSupportedException();

    public override void Write(Byte[] buffer, Int32 offset, Int32 count) => _writer.WriteBytes(new ReadOnlySpan<Byte>(buffer, offset, count));

#if NETSTANDARD2_1_OR_GREATER || NET5_0_OR_GREATER
    public override void Write(ReadOnlySpan<Byte> buffer) => _writer.WriteBytes(buffer);
#endif

    public override void WriteByte(Byte value) => _writer.WriteByteValue(value);
}
