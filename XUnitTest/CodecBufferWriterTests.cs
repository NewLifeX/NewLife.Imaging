using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>编解码缓冲写入器单元测试</summary>
public class CodecBufferWriterTests
{
    [Fact]
    [DisplayName("写入字节块与单个字节后长度和视图一致")]
    public void WritesBytesAndSingleByte()
    {
        using var writer = new CodecBufferWriter(16);

        writer.WriteBytes([1, 2, 3]);
        writer.WriteByteValue(4);

        Assert.Equal(4, writer.Length);
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, writer.WrittenSpan.ToArray());
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, writer.ToArray());
    }

    [Fact]
    [DisplayName("容量不足时自动扩容并保留已有数据")]
    public void GrowsWhenCapacityExceeded()
    {
        using var writer = new CodecBufferWriter(4);
        var data = new Byte[1000];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)i;

        writer.WriteBytes(data);

        Assert.Equal(data.Length, writer.Length);
        Assert.Equal(data, writer.ToArray());
    }

    [Fact]
    [DisplayName("通过 IBufferWriter.Write 写入超过初始容量的大块")]
    public void WritesLargeBlockThroughInterface()
    {
        using var writer = new CodecBufferWriter(4096);
        var data = new Byte[13500];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)i;

        ((IBufferWriter<Byte>)writer).Write(data);

        Assert.Equal(data, writer.ToArray());
    }

    [Fact]
    [DisplayName("ToArray 返回与内部缓冲解耦的精确副本")]
    public void ToArrayReturnsDetachedCopy()
    {
        using var writer = new CodecBufferWriter(8);
        writer.WriteBytes([1, 2, 3]);

        var array = writer.ToArray();
        writer.WriteByteValue(4);

        Assert.Equal(new Byte[] { 1, 2, 3 }, array);
        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, writer.ToArray());
    }

    [Fact]
    [DisplayName("空写入器返回空数组并允许零字节写入")]
    public void EmptyWriterReturnsEmptyArray()
    {
        using var writer = new CodecBufferWriter();

        writer.WriteBytes(ReadOnlySpan<Byte>.Empty);

        Assert.Equal(0, writer.Length);
        Assert.True(writer.WrittenSpan.IsEmpty);
        Assert.Empty(writer.ToArray());
    }

    [Fact]
    [DisplayName("Advance 校验提交长度")]
    public void AdvanceValidatesBounds()
    {
        using var writer = new CodecBufferWriter(4);
        var writable = writer.GetSpan(4).Length;

        Assert.True(writable >= 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(writable + 1));
        Assert.Equal(0, writer.Length);
    }

    [Fact]
    [DisplayName("通过 GetMemory 写入后提交的数据可读回")]
    public void WriteThroughGetMemory()
    {
        using var writer = new CodecBufferWriter(8);
        var memory = writer.GetMemory(3);
        memory.Span[0] = 9;
        memory.Span[1] = 8;
        memory.Span[2] = 7;

        writer.Advance(3);

        Assert.Equal(new Byte[] { 9, 8, 7 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    [DisplayName("释放后写入或读取视图抛出 ObjectDisposedException，重复释放无副作用")]
    public void DisposeReleasesBuffer()
    {
        var writer = new CodecBufferWriter(16);
        writer.WriteBytes([1, 2, 3]);

        writer.Dispose();
        writer.Dispose();

        Assert.Equal(0, writer.Length);
        Assert.Throws<ObjectDisposedException>(() => writer.WriteByteValue(1));
        Assert.Throws<ObjectDisposedException>(() => writer.WriteBytes([1]));
        Assert.Throws<ObjectDisposedException>(() => writer.WrittenSpan.ToArray());
        Assert.Throws<ObjectDisposedException>(() => writer.ToArray());
    }
}

/// <summary>缓冲写入扩展与只写流适配器单元测试</summary>
public class BufferWriterExtensionsTests
{
    [Fact]
    [DisplayName("扩展方法可向任意 IBufferWriter 写入字节")]
    public void ExtensionsWriteToAnyWriter()
    {
        var writer = new ArrayBufferWriter<Byte>();

        writer.WriteBytes([1, 2]);
        writer.WriteByteValue(3);
        writer.WriteBytes(ReadOnlySpan<Byte>.Empty);

        Assert.Equal(new Byte[] { 1, 2, 3 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    [DisplayName("BufferWriterStream 把写入转发到目标缓冲并拒绝不支持的操作")]
    public void StreamForwardsWritesAndRejectsUnsupportedOperations()
    {
        var writer = new ArrayBufferWriter<Byte>();
        using var stream = new BufferWriterStream(writer);

        stream.Write([1, 2, 3]);
        stream.WriteByte(4);
        stream.Flush();

        Assert.Equal(new Byte[] { 1, 2, 3, 4 }, writer.WrittenSpan.ToArray());
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Read(new Byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<ArgumentNullException>(() => new BufferWriterStream(null));
    }
}
